using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;

namespace SharePointDiff.Core;

public static class JsonFiles
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(), new SchemaStorage.MetadataConverter(), new SchemaStorage.ManifestDictionaryConverter() }
    };
    /// <summary>Same converters, no indentation: for large machine files (manifest, snapshots, delta state, journals) that nobody edits by hand.
    /// Readers accept both forms, so an older version still reads them.</summary>
    public static readonly JsonSerializerOptions MachineOptions = new(Options) { WriteIndented = false };
    /// <summary>UTF-8 files at least this large are parsed from a stream (no whole-file string).</summary>
    internal const long StreamReadThreshold = 1024 * 1024;
    public static JsonElement Empty => JsonSerializer.SerializeToElement(new Dictionary<string, object>());
    public static JsonElement EmptyArray => JsonSerializer.SerializeToElement(Array.Empty<object>());
    public static async Task WriteAsync<T>(string path, T value, CancellationToken ct = default, bool compact = false)
    {
        using var schemas = SchemaStorage.For(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(f, value, compact ? MachineOptions : Options, ct);
                await schemas.PersistAsync(ct);
                await f.FlushAsync(ct);
                f.Flush(true);
                IoMetrics.Add("Metadata.WriteBytes", f.Length);
                IoMetrics.Add("Metadata.Writes");
            }
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    /// <summary>Like <see cref="WriteAsync"/> but never replaces an existing file (IOException instead).</summary>
    public static async Task WriteNewAsync<T>(string path, T value, CancellationToken ct = default, bool compact = false)
    {
        using var schemas = SchemaStorage.For(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(f, value, compact ? MachineOptions : Options, ct);
                await schemas.PersistAsync(ct);
                await f.FlushAsync(ct);
                f.Flush(true);
                IoMetrics.Add("Metadata.WriteBytes", f.Length);
                IoMetrics.Add("Metadata.Writes");
            }
            File.Move(tmp, path, false);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public static T? Read<T>(string path)
    {
        if (!File.Exists(path)) return default;
        using var schemas = SchemaStorage.For(path);
        long length = new FileInfo(path).Length;
        IoMetrics.Add("Metadata.Reads"); IoMetrics.Add("Metadata.ReadBytes", length);
        // Small files keep the text path (it also accepts hand-edited UTF-16). A large file read as one string costs
        // twice its size on the large-object heap plus a 3x transcode buffer, so it is parsed from the stream instead.
        if (length < StreamReadThreshold) return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        // A user-supplied file (a saved CLI plan edited in Windows PowerShell) can be UTF-16 or UTF-32: keep the text path for those.
        // Only real byte-order marks: UTF-32 BE is 00 00 FE FF, so a zero-filled (damaged) file stays on the stream path.
        Span<byte> bom = stackalloc byte[4];
        int read = stream.ReadAtLeast(bom, 4, false); stream.Position = 0;
        if (read >= 2 && (bom[0] == 0xFF && bom[1] == 0xFE || bom[0] == 0xFE && bom[1] == 0xFF) ||
            read == 4 && bom[0] == 0 && bom[1] == 0 && bom[2] == 0xFE && bom[3] == 0xFF)
        { stream.Dispose(); return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options); }
        IoMetrics.Add("Metadata.StreamReads");
        // Decode like File.ReadAllText on the small path: invalid UTF-8 becomes U+FFFD now, instead of staying raw inside
        // JsonElements where a later GetString()/ToString() throws InvalidOperationException (a programming fault).
        using var utf8 = Encoding.CreateTranscodingStream(stream, Encoding.UTF8, Encoding.UTF8, leaveOpen: true);
        return JsonSerializer.Deserialize<T>(utf8, Options);
    }
    public static string StableId(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..16];
    public static string Cell(object? value)
    {
        string s = value?.ToString() ?? "";
        // CSV is intended for Excel as well; prevent file names/field values becoming formulas.
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
    public static async Task CsvAsync(string path, IEnumerable<IEnumerable<object?>> rows, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var f = new StreamWriter(path, false, new UTF8Encoding(true));
        foreach (var row in rows) { ct.ThrowIfCancellationRequested(); await f.WriteLineAsync(string.Join(',', row.Select(Cell))); }
        await f.FlushAsync(ct);
        IoMetrics.Add("Metadata.WriteBytes", f.BaseStream.Position); IoMetrics.Add("Metadata.Writes");
    }
}

public sealed class Workspace
{
    public string LocalRoot { get; }
    public string DataRoot { get; }
    /// <summary>The <c>&lt;LocalRoot&gt;_SPDiff</c> sibling shared by every site mirrored into this folder.</summary>
    public string MirrorDataRoot => Path.GetDirectoryName(DataRoot)!;
    /// <summary>Mirror-level lock file; see <see cref="WorkspaceLock"/>.</summary>
    public string LockPath => Path.Combine(MirrorDataRoot, "mirror.lock");
    public string CacheRoot => Path.Combine(DataRoot, "cache");
    public Workspace(string siteUrl, string localRoot)
    {
        (LocalRoot, DataRoot) = Locate(siteUrl, localRoot);
        if (!Directory.Exists(LocalRoot)) throw new OperationException("InvalidRoot");
        if ((File.GetAttributes(LocalRoot) & FileAttributes.ReparsePoint) != 0) throw new OperationException("LinkBlocked", localRoot);
        if (DataRoot.StartsWith(LocalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new OperationException("OutsideRoot");
        string sibling = Path.GetDirectoryName(DataRoot)!;
        foreach (string dir in new[] { sibling, DataRoot, CacheRoot, Path.Combine(DataRoot, "schemas") })
        {
            if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new OperationException("LinkBlocked", dir);
            Directory.CreateDirectory(dir);
        }
    }
    /// <summary>The data root for a normalised site URL, computed without creating or checking any folder.</summary>
    public static string DataRootFor(string siteUrl, string localRoot) => Locate(SafePaths.SiteUri(siteUrl).ToString().TrimEnd('/'), localRoot).DataRoot;
    public string RootIdentity()
    {
        var identity = NativeFileInfo.DirectoryIdentity(LocalRoot) ?? throw new OperationException("PlanWorkspaceIdentityUnavailable", LocalRoot);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{LocalRoot.ToUpperInvariant()}|{identity.VolumeSerial}|{identity.FileId}|{identity.CreationTime}"))));
    }
    private static (string LocalRoot, string DataRoot) Locate(string siteUrl, string localRoot)
    {
        string full = Path.GetFullPath(localRoot);
        // Not valid Unicode: JSON would store another path, and reports could not name it.
        if (SafePaths.TryKey(full) == null || new DirectoryInfo(full).Parent == null) throw new OperationException("InvalidRoot");
        string root = full.TrimEnd(Path.DirectorySeparatorChar);
        var parent = Directory.GetParent(root) ?? throw new OperationException("InvalidRoot");
        return (root, Path.Combine(parent.FullName, Path.GetFileName(root) + "_SPDiff", JsonFiles.StableId(siteUrl.ToLowerInvariant())));
    }
    public string CachePath(RemoteFile file) => Path.Combine(CacheRoot,
        JsonFiles.StableId(file.QuickXorHash is { Length: > 0 } ? file.QuickXorHash + ":" + file.Size : file.DriveId + file.ItemId + file.ETag) + ".bin");
    public string CreateRun() { string p = Path.Combine(DataRoot, "runs", DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(p); return p; }
}
