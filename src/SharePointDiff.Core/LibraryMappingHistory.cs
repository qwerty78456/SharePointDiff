using System.Text.Json;

namespace SharePointDiff.Core;

internal static class LibraryMappingHistory
{
    private sealed record CheckedFolder(string Folder, string[] PreviousFolders);
    private sealed record StateHint(string? Site, string? Library, string? Folder, string? Generation);
    private sealed record CursorHint(string? Generation, string? PreviousGeneration);
    private sealed record ReportHint(string? SiteUrl, LibraryInfo[]? Libraries);
    private static readonly EnumerationOptions NoLinks = new() { AttributesToSkip = FileAttributes.ReparsePoint };

    public static async Task<IReadOnlyList<LibraryMappingWarning>> CheckAsync(Workspace workspace, string site,
        IReadOnlyList<LibraryInfo> libraries, CancellationToken ct)
    {
        string path = Path.Combine(workspace.DataRoot, "library-mapping-warnings.json");
        var checkedFolders = Read<Dictionary<string, CheckedFolder>>(path) ?? new(StringComparer.Ordinal);
        var pending = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var targets = libraries.ToDictionary(l => LibrarySelectionStore.Id(l.Id), l => l.LocalFolder, StringComparer.Ordinal);
        foreach (var (id, folder) in targets)
            if (checkedFolders.GetValueOrDefault(id) is not { PreviousFolders: not null } saved || saved.Folder != folder)
                pending.Add(id, new(StringComparer.Ordinal));

        if (pending.Count != 0)
        {
            AddHistory();
            foreach (var (id, old) in pending)
                checkedFolders[id] = new(targets[id], old.Order(StringComparer.Ordinal).ToArray());
            ct.ThrowIfCancellationRequested();
            try { await JsonFiles.WriteAsync(path, checkedFolders, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { IoMetrics.Add("LibraryMappings.WarningLogWriteFailed"); }
        }

        return libraries.Select(l => (Library: l, Saved: checkedFolders[LibrarySelectionStore.Id(l.Id)]))
            .Where(x => x.Saved.PreviousFolders.Length > 0)
            .Select(x => new LibraryMappingWarning(LibrarySelectionStore.Id(x.Library.Id), x.Library.Title,
                x.Library.LocalFolder, x.Saved.PreviousFolders)).ToArray();

        void AddHistory()
        {
            string manifest = Path.Combine(workspace.DataRoot, "installed-manifest.json");
            // Only the path and library of each record are needed: read slim hints, never the whole metadata.
            var hints = Read<ManifestHint>(manifest) is { FormatVersion: 2, Records: { } v2 } ? v2 : Read<Dictionary<string, RecordHint>>(manifest);
            foreach (var record in hints?.Values ?? Enumerable.Empty<RecordHint>())
            {
                ct.ThrowIfCancellationRequested();
                if (record?.Remote is { } remote && record.Path is { } relative &&
                    relative.IndexOfAny(['/', '\\']) is > 0 and var separator)
                    Add(remote.SiteUrl, remote.LibraryId, relative[..separator]);
            }
            foreach (string directory in Directories(Path.Combine(workspace.DataRoot, "remote-state")))
            {
                ct.ThrowIfCancellationRequested();
                var cursor = Read<CursorHint>(Path.Combine(directory, "cursor.json"));
                string snapshots = Path.Combine(directory, "snapshots");
                if (cursor == null || IsLink(snapshots)) continue;
                foreach (var generation in new[] { cursor.Generation, cursor.PreviousGeneration }.Distinct())
                    if (Guid.TryParseExact(generation, "N", out _) &&
                        Read<StateHint>(Path.Combine(snapshots, generation + ".json")) is { } state && state.Generation == generation)
                        Add(state.Site, state.Library, state.Folder);
            }
            // Run directories are timestamped. Only use recent reports for IDs without a conflicting hint.
            var unresolved = pending.Where(p => p.Value.Count == 0).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            if (unresolved.Count == 0) return;
            foreach (string run in Directories(Path.Combine(workspace.DataRoot, "runs")).OrderDescending(StringComparer.Ordinal).Take(20))
            {
                ct.ThrowIfCancellationRequested();
                var report = Read<ReportHint>(Path.Combine(run, "scan.json"));
                foreach (var library in report?.Libraries ?? [])
                    if (library?.Id is { } id && unresolved.Contains(LibrarySelectionStore.Id(id)))
                        Add(report!.SiteUrl, id, library.LocalFolder);
            }
        }

        void Add(string? sourceSite, string? libraryId, string? folder)
        {
            if (!string.Equals(sourceSite, site, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(libraryId) || string.IsNullOrEmpty(folder)) return;
            string id = LibrarySelectionStore.Id(libraryId);
            if (!pending.TryGetValue(id, out var old)) return;
            try
            {
                string key = LibraryMappingStore.FolderKey(folder);
                if (key != LibraryMappingStore.FolderKey(targets[id]) && !old.Any(x => SafePaths.Key(x) == key)) old.Add(folder);
            }
            catch (Exception ex) when (ex is OperationException or ArgumentException) { }
        }
    }

    private sealed record ManifestHint(int FormatVersion, Dictionary<string, RecordHint>? Records);
    private sealed record RecordHint(string? Path, RemoteHint? Remote);
    private sealed record RemoteHint(string? SiteUrl, string? LibraryId);
    private static T? Read<T>(string path) where T : class
    {
        try { return IsLink(path) ? null : JsonFiles.Read<T>(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or KeyNotFoundException or OperationException) { return null; }
    }

    private static IEnumerable<string> Directories(string path)
    {
        try { return IsLink(path) ? [] : Directory.GetDirectories(path, "*", NoLinks); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
