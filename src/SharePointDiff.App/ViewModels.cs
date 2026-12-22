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
    public string StatusColor => Entry.Status switch { DiffStatus.Match => "#047857", DiffStatus.MissingLocal => "#086A72", DiffStatus.DifferentHash or DiffStatus.DifferentSize => "#995E13", DiffStatus.Error => "#B42318", DiffStatus.Unverified => "#6941C6", _ => "#52657B" };
    public string StatusBackground => Entry.Status switch { DiffStatus.Match => "#ECFDF3", DiffStatus.MissingLocal => "#E8F7F8", DiffStatus.DifferentHash or DiffStatus.DifferentSize => "#FFF5DE", DiffStatus.Error => "#FEF3F2", DiffStatus.Unverified => "#F4F0FF", _ => "#F1F5F9" };
    public string Details
    {
        get
        {
            var e = Entry; var r = e.Remote;
            return string.Join(Environment.NewLine, new[]{e.RelativePath,"",l["LocalHash"]+": "+(e.Local?.Hashes.QuickXorHash??"—"),
                l["RemoteHash"]+": "+(r?.QuickXorHash??"—"),l["Sha256"]+": "+(e.Local?.Hashes.Sha256??"—"),
                l["HashBasisLabel"]+": "+(e.Local == null ? "—" : l[e.Local.HashBasis == HashBasis.Saved ? "SavedHash" : "FreshHash"]),
                l["LastHashedAt"]+": "+(e.Local == null ? "—" : e.Local.LastHashedAt?.ToLocalTime().ToString("g", l.Culture) ?? l["UnknownTime"]),
                l["MetadataReadAt"]+": "+(r == null ? "—" : r.Metadata.ObservedAt?.ToLocalTime().ToString("g", l.Culture) ?? l["UnknownTime"]),
                l["ReuseSource"]+": "+(e.ReusePath??"—"),e.Issue == null ? "" : TransferMessages.Format(l, e.Issue.Code, e.Issue.Diagnostic) + Environment.NewLine + e.Issue.Detail,"",
                l["Metadata"]+":",r==null?"—":JsonSerializer.Serialize(r.Metadata,JsonFiles.Options)});
        }
    }
    // Sizes are formatted with the UI culture too (42,0 KB / 42.0 KB), so they change with the language.
    public void RefreshText() { Raise(nameof(Status)); Raise(nameof(Details)); Raise(nameof(CanSelect)); Raise(nameof(LocalSize)); Raise(nameof(RemoteSize)); }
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
        ForgetSignInCommand = new(() => RunAsync(ForgetSignInAsync), () => !Busy && !Demo && EditIndex >= 0 && EditIndex < Profiles.Count);
        ScanCommand = new(() => RunAsync(ScanAsync, relieve: true, stopped: "CompareStopped"), () => !Busy && connected && !scopeNeedsReview && Libraries.Any(x => x.Selected));
        RecheckFileCommand = new(() => RunAsync(RecheckFileAsync, relieve: true), () => !Busy && !Demo && reader != null &&
            scan != null && SelectedRow?.Entry is { Status: DiffStatus.Error, Remote: not null });
        ApplyCommand = new(() => RunAsync(ApplyAsync, relieve: true), () => !Busy && !Demo && scan != null && CurrentPlan.Items.Count > 0);
        CancelCommand = new(() => { cancellation?.Cancel(); if (!Busy && idle != null) _ = idle.PauseAsync(user: true); }, () => Busy || idle?.Active == true);
        BrowseCommand = new(Browse, () => !Busy);
        AddProfileCommand = new(AddProfile, () => !Busy);
        SaveProfileCommand = new(async () => await SaveProfileAsync(), () => !Busy); // async void: a programming fault still reaches the fatal handler
        SelectVisibleCommand = new(() => SelectVisible(true), () => !Busy);
        ClearVisibleCommand = new(() => SelectVisible(false), () => !Busy);
        OpenReportsCommand = new(OpenReports, () => Directory.Exists(reportDirectory));
        CopyErrorCommand = new(() => { try { Clipboard.SetText(ErrorDetail); } catch { } }, () => ErrorDetail.Length > 0);
        L.PropertyChanged += (_, _) => RefreshLanguage();
        UseThisCopyCommand = new(UseThisCopy, () => !Busy && CanStartWithWindows && settings.StartWithWindows);
        if (profileIndex < 0 && openedEntry != null) SetLocalizedError(ChooseProfile);
        ShowCatalogIssues();
        if (demo) LoadDemo();
        ReadLastChecked();
        RefreshStartup();
    }
    public string SiteUrl { get => siteUrl; set { if (Set(ref siteUrl, value)) { lastCheckedOnDisk = null; ResetScope(); InvalidateConnection(); Raise(nameof(ConnectionSummary)); } } }
    public string LocalRoot { get => localRoot; set { if (Set(ref localRoot, value)) { lastCheckedOnDisk = null; InvalidateConnection(); Raise(nameof(RootHint)); Raise(nameof(ConnectionSummary)); } } }
    public string Filter { get => filter; set { if (Set(ref filter, value)) FilesView.Refresh(); } }
    public bool Busy { get => busy; private set { Set(ref busy, value); Raise(nameof(NotBusy)); Raise(nameof(CanToggleStartWithWindows)); Raise(nameof(CanSkipFolders)); UpdateCommands(); } }
    public bool NotBusy => !Busy;
    public bool RehashAllLocal { get => rehashAllLocal; set => Set(ref rehashAllLocal, value); }
    public bool ReadAllRemote { get => readAllRemote; set => Set(ref readAllRemote, value); }
    public bool IdleVerification { get => settings.IdleVerification; set { settings.IdleVerification = value; if (value) idle?.Resume(); else if (idle != null) _ = idle.PauseAsync(user: true); Persist(s => s.IdleVerification = value); Raise(); } }
    public string HashSummary => L.Format("HashSummary", Rows.Count(r => r.Entry.Local?.HashBasis == HashBasis.Saved), Rows.Count(r => r.Entry.Local?.HashBasis == HashBasis.Fresh));
    public string RemoteReadSummary => scan?.RemoteReads is { Count: > 0 } reads ? L.Format("RemoteReadSummary", reads.Min(r => r.FullReadAt).ToLocalTime().ToString("g", L.Culture)) : "";
    private DateTimeOffset? lastCheckedOnDisk;
    /// <summary>When this folder was last compared with SharePoint: the comparison in the list, else the last completed one (window, logon check or CLI).</summary>
    public string LastCheckedText => (scan?.ScannedAt ?? lastCheckedOnDisk) is { } at ? L.Format("LastChecked", at.ToLocalTime().ToString("g", L.Culture)) : "";
    /// <summary>Reads the time of the file every completed scan writes. Creates nothing (DataRootFor only computes a path) and never runs in demo.</summary>
    internal void ReadLastChecked()
    {
        lastCheckedOnDisk = null;
        if (!Demo && SiteUrl.Length > 0 && LocalRoot.Length > 0)
            try
            {
                string data = Workspace.DataRootFor(SiteUrl, LocalRoot); var file = new FileInfo(Path.Combine(data, "last-scan-io.json")); if (file.Exists) lastCheckedOnDisk = file.LastWriteTime;
                // "Open reports folder" works without a Compare in this session, and never opens the folder of the connection before. A run of this connection stays.
                if (!reportDirectory.StartsWith(data, StringComparison.OrdinalIgnoreCase)) { reportDirectory = Directory.Exists(data) ? data : ""; OpenReportsCommand.Update(); }
            }
            catch (Exception ex) when (ex is OperationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        Raise(nameof(LastCheckedText));
    }
    public string IoSummary => statistics == null ? "" : FormatIo(statistics);
    public string IdleInfo => idle?.LastError is { } issue ? L["Error" + issue.Code] + " " + issue.Path
        : idle?.PausedByUser == true ? L["IdlePaused"] : idle?.Active == true ? L["IdleChecking"] : idle?.LastResult is { } result ? L.Format("IdleChecked", result.VerifiedBlocks, FileRow.FormatBytes(result.ReadBytes, L.Culture)) : L["IdleCheckHint"];
    private void RefreshIdle()
    {
        Raise(nameof(IdleInfo)); CancelCommand.Update();
        // The mismatch asks for a new Compare: drop the scan once per report. Every operation pauses the idle check (Changed), so
        // without this the Compare the message asks for would be dropped again before Apply could use it.
        if (idle?.LastError is { Code: "HashCacheMismatch" } mismatch && !ReferenceEquals(mismatch, handledMismatch))
        {
            handledMismatch = mismatch; scan = null; RefreshPlan();
            // Without the scan the download button is disabled; the error area is the only place on this window that can say why.
            SetLocalizedError(() => L["ErrorHashCacheMismatch"] + Environment.NewLine + mismatch.Path); ErrorDetail = mismatch.Detail ?? "";
        }
        ApplyCommand.Update();
    }
    public bool ConnectionExpanded { get => connectionExpanded; set { if (Set(ref connectionExpanded, value)) Raise(nameof(ConnectionSummary)); } }
    /// <summary>From where to where, shown beside the title of the closed connection panel.</summary>
    public string ConnectionSummary => ConnectionExpanded || SiteUrl.Length == 0 ? "" :
        (Uri.TryCreate(SiteUrl.Trim(), UriKind.Absolute, out var site) ? site.Host + Uri.UnescapeDataString(site.AbsolutePath).TrimEnd('/') : SiteUrl) + "  →  " + LocalRoot;
    // One of two menu entries. Choosing the current one again must not clear its mark, so the change is always announced.
    public bool IsVietnamese { get => languageIndex == 0; set { if (value) LanguageIndex = 0; Raise(); } }
    public bool IsEnglish { get => languageIndex == 1; set { if (value) LanguageIndex = 1; Raise(); } }
    public int LanguageIndex { get => languageIndex; set { if (Set(ref languageIndex, value)) { Raise(nameof(IsVietnamese)); Raise(nameof(IsEnglish)); string language = value == 1 ? "en-US" : "vi-VN"; L.Switch(language); Persist(s => s.Language = language); } } }
    /// <summary>The profile the main window connects with.</summary>
    public int ProfileIndex
    {
        get => profileIndex;
        set
        {
            if (replacingProfile) { profileIndex = value; return; }
            if (!Set(ref profileIndex, value)) return;
            InvalidateConnection(); RefreshProfileNotice();
            if (!NeedsProfile && Equals(errorFormatter, (Func<string>)ChooseProfile)) Error = ""; // just done
        }
    }
    private string ChooseProfile() => L["ChooseMissingProfile"];
    public bool NeedsProfile => !Demo && (ProfileIndex < 0 || ProfileIndex >= Profiles.Count);
    public string ProfileNotice => NeedsProfile && Profiles.Count == 0 ? L["ProfileNeeded"] : "";
    private void RefreshProfileNotice() { Raise(nameof(NeedsProfile)); Raise(nameof(ProfileNotice)); }
    // ---- The profile dialog. It edits a copy: nothing below touches ProfileIndex or the connection before SaveProfileAsync. ----
    private int editIndex = -1;
    private bool replacingProfile; // replacing the selected item makes both bound lists write -1 back for a moment: taken over without acting on it, or the lists stay blank
    private string profileProblem = "";
    private Func<string>? saveError;
    /// <summary>The profile shown in the dialog; -1 for a new one.</summary>
    public int EditIndex { get => editIndex; set { if (replacingProfile) editIndex = value; else if (Set(ref editIndex, value)) LoadProfileFields(); } }
    public string ProfileName { get => profileName; set { if (Set(ref profileName, value)) ProfileProblem = ""; } }
    public string Tenant { get => tenant; set { if (Set(ref tenant, value)) ProfileProblem = ""; } }
    public string Client { get => client; set { if (Set(ref client, value)) ProfileProblem = ""; } }
    /// <summary>Why the last Save in the dialog was refused.</summary>
    public string ProfileProblem { get => profileProblem; private set => Set(ref profileProblem, value); }
    /// <summary>Starts from what is saved: the profile in use, without anything typed and not saved last time.</summary>
    internal void BeginProfileEdit() { editIndex = ProfileIndex; Raise(nameof(EditIndex)); LoadProfileFields(); }
    public int ModeIndex { get => modeIndex; set { if (Set(ref modeIndex, value)) { foreach (var r in Rows) r.RefreshText(); RefreshPlan(); } } }
    public int StatusFilterIndex { get => statusFilterIndex; set { if (Set(ref statusFilterIndex, value)) FilesView.Refresh(); } }
    public FileRow? SelectedRow { get => selectedRow; set { Set(ref selectedRow, value); Raise(nameof(Details)); Raise(nameof(SelectedPath)); Raise(nameof(MetadataItems)); Raise(nameof(SelectedFileError)); RecheckFileCommand?.Update(); } }
    public string Details => SelectedRow?.Details ?? "";
    public string SelectedPath => SelectedRow?.Path ?? "";
    public string SelectedFileError => SelectedRow?.Entry.Issue is { } issue ? TransferMessages.Format(L, issue.Code, issue.Diagnostic) : "";
    public IReadOnlyList<MetadataDisplay> MetadataItems
    {
        get
        {
            var rows = new List<MetadataDisplay>();
            if (SelectedRow?.Entry.Remote is not { } r) return rows;
            var m = r.Metadata; JsonElement fields = m.Fields, displayValues = m.DisplayValues; // each read parses
            foreach (var c in m.Columns.EnumerateArray())
            {
                if (c.TryGetProperty("Hidden", out var hidden) && hidden.GetBoolean()) continue;
                string n = c.GetProperty("InternalName").GetString()!;
                string value = MetadataFields.TryGet(displayValues, c, out var d) ? d.ToString() : MetadataFields.TryGet(fields, c, out var raw) ? raw.ToString() : "";
                if (value.Length > 0) rows.Add(new(c.GetProperty("Title").ToString(), value));
            }
            if (rows.Count == 0) foreach (var p in fields.EnumerateObject()) rows.Add(new(p.Name, p.Value.ToString()));
            return rows;
        }
    }
    // Formatted here with the UI culture: a XAML StringFormat would use the window's default en-US language (10,000 in Vietnamese).
    public IReadOnlyList<SummaryStat> SummaryStats
    {
        get
        {
            int all = 0, missing = 0, different = 0, localOnly = 0, review = 0;
            foreach (var row in ActiveRows)
            {
                all++;
                if (row.Entry.IsDifference) different++;
                else if (row.Entry.Status == DiffStatus.MissingLocal) missing++;
                else if (row.Entry.Status == DiffStatus.LocalOnly) localOnly++;
                else if (row.Entry.Status is DiffStatus.Error or DiffStatus.Unverified) review++;
            }
            return [new(L["StatTotal"], all, "#172C43", L.Culture), new(L["StatMissing"], missing, "#086A72", L.Culture), new(L["StatDifferent"], different, "#995E13", L.Culture),
                new(L["StatLocal"], localOnly, "#52657B", L.Culture), new(L["StatReview"], review, "#6941C6", L.Culture)];
        }
    }
    /// <summary>While skip-folders.json cannot be read, this always says so first: the user's rules are not in force, whatever else is reported.</summary>
    public string Error { get => WithSkipIssue(IssueText, errorFormatter?.Invoke() ?? error); private set { errorFormatter = null; Set(ref error, value); Raise(nameof(Error)); } }
    internal void SetLocalizedError(Func<string> formatter) { errorFormatter = formatter; Raise(nameof(Error)); }
    private string WithSkipIssue(Func<OperationException, string> text, string own) => SkipFoldersIssue is not { } issue ? own : own.Length == 0 ? text(issue) : text(issue) + Environment.NewLine + own;
    public string ErrorDetail { get => WithSkipIssue(e => e.ToString(), errorDetail); private set { Set(ref errorDetail, value); CopyErrorCommand?.Update(); } }
    public string StatusText => L.Format(statusCode, completed, total);
    public string ProgressPath { get => progressPath; private set => Set(ref progressPath, value); }
    public double ProgressPercent => total > 0 ? Math.Clamp(100d * completed / total, 0, 100) : 0;
    public bool Indeterminate => Busy && total == 0;
    /// <summary>Never a file in a skipped folder, also not with "Replace all differences".</summary>
    public SyncPlan CurrentPlan { get { var rows = ActiveRows.ToList(); return DiffService.Plan(rows.Select(x => x.Entry), rows.Where(x => x.Selected).Select(x => SafePaths.Key(x.Path)).ToHashSet(), (OverwriteMode)ModeIndex); } }
    private SyncPlan? shownPlan; // computed once per RefreshPlan for the two texts below; null while the list is empty
    /// <summary>What the main button will do now; empty before the first Compare.</summary>
    public string Estimate => shownPlan is not { } p ? "" : p.Items.Count == 0 ? L["EstimateNothing"] :
        p.Reused == 0 ? L.Format("Estimate", p.Missing, p.Replacements, FileRow.FormatBytes(p.NetworkBytes, L.Culture)) :
        // "About 0 B" says nothing to a user whose files only moved on SharePoint: name the copies that are already here.
        p.Reused == p.Items.Count ? L.Format("EstimateLocal", p.Missing, p.Replacements) :
        L.Format("EstimateReuse", p.Missing, p.Replacements, FileRow.FormatBytes(p.NetworkBytes, L.Culture), p.Reused);
    public string? EstimateDetail => shownPlan is not { Items.Count: > 0 } p ? null : L.Format("EstimateDetail", p.Reused, FileRow.FormatBytes(p.BackupBytes, L.Culture));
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
    /// <summary>Only here: a delegate written inside an async method lives in that method's closure, and every row would keep all of it (an old plan, for example) alive.</summary>
    private FileRow Row(DiffEntry entry) => new(entry, L, () => (OverwriteMode)ModeIndex, RefreshPlan);
    private bool FilterRow(object o)
    {
        if (o is not FileRow r || skip.IsSkipped(r.Entry)) return false;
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
    private void InvalidateConnection() { if (connected) SetStatus("Ready"); connected = false; scan = null; installed.Clear(); locallyChanged = new HashSet<string>(); Libraries.Clear(); Rows.Clear(); SetMappingWarnings([]); RefreshPlan(); RefreshStartup(); }
    private void LoadProfileFields()
    {
        var p = EditIndex >= 0 && EditIndex < Profiles.Count ? Profiles[EditIndex] : new("", "", "");
        ProfileName = p.Name; Tenant = p.TenantId; Client = p.ClientId; ProfileProblem = ""; ForgetSignInCommand.Update();
    }
    private void AddProfile() { EditIndex = -1; LoadProfileFields(); }
    /// <summary>The field that is wrong, in words; null when the profile can be saved. The same rules as <see cref="ProfileCatalog.Valid"/>.</summary>
    private string? CheckProfile(ConnectionProfile p, ConnectionProfile? previous)
    {
        if (p.Name.Length == 0) return L["ProfileNameNeeded"];
        if (Profiles.Any(other => other != previous && SafePaths.Key(other.Name) == SafePaths.Key(p.Name))) return L["ProfileNameUsed"];
        if (!ProfileCatalog.Valid(p with { ClientId = Guid.Empty.ToString() })) return L["ProfileTenantInvalid"];
        return ProfileCatalog.Valid(p) ? null : L["ProfileClientInvalid"];
    }
    /// <returns>False when the profile was not saved; <see cref="ProfileProblem"/> says why.</returns>
    internal async Task<bool> SaveProfileAsync()
    {
        Busy = true;
        try
        {
            var p = new ConnectionProfile(ProfileName.Trim(), Tenant.Trim(), Client.Trim());
            int i = EditIndex;
            var previous = i >= 0 && i < Profiles.Count ? Profiles[i] : null;
            if (CheckProfile(p, previous) is { } problem) { ProfileProblem = problem; return false; }
            if (Demo) p = new ProfileCatalog { Profiles = [.. Profiles] }.Save(p, previous); // in memory only
            else
                await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, catalog =>
                    p = catalog.Save(p, previous, makeDefault: true));
            bool used = i == profileIndex; replacingProfile = true;
            try { if (previous != null) Profiles[i] = p; else { Profiles.Add(p); i = Profiles.Count - 1; } }
            finally { replacingProfile = false; }
            // The id survives only with the same tenant and client: a new name, or no change at all, keeps the connection and the list.
            bool same = used && p.Id == previous?.Id;
            profileIndex = i; Raise(nameof(ProfileIndex)); BeginProfileEdit(); RefreshProfileNotice();
            // Otherwise the next step is to connect, and that button is in the panel. A message about the list that stays must stay too.
            if (!same) { InvalidateConnection(); ConnectionExpanded = true; SetStatus("Ready"); }
            if (!same || saveError != null && ReferenceEquals(errorFormatter, saveError)) { Error = ""; ErrorDetail = ""; ShowCatalogIssues(); }
            RefreshStartup();
            return true;
        }
        catch (OperationException ex) when (ex.Code == "InvalidProfile") { ProfileProblem = L["ProfileNameUsed"]; return false; } // the name was added elsewhere (CLI) meanwhile
        catch (OperationException ex) { SetError(ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetError(new OperationException("SettingsWrite", SettingsStore.PathName, ex)); }
        finally { Busy = false; }
        saveError = errorFormatter; ProfileProblem = saveError!(); // the main window shows it too, with its details, but the dialog covers it
        return false;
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
            string audit = JsonSerializer.Serialize(PermissionMessages.Audit(permissions), JsonFiles.Options);
            try { audit += Environment.NewLine + PermissionMessages.Save(L, permissions); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { audit += Environment.NewLine + L["LogWriteFailed"] + ": " + ex.Message; }
            ErrorDetail = audit;
        }
        if (SkipFoldersIssue != null) ReloadSkipFolders(); // perhaps repaired since, or only locked for a moment
        ShowCatalogIssues();
        ReadLastChecked();
        RefreshStartup();
        SetStatistics(measurements.Snapshot(), "Connect");
    }
    private async Task ForgetSignInAsync(CancellationToken ct)
    {
        // The profile shown in the dialog, which need not be the one in use. Two profiles with the same registration share one sign-in.
        if (EditIndex < 0 || EditIndex >= Profiles.Count) throw new OperationException("InvalidProfile", CatalogStore.ProfilesPath);
        var forgotten = BrowserAuthentication.Shared(Profiles[EditIndex], SettingsStore.TokenCacheDirectory);
        await forgotten.ForgetAsync(ct);
        if (NeedsProfile || ReferenceEquals(forgotten, BrowserAuthentication.Shared(Profiles[ProfileIndex], SettingsStore.TokenCacheDirectory)))
        { reader?.Dispose(); reader = null; InvalidateConnection(); ConnectionExpanded = true; }
        SetStatus("SignInForgotten");
    }
    private async Task ScanAsync(CancellationToken ct)
    {
        if (reader == null) throw new OperationException("InvalidProfile");
        Error = ""; ErrorDetail = ""; // pausing the idle check may just have shown its request for this very Compare
        var selected = Libraries.Where(x => x.Selected).Select(x => x.Value).ToArray();
        string site = DiffService.NormalizeSite(SiteUrl), root = LocalRoot; var progress = CreateProgress();
        var options = new ScanOptions(RehashAllLocal, ReadAllRemote);
        // Let go of the window's own previous result first: a second Compare would otherwise hold both. A Compare that fails or is stopped leaves an empty list.
        // A pending offer of the tray ("Details" on its card) keeps its scan until this Compare has succeeded.
        scan = null; SelectedRow = null; Rows.Clear(); installed.Clear(); locallyChanged = new HashSet<string>(); RefreshPlan(); RefreshStartup();
        scan = await Task.Run(() => new DiffService(reader).ScanAsync(site, root, selected, progress, ct, options: options), ct);
        lastCheckedOnDisk = scan.ScannedAt;
        SetStatistics(scan.Statistics, "Compare"); RehashAllLocal = false; ReadAllRemote = false;
        var workspace = new Workspace(site, root);
        // The scan hands over the manifest digest it already holds; loading the manifest again here would block the window.
        installed = new(scan.Installed ?? new Dictionary<string, InstalledDigest>(), StringComparer.Ordinal);
        locallyChanged = DiffService.LocallyChangedKeys(scan.Entries, installed);
        await ReadSkipFoldersAsync(); UseSkipRules();
        Rows.Clear(); foreach (var e in scan.Entries) Rows.Add(Row(e));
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
        int shown = ActiveRows.Count(); SetStatus("ScanComplete", shown, shown); RefreshPlan(); RefreshStartup();
        // Last: the comparison is finished and stays in the list, also when its library choice cannot be saved. Stop has nothing left to stop.
        if (scan.Issues.Count == 0 && singleLibrary == null && !agentScope) await SaveSelectionAsync(workspace, selected);
    }
    private async Task SaveSelectionAsync(Workspace workspace, LibraryInfo[] selected)
    {
        // Keep the workspace selection for existing CLI callers without a saved connection.
        try
        {
            LibrarySelection? previous;
            try { previous = LibrarySelectionStore.Read(workspace.DataRoot); }
            catch (OperationException) { previous = null; } // damaged; a file that is only locked must not lose the libraries it remembers
            await LibrarySelectionStore.WriteAsync(workspace, LibrarySelectionStore.Merge(previous, Libraries.Select(x => x.Value), selected, DateTimeOffset.Now), CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { SetError(new OperationException("SettingsWrite", Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName), ex)); }
        if (openedEntry is not { } entry) return;
        try
        {
            await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, catalog =>
            {
                catalog.SaveGroup(entry.Id, selected.Select(l => LibrarySelectionStore.Id(l.Id)).ToArray());
                history = catalog;
                openedEntry = catalog.Entries.Find(e => e.Id == entry.Id);
            });
        }
        catch (OperationException ex) when (ex.Code is "SettingsRead" or "SettingsWrite" or "SettingsBusy")
        { RememberIssue(ex); ShowCatalogIssues(); }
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
        var replacement = Row(entry!); replacement.Selected = false;
        Rows[index] = replacement;
        SelectedRow = replacement;
        scan = currentScan with { Entries = Rows.Select(x => x.Entry).ToArray(), IsPartial = true };
        reportDirectory = result.ReportDirectory ?? reportDirectory;
        SetStatus(entry!.Status == DiffStatus.Error ? "Failed" : "FileRechecked");
        RefreshPlan();
    }

    private static DiffEntry FailedEntry(DiffEntry entry, OperationIssue issue) =>
        new() { RelativePath = entry.RelativePath, Local = entry.Local, Remote = entry.Remote, Status = DiffStatus.Error, Issue = issue };

    /// <summary>Static and separate, so that the plan (the old metadata of every planned file) is in no closure of <see cref="ApplyAsync"/> that the new list or its error text keeps.</summary>
    private static Task<ApplyResult> StartApplyAsync(SharePointReader reader, ScanResult scan, SyncPlan plan, IProgress<OperationProgress> progress, CancellationToken ct) =>
        Task.Run(() => new SyncEngine(reader).ApplyAsync(scan, plan, progress, ct), ct);
    private async Task ApplyAsync(CancellationToken ct)
    {
        if (reader == null || scan == null) return;
        var plan = CurrentPlan;
        // Clicking Apply after the explicit mode/selection and estimate is the user's authorization.
        // The engine gets the complete scan, skipped folders included: only the plan is filtered (retention needs every entry).
        var progress = CreateProgress();
        var result = await StartApplyAsync(reader, scan, plan, progress, ct);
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
            Rows[i] = Row(new()
            {
                RelativePath = e.RelativePath,
                Remote = latest,
                Local = completed.InstalledLocal ?? throw new InvalidOperationException("Successful transfer has no installed hashes: " + row.Path),
                Status = latest?.QuickXorHash is { Length: > 0 } ? DiffStatus.Match : DiffStatus.Unverified
            });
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
                var failedRow = Row(FailedEntry(row.Entry, issue));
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
        await File.WriteAllTextAsync(Path.Combine(reportDirectory, "summary.txt"), FormatSummary(L, result, success.Count, failed.Length, skippedCount), CancellationToken.None);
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
    /// <param name="relieve">The action holds a whole scan or manifest: collect and return the memory once it has ended, also when it failed.</param>
    /// <param name="stopped">The status after Stop.</param>
    private async Task RunAsync(Func<CancellationToken, Task> action, bool relieve = false, string stopped = "Cancelled")
    {
        if (Busy) return; Busy = true; Error = ""; ErrorDetail = ""; cancellation = new(); completed = total = 0;
        try { if (idle != null) await idle.PauseAsync(); await action(cancellation.Token); }
        catch (OperationCanceledException) { SetStatus(stopped); }
        catch (Exception ex) when (ex is OperationException or IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        { SetError(ex); SetStatus("Failed"); }
        finally { Busy = false; cancellation.Dispose(); cancellation = null; Raise(nameof(Indeterminate)); RefreshPlan(); if (relieve) Application.Current.Dispatcher.RelieveMemoryWhenIdle(); }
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
        }, relieve: true);
    }
    /// <summary>The real Apply in demo, against the stand-in for SharePoint that the smoke run passed to <see cref="LoadAgentScan"/>.</summary>
    internal Task ApplyForSmokeAsync() => Demo ? RunAsync(ApplyAsync, relieve: true) : throw new InvalidOperationException("The synthetic download requires demo mode");
    private void SetError(Exception ex)
    {
        string code = ex is OperationException op ? op.Code : ex is IOException or UnauthorizedAccessException ? "FileIoError" : ex is System.Net.Http.HttpRequestException ? "HttpError" : "Unexpected";
        // These are solved in the connection panel, which closes itself after a successful connect.
        if (code is "SignInRequired" or "AuthenticationFailed" or "AuthNetworkFailed" or "TokenCacheUnavailable" or "SignInAccountChanged" or "InvalidProfile" or "InvalidSite" or "InvalidRoot") ConnectionExpanded = true;
        string action = StatusText; string? path = (ex as OperationException)?.ItemPath ?? ProgressPath;
        string log = SaveLog(L, ex, action, path);
        // Words only; the code and the exception are in ErrorDetail and the log.
        SetLocalizedError(() => L["Error" + code] + (string.IsNullOrEmpty(path) ? "" : Environment.NewLine + path));
        ErrorDetail = ErrorDetails.Format(ex, action, path, log);
    }
    /// <returns>The path of the log, or why it could not be written.</returns>
    internal static string SaveLog(LocalizationService l, Exception ex, string action, string? path)
    {
        try { return ErrorDetails.Save(ex, action, path); }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException) { return l["LogWriteFailed"] + ": " + logError.Message; }
    }
    private void SetStatus(string code, int done = 0, int count = 0) { statusCode = code; completed = done; total = count; Raise(nameof(StatusText)); Raise(nameof(ProgressPercent)); Raise(nameof(Indeterminate)); }
    internal void RefreshPlanForSmoke() => RefreshPlan();
    private void RefreshPlan() { if (bulkSelecting) return; skippedCount = CountSkipped(skip); shownPlan = Rows.Count == 0 ? null : CurrentPlan; Raise(nameof(SkipFoldersLabel)); Raise(nameof(Estimate)); Raise(nameof(EstimateDetail)); Raise(nameof(SummaryStats)); Raise(nameof(LastCheckedText)); Raise(nameof(HashSummary)); Raise(nameof(RemoteReadSummary)); Raise(nameof(IoSummary)); Raise(nameof(Details)); Raise(nameof(SelectedPath)); Raise(nameof(MetadataItems)); Raise(nameof(SelectedFileError)); Raise(nameof(IdleInfo)); UpdateCommands(); }
    private void RefreshLanguage() { foreach (var r in Rows) r.RefreshText(); FilesView.Refresh(); Raise(nameof(StatusText)); Raise(nameof(Error)); Raise(nameof(RootHint)); Raise(nameof(ScopeHint)); Raise(nameof(MappingWarningText)); Raise(nameof(SkipFoldersHint)); RefreshProfileNotice(); RefreshPlan(); RefreshStartup(); }
    // ---- Check at Windows sign-in -------------------------------------------------------------
    public RelayCommand UseThisCopyCommand { get; }
    /// <summary>The logon check needs a completed Compare for this site and folder, real settings, and a sign-in that may be kept on disk.</summary>
    public bool CanStartWithWindows => !Demo && !SettingsStore.IsRedirected && HasSelection && openedEntry != null && !PersistenceBlocked && ProfileIndex >= 0 && ProfileIndex < Profiles.Count;
    /// <summary>Turning the option off is always possible; turning it on needs <see cref="CanStartWithWindows"/>.</summary>
    public bool CanToggleStartWithWindows => !Busy && !Demo && !SettingsStore.IsRedirected && (settings.StartWithWindows || CanStartWithWindows);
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
        Profiles.Clear(); Profiles.Add(new("Contoso • demo", "contoso.onmicrosoft.com", "00000000-0000-0000-0000-000000000000")); profileIndex = 0;
        Libraries.Add(new(DemoData.Library)); UseSkipRules();
        foreach (var entry in DemoData.Scan().Entries) Rows.Add(Row(entry));
        ConnectionExpanded = false; SetStatus("DemoMode"); RefreshPlan();
    }
    /// <summary>Shows a scan made by the logon check ("Details" on the card), in Keep-local mode so nothing is replaced by accident.</summary>
    public void LoadAgentScan(CheckOutcome outcome, SharePointReader? agentReader, HistoryEntry? target = null)
    {
        ResetScope(); Error = ""; ErrorDetail = "";
        if (target != null)
        {
            ProfileIndex = Profiles.ToList().FindIndex(p => p.Id == target.ProfileId);
            openedEntry = target;
            // The agent provides a pinned subset. Its view must never replace the saved group.
            agentScope = true;
        }
        siteUrl = outcome.Scan.SiteUrl; localRoot = outcome.Scan.LocalRoot; Raise(nameof(SiteUrl)); Raise(nameof(LocalRoot)); Raise(nameof(ConnectionSummary));
        if (agentReader != null) { reader?.Dispose(); reader = agentReader; }
        Libraries.Clear();
        foreach (var library in outcome.Libraries) { var row = new LibraryRow(library); row.PropertyChanged += (_, _) => { scan = null; Rows.Clear(); RefreshPlan(); }; Libraries.Add(row); }
        scan = outcome.Scan; lastCheckedOnDisk = scan.ScannedAt; locallyChanged = outcome.LocallyChangedKeys;
        installed = new(outcome.Scan.Installed ?? new Dictionary<string, InstalledDigest>(), StringComparer.Ordinal);
        SetMappingWarnings(outcome.MappingWarnings);
        // The same rules as the check, and the box ticked: the list shows what the card counted.
        LoadSkipFolders(); skipTick = true; RaiseSkip(); UseSkipRules(); ShowCatalogIssues();
        Rows.Clear(); foreach (var e in scan.Entries) Rows.Add(Row(e));
        connected = true; ConnectionExpanded = false; modeIndex = 0; Raise(nameof(ModeIndex));
        if (!Demo) reportDirectory = Workspace.DataRootFor(scan.SiteUrl, scan.LocalRoot);
        int shown = ActiveRows.Count(); SetStatus("ScanComplete", shown, shown); RefreshPlan(); RefreshStartup();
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
