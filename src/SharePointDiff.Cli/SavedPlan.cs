using System.Text.Json;
using SharePointDiff.Core;

namespace SharePointDiff.Cli;

internal sealed record PlanLibrary(string Id, string DriveId, string Folder);
internal sealed record PlanItem(string Path, bool Replace, string LibraryId, string DriveId, string ItemId,
    string ListItemId, string ETag, long Size, string? QuickXorHash, FileHashes? LocalHashes)
{
    public static PlanItem From(WorkItem work)
    {
        var entry = work.Entry;
        var remote = entry.Remote!;
        if (string.IsNullOrEmpty(remote.ETag)) throw new OperationException("PlanVersionUnavailable", entry.RelativePath);
        return new(entry.RelativePath, work.Replace, remote.LibraryId, remote.DriveId, remote.ItemId, remote.ListItemId,
            remote.ETag, remote.Size, remote.QuickXorHash, entry.Local?.Hashes);
    }

    public string? Recheck(DiffEntry? entry, out TransferDiagnostic? diagnostic)
    {
        diagnostic = entry?.Issue?.Diagnostic;
        if (entry?.Remote == null) return entry?.Issue?.Code ?? "RemoteMissingOrUnreadable";
        if (entry.Issue != null) return entry.Issue.Code;
        var remote = entry.Remote;
        var approved = remote with { LibraryId = LibraryId, DriveId = DriveId, ItemId = ItemId,
            ListItemId = ListItemId, ETag = ETag, Size = Size, QuickXorHash = QuickXorHash, RelativePath = Path.Replace('\\', '/') };
        var changes = RemoteFileVersion.Compare(approved, remote, allowNewHash: true);
        if (changes.Count > 0)
        {
            diagnostic = new("SavedPlan", Changes: changes);
            return "RemoteChanged";
        }
        if (Replace ? !entry.IsDifference || entry.Local?.Hashes != LocalHashes : entry.Status != DiffStatus.MissingLocal)
            return "FileChanged";
        return null;
    }
}

internal sealed record SavedPlan(int FormatVersion, DateTimeOffset CreatedAt, string Site, string Root, string RootIdentity,
    ConnectionProfile Profile, string AccountIdentity, PlanLibrary[] Libraries, PlanItem[] Items)
{
    private const int Version = 1;
    public static SavedPlan Create(ScanResult scan, ConnectionProfile profile, string account, string rootIdentity, SyncPlan plan) =>
        new(Version, scan.ScannedAt, scan.SiteUrl, scan.LocalRoot, rootIdentity, profile, account,
            scan.Libraries!.Select(x => new PlanLibrary(x.Id, x.DriveId, x.LocalFolder)).ToArray(),
            plan.Items.Select(PlanItem.From).ToArray());

    public static SavedPlan Read(string path)
    {
        try
        {
            var plan = JsonFiles.Read<SavedPlan>(path);
            if (plan is not { FormatVersion: Version, Libraries.Length: > 0, Items: not null, Profile: not null } ||
                !IsFingerprint(plan.AccountIdentity) || !IsFingerprint(plan.RootIdentity) || string.IsNullOrWhiteSpace(plan.Site) ||
                plan.Root == null || !System.IO.Path.IsPathFullyQualified(plan.Root) || plan.CreatedAt == default)
                throw Invalid(path);
            if (DiffService.NormalizeSite(plan.Site) != plan.Site || System.IO.Path.GetFullPath(plan.Root) != plan.Root)
                throw Invalid(path);
            var libraries = new Dictionary<string, PlanLibrary>(StringComparer.OrdinalIgnoreCase);
            foreach (var lib in plan.Libraries)
            {
                if (lib == null || string.IsNullOrWhiteSpace(lib.Id) || string.IsNullOrWhiteSpace(lib.DriveId) ||
                    string.IsNullOrEmpty(lib.Folder) || SafePaths.Parts(lib.Folder).Length != 1 ||
                    !libraries.TryAdd(LibrarySelectionStore.Id(lib.Id), lib)) throw Invalid(path);
            }
            var keys = new HashSet<string>();
            foreach (var item in plan.Items)
            {
                if (item == null || string.IsNullOrEmpty(item.Path) || string.IsNullOrEmpty(item.LibraryId) ||
                    !libraries.TryGetValue(LibrarySelectionStore.Id(item.LibraryId), out var lib) ||
                    item.DriveId != lib.DriveId || string.IsNullOrEmpty(item.ETag) || string.IsNullOrEmpty(item.ItemId) ||
                    string.IsNullOrEmpty(item.ListItemId) || item.Size < 0 || item.Replace != (item.LocalHashes != null) ||
                    item.LocalHashes is { } local && (local.Size < 0 || !IsFingerprint(local.Sha256) || string.IsNullOrEmpty(local.QuickXorHash)))
                    throw Invalid(path);
                var parts = SafePaths.Parts(item.Path);
                if (parts.Length < 2 || SafePaths.Key(parts[0]) != SafePaths.Key(lib.Folder) || !keys.Add(SafePaths.Key(item.Path)))
                    throw Invalid(path);
            }
            return plan;
        }
        catch (Exception ex) when (ex is JsonException or OperationException or IOException or UnauthorizedAccessException or ArgumentException)
        { throw Invalid(path, ex); }
    }

    private static bool IsFingerprint(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);
    private static CliInputException Invalid(string path, Exception? inner = null) =>
        new("InvalidPlan", "The saved plan is missing, unreadable, or uses an invalid format.", path, inner);
}
