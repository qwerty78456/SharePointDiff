using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using SharePointDiff.Core;

namespace SharePointDiff.App;

public sealed class LibraryRow(LibraryInfo value) : Observable
{
    private bool selected = true;
    public LibraryInfo Value { get; } = value;
    public string Title => Value.Title;
    public string Folder => Value.LocalFolder;
    public bool Selected { get => selected; set => Set(ref selected, value); }
}
public sealed class FileRow(DiffEntry entry, LocalizationService l, Func<OverwriteMode> mode, Action changed) : Observable
{
    private bool selected = entry.Status == DiffStatus.MissingLocal;
    public DiffEntry Entry { get; } = entry;
    public string Path => Entry.RelativePath;
    public bool Selected { get => selected; set { if (Set(ref selected, value)) changed(); } }
    public bool CanSelect => Entry.Status == DiffStatus.MissingLocal || (Entry.IsDifference && mode() == OverwriteMode.Selected);
    public string Status => l["Status" + Entry.Status];
    public string LocalSize => Entry.Local == null ? "—" : FormatBytes(Entry.Local.Hashes.Size, l.Culture);
    public string RemoteSize => Entry.Remote == null ? "—" : FormatBytes(Entry.Remote.Size, l.Culture);
    // Sort keys: the size columns show formatted text, so they sort by these numbers ("—" is null and comes first ascending).
    public long? LocalBytes => Entry.Local?.Hashes.Size;
    public long? RemoteBytes => Entry.Remote?.Size;
    /// <summary>Status order that does not depend on the UI language: what needs attention first.</summary>
    public int StatusRank => Entry.Status switch { DiffStatus.Error => 0, DiffStatus.Unverified => 1, DiffStatus.DifferentHash or DiffStatus.DifferentSize => 2, DiffStatus.MissingLocal => 3, DiffStatus.LocalOnly => 4, _ => 5 };
    public string Reuse => Entry.ReusePath == null ? "" : l["ReuseYes"];
    public string StatusColor => Entry.Status switch { DiffStatus.Match => "#047857", DiffStatus.MissingLocal => "#086A72", DiffStatus.DifferentHash or DiffStatus.DifferentSize => "#995E13", DiffStatus.Error => "#B42318", DiffStatus.Unverified => "#6941C6", _ => "#52657B" };
    public string StatusBackground => Entry.Status switch { DiffStatus.Match => "#ECFDF3", DiffStatus.MissingLocal => "#E8F7F8", DiffStatus.DifferentHash or DiffStatus.DifferentSize => "#FFF5DE", DiffStatus.Error => "#FEF3F2", DiffStatus.Unverified => "#F4F0FF", _ => "#F1F5F9" };
    public string Details
    {
        get
        {
            var e = Entry; var r = e.Remote;
            return string.Join(Environment.NewLine, new[]{e.RelativePath,"",l["LocalHash"]+": "+(e.Local?.Hashes.QuickXorHash??"—"),
                l["RemoteHash"]+": "+(r?.QuickXorHash??"—"),l["Sha256"]+": "+(e.Local?.Hashes.Sha256??"—"),
                l["ReuseSource"]+": "+(e.ReusePath??"—"),e.Issue == null ? "" : TransferMessages.Format(l, e.Issue.Code, e.Issue.Diagnostic) + Environment.NewLine + e.Issue.Detail,"",
                l["Metadata"]+":",r==null?"—":JsonSerializer.Serialize(r.Metadata,JsonFiles.Options)});
        }
    }
    // Sizes are formatted with the UI culture too (42,0 KB / 42.0 KB), so they change with the language.
    public void RefreshText() { Raise(nameof(Status)); Raise(nameof(Reuse)); Raise(nameof(Details)); Raise(nameof(CanSelect)); Raise(nameof(LocalSize)); Raise(nameof(RemoteSize)); }
    /// <summary>Decimal units in the UI language. The culture is explicit: WPF can re-evaluate a binding later in a callback that still carries
    /// the previous thread culture, which left "42,0 KB" in the English grid.</summary>
    public static string FormatBytes(long bytes, IFormatProvider culture) => bytes >= 1_000_000_000 ? string.Create(culture, $"{bytes / 1_000_000_000d:0.00} GB") :
        bytes >= 1_000_000 ? string.Create(culture, $"{bytes / 1_000_000d:0.0} MB") : bytes >= 1000 ? string.Create(culture, $"{bytes / 1000d:0.0} KB") : string.Create(culture, $"{bytes} B");
}

public sealed partial class MainViewModel : Observable, IDisposable
{
    private const string Graph = "https://graph.microsoft.com";
    /// <summary>Raised after a completed Compare or Apply, so the tray agent can drop a prompt that is now out of date.</summary>
    public event Action? WorkspaceChanged;
    public LocalizationService L { get; } = new();
    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];
    public ObservableCollection<LibraryRow> Libraries { get; } = [];
    public ObservableCollection<FileRow> Rows { get; } = [];
    public ICollectionView FilesView { get; }
    public string[] Languages { get; } = ["Tiếng Việt", "English"];
    public bool Demo { get; }
    private Preferences settings = new();
    private SharePointReader? reader;
    private BrowserAuthentication? session;
    private CancellationTokenSource? cancellation;
    private ScanResult? scan;
    private IReadOnlySet<string> locallyChanged = new HashSet<string>();
    /// <summary>Sha256 and SharePoint hash of the last verified version of each file (from the last full scan, kept up to date by Apply),
    /// so "Compare this file again" can re-classify a file without loading the manifest.</summary>
    private Dictionary<string, InstalledDigest> installed = new(StringComparer.Ordinal);
    private bool busy, connected, bulkSelecting, connectionExpanded = true;
    private string siteUrl = "", localRoot = "", filter = "", statusCode = "Ready", progressPath = "", reportDirectory = "";
    private string tenant = "", client = "", profileName = "";
    private int languageIndex, profileIndex = -1, modeIndex, statusFilterIndex;
    private int completed, total;
    private FileRow? selectedRow;
    private string error = "";
    private Func<string>? errorFormatter;
    private string errorDetail = "";
    private bool rehashAllLocal, readAllRemote;
    private IoStatistics? statistics;
    private readonly IdleVerifier? idle;
    private OperationIssue? handledMismatch;
    public MainViewModel(bool demo = false)
    {
        Demo = demo;
        if (!demo) LoadCatalogs();
        idle = demo ? null : (Application.Current as App)?.IdleChecks;
        if (idle != null) idle.Changed += RefreshIdle;
        languageIndex = settings.Language == "en-US" ? 1 : 0; L.Switch(languageIndex == 1 ? "en-US" : "vi-VN");
        FilesView = CollectionViewSource.GetDefaultView(Rows); FilesView.Filter = FilterRow;
        ConnectCommand = new(() => RunAsync(ConnectAsync), () => !Busy && !Demo);
        ForgetSignInCommand = new(() => RunAsync(ForgetSignInAsync), () => !Busy && !Demo && ProfileIndex >= 0 && ProfileIndex < Profiles.Count);
        ScanCommand = new(() => RunAsync(ScanAsync), () => !Busy && connected && !scopeNeedsReview && Libraries.Any(x => x.Selected));
        RecheckFileCommand = new(() => RunAsync(RecheckFileAsync), () => !Busy && !Demo && reader != null &&
            scan != null && SelectedRow?.Entry is { Status: DiffStatus.Error, Remote: not null });
        ApplyCommand = new(() => RunAsync(ApplyAsync), () => !Busy && !Demo && scan != null && CurrentPlan.Items.Count > 0);
        CancelCommand = new(() => { cancellation?.Cancel(); if (!Busy && idle != null) _ = idle.PauseAsync(user: true); }, () => Busy || idle?.Active == true);
        BrowseCommand = new(Browse, () => !Busy);
        AddProfileCommand = new(AddProfile, () => !Busy);
        SaveProfileCommand = new(SaveProfile, () => !Busy);
        SelectVisibleCommand = new(() => SelectVisible(true), () => !Busy);
        ClearVisibleCommand = new(() => SelectVisible(false), () => !Busy);
        OpenReportsCommand = new(OpenReports, () => Directory.Exists(reportDirectory));
        CopyErrorCommand = new(() => { try { Clipboard.SetText(ErrorDetail); } catch { } }, () => ErrorDetail.Length > 0);
        L.PropertyChanged += (_, _) => RefreshLanguage();
        UseThisCopyCommand = new(UseThisCopy, () => !Busy && CanStartWithWindows && settings.StartWithWindows);
        if (profileIndex >= 0) LoadProfileFields();
        else if (openedEntry != null) SetLocalizedError(() => L["ChooseMissingProfile"]);
        ShowCatalogIssues();
        if (demo) LoadDemo();
        RefreshStartup();
    }
    public string SiteUrl { get => siteUrl; set { if (Set(ref siteUrl, value)) { ResetScope(); InvalidateConnection(); } } }
    public string LocalRoot { get => localRoot; set { if (Set(ref localRoot, value)) { InvalidateConnection(); Raise(nameof(RootHint)); } } }
    public string Filter { get => filter; set { if (Set(ref filter, value)) FilesView.Refresh(); } }
    public bool Busy { get => busy; private set { Set(ref busy, value); Raise(nameof(NotBusy)); UpdateCommands(); } }
    public bool NotBusy => !Busy;
    public bool RehashAllLocal { get => rehashAllLocal; set => Set(ref rehashAllLocal, value); }
    public bool ReadAllRemote { get => readAllRemote; set => Set(ref readAllRemote, value); }
    public bool IdleVerification { get => settings.IdleVerification; set { settings.IdleVerification = value; if (value) idle?.Resume(); else if (idle != null) _ = idle.PauseAsync(user: true); Persist(s => s.IdleVerification = value); Raise(); } }
    public string HashSummary => L.Format("HashSummary", Rows.Count(r => r.Entry.Local?.HashBasis == HashBasis.Saved), Rows.Count(r => r.Entry.Local?.HashBasis == HashBasis.Fresh));
    public string RemoteReadSummary => scan?.RemoteReads is { Count: > 0 } reads ? L.Format("RemoteReadSummary", reads.Min(r => r.FullReadAt).ToLocalTime().ToString("g", L.Culture)) : "";
    public string IoSummary => statistics == null ? "" : FormatIo(statistics);
    public string IdleInfo => idle?.LastError is { } issue ? L["Error" + issue.Code] + " " + issue.Path
        : idle?.PausedByUser == true ? L["IdlePaused"] : idle?.Active == true ? L["IdleChecking"] : idle?.LastResult is { } result ? L.Format("IdleChecked", result.VerifiedBlocks, FileRow.FormatBytes(result.ReadBytes, L.Culture)) : L["IdleCheckHint"];
    private void RefreshIdle()
    {
        Raise(nameof(IdleInfo)); CancelCommand.Update();
        // The mismatch asks for a new Compare: drop the scan once per report. Every operation pauses the idle check (Changed), so
        // without this the Compare the message asks for would be dropped again before Apply could use it.
        if (idle?.LastError is { Code: "HashCacheMismatch" } mismatch && !ReferenceEquals(mismatch, handledMismatch)) { handledMismatch = mismatch; scan = null; }
        ApplyCommand.Update();
    }
    public bool ConnectionExpanded { get => connectionExpanded; set => Set(ref connectionExpanded, value); }
    public int LanguageIndex { get => languageIndex; set { if (Set(ref languageIndex, value)) { string language = value == 1 ? "en-US" : "vi-VN"; L.Switch(language); Persist(s => s.Language = language); } } }
    public int ProfileIndex { get => profileIndex; set { if (Set(ref profileIndex, value)) { LoadProfileFields(); InvalidateConnection(); } } }
    public string ProfileName { get => profileName; set => Set(ref profileName, value); }
    public string Tenant { get => tenant; set => Set(ref tenant, value); }
    public string Client { get => client; set => Set(ref client, value); }
    public int ModeIndex { get => modeIndex; set { if (Set(ref modeIndex, value)) { foreach (var r in Rows) r.RefreshText(); RefreshPlan(); } } }
    public int StatusFilterIndex { get => statusFilterIndex; set { if (Set(ref statusFilterIndex, value)) FilesView.Refresh(); } }
    public FileRow? SelectedRow { get => selectedRow; set { Set(ref selectedRow, value); Raise(nameof(Details)); Raise(nameof(SelectedPath)); Raise(nameof(MetadataItems)); Raise(nameof(SelectedFileError)); RecheckFileCommand?.Update(); } }
    public string Details => SelectedRow?.Details ?? L["DetailsHint"];
    public string SelectedPath => SelectedRow?.Path ?? L["DetailsHint"];
    public string SelectedFileError => SelectedRow?.Entry.Issue is { } issue ? TransferMessages.Format(L, issue.Code, issue.Diagnostic) : "";
    public IReadOnlyList<MetadataDisplay> MetadataItems
    {
        get
        {
            var rows = new List<MetadataDisplay>();
            if (SelectedRow?.Entry.Local is { } local)
            {
                rows.Add(new(L["HashBasisLabel"], L[local.HashBasis == HashBasis.Saved ? "SavedHash" : "FreshHash"]));
                rows.Add(new(L["LastHashedAt"], local.LastHashedAt?.ToLocalTime().ToString("g", L.Culture) ?? L["UnknownTime"]));
            }
            if (SelectedRow?.Entry.Remote is not { } r) return rows;
            var m = r.Metadata;
            rows.Add(new(L["MetadataReadAt"], m.ObservedAt?.ToLocalTime().ToString("g", L.Culture) ?? L["UnknownTime"]));
            foreach (var c in m.Columns.EnumerateArray())
            {
                if (c.TryGetProperty("Hidden", out var hidden) && hidden.GetBoolean()) continue;
                string n = c.GetProperty("InternalName").GetString()!;
                string value = MetadataFields.TryGet(m.DisplayValues, c, out var d) ? d.ToString() : MetadataFields.TryGet(m.Fields, c, out var raw) ? raw.ToString() : "";
                if (value.Length > 0) rows.Add(new(c.GetProperty("Title").ToString(), value));
            }
            if (rows.Count == 0) foreach (var p in m.Fields.EnumerateObject()) rows.Add(new(p.Name, p.Value.ToString()));
            return rows;
        }
    }
    // Formatted here with the UI culture: a XAML StringFormat would use the window's default en-US language (10,000 in Vietnamese).
    public IReadOnlyList<SummaryStat> SummaryStats => [
        new(L["StatTotal"],Rows.Count,"#172C43",L.Culture),new(L["StatMatch"],Rows.Count(x=>x.Entry.Status==DiffStatus.Match),"#047857",L.Culture),
        new(L["StatMissing"],Rows.Count(x=>x.Entry.Status==DiffStatus.MissingLocal),"#086A72",L.Culture),new(L["StatDifferent"],Rows.Count(x=>x.Entry.IsDifference),"#995E13",L.Culture),
        new(L["StatLocal"],Rows.Count(x=>x.Entry.Status==DiffStatus.LocalOnly),"#52657B",L.Culture),new(L["StatReview"],Rows.Count(x=>x.Entry.Status is DiffStatus.Error or DiffStatus.Unverified),"#6941C6",L.Culture)];
    public string Error { get => errorFormatter?.Invoke() ?? error; private set { errorFormatter = null; Set(ref error, value); Raise(nameof(Error)); } }
    internal void SetLocalizedError(Func<string> formatter) { errorFormatter = formatter; Raise(nameof(Error)); }
    public string ErrorDetail { get => errorDetail; private set { Set(ref errorDetail, value); CopyErrorCommand?.Update(); } }
    public string StatusText => L.Format(statusCode, completed, total);
    public string ProgressPath { get => progressPath; private set => Set(ref progressPath, value); }
    public double ProgressPercent => total > 0 ? Math.Clamp(100d * completed / total, 0, 100) : 0;
    public bool Indeterminate => Busy && total == 0;
    public string Summary => L.Format("Summary", Rows.Count, Rows.Count(x => x.Entry.Status == DiffStatus.Match), Rows.Count(x => x.Entry.Status == DiffStatus.MissingLocal), Rows.Count(x => x.Entry.IsDifference), Rows.Count(x => x.Entry.Status == DiffStatus.LocalOnly), Rows.Count(x => x.Entry.Status is DiffStatus.Error or DiffStatus.Unverified));
    public SyncPlan CurrentPlan => DiffService.Plan(Rows.Select(x => x.Entry), Rows.Where(x => x.Selected).Select(x => SafePaths.Key(x.Path)).ToHashSet(), (OverwriteMode)ModeIndex);
    public string Estimate
    {
        get { var p = CurrentPlan; return L.Format("Estimate", p.Missing, p.Replacements, p.Reused, FileRow.FormatBytes(p.NetworkBytes, L.Culture), FileRow.FormatBytes(p.BackupBytes, L.Culture)); }
    }
    public AsyncCommand ConnectCommand { get; }
    public AsyncCommand ForgetSignInCommand { get; }
    public AsyncCommand ScanCommand { get; }
    public AsyncCommand ApplyCommand { get; }
    public AsyncCommand RecheckFileCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand BrowseCommand { get; }
    public RelayCommand AddProfileCommand { get; }
    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand SelectVisibleCommand { get; }
    public RelayCommand ClearVisibleCommand { get; }
    public RelayCommand OpenReportsCommand { get; }
    public RelayCommand CopyErrorCommand { get; }
    private bool FilterRow(object o)
    {
        if (o is not FileRow r) return false;
        if (Filter.Length > 0 && !r.Path.Contains(Filter, StringComparison.CurrentCultureIgnoreCase)) return false;
        return StatusFilterIndex switch { 1 => r.Entry.Status == DiffStatus.MissingLocal, 2 => r.Entry.IsDifference, 3 => r.Entry.Status == DiffStatus.LocalOnly, 4 => r.Entry.Status is DiffStatus.Error or DiffStatus.Unverified, 5 => r.Entry.Status == DiffStatus.Match, 6 => locallyChanged.Contains(SafePaths.Key(r.Path)), _ => true };
    }
    private IReadOnlyList<LibraryMappingWarning> mappingWarnings = [];
    public string MappingWarningText => string.Join(Environment.NewLine, mappingWarnings.Select(w => FormatMappingWarning(L, w)));
    internal static string FormatMappingWarning(LocalizationService language, LibraryMappingWarning warning) =>
        language.Format("LibraryMappingHistoryWarning", warning.Title, warning.LibraryId, string.Join(", ", warning.PreviousFolders), warning.CurrentFolder);
    private void SetMappingWarnings(IReadOnlyList<LibraryMappingWarning> warnings)
    {
        mappingWarnings = warnings;
        Raise(nameof(MappingWarningText));
    }
    private void InvalidateConnection() { connected = false; scan = null; installed.Clear(); locallyChanged = new HashSet<string>(); Libraries.Clear(); Rows.Clear(); SetMappingWarnings([]); RefreshPlan(); RefreshStartup(); }
    private void LoadProfileFields() { if (ProfileIndex < 0 || ProfileIndex >= Profiles.Count) { ProfileName = Tenant = Client = ""; return; } var p = Profiles[ProfileIndex]; ProfileName = p.Name; Tenant = p.TenantId; Client = p.ClientId; }
    private void AddProfile() { ProfileIndex = -1; ProfileName = ""; Tenant = ""; Client = ""; InvalidateConnection(); }
    private async void SaveProfile()
    {
        Busy = true;
        try
        {
            var p = new ConnectionProfile(ProfileName.Trim(), Tenant.Trim(), Client.Trim());
            if (string.IsNullOrEmpty(p.Name) || !Guid.TryParse(p.ClientId, out _) || string.IsNullOrWhiteSpace(p.TenantId)) throw new OperationException("InvalidProfile");
            int i = ProfileIndex;
            var previous = i >= 0 && i < Profiles.Count ? Profiles[i] : null;
            if (!Demo)
                await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, catalog =>
                    p = catalog.Save(p, previous, makeDefault: true));
            if (previous != null) Profiles[i] = p; else { Profiles.Add(p); i = Profiles.Count - 1; }
            profileIndex = i; Raise(nameof(ProfileIndex)); InvalidateConnection(); Error = "";
        }
        catch (OperationException ex) { SetError(ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetError(new OperationException("SettingsWrite", SettingsStore.PathName, ex)); }
        finally { Busy = false; }
    }
    private void Browse()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = L["ChooseFolder"] };
        if (dialog.ShowDialog() == true) LocalRoot = dialog.FolderName;
    }
    private async Task ConnectAsync(CancellationToken ct)
    {
        using var measurements = IoMetrics.Begin("Connect");
        if (ProfileIndex < 0 || ProfileIndex >= Profiles.Count) throw new OperationException("InvalidProfile", CatalogStore.ProfilesPath);
        string site = SafePaths.SiteUri(SiteUrl).ToString().TrimEnd('/');
        if (!Directory.Exists(LocalRoot)) throw new OperationException("InvalidRoot", LocalRoot);
        InvalidateConnection();
        var profile = Profiles[ProfileIndex];
        session = BrowserAuthentication.Shared(profile, SettingsStore.TokenCacheDirectory);
        reader?.Dispose(); reader = new(session.Interactive);
        SetStatus("Connecting");
        // Sign in for both resources first, so the saved sign-in is checked read-only for Graph and SharePoint before anything else.
        await session.SignInAsync([Graph, new Uri(site).GetLeftPart(UriPartial.Authority)], ct);
        var connection = await new DiffService(reader).ConnectWithWarningsAsync(site, LocalRoot, ct);
        var list = connection.Libraries;
        SetMappingWarnings(connection.Warnings);
        var entry = history.Entries.Find(e => e.Matches(site, LocalRoot, profile.Id));
        if (entry == null && openedEntry is { } requestedEntry &&
            (requestedEntry.ProfileId == profile.Id || !Profiles.Any(p => p.Id == requestedEntry.ProfileId)))
            entry = requestedEntry;
        if (entry?.Id != openedEntry?.Id) singleLibrary = null;
        var requested = entry?.Selection(singleLibrary);
        var included = requested?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = entry?.Missing(list, singleLibrary) ?? [];
        scopeNeedsReview = missing.Length > 0;
        Libraries.Clear();
        foreach (var library in list)
        {
            var row = new LibraryRow(library) { Selected = included == null || included.Contains(LibrarySelectionStore.Id(library.Id)) };
            row.PropertyChanged += (_, _) => { scopeNeedsReview = false; scopeWarning = ""; Raise(nameof(ScopeHint)); scan = null; Rows.Clear(); RefreshPlan(); RefreshStartup(); };
            Libraries.Add(row);
        }
        connected = true;
        ConnectionExpanded = scopeNeedsReview;
        SetStatus("Connected", list.Count, list.Count);
        openedEntry = null;
        try
        {
            await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, catalog =>
            {
                var names = list.Select(l => new HistoryLibrary(LibrarySelectionStore.Id(l.Id), l.Title));
                openedEntry = catalog.Visit(site, LocalRoot, profile.Id, names, entry?.Included);
                history = catalog;
            }, ct);
        }
        catch (OperationException ex) when (ex.Code is "SettingsRead" or "SettingsWrite" or "SettingsBusy")
        { RememberIssue(ex); }
        scopeWarning = missing.Length == 0 ? "" : string.Join(", ", missing);
        Raise(nameof(ScopeHint));
        UpdateCommands();
        // A write-capable app registration still works here, but its sign-in is never kept on disk.
        if (session.PersistenceBlocked)
        {
            var permissions = session.PermissionReports;
            SetLocalizedError(() => PermissionMessages.Format(L, permissions));
            ErrorDetail = JsonSerializer.Serialize(PermissionMessages.Audit(permissions), JsonFiles.Options);
            try { ErrorDetail += Environment.NewLine + PermissionMessages.Save(L, permissions); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorDetail += Environment.NewLine + L["LogWriteFailed"] + ": " + ex.Message; }
        }
        ShowCatalogIssues();
        RefreshStartup();
        SetStatistics(measurements.Snapshot(), "Connect");
    }
    private async Task ForgetSignInAsync(CancellationToken ct)
    {
        if (ProfileIndex < 0 || ProfileIndex >= Profiles.Count) throw new OperationException("InvalidProfile", CatalogStore.ProfilesPath);
        await BrowserAuthentication.Shared(Profiles[ProfileIndex], SettingsStore.TokenCacheDirectory).ForgetAsync(ct);
        reader?.Dispose(); reader = null; InvalidateConnection(); ConnectionExpanded = true; SetStatus("SignInForgotten");
    }
    private async Task ScanAsync(CancellationToken ct)
    {
        if (reader == null) throw new OperationException("InvalidProfile");
        var selected = Libraries.Where(x => x.Selected).Select(x => x.Value).ToArray();
        string site = DiffService.NormalizeSite(SiteUrl), root = LocalRoot; var progress = CreateProgress();
        var options = new ScanOptions(RehashAllLocal, ReadAllRemote);
        scan = await Task.Run(() => new DiffService(reader).ScanAsync(site, root, selected, progress, ct, options: options), ct);
        SetStatistics(scan.Statistics, "Compare"); RehashAllLocal = false; ReadAllRemote = false;
        var workspace = new Workspace(site, root);
        // Keep the workspace selection for existing CLI callers without a saved connection.
        LibrarySelection? previous;
        try { previous = LibrarySelectionStore.Read(workspace.DataRoot); }
        catch (OperationException) { previous = null; }
        if (scan.Issues.Count == 0 && singleLibrary == null && !agentScope)
        {
            await LibrarySelectionStore.WriteAsync(workspace, LibrarySelectionStore.Merge(previous, Libraries.Select(x => x.Value), selected, DateTimeOffset.Now), ct);
            if (openedEntry is { } entry)
            {
                try
                {
                    await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, catalog =>
                    {
                        catalog.SaveGroup(entry.Id, selected.Select(l => LibrarySelectionStore.Id(l.Id)).ToArray());
                        history = catalog;
                        openedEntry = catalog.Entries.Find(e => e.Id == entry.Id);
                    }, ct);
                }
                catch (OperationException ex) when (ex.Code is "SettingsRead" or "SettingsWrite" or "SettingsBusy")
                { RememberIssue(ex); ShowCatalogIssues(); }
            }
        }
        // The scan hands over the manifest digest it already holds; loading the manifest again here would block the window.
        installed = new(scan.Installed ?? new Dictionary<string, InstalledDigest>(), StringComparer.Ordinal);
        locallyChanged = DiffService.LocallyChangedKeys(scan.Entries, installed);
        Rows.Clear(); foreach (var e in scan.Entries) Rows.Add(new(e, L, () => (OverwriteMode)ModeIndex, RefreshPlan));
        modeIndex = 0; Raise(nameof(ModeIndex));
        reportDirectory = workspace.DataRoot;
        if (scan.Issues.Count > 0)
        {
            var issues = scan.Issues.ToArray();
            SetLocalizedError(() => L.Format("ScanIssues", issues.Length) + Environment.NewLine + string.Join(Environment.NewLine, issues.Take(20).Select(x => L["Error" + x.Code] + ": " + x.Path)));
        }
        if (scan.Issues.Count > 0) ErrorDetail = string.Join(Environment.NewLine + Environment.NewLine, scan.Issues.Select(x => $"{x.Code}: {x.Path}\n{x.Detail}"));
        if (handledMismatch != null) idle?.Acknowledge(handledMismatch);
        WorkspaceChanged?.Invoke();
        SetStatus("ScanComplete", Rows.Count, Rows.Count); RefreshPlan(); RefreshStartup();
    }
    private async Task RecheckFileAsync(CancellationToken ct)
    {
        if (reader == null || scan?.Libraries is not { } libraries || SelectedRow is not { } row) return;
        var currentScan = scan;
        var service = new DiffService(reader);
        SetStatus("RecheckingFile");
        var result = await Task.Run(() => service.CompareFilesAsync(currentScan.SiteUrl, currentScan.LocalRoot,
            libraries, [row.Path], ct), ct);
        if (scan == currentScan) ApplyRecheck(row, result);
    }
    /// <summary>Shows the result of "Compare this file again" for one row. Separate so the agent smoke can drive it without a network.</summary>
    internal void ApplyRecheck(FileRow row, ScanResult result)
    {
        if (scan is not { } currentScan) return;
        var entry = result.Entries.SingleOrDefault();
        bool failed = entry == null || entry.Status is DiffStatus.Error or DiffStatus.LocalOnly;
        if (failed)
        {
            var issue = entry?.Issue ?? new OperationIssue("RemoteMissing", row.Path);
            entry = FailedEntry(row.Entry, issue);
            SetLocalizedError(() => TransferMessages.Format(L, issue.Code, issue.Diagnostic) + Environment.NewLine + issue.Path);
            ErrorDetail = issue.Detail ?? "";
        }

        int index = Rows.IndexOf(row);
        if (index < 0) return;
        if (result.Statistics != null) SetStatistics(result.Statistics, "RecheckFile");
        // A successful comparison re-classifies this file for the "Locally changed" filter (review item 6.3); a failed one teaches
        // nothing new, so the file keeps its earlier answer. Update the set before the row is replaced, so the view filters the new row with it.
        if (!failed) locallyChanged = DiffService.MergeLocallyChanged(locallyChanged, [entry!], DiffService.LocallyChangedKeys([entry!], installed));
        ModeIndex = (int)OverwriteMode.KeepLocal;
        var replacement = new FileRow(entry!, L, () => (OverwriteMode)ModeIndex, RefreshPlan) { Selected = false };
        Rows[index] = replacement;
        SelectedRow = replacement;
        scan = currentScan with { Entries = Rows.Select(x => x.Entry).ToArray(), IsPartial = true };
        reportDirectory = result.ReportDirectory ?? reportDirectory;
        SetStatus(entry!.Status == DiffStatus.Error ? "Failed" : "FileRechecked");
        RefreshPlan();
    }

    private static DiffEntry FailedEntry(DiffEntry entry, OperationIssue issue) =>
        new() { RelativePath = entry.RelativePath, Local = entry.Local, Remote = entry.Remote, Status = DiffStatus.Error, Issue = issue };

    private async Task ApplyAsync(CancellationToken ct)
    {
        if (reader == null || scan == null) return;
        var plan = CurrentPlan;
        // Clicking Apply after the explicit mode/selection and estimate is the user's authorization.
        var progress = CreateProgress();
        var result = await Task.Run(() => new SyncEngine(reader).ApplyAsync(scan, plan, progress, ct), ct);
        SetStatistics(result.Statistics, "Apply");
        reportDirectory = result.RunDirectory;
        var completedResults = result.Results.Where(r => r.Status is "Verified" or "DownloadedUnverified").ToDictionary(r => SafePaths.Key(r.Path));
        var success = completedResults.Keys.ToHashSet();
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i]; if (!success.Contains(SafePaths.Key(row.Path))) continue;
            var e = row.Entry;
            var completed = completedResults[SafePaths.Key(row.Path)];
            // The manifest now records exactly these bytes as the verified SharePoint version.
            installed[SafePaths.Key(row.Path)] = new(completed.NewSha256 ?? throw new InvalidOperationException("Successful transfer has no installed hash: " + row.Path), completed.SharePointHash);
            var latest = completed.InstalledRemote ?? throw new InvalidOperationException("Successful transfer has no installed metadata: " + row.Path);
            Rows[i] = new(new()
            {
                RelativePath = e.RelativePath,
                Remote = latest,
                Local = completed.InstalledLocal ?? throw new InvalidOperationException("Successful transfer has no installed hashes: " + row.Path),
                Status = latest?.QuickXorHash is { Length: > 0 } ? DiffStatus.Match : DiffStatus.Unverified
            }, L, () => (OverwriteMode)ModeIndex, RefreshPlan);
        }
        // Installed files now equal SharePoint, so they are no longer "locally changed".
        locallyChanged = locallyChanged.Where(k => !success.Contains(k)).ToHashSet(); FilesView.Refresh();
        modeIndex = 0; Raise(nameof(ModeIndex));
        var failed = result.Results.Where(x => x.Status == "Error").ToArray();
        if (failed.Length > 0)
        {
            var failuresByPath = failed.ToDictionary(x => SafePaths.Key(x.Path));
            for (int i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                if (!failuresByPath.TryGetValue(SafePaths.Key(row.Path), out var failure)) continue;
                bool wasSelected = SelectedRow == row;
                var issue = new OperationIssue(failure.Error ?? "TransferFailed", failure.Path, Diagnostic: failure.Diagnostic);
                var failedRow = new FileRow(FailedEntry(row.Entry, issue), L, () => (OverwriteMode)ModeIndex, RefreshPlan);
                Rows[i] = failedRow;
                if (wasSelected) SelectedRow = failedRow;
            }
            FilesView.Refresh();
            SetLocalizedError(() => string.Join(Environment.NewLine, failed.Take(30)
                .Select(x => x.Path + Environment.NewLine + TransferMessages.Format(L, x.Error ?? "TransferFailed", x.Diagnostic))));
            string errors = Path.Combine(reportDirectory, "errors");
            ErrorDetail = Directory.Exists(errors) ? string.Join(Environment.NewLine, Directory.GetFiles(errors, "*.json").Select(File.ReadAllText)) : Error;
        }
        // Rows now hold the installed versions; drop the superseded scan entries. The view is partial, so a second Apply without
        // a new Compare never runs retention (the same rule as after "Compare this file again").
        scan = scan with { Entries = Rows.Select(x => x.Entry).ToArray(), IsPartial = true };
        SetStatus(result.Cancelled || result.StopReason != null ? "Cancelled" : "ApplyComplete", success.Count, result.Results.Count);
        WorkspaceChanged?.Invoke();
        await File.WriteAllTextAsync(Path.Combine(reportDirectory, "summary.txt"), L.Format("ReportSummary", success.Count, failed.Length, result.Results.Sum(x => x.BytesDownloaded), reportDirectory), CancellationToken.None);
        RefreshPlan();
    }
    private IProgress<OperationProgress> CreateProgress()
    {
        return new ThrottledProgress(new Progress<OperationProgress>(p =>
        {
            SetStatus(p.Code, p.Completed, p.Total); ProgressPath = p.Path ?? "";
            if (p.TotalBytes > 0) { completed = (int)Math.Min(1000, 1000d * p.Bytes / p.TotalBytes); total = 1000; Raise(nameof(ProgressPercent)); }
        }));
    }
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (Busy) return; Busy = true; Error = ""; ErrorDetail = ""; cancellation = new(); completed = total = 0;
        try { if (idle != null) await idle.PauseAsync(); await action(cancellation.Token); }
        catch (OperationCanceledException) { SetStatus("Cancelled"); }
        catch (Exception ex) when (ex is OperationException or IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        { SetError(ex); SetStatus("Failed"); }
        finally { Busy = false; cancellation.Dispose(); cancellation = null; Raise(nameof(Indeterminate)); RefreshPlan(); }
    }
    internal Task BackgroundWorkForSmokeAsync()
    {
        if (!Demo) throw new InvalidOperationException("Synthetic work requires demo mode");
        return RunAsync(async ct =>
        {
            var progress = CreateProgress();
            await Task.Run(async () =>
            {
                for (int i = 0; i < 200; i++) { ct.ThrowIfCancellationRequested(); progress.Report(new("Hashing", i, 200, "synthetic")); await Task.Delay(50, ct); }
            }, ct);
        });
    }
    private void SetError(Exception ex)
    {
        string code = ex is OperationException op ? op.Code : ex is IOException ? "FileIoError" : "Unexpected";
        string action = StatusText; string? path = (ex as OperationException)?.ItemPath ?? ProgressPath;
        string? log = null;
        try { log = ErrorDetails.Save(ex, action, path); }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException) { log = L["LogWriteFailed"] + ": " + logError.Message; }
        SetLocalizedError(() => L["Error" + code] + Environment.NewLine + ex.GetBaseException().Message + (path != null ? Environment.NewLine + path : ""));
        ErrorDetail = ErrorDetails.Format(ex, action, path, log);
    }
    private void SetStatus(string code, int done = 0, int count = 0) { statusCode = code; completed = done; total = count; Raise(nameof(StatusText)); Raise(nameof(ProgressPercent)); Raise(nameof(Indeterminate)); }
    private void RefreshPlan() { if (bulkSelecting) return; Raise(nameof(Estimate)); Raise(nameof(Summary)); Raise(nameof(SummaryStats)); Raise(nameof(HashSummary)); Raise(nameof(RemoteReadSummary)); Raise(nameof(IoSummary)); Raise(nameof(Details)); Raise(nameof(SelectedPath)); Raise(nameof(MetadataItems)); Raise(nameof(SelectedFileError)); Raise(nameof(IdleInfo)); UpdateCommands(); }
    private void RefreshLanguage() { foreach (var r in Rows) r.RefreshText(); FilesView.Refresh(); Raise(nameof(StatusText)); Raise(nameof(Error)); Raise(nameof(RootHint)); Raise(nameof(ScopeHint)); Raise(nameof(MappingWarningText)); RefreshPlan(); RefreshStartup(); }
    // ---- Check at Windows sign-in -------------------------------------------------------------
    public RelayCommand UseThisCopyCommand { get; }
    /// <summary>The logon check needs a completed Compare for this site and folder, real settings, and a sign-in that may be kept on disk.</summary>
    public bool CanStartWithWindows => !Demo && !SettingsStore.IsRedirected && HasSelection && openedEntry != null && !PersistenceBlocked && ProfileIndex >= 0 && ProfileIndex < Profiles.Count;
    /// <summary>Turning the option off is always possible; turning it on needs <see cref="CanStartWithWindows"/>.</summary>
    public bool CanToggleStartWithWindows => !Demo && !SettingsStore.IsRedirected && (settings.StartWithWindows || CanStartWithWindows);
    /// <summary>The shared session of the selected profile (the same one the tray agent uses) has seen a token that is not read-only.</summary>
    private bool PersistenceBlocked
    {
        get
        {
            if (ProfileIndex < 0 || ProfileIndex >= Profiles.Count) return false;
            try { return BrowserAuthentication.Shared(Profiles[ProfileIndex], SettingsStore.TokenCacheDirectory).PersistenceBlocked; }
            catch (OperationException) { return false; } // an incomplete profile is reported by Connect
        }
    }
    public bool StartWithWindows
    {
        get => settings.StartWithWindows;
        set
        {
            if (value == settings.StartWithWindows || (value && !CanStartWithWindows)) { RefreshStartup(); return; }
            var pin = value ? new BackgroundTarget(openedEntry!.Id, Libraries.Where(r => r.Selected).Select(r => LibrarySelectionStore.Id(r.Value.Id)).ToArray()) : null;
            SetStartupAsync(pin);
            RefreshStartup();
        }
    }
    public string StartupHint
    {
        get
        {
            if (Demo) return L["StartupDemo"];
            if (SettingsStore.IsRedirected) return L["StartupRedirected"];
            if (settings.Target is { } target)
            {
                var entry = history.Entries.Find(e => e.Id == target.EntryId);
                if (entry == null) return L["ErrorPinnedHistoryMissing"];
                var profile = Profiles.FirstOrDefault(p => p.Id == entry.ProfileId);
                if (profile == null) return L["ErrorPinnedProfileMissing"];
                var names = target.LibraryIds.Select(id => entry.Libraries.FirstOrDefault(l => l.Id == id)?.Title ?? id);
                return L.Format("PinnedTarget", entry.Site, entry.Root, profile.Name, string.Join(", ", names));
            }
            if (PersistenceBlocked) return PermissionMessages.Format(L, BrowserAuthentication.Shared(Profiles[ProfileIndex], SettingsStore.TokenCacheDirectory).PermissionReports);
            return L[HasSelection ? "StartupHint" : "StartupNeedsCompare"];
        }
    }
    public string StartupWarning
    {
        get
        {
            if (Demo || SettingsStore.IsRedirected || !settings.StartWithWindows) return "";
            StartupRegistration.State state;
            try { state = StartupRegistration.Read(); } catch (OperationException ex) { return L["Error" + ex.Code]; }
            if (!state.IsCurrent) return state.TargetExists && StartupCommand.TryParse(state.Value, out string other, out _) ? L.Format("StartupPathMismatch", other) : L["StartupMissingTarget"];
            if (state.DisabledByUser) return L["StartupDisabledInTaskManager"];
            return StartupCommand.IsTemporaryLocation(StartupRegistration.Exe) ? L["StartupTemporaryLocation"] : "";
        }
    }
    private bool HasSelection => connected && scan is { Issues.Count: 0 } && Libraries.Any(l => l.Selected);

    private async void SetStartupAsync(BackgroundTarget? pin)
    {
        Busy = true;
        try
        {
            var previous = settings.Target;
            await SettingsStore.UpdateAsync(p => p.Target = pin);
            try { StartupRegistration.Apply(pin != null); }
            catch (OperationException) { await SettingsStore.UpdateAsync(p => p.Target = previous); throw; }
            settings.Target = pin;
        }
        catch (OperationException ex) { SetError(ex); }
        finally { Busy = false; RefreshStartup(); }
    }
    private void UseThisCopy()
    {
        try { StartupRegistration.Apply(true); } catch (OperationException ex) { SetError(ex); }
        RefreshStartup();
    }
    private void RefreshStartup()
    {
        Raise(nameof(StartWithWindows)); Raise(nameof(CanStartWithWindows)); Raise(nameof(CanToggleStartWithWindows)); Raise(nameof(StartupHint)); Raise(nameof(StartupWarning)); UseThisCopyCommand?.Update();
    }
    private void SelectVisible(bool selected) { bulkSelecting = true; try { foreach (FileRow row in FilesView.Cast<FileRow>().Where(x => x.CanSelect)) row.Selected = selected; } finally { bulkSelecting = false; RefreshPlan(); } }
    private void UpdateCommands() { UseThisCopyCommand?.Update(); ConnectCommand?.Update(); ForgetSignInCommand?.Update(); ScanCommand?.Update(); ApplyCommand?.Update(); RecheckFileCommand?.Update(); CancelCommand?.Update(); BrowseCommand?.Update(); AddProfileCommand?.Update(); SaveProfileCommand?.Update(); SelectVisibleCommand?.Update(); ClearVisibleCommand?.Update(); OpenReportsCommand?.Update(); }
    private async void Persist(Action<Preferences> edit)
    {
        if (Demo) return;
        try { await SettingsStore.UpdateAsync(edit); }
        catch (OperationException ex) { SetError(ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetError(new OperationException("SettingsWrite", SettingsStore.PathName, ex)); }
    }
    private void OpenReports() { if (Directory.Exists(reportDirectory)) Process.Start(new ProcessStartInfo(reportDirectory) { UseShellExecute = true }); }
    public void LoadDemo()
    {
        siteUrl = DemoData.Site; localRoot = DemoData.Root;
        Profiles.Clear(); Profiles.Add(new("Contoso • demo", "contoso.onmicrosoft.com", "00000000-0000-0000-0000-000000000000")); profileIndex = 0; LoadProfileFields();
        Libraries.Add(new(DemoData.Library));
        foreach (var entry in DemoData.Scan().Entries) Rows.Add(new(entry, L, () => (OverwriteMode)ModeIndex, RefreshPlan));
        ConnectionExpanded = false; SetStatus("DemoMode"); RefreshPlan();
    }
    /// <summary>Shows a scan made by the logon check ("Details" on the card), in Keep-local mode so nothing is replaced by accident.</summary>
    public void LoadAgentScan(CheckOutcome outcome, SharePointReader? agentReader, HistoryEntry? target = null)
    {
        ResetScope();
        if (target != null)
        {
            ProfileIndex = Profiles.ToList().FindIndex(p => p.Id == target.ProfileId);
            openedEntry = target;
            // The agent provides a pinned subset. Its view must never replace the saved group.
            agentScope = true;
        }
        siteUrl = outcome.Scan.SiteUrl; localRoot = outcome.Scan.LocalRoot; Raise(nameof(SiteUrl)); Raise(nameof(LocalRoot));
        if (agentReader != null) { reader?.Dispose(); reader = agentReader; }
        Libraries.Clear();
        foreach (var library in outcome.Libraries) { var row = new LibraryRow(library); row.PropertyChanged += (_, _) => { scan = null; Rows.Clear(); RefreshPlan(); }; Libraries.Add(row); }
        scan = outcome.Scan; locallyChanged = outcome.LocallyChangedKeys;
        installed = new(outcome.Scan.Installed ?? new Dictionary<string, InstalledDigest>(), StringComparer.Ordinal);
        SetMappingWarnings(outcome.MappingWarnings);
        Rows.Clear(); foreach (var e in scan.Entries) Rows.Add(new(e, L, () => (OverwriteMode)ModeIndex, RefreshPlan));
        connected = true; ConnectionExpanded = false; modeIndex = 0; Raise(nameof(ModeIndex));
        if (!Demo) reportDirectory = Workspace.DataRootFor(scan.SiteUrl, scan.LocalRoot);
        SetStatus("ScanComplete", Rows.Count, Rows.Count); RefreshPlan(); RefreshStartup();
    }
    public void Dispose() { if (idle != null) idle.Changed -= RefreshIdle; cancellation?.Cancel(); reader?.Dispose(); }
}
public sealed record SummaryStat(string Label, int Value, string Color, System.Globalization.CultureInfo Culture)
{
    public string Text => Value.ToString("N0", Culture);
}
public sealed record MetadataDisplay(string Label, string Value);
/// <summary>Synthetic data shared by --demo, the UI smoke and the agent smoke (no network, no real paths).</summary>
internal static class DemoData
{
    public const string Site = "https://contoso.sharepoint.com/sites/Engineering", Root = @"D:\SharePointMirror";
    public static LibraryInfo Library => new("demo", "demo", "Engineering", "/sites/Engineering/Shared Documents", "Engineering", 10000);
    private static readonly string LocalSha = new('A', 64);
    public static ScanResult Scan()
    {
        var meta = new MetadataSnapshot(JsonSerializer.SerializeToElement(new { DocumentNumber = "DOC-2026-0042", Revision = "B", Discipline = "Civil" }), JsonFiles.Empty, JsonFiles.EmptyArray, true);
        var entries = new List<DiffEntry>();
        for (int i = 0; i < 10000; i++)
        {
            string p = $"Engineering/{(i % 3 == 0 ? "Thiết kế / Design" : "Tài liệu / Documents")}/Review_{i:00000}.pdf";
            var status = (i % 10) switch { 0 => DiffStatus.MissingLocal, 1 => DiffStatus.DifferentHash, 2 => DiffStatus.LocalOnly, 3 => DiffStatus.Unverified, _ => DiffStatus.Match };
            var h = new FileHashes(42000 + i * 10, "QYqzIkdUfXTy0qQy5geE9Qe54cQ=", LocalSha);
            var r = new RemoteFile(Site, "demo", "demo", i.ToString(), i.ToString(), p, Path.GetFileName(p), h.Size, h.QuickXorHash, "demo", DateTimeOffset.Now, DateTimeOffset.Now, "", JsonFiles.Empty, meta);
            entries.Add(new() { RelativePath = p, Status = status, Remote = status == DiffStatus.LocalOnly ? null : r, Local = status == DiffStatus.MissingLocal ? null : new(p, p, h, DateTime.UtcNow) });
        }
        return new(Site, Root, entries, ["Engineering"], [], DateTimeOffset.Now, [Library]);
    }
    /// <summary>Half of the differences were installed by an earlier sync (pristine); the other half have no record (unknown).</summary>
    public static IReadOnlyDictionary<string, InstalledRecord> Manifest(ScanResult scan) => scan.Entries
        .Where(e => e.Status == DiffStatus.DifferentHash && int.Parse(e.Remote!.ItemId) % 20 == 1)
        .ToDictionary(e => SafePaths.Key(e.RelativePath), e => new InstalledRecord(e.RelativePath, LocalSha, "old", "demo", DateTimeOffset.Now, e.Remote!, "Downloaded"));
    public static CheckOutcome Outcome()
    {
        var scan = Scan(); var manifest = Manifest(scan);
        scan = scan with { Installed = DiffService.Digest(manifest) };
        var changed = DiffService.LocallyChangedKeys(scan.Entries, scan.Installed);
        return new(scan, [Library], [], DiffService.Summarize(scan, manifest, 0, 0, false), changed);
    }
}
