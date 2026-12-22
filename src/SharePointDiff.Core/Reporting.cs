using System.Text.Json;

namespace SharePointDiff.Core;

/// <param name="Source">Audit only: Downloaded, Reused or Matched. Retention never depends on it.</param>
public sealed record InstalledRecord(string Path, string Sha256, string? SharePointHash, string ETag, DateTimeOffset ObservedAt, RemoteFile Remote, string? Source = null);
/// <summary>The part of an <see cref="InstalledRecord"/> that classifying a difference needs (a few hundred bytes instead of the whole SharePoint metadata).</summary>
public sealed record InstalledDigest(string Sha256, string? SharePointHash)
{
    public static InstalledDigest Of(InstalledRecord record) => new(record.Sha256, record.SharePointHash);
}
public static class ManifestStore
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static async Task<InstalledRecord?> ReadAsync(Workspace workspace, string relative, CancellationToken ct) =>
        (await ReadAllAsync(workspace, ct)).GetValueOrDefault(SafePaths.Key(relative));
    public static async Task<IReadOnlyDictionary<string, InstalledRecord>> ReadAllAsync(Workspace workspace, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try { return ManifestSession.Load(workspace).Records; }
        finally { Gate.Release(); }
    }
    public static async Task SaveAsync(Workspace workspace, RemoteFile remote, FileHashes local, CancellationToken ct, string? source = null)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var session = await ManifestSession.OpenAsync(workspace, ct, recover: false);
            await session.PutAsync(new(remote.RelativePath, local.Sha256, remote.QuickXorHash, remote.ETag, DateTimeOffset.Now, remote, source), ct);
        }
        finally { Gate.Release(); }
    }
    public static async Task RefreshMatchesAsync(Workspace workspace, IEnumerable<DiffEntry> entries, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var session = await ManifestSession.OpenAsync(workspace, ct);
            await session.ObserveMatchesAsync(entries, ct);
        }
        finally { Gate.Release(); }
    }
}
public static class ReportWriter
{
    public static async Task<string> WriteScanAsync(Workspace workspace, ScanResult scan, CancellationToken ct)
    {
        string run = workspace.CreateRun();
        await JsonFiles.WriteAsync(Path.Combine(run, "scan.json"), scan, ct);
        var rows = new List<IEnumerable<object?>> { new object?[] { "Status", "Path", "LocalBytes", "SharePointBytes", "LocalQuickXor", "SharePointQuickXor", "ReusePath", "Issue" } };
        rows.AddRange(scan.Entries.Select(e => new object?[] { e.Status, e.RelativePath, e.Local?.Hashes.Size, e.Remote?.Size, e.Local?.Hashes.QuickXorHash, e.Remote?.QuickXorHash, e.ReusePath, e.Issue?.Code }));
        await JsonFiles.CsvAsync(Path.Combine(run, "diff.csv"), rows, ct);
        await WriteMetadataCsvAsync(Path.Combine(run, "metadata.csv"), scan.Entries.Where(e => e.Remote != null).Select(e => e.Remote!), ct);
        return run;
    }
    public static Task WriteMetadataCsvAsync(string path, IEnumerable<RemoteFile> files, CancellationToken ct)
    {
        IEnumerable<IEnumerable<object?>> Rows()
        {
            yield return new object?[] { "Path", "InternalName", "DisplayName", "Type", "RawValue", "DisplayValue", "Complete" };
            foreach (var f in files)
            {
                JsonElement fields = f.Metadata.Fields, displayValues = f.Metadata.DisplayValues; // each read parses
                foreach (var col in f.Metadata.Columns.EnumerateArray())
                {
                    string n = col.GetProperty("InternalName").GetString()!;
                    string raw = MetadataFields.TryGet(fields, col, out var v) ? v.GetRawText() : "";
                    string display = MetadataFields.TryGet(displayValues, col, out var d) ? d.ToString() : "";
                    yield return new object?[] { f.RelativePath, n, col.GetProperty("Title").ToString(), col.GetProperty("TypeAsString").ToString(), raw, display, f.Metadata.Complete };
                }
            }
        }
        return JsonFiles.CsvAsync(path, Rows(), ct);
    }
}
