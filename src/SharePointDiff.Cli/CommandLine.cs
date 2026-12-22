using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharePointDiff.Core;

namespace SharePointDiff.Cli;

public sealed class CommandLine(TextReader input, TextWriter output, TextWriter diagnostics, bool redirected,
    Func<Exception, string, string?, string> saveError, string version)
{
    private const string Graph = "https://graph.microsoft.com";
    private const string Executable = "SharePointDiff.exe";
    private static readonly JsonSerializerOptions OutputOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private string stage = "Parse arguments";
    private string? target;
    private string? reportDirectory;
    private IReadOnlyList<TokenPermissionReport> permissions = [];
    private readonly List<Warning> warnings = [];
    /// <summary>False when nobody can use a browser on this desktop, although someone may answer questions (an SSH terminal).</summary>
    public bool AllowBrowser { get; init; } = true;
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>How long a command waits for another operation on the same mirror. The help text names it.</summary>
    internal TimeSpan LockWait { get; init; } = TimeSpan.FromMinutes(2);
    internal Func<ConnectionProfile, string, bool, CancellationToken, Task<CliSession>> Connect { get; init; } = ConnectAsync;
    private sealed record Result(int ExitCode, object? Data = null, string? Message = null);
    private sealed record Warning(string Code, string? Path, string Message);
    private sealed record Failure(string Code, string Stage, string? Path, string Reason, string? Log, string? LogError);

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        string name = args.Length == 0 || args[0].StartsWith('-') ? "help" : args[0];
        bool json = args.Zip(args.Skip(1)).Any(x => x is ("--format", "json"));
        Result result;
        Failure? failure = null;
        try
        {
            var command = Arguments.Parse(args);
            if (command.Has("--version"))
                result = new(0, new { version }, $"SharePoint Diff {version}");
            else if (command.Help || command is { Command: "profile", ProfileCommand: null })
            {
                string help = Help(command);
                result = new(0, new { help }, help);
            }
            else
            {
                ct.ThrowIfCancellationRequested();
                result = command.Command == "profile"
                    ? await ProfileAsync(command, ct)
                    : await SiteCommandAsync(command, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result = new(130, Message: "Cancelled.");
            failure = new("Cancelled", stage, target, "The operation was cancelled.", null, null);
        }
        catch (Exception ex)
        {
            int code = ExitFor(ex);
            failure = Describe(ex);
            result = new(code);
        }

        if (failure != null && !json)
            Line(diagnostics, $"{name} - {failure.Stage}: {failure.Reason} [{failure.Code}]" +
                (failure.Path == null ? "" : $"\nPath or resource: {failure.Path}") +
                (failure.Log == null ? "" : $"\nLog: {failure.Log}") +
                (failure.LogError == null ? "" : $"\n{failure.LogError}"));
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, command = name, result.ExitCode, result.Data, result.Message, reportDirectory,
                error = failure, permissions, warnings
            }, OutputOptions));
        }
        else if (result.Message != null) Line(output, result.Message);
        return result.ExitCode;
    }

    private async Task<Result> ProfileAsync(Arguments args, CancellationToken ct)
    {
        stage = "Read profiles";
        target = CatalogStore.ProfilesPath;
        if (args.ProfileCommand == "list")
        {
            var settings = CatalogStore.Profiles();
            var profiles = settings.Profiles.Select((p, i) => new { profile = p, isDefault = p.Id == settings.DefaultId }).ToArray();
            if (!args.Json)
            {
                foreach (var p in profiles)
                    Line(output, $"{(p.isDefault ? "*" : " ")} {p.profile.Name} [{p.profile.TenantId}, {p.profile.ClientId}]");
                if (profiles.Length == 0) Line(output, "No saved profiles. Use profile add to create one.");
            }
            return new(0, profiles);
        }

        stage = "Save profiles";
        string name = args.Name!.Trim();
        var add = args.ProfileCommand == "add" ? MakeProfile(name, args.Get("--tenant")!, args.Get("--client-id")!) : null;
        ConnectionProfile? changed = null;
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, current =>
        {
            if (add != null)
            {
                if (current.Profiles.Any(p => SameName(p.Name, name)))
                    throw Arguments.Invalid("A profile with that name already exists.", name);
                changed = current.Save(add);
            }
            else
            {
                changed = FindProfile(current, name);
                current.DefaultId = changed.Id;
            }
        }, ct);
        return new(0, changed, add != null ? $"Profile added: {name}" : $"Default profile: {name}");
    }

    private async Task<Result> SiteCommandAsync(Arguments args, CancellationToken ct)
    {
        bool nonInteractive = redirected || args.Has("--non-interactive"), browser = !nonInteractive && AllowBrowser;
        if (nonInteractive && args.Mode == ReplaceMode.Ask) throw Arguments.Invalid("--overwrite ask needs an interactive terminal.");
        stage = "Read configuration";
        var fromPlan = args.Get("--plan");
        SavedPlan? saved = null;
        if (fromPlan != null)
        {
            stage = "Read saved plan";
            target = FullPath(fromPlan);
            saved = SavedPlan.Read(target);
        }
        target = SettingsStore.PathName;
        var recent = saved == null && (!args.Has("--site") || !args.Has("--root"))
            ? CatalogStore.History().Entries.FirstOrDefault() : null;
        string site = DiffService.NormalizeSite(saved?.Site ?? args.Get("--site") ?? recent?.Site ?? "");
        string rootOption = saved?.Root ?? args.Get("--root") ?? recent?.Root ?? "";
        if (string.IsNullOrWhiteSpace(rootOption)) throw new OperationException("InvalidRoot", CatalogStore.HistoryPath);
        string root = Path.TrimEndingDirectorySeparator(FullPath(rootOption));
        target = root;
        if (!Directory.Exists(root)) throw new OperationException("InvalidRoot", root);
        var profile = saved?.Profile ?? ResolveProfile(args);
        profile = MakeProfile(profile.Name, profile.TenantId, profile.ClientId) with { Id = profile.Id };
        var savePath = args.Get("--save-plan") is { } path ? FullPath(path) : null;
        if (savePath != null && (savePath.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            savePath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw Arguments.Invalid("Save the plan outside the mirror folder.", savePath);
        if (savePath != null && (File.Exists(savePath) || Directory.Exists(savePath)))
            throw Arguments.Invalid("The plan path already exists. Choose a new path.", savePath);
        var requestedFiles = ReadFiles(args);

        string? rootIdentity = null;
        if (saved != null || savePath != null)
        {
            stage = "Check mirror identity";
            var workspace = new Workspace(site, root);
            rootIdentity = workspace.RootIdentity();
            if (saved != null && rootIdentity != saved.RootIdentity) throw new OperationException("PlanWorkspaceChanged", root);
        }

        stage = "Sign in";
        target = site;
        if (browser)
            Line(diagnostics, "Signing in to Microsoft. If a browser opens, complete sign-in there.");
        using var session = await Connect(profile, site, browser, ct);
        permissions = session.Permissions;
        WarnPermissions();
        if (saved != null && session.AccountIdentity != saved.AccountIdentity)
            throw new OperationException("PlanAccountChanged", site);
        if (savePath != null && session.AccountIdentity == null)
            throw new OperationException("PlanAccountUnavailable", site);

        stage = "List libraries";
        var service = new DiffService(session.Reader);
        // One lock from here to the end: no other operation can take the mirror between Compare and Apply.
        using var mirror = await WorkspaceLock.AcquireAsync(new Workspace(site, root), LockWait,
            () => Line(diagnostics, $"This mirror is in use by another operation. Waiting up to {LockWait.TotalMinutes:0.#} minutes."), ct);
        var connection = await service.ConnectWithWarningsAsync(site, root, ct, mirror);
        var listed = connection.Libraries;
        foreach (var warning in connection.Warnings)
            Line(diagnostics, $"Library {warning.Title} ({warning.LibraryId}) previously used {string.Join(", ", warning.PreviousFolders)}. Current folder: {warning.CurrentFolder}. Check library-mappings.json before applying changes.");
        HistoryEntry? historyEntry = null;
        OperationException? unknownScope = null;
        if (saved == null && profile.Id != Guid.Empty)
        {
            try
            {
                await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, history =>
                {
                    var names = listed.Select(l => new HistoryLibrary(LibrarySelectionStore.Id(l.Id), l.Title));
                    historyEntry = history.Visit(site, root, profile.Id, names);
                }, ct);
            }
            catch (OperationException ex) when (IsHistoryProblem(ex))
            {
                // A file that is only busy or read-only can still be read. A damaged one says nothing about the saved libraries.
                try { historyEntry = CatalogStore.History().Entries.Find(e => e.Matches(site, root, profile.Id)); }
                catch (OperationException read) when (IsHistoryProblem(read)) { unknownScope = read; }
                WarnHistory(ex, "This connection was not recorded." + (unknownScope == null || args.Has("--library") || args.Command == "libraries" ? "" :
                    requestedFiles == null && (args.Command == "apply" || savePath != null) ? " The library selection saved with it is unknown." :
                    " The library selection saved with it is unknown: without --library, every library is in scope."));
            }
        }
        if (args.Command == "libraries")
        {
            if (!args.Json) PrintLibraries(listed);
            return new(0, new { site, root, libraries = listed, mappingWarnings = connection.Warnings });
        }
        // The saved libraries are unknown, and the selection of the window is another one: it may be wider or narrower.
        // An apply must not install more than was chosen, so it stops. A Compare reads every library, so that "all match" is never said of fewer.
        if (unknownScope != null && !args.Has("--library") && requestedFiles == null && (args.Command == "apply" || savePath != null))
            throw new CliInputException("SettingsRead", "The saved library selection cannot be read. Pass --library with a current library ID.", unknownScope.ItemPath, unknownScope);
        var issues = new List<OperationIssue>();
        var libraries = unknownScope != null && !args.Has("--library") && listed.Count > 0 ? listed.ToArray() : ChooseLibraries(listed, site, root, args, saved, issues, historyEntry);
        if (!args.Json) PrintLibraries(libraries);
        if (libraries.Length == 0 && saved != null)
        {
            if (!args.Json)
                foreach (var issue in issues) Line(diagnostics, $"Compare: {issue.Path} [{issue.Code}: {Explain(issue.Code)}]{DescribeDiagnostic(issue.Diagnostic)}");
            return new(4, new { issues, mappingWarnings = connection.Warnings, skipped = saved.Items.Select(item => new { path = item.Path, code = "PlanLibraryChanged" }) },
                "No approved libraries are available. No files applied.");
        }

        stage = "Compare";
        target = root;
        var progress = new TerminalProgress(diagnostics, ProgressInterval);
        var scan = requestedFiles != null && !args.Has("--full-remote")
            ? await service.CompareFilesAsync(site, root, libraries, requestedFiles.Values, ct, held: mirror)
            : await service.ScanAsync(site, root, libraries, progress, ct,
                options: new(args.Has("--rehash-all"), args.Has("--full-remote")), held: mirror);
        reportDirectory = scan.ReportDirectory;
        issues.AddRange(scan.Issues);
        if (historyEntry != null && requestedFiles == null && issues.Count == 0 && args.Command == "compare")
            try
            {
                await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, history =>
                    history.SaveGroup(historyEntry.Id, libraries.Select(l => LibrarySelectionStore.Id(l.Id)).ToArray()), ct);
            }
            catch (OperationException ex) when (IsHistoryProblem(ex)) { WarnHistory(ex, "The library selection was not saved."); }
        var entries = saved == null ? FilterEntries(scan.Entries, requestedFiles) : scan.Entries;
        var skipped = new List<OperationIssue>();
        SyncPlan plan;
        if (saved == null)
        {
            stage = "Select files";
            var selected = entries.Where(e => e.Status == DiffStatus.MissingLocal).Select(e => SafePaths.Key(e.RelativePath)).ToHashSet();
            if (args.Mode == ReplaceMode.Selected) selected.UnionWith(requestedFiles!.Keys);
            if (args.Mode == ReplaceMode.Ask) await AskAsync(entries.Where(e => e.IsDifference), selected, ct);
            var mode = args.Mode switch
            {
                ReplaceMode.All => OverwriteMode.AllDifferences,
                ReplaceMode.Ask or ReplaceMode.Selected => OverwriteMode.Selected,
                _ => OverwriteMode.KeepLocal
            };
            plan = DiffService.Plan(entries, selected, mode);
        }
        else
        {
            stage = "Recheck saved plan";
            var byPath = entries.ToDictionary(e => SafePaths.Key(e.RelativePath));
            var work = new List<WorkItem>();
            foreach (var item in saved.Items)
            {
                ct.ThrowIfCancellationRequested();
                var entry = byPath.GetValueOrDefault(SafePaths.Key(item.Path));
                if (item.Recheck(entry, out var detail) is { } reason)
                    skipped.Add(new(reason, item.Path, "Review this file again before applying it.", detail));
                else work.Add(new(entry!, item.Replace));
            }
            plan = DiffService.Estimate(work);
            entries = saved.Items.Select(item => byPath.GetValueOrDefault(SafePaths.Key(item.Path))).OfType<DiffEntry>().ToArray();
        }

        string estimate = $"New: {plan.Missing} | Replace: {plan.Replacements} | Reuse: {plan.Reused} | " +
            $"Estimated download: {plan.NetworkBytes} bytes | Backup: {plan.BackupBytes} bytes";
        if (!args.Json)
        {
            foreach (var entry in entries.Where(e => e.Status != DiffStatus.Match)) Line(output, DescribeEntry(entry));
            foreach (var issue in issues.Concat(skipped))
                Line(diagnostics, $"Compare: {issue.Path} [{issue.Code}: {Explain(issue.Code)}]{DescribeDiagnostic(issue.Diagnostic)}");
            Line(output, estimate);
            Line(output, $"Compare report: {reportDirectory}");
        }

        if (savePath != null)
        {
            stage = "Save approved plan";
            target = savePath;
            if (new Workspace(site, root).RootIdentity() != rootIdentity)
                throw new OperationException("PlanWorkspaceChanged", root);
            await JsonFiles.WriteNewAsync(savePath, SavedPlan.Create(scan, profile, session.AccountIdentity!, rootIdentity!, plan), ct);
            if (!args.Json) Line(output, $"Saved plan: {savePath}");
        }

        var projection = ProjectScan(scan, entries, plan, issues, savePath, connection.Warnings);
        int scanCode = issues.Count > 0 || entries.Any(e => e.Status is DiffStatus.Error or DiffStatus.Unverified) ? 4 : 0;
        if (args.Command == "compare")
        {
            if (scanCode == 0 && args.Has("--exit-code") && entries.Any(e => e.Status != DiffStatus.Match)) scanCode = 10;
            return new(scanCode, projection);
        }

        stage = "Apply";
        var applied = plan.Items.Count == 0 ? null : await new SyncEngine(session.Reader).ApplyAsync(scan, plan, progress, ct, rootIdentity, mirror);
        if (applied != null)
        {
            reportDirectory = applied.RunDirectory;
            if (!args.Json)
            {
                foreach (var transfer in applied.Results)
                    Line(transfer.Error == null ? output : diagnostics,
                        $"{transfer.Status}: {transfer.Path}" + (transfer.Error == null ? "" : $" [{transfer.Error}: {Explain(transfer.Error)}]{DescribeDiagnostic(transfer.Diagnostic)}") +
                        (transfer.BackupPath == null ? "" : $" | Backup: {transfer.BackupPath}") +
                        (transfer.PreservedPath == null ? "" : $" | Preserved: {transfer.PreservedPath}"));
                if (applied.StopReason is { } reason) Line(diagnostics, $"Apply stopped: {Explain(reason)} [{reason}]");
                Line(output, $"Apply report: {applied.RunDirectory}");
            }
        }
        if (skipped.Count > 0 && reportDirectory != null)
        {
            stage = "Write saved plan review report";
            target = Path.Combine(reportDirectory, "cli-skipped.json");
            await JsonFiles.WriteNewAsync(target, skipped, CancellationToken.None);
        }
        int status = applied?.Cancelled == true || ct.IsCancellationRequested ? 130
            : applied?.StopReason is { } stop ? ExitFor(stop)
            : scanCode != 0 || skipped.Count > 0 || applied?.Results.Any(r => r.Status != "Verified") == true ? 4 : 0;
        var transfers = applied?.Results.Select(r => new { r.Path, r.Status, r.BackupPath, r.PreservedPath, r.OldSha256,
            r.NewSha256, r.SharePointHash, r.BytesDownloaded, r.Error, r.Attempts, r.Stalls, r.Diagnostic }).ToArray();
        return new(status, new { scan = projection, skipped, transfers, stopReason = applied?.StopReason, statistics = applied?.Statistics },
            applied == null ? "No files applied." : $"Downloaded content: {applied.Results.Sum(r => r.BytesDownloaded)} bytes");
    }

    private static bool IsHistoryProblem(OperationException ex) => ex.Code is "SettingsRead" or "SettingsWrite" or "SettingsBusy";
    /// <summary>History is a convenience: a command that knows its connection goes on without it.</summary>
    private void WarnHistory(OperationException ex, string consequence)
    {
        string message = $"{Explain(ex.Code)} {consequence}";
        warnings.Add(new(ex.Code, ex.ItemPath, message));
        Line(diagnostics, $"Warning: {message} [{ex.Code}]\nPath or resource: {ex.ItemPath} ({ex.GetBaseException().Message})");
    }

    private static string DescribeDiagnostic(TransferDiagnostic? diagnostic)
    {
        if (diagnostic == null) return "";
        var fields = new List<string> { $"Stage {diagnostic.Stage}" };
        if (diagnostic.HttpStatus is int status) fields.Add($"HTTP {status}");
        if (diagnostic.ExpectedBytes is long expected && diagnostic.ObservedBytes is long observed && expected != observed)
            fields.Add($"Expected {expected} bytes, observed {(diagnostic.ObservedIsMinimum ? "at least " : "")}{observed} bytes");
        if (diagnostic.Changes != null)
            foreach (var change in diagnostic.Changes)
                fields.Add($"{change.Field}: {change.Before ?? "(missing)"} -> {change.After ?? "(missing)"}");
        if (diagnostic.RecheckError != null) fields.Add($"Source recheck failed ({diagnostic.RecheckError})");
        return " | " + string.Join(" | ", fields);
    }

    private static object ProjectScan(ScanResult scan, IReadOnlyList<DiffEntry> entries, SyncPlan plan, List<OperationIssue> issues,
        string? savedPlan, IReadOnlyList<LibraryMappingWarning> mappingWarnings)
    {
        var counting = entries.GroupBy(e => e.Status).ToDictionary(g => g.Key, g => g.Count());
        return new
        {
            site = scan.SiteUrl, root = scan.LocalRoot, scan.ScannedAt, scan.ReportDirectory, scan.Libraries, scan.RemoteReads,
            scan.Statistics, scan.IsPartial, savedPlan, mappingWarnings,
            counts = Enum.GetValues<DiffStatus>().ToDictionary(s => s.ToString(), s => counting.GetValueOrDefault(s)),
            estimate = new { plan.Missing, plan.Replacements, plan.Reused, plan.NetworkBytes, plan.BackupBytes },
            selected = plan.Items.Select(w => new { path = w.Entry.RelativePath, w.Replace }),
            issues = issues.Select(i => new { i.Code, i.Path, i.Diagnostic }),
            entries = entries.Select(e => new
            {
                path = e.RelativePath, e.Status, issue = e.Issue?.Code,
                local = e.Local == null ? null : new { e.Local.Hashes, e.Local.HashBasis, e.Local.LastHashedAt },
                sharePoint = e.Remote == null ? null : new { e.Remote.Size, e.Remote.QuickXorHash, e.Remote.ETag,
                    e.Remote.LibraryId, e.Remote.ItemId, metadataReadAt = e.Remote.Metadata.ObservedAt }
            })
        };
    }

    private async Task AskAsync(IEnumerable<DiffEntry> entries, HashSet<string> selected, CancellationToken ct)
    {
        bool all = false;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!all)
            {
                Line(diagnostics, DescribeEntry(entry));
                for (;;)
                {
                    diagnostics.Write("Replace this file? [y/N/a=all remaining/q=quit] ");
                    diagnostics.Flush();
                    string? response = (await Task.Run(input.ReadLine).WaitAsync(ct))?.Trim().ToLowerInvariant();
                    if (response is null or "q" or "quit") throw new CliInputException("SelectionCancelled", "File selection was cancelled.");
                    if (response is not ("" or "n" or "no" or "y" or "yes" or "a")) continue;
                    if (response is "y" or "yes" or "a") selected.Add(SafePaths.Key(entry.RelativePath));
                    all = response == "a";
                    break;
                }
            }
            else selected.Add(SafePaths.Key(entry.RelativePath));
        }
    }

    private static LibraryInfo[] ChooseLibraries(IReadOnlyList<LibraryInfo> listed, string site, string root, Arguments args,
        SavedPlan? saved, List<OperationIssue> issues, HistoryEntry? historyEntry)
    {
        if (saved != null)
        {
            var byId = listed.ToDictionary(x => LibrarySelectionStore.Id(x.Id));
            var selected = new List<LibraryInfo>();
            foreach (var expected in saved.Libraries)
            {
                var lib = byId.GetValueOrDefault(LibrarySelectionStore.Id(expected.Id));
                if (lib == null || lib.DriveId != expected.DriveId || lib.LocalFolder != expected.Folder)
                    issues.Add(new("PlanLibraryChanged", expected.Folder));
                else selected.Add(lib);
            }
            return selected.ToArray();
        }
        bool explicitLibraries = args.Has("--library");
        var ids = explicitLibraries ? args.Values("--library") :
            historyEntry?.Included ?? LibrarySelectionStore.Read(Workspace.DataRootFor(site, root))?.Included;
        if (ids == null)
        {
            if (listed.Count == 0) throw new OperationException("NoLibrariesSelected", site);
            return listed.ToArray();
        }
        var keys = ids.Select(LibrarySelectionStore.Id).ToHashSet();
        var available = listed.Where(x => keys.Remove(LibrarySelectionStore.Id(x.Id))).ToArray();
        if (historyEntry?.Included != null && !explicitLibraries && keys.Count > 0)
            throw Arguments.Invalid("Saved libraries are unavailable. Choose the current scope with --library.", string.Join(", ", keys));
        foreach (string key in keys)
        {
            if (explicitLibraries) throw Arguments.Invalid("Library ID is not available at this site.", key);
            issues.Add(new("LibraryNotAvailable", key));
        }
        if (available.Length == 0) throw new OperationException("NoLibrariesSelected", site);
        return available;
    }

    private static Dictionary<string, string>? ReadFiles(Arguments args)
    {
        if (!args.Has("--file") && !args.Has("--files-from")) return null;
        var files = new Dictionary<string, string>();
        void Add(string relative, string? source)
        {
            try { SafePaths.Parts(relative); files.TryAdd(SafePaths.Key(relative), relative); }
            catch (OperationException ex)
            { throw new CliInputException("InvalidFilePath", $"Invalid relative file path: {relative}", source ?? relative, ex); }
        }
        foreach (var file in args.Values("--file")) Add(file, null);
        if (args.Get("--files-from") is { } path)
        {
            int lineNumber = 0;
            try
            {
                foreach (var line in File.ReadLines(FullPath(path), new UTF8Encoding(false, true)))
                {
                    lineNumber++;
                    if (line.Length > 0) Add(line, $"{path}, line {lineNumber}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
            { throw new CliInputException("FileListReadFailed", "Could not read the UTF-8 file list.", path, ex); }
        }
        if (files.Count == 0) throw Arguments.Invalid("The file selection is empty.");
        return files;
    }

    private static IReadOnlyList<DiffEntry> FilterEntries(IReadOnlyList<DiffEntry> entries, Dictionary<string, string>? requested)
    {
        if (requested == null) return entries;
        var result = entries.Where(e => requested.ContainsKey(SafePaths.Key(e.RelativePath))).ToArray();
        var found = result.Select(e => SafePaths.Key(e.RelativePath)).ToHashSet();
        if (requested.FirstOrDefault(pair => !found.Contains(pair.Key)).Value is { } missing)
            throw Arguments.Invalid("File was not found in the selected libraries or on disk.", missing);
        return result;
    }

    private void PrintLibraries(IEnumerable<LibraryInfo> libraries)
    {
        Line(output, "Libraries in scope:");
        foreach (var library in libraries) Line(output, $"{library.Id} | {library.Title} | {library.LocalFolder}");
    }

    private void WarnPermissions()
    {
        if (!permissions.Any(p => !p.IsReadOnly)) return;
        Line(diagnostics, "Sign-in is available for this process only. The Entra permissions do not qualify for session storage.");
        foreach (var p in permissions)
            Line(diagnostics, $"{p.Resource}: {(p.ScopesReadable ? string.Join(", ", p.GrantedScopes) : "Granted permissions could not be read.")}");
        Line(diagnostics, "Required read permissions: Microsoft Graph Sites.Read.All and SharePoint AllSites.Read.");
        var rejected = permissions.SelectMany(p => p.RejectedScopes).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (rejected.Length > 0) Line(diagnostics, "Remove these permissions to save the session: " + string.Join(", ", rejected));
    }

    private static async Task<CliSession> ConnectAsync(ConnectionProfile profile, string site, bool interactive, CancellationToken ct)
    {
        var auth = new BrowserAuthentication(profile, cacheDirectory: SettingsStore.TokenCacheDirectory);
        await auth.SignInAsync([Graph, new Uri(site).GetLeftPart(UriPartial.Authority)], ct, interactive);
        var tokens = new PinnedAccount(auth, auth.AccountIdentity, interactive);
        return new(new SharePointReader(tokens), auth.AccountIdentity, auth.PermissionReports);
    }

    private sealed class PinnedAccount(BrowserAuthentication auth, string? expected, bool interactive) : ITokenProvider
    {
        public string? CacheIdentity => auth.CacheIdentity;
        public async Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false)
        {
            string token = await (interactive ? auth.Interactive : auth.Background).GetAsync(resource, ct, refresh);
            if (auth.AccountIdentity != expected) throw new OperationException("SignInRequired", resource);
            return token;
        }
    }

    private static ConnectionProfile ResolveProfile(Arguments args)
    {
        if (args.Get("--tenant") is { } tenant) return MakeProfile("Command line", tenant, args.Get("--client-id")!);
        var settings = CatalogStore.Profiles();
        if (args.Get("--profile") is { } name) return FindProfile(settings, name);
        var wanted = settings.DefaultId;
        return settings.Profiles.Find(p => p.Id == wanted) ?? throw new OperationException("InvalidProfile", CatalogStore.ProfilesPath);
    }

    private static ConnectionProfile FindProfile(ProfileCatalog settings, string name)
    {
        // Old settings may contain duplicates. Never guess between credentials.
        var matches = settings.Profiles.Where(p => SameName(p.Name, name)).Take(2).ToArray();
        if (matches.Length != 1) throw Arguments.Invalid("Profile name was not found or is ambiguous.", name);
        return matches[0];
    }

    private static ConnectionProfile MakeProfile(string name, string tenant, string client)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(tenant) ||
            tenant.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')) || !Guid.TryParse(client, out var id))
            throw new OperationException("InvalidProfile", name);
        return new(name, tenant.ToLowerInvariant(), id.ToString("D"));
    }

    private static bool SameName(string a, string b) => string.Equals(SafePaths.Key(a), SafePaths.Key(b), StringComparison.Ordinal);
    private static string FullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        { throw new CliInputException("InvalidPath", "Enter a valid Windows path.", path, ex); }
    }

    private Failure Describe(Exception ex)
    {
        string code = ex is CliInputException inputError ? inputError.Code : (ex as OperationException)?.Code ?? ex.GetType().Name;
        string operation = ex.Data["Operation"] as string ?? stage;
        string? path = (ex as CliInputException)?.Path ?? (ex as OperationException)?.ItemPath ?? ex.Data["Path"] as string ?? target;
        string? log = null, logError = null;
        if (ex is not CliInputException { InnerException: null })
        {
            try { log = saveError(ex, operation, path); }
            catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException)
            { logError = $"Could not write diagnostic log in {SettingsStore.LogDirectory} ({writeError.GetType().Name})."; }
        }
        string reason = ex is CliInputException ? ex.Message : Explain(code);
        if (code is "SettingsRead" or "SettingsWrite" or "LibraryMappingsInvalid" && ex.InnerException != null) reason += " " + ex.GetBaseException().Message;
        return new(code, operation, path, reason, log, logError);
    }

    private static int ExitFor(Exception ex) => ex switch
    {
        CliInputException { Code: "SelectionCancelled" } => 130,
        CliInputException => 2,
        OperationException op => ExitFor(op.Code),
        UnauthorizedAccessException or IOException or HttpRequestException => 5,
        _ => 1
    };
    private static int ExitFor(string code) => code switch
    {
        "InvalidSite" or "InvalidRoot" or "InvalidProfile" or "SettingsRead" or "NoLibrariesSelected" or "AgentNotReady" or "BackgroundCheckOff" or "PinnedTargetChanged"
            or "PlanWorkspaceChanged" or "PlanVersionUnavailable" or "PlanWorkspaceIdentityUnavailable" => 2,
        "SignInRequired" or "AccessDenied" or "AuthenticationFailed" or "PlanAccountChanged" or "SignInAccountChanged"
            or "PlanAccountUnavailable" => 3,
        _ => 5
    };

    private static string Explain(string code) => code switch
    {
        "InvalidSite" => "Enter an HTTPS SharePoint Online site URL with --site or in settings.",
        "InvalidRoot" => "Enter an existing mirror folder with --root or in settings.",
        "InvalidProfile" => "Use a valid profile with a tenant and a client ID. Run profile list to check the available profiles.",
        "SettingsRead" => "Could not read the shared settings file.",
        "SettingsBusy" => "Another process is writing the shared settings. Try again.",
        "WorkspaceBusy" => "Another operation is using this mirror. Try again when it finishes.",
        "LibraryFolderCollision" => "Two library IDs claim the same folder. Review library-mappings.json and the listed IDs.",
        "LibraryMappingsInvalid" => "Correct the saved library mappings before connecting again.",
        "NoLibrariesSelected" => "No available libraries were selected. Run libraries to check their IDs.",
        "AgentNotReady" => "The saved library selection cannot be read. Pass --library with a current library ID.",
        "BackgroundCheckOff" => "The check at Windows sign-in is turned off in the desktop app.",
        "PinnedTargetChanged" => "The pinned connection or libraries changed after the check. Check again.",
        "PlanWorkspaceChanged" => "The mirror folder is different from the one that was approved.",
        "PlanLibraryChanged" => "The library is unavailable or its folder mapping has changed.",
        "LibraryNotAvailable" => "A previously selected library is unavailable.",
        "PlanWorkspaceIdentityUnavailable" => "Windows could not verify the identity of this folder. Use a supported local folder for saved plans.",
        "PlanAccountChanged" or "SignInAccountChanged" => "The Microsoft account did not match the approved session.",
        "PlanAccountUnavailable" => "The Microsoft account could not be identified for a saved plan.",
        "PlanVersionUnavailable" => "SharePoint did not return a file version. This entry cannot be saved for later.",
        "SignInRequired" => "No valid saved sign-in is available. Run the command in a terminal that can open the sign-in page.",
        "AccessDenied" => "Microsoft denied access to this site or resource.",
        "AuthenticationFailed" => "Microsoft sign-in failed or timed out. See the log for the Microsoft error.",
        "AuthNetworkFailed" => "Could not reach the Microsoft sign-in service.",
        "RetryLater" or "ServiceUnavailable" => "Microsoft is throttling requests or the service is unavailable. Try again later.",
        "FileChanged" => "The file on disk changed after it was compared.",
        "RemoteChanged" or "RemoteMissing" => "The SharePoint file changed or is unavailable. Compare again.",
        "RemoteMissingOrUnreadable" => "The approved SharePoint file could not be found in this scan.",
        "MetadataIncomplete" => "SharePoint did not return all metadata required to install this file.",
        "ManifestWriteFailed" => "The installed-file manifest could not be written.",
        "LocalReadFailed" => "A local file or directory could not be read.",
        "StaleInstallTemp" => "A temporary installation file from an earlier operation requires review.",
        "IncompleteInventory" or "UnscannedLibrary" => "This library could not be fully inventoried.",
        "InvalidPagingLink" => "The API returned an invalid link to the next page. See the scan report for the endpoint and reason.",
        "TokenCacheUnavailable" => "The Windows account could not use the protected sign-in cache.",
        "DiskFull" => "There is not enough disk space for staging and backup.",
        "CommitPathConflict" => "The destination changed during replacement. Check the preserved copy and backup.",
        "HashMismatch" => "The file hash differs from the expected hash.",
        "DownloadSizeMismatch" => "The downloaded representation differs in size from the SharePoint file.",
        "FileRecheckFailed" or "FileRecheckUnavailable" => "Could not check this file. See the report.",
        "LinkBlocked" or "OutsideRoot" or "PathCollision" => "The path cannot be used safely in this mirror.",
        "IOException" or "FileIoError" or "UnauthorizedAccessException" => "A file could not be read or written. Check the log for the system error.",
        "MetadataStoreCorrupt" => "Saved metadata is damaged, has a missing schema or uses an unsupported format. Updates stopped; see the affected file in the log.",
        "InterruptedCommit" => "A previous update was interrupted. Current files were checked and backups kept; see recovery-reviewed.json in the interrupted run's folder.",
        "SettingsWrite" => "Unable to save settings. Check write access to your user data folder.",
        "HashCacheInvalid" => "Saved hashes are damaged. File contents will be read again; old hashes will not be used.",
        "RequestTimeout" => "SharePoint did not answer in time. The connection may be slow; try again later.",
        "DownloadInterrupted" or "DownloadStalled" => "The download was interrupted or stopped receiving data. The part already downloaded is kept and resumes next time.",
        "InvalidDownload" => "Invalid download response; the local file is preserved.",
        "InvalidDeltaLink" => "SharePoint returned an invalid paging or delta URL. The request stopped before credentials could be sent to an unexpected endpoint.",
        "InvalidResponse" => "SharePoint returned unreadable or invalid data. See the endpoint and parsing error in the log.",
        "HttpError" => "The Microsoft request failed. Try again later.",
        "ReadLibraryFailed" => "Unable to read the library; it is not treated as empty.",
        "CountChanged" => "The item count changed during the scan. Compare again before applying.",
        "UnsupportedItem" => "This SharePoint item type is not supported.",
        "NotEligible" => "This item is not eligible for updating.",
        "InvalidPath" => "The name or path is not valid. Rename it, then try again.",
        "TransferFailed" => "The file could not be updated. Cached data is retained for retry.",
        _ => "The operation could not complete. Check the diagnostic log or report."
    };

    private static string DescribeEntry(DiffEntry e) =>
        $"{e.Status}: {e.RelativePath} | Local: {e.Local?.Hashes.Size.ToString(CultureInfo.InvariantCulture) ?? "-"} bytes, " +
        $"{e.Local?.Hashes.QuickXorHash ?? "-"} | SharePoint: {e.Remote?.Size.ToString(CultureInfo.InvariantCulture) ?? "-"} bytes, " +
        (e.Remote?.QuickXorHash ?? "-") + (e.Issue == null ? "" : $" [{e.Issue.Code}]");

    // Escape dynamic text as well so even legacy console code pages can display it without loss.
    // The JSON serializer preserves the original string values independently of this display format.
    private static void Line(TextWriter writer, string text)
    {
        var printable = new StringBuilder(text.Length);
        foreach (char c in text)
            if (c is '\r' or '\n' || c is >= ' ' and <= '~') printable.Append(c);
            else printable.Append(@"\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
        writer.WriteLine(printable.ToString());
    }

    private sealed class TerminalProgress(TextWriter writer, TimeSpan interval) : IProgress<OperationProgress>
    {
        private long last;
        public void Report(OperationProgress value)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long previous = Interlocked.Read(ref last);
            if (previous != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(previous, now) < interval) return;
            if (Interlocked.CompareExchange(ref last, now, previous) != previous) return;
            string count = value.Total > 0 ? $" {value.Completed}/{value.Total}" : "";
            Line(writer, $"{value.Code}{count}" + (value.Path == null ? "" : $" - {value.Path}"));
        }
    }

    private static string Help(Arguments args)
    {
        const string connection = "Connection: [--site URL] [--root FOLDER] [--profile NAME | --tenant ID --client-id GUID]";
        const string selection = "Scope: [--library ID]... [--file PATH]... [--files-from UTF8_FILE]\n" +
            "       [--overwrite keep|ask|selected|all] [--rehash-all] [--full-remote]";
        const string automation = "Use --format json for one machine-readable result.\n" +
            "Use --non-interactive to disable browser sign-in and prompts. Scheduled tasks should always pass it.\n" +
            "If another operation is using the mirror, the command waits up to 2 minutes for it.";
        return args.Command switch
        {
            "compare" => $"Usage: {Executable} compare [--save-plan FILE] [--exit-code]\n{connection}\n{selection}\n{automation}",
            "apply" => $"Usage: {Executable} apply [--plan FILE]\n{connection}\n{selection}\n{automation}\n" +
                "A saved plan fixes connection and selection. The default mode adds missing files only.",
            "libraries" => $"Usage: {Executable} libraries\n{connection}\n{automation}",
            "profile" => $"Usage: {Executable} profile list | add NAME --tenant ID --client-id GUID | use NAME\n" +
                "The settings file is shared with the desktop app. Use --format json for scripts.",
            _ => $"SharePoint Diff command line\nUsage: {Executable} <command> [options]\n\n" +
                "Commands:\n  profile    List, add, or select sign-in profiles\n  libraries  List document libraries\n" +
                "  compare    Compare file sizes and hashes without downloading files\n  apply      Add missing files or replace approved differences\n\n" +
                $"Use {Executable} <command> --help for options.\nUse --gui for the desktop window and --version for the version."
        };
    }
}

internal sealed record CliSession(IRemoteReader Reader, string? AccountIdentity, IReadOnlyList<TokenPermissionReport> Permissions) : IDisposable
{
    public void Dispose() => (Reader as IDisposable)?.Dispose();
}
