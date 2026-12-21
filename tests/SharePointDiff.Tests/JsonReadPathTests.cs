using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>QA for 1.5.0: every JSON file read or written after the streaming read (1 MiB threshold, BOM sniffing), the compact
/// machine files, the SerializeToElement metadata copies and the unbuffered/64 KB output streams.</summary>
public sealed class JsonReadPathTests
{
    public sealed record QaDoc(string Name, JsonElement Data, int[] Numbers, Dictionary<string, string> Map);
    private const long T = JsonFiles.StreamReadThreshold;
    private const string Name = "Tiếng Việt – Đặng \"trích\" <a&b> 'é' 𝄞 \\ /";
    private static readonly JsonSerializerOptions Relaxed = new(JsonFiles.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static JsonElement DocData() => JsonSerializer.SerializeToElement(new { v = "Hồ sơ", n = 1.5e3, nested = new object?[] { 1, "ổ", new { z = (string?)null } } });
    private static string DocJson() => JsonSerializer.Serialize(new QaDoc(Name, DocData(), [1, 2, 3], new() { ["khóa"] = "giá trị" }), Relaxed);
    private static long Counter(IoMetrics metrics, string name) => metrics.Snapshot().Counters.GetValueOrDefault(name);

    private static (Encoding Codec, byte[] Bom, int Unit) Codec(string name) => name switch
    {
        "utf8" => (new UTF8Encoding(false), [], 1),
        "utf8-bom" => (new UTF8Encoding(false), [0xEF, 0xBB, 0xBF], 1),
        "utf16le" => (new UnicodeEncoding(false, false), [0xFF, 0xFE], 2),
        "utf16be" => (new UnicodeEncoding(true, false), [0xFE, 0xFF], 2),
        "utf32le" => (new UTF32Encoding(false, false), [0xFF, 0xFE, 0, 0], 4),
        "utf32be" => (new UTF32Encoding(true, false), [0, 0, 0xFE, 0xFF], 4),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };
    /// <summary>The text in <paramref name="encoding"/> (with its BOM), padded with spaces to exactly <paramref name="size"/> bytes.</summary>
    private static byte[] Encode(string json, string encoding, long? size = null)
    {
        var (codec, bom, unit) = Codec(encoding);
        byte[] body = codec.GetBytes(json);
        long padding = (size ?? bom.Length + body.Length) - bom.Length - body.Length;
        Assert.True(padding >= 0 && padding % unit == 0, $"cannot pad {encoding} to {size}");
        return [.. bom, .. body, .. codec.GetBytes(new string(' ', (int)(padding / unit)))];
    }
    private static byte[] Pad(byte[] head, long size) { var bytes = new byte[size]; head.CopyTo(bytes, 0); bytes.AsSpan(head.Length).Fill((byte)' '); return bytes; }
    private static byte[] RandomBytes(int size, int seed) { var bytes = new byte[size]; new Random(seed).NextBytes(bytes); return bytes; }
    private static FileHashes Expected(byte[] data)
    {
        var quick = new QuickXorHasher(); quick.Append(data);
        return new(data.Length, quick.Finish(), Convert.ToHexString(SHA256.HashData(data)));
    }

    public static TheoryData<string, string> EncodingSides()
    {
        var data = new TheoryData<string, string>();
        foreach (string encoding in new[] { "utf8", "utf8-bom", "utf16le", "utf16be", "utf32le", "utf32be" })
            foreach (string side in new[] { "below", "at", "above" }) data.Add(encoding, side);
        return data;
    }

    // ---------------------------------------------------------------- JsonFiles.Read: text path vs stream path

    [Theory]
    [MemberData(nameof(EncodingSides))]
    public void EveryBomEncodingReadsTheSameValueOnBothSidesOfTheStreamThreshold(string encoding, string side)
    {
        using var f = new Fixture();
        int unit = Codec(encoding).Unit;
        long size = side switch { "below" => T - unit, "at" => T, _ => T + unit };
        string path = Path.Combine(f.Root, "doc.json");
        File.WriteAllBytes(path, Encode(DocJson(), encoding, size));
        Assert.Equal(size, new FileInfo(path).Length);
        using var metrics = IoMetrics.Begin("QaRead");
        var doc = JsonFiles.Read<QaDoc>(path)!;
        Assert.Equal(Name, doc.Name);
        Assert.True(JsonElement.DeepEquals(DocData(), doc.Data), doc.Data.GetRawText());
        Assert.Equal("Hồ sơ", doc.Data.GetProperty("v").GetString());
        Assert.Equal([1, 2, 3], doc.Numbers);
        Assert.Equal("giá trị", doc.Map["khóa"]);
        // Only UTF-8 files at or above the threshold are parsed from the stream; UTF-16/32 (hand-edited) keep the text path.
        Assert.Equal(encoding.StartsWith("utf8", StringComparison.Ordinal) && size >= T ? 1 : 0, Counter(metrics, "Metadata.StreamReads"));
    }

    [Theory]
    [InlineData("{\"Name\":\"x\",\"Data\":{")]
    [InlineData("{\"Name\":\"x\"} trailing")]
    [InlineData("{\"Name\":\"x\"}{\"Name\":\"y\"}")]
    [InlineData("{\"Name\":tru}")]
    [InlineData("{\"Name\":\"x")]
    [InlineData("{\"Numbers\":\"one\"}")]
    [InlineData("{\"Name\":\"x\",}")]
    [InlineData("// comment\n{}")]
    [InlineData("")]
    public void DamagedJsonIsAJsonExceptionOnBothSidesOfTheThreshold(string json)
    {
        using var f = new Fixture();
        foreach (long size in new[] { Encoding.UTF8.GetByteCount(json) + 1, T + 1 })
        {
            string path = Path.Combine(f.Root, "damaged-" + size + ".json");
            File.WriteAllBytes(path, Encode(json, "utf8", size));
            var error = Record.Exception(() => JsonFiles.Read<QaDoc>(path));
            Assert.True(error is JsonException, $"{size} bytes: {error?.GetType().FullName ?? "no exception"}");
        }
    }

    [Fact]
    public void NullLiteralIsDefaultOnBothSidesOfTheThreshold()
    {
        using var f = new Fixture();
        foreach (long size in new[] { 4L, T + 3 })
        {
            string path = Path.Combine(f.Root, "null-" + size + ".json");
            File.WriteAllBytes(path, Encode("null", "utf8", size));
            Assert.Null(JsonFiles.Read<QaDoc>(path));
        }
    }

    /// <summary>A large file of zero bytes (a torn write on a non-journaled volume) is damage, not UTF-32: it must be rejected
    /// from the stream instead of being read whole into a string (the 2-byte "00 00" test sends it to File.ReadAllText).</summary>
    [Fact]
    public void ZeroFilledLargeFileIsRejectedWithoutAWholeFileString()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        string path = Path.Combine(workspace.DataRoot, "installed-manifest.json");
        File.WriteAllBytes(path, new byte[8 * 1024 * 1024]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        // A damaged manifest is the expected MetadataStoreCorrupt failure (with the JSON error inside), never a programming fault.
        var error = Assert.Throws<OperationException>(() => ManifestSession.Load(workspace));
        Assert.Equal("MetadataStoreCorrupt", error.Code); Assert.IsAssignableFrom<JsonException>(error.InnerException);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < new FileInfo(path).Length, $"allocated {allocated:N0} bytes to reject an {new FileInfo(path).Length:N0}-byte zero-filled file");
    }

    /// <summary>A stray non-UTF-8 byte (bit rot, or text saved in Windows-1258) gives the same result below and above the threshold,
    /// and never surfaces later as an InvalidOperationException from GetString()/ToString()/property names (a programming fault).</summary>
    [Theory]
    [InlineData("string")]
    [InlineData("element")]
    [InlineData("name")]
    public void InvalidUtf8ReadsTheSameOnBothSidesAndNeverFaultsLater(string where)
    {
        using var f = new Fixture();
        byte[] bad = [0x50, 0x68, 0xF2, 0x6E, 0x67]; // "Ph?ng": a Windows-1258 byte inside UTF-8 JSON
        var head = new MemoryStream();
        void W(string s) => head.Write(Encoding.UTF8.GetBytes(s));
        if (where == "string") { W("{\"Name\":\""); head.Write(bad); W("\",\"Data\":{},\"Numbers\":[1],\"Map\":{}}"); }
        else if (where == "element") { W("{\"Name\":\"x\",\"Data\":{\"v\":\""); head.Write(bad); W("\"},\"Numbers\":[1],\"Map\":{}}"); }
        else { W("{\"Name\":\"x\",\"Data\":{\""); head.Write(bad); W("\":1},\"Numbers\":[1],\"Map\":{}}"); }
        string Outcome(long size)
        {
            string path = Path.Combine(f.Root, "bad-" + size + ".json");
            File.WriteAllBytes(path, Pad(head.ToArray(), size));
            QaDoc? doc = null;
            var atRead = Record.Exception(() => doc = JsonFiles.Read<QaDoc>(path));
            if (atRead != null) { Assert.True(atRead is JsonException, atRead.ToString()); return "JsonException"; }
            var later = Record.Exception(() => Touch(doc!.Data));
            Assert.True(later == null, $"{size} bytes: read accepted the file, then using it threw {later}");
            return doc!.Name + " " + JsonSerializer.Serialize(doc.Data);
        }
        Assert.Equal(Outcome(head.Length), Outcome(T + 10));
    }
    private static void Touch(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) { _ = p.Name; Touch(p.Value); } break;
            case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) Touch(x); break;
            case JsonValueKind.String: _ = e.GetString(); break;
        }
    }

    // ---------------------------------------------------------------- Saved CLI plan (the one user-supplied file read by JsonFiles.Read)

    private static SavedPlan Plan(string root, int items) => new(1, DateTimeOffset.Parse("2026-12-01T00:00:00Z"), Fixture.Site, root, new string('a', 64),
        new ConnectionProfile("Kiểm thử", "tenant", "client", Guid.Parse("6f0f2a52-8a83-4d0a-9d4e-5c0f6f8f7a11")), new string('b', 64),
        [new PlanLibrary("list", "drive", "Docs")],
        Enumerable.Range(1, items).Select(i => new PlanItem($"Docs/Thư mục/Tệp {i}.bin", false, "list", "drive", "item-" + i, i.ToString(),
            "\"{0B8A}," + i + "\"", 3, "AAAAAAAAAAAAAAAAAAAAAAAAAAA=", null)).ToArray());

    [Theory]
    [InlineData("utf8", false)]
    [InlineData("utf8-bom", false)]
    [InlineData("utf16le", false)]
    [InlineData("utf16be", false)]
    [InlineData("utf8", true)]
    [InlineData("utf8-bom", true)]
    [InlineData("utf16le", true)]
    [InlineData("utf16be", true)]
    public void SavedPlanIsAcceptedInEveryEditorEncodingOnBothSidesOfTheThreshold(string encoding, bool large)
    {
        using var f = new Fixture();
        int count = large ? 5000 : 3;
        string path = Path.Combine(f.Root, "..", "plan.json");
        File.WriteAllBytes(path, Encode(JsonSerializer.Serialize(Plan(f.Root, count), Relaxed), encoding));
        Assert.Equal(large, new FileInfo(path).Length >= T);
        using var metrics = IoMetrics.Begin("QaPlan");
        var plan = SavedPlan.Read(path);
        Assert.Equal(count, plan.Items.Length);
        Assert.Equal("Docs/Thư mục/Tệp 1.bin", plan.Items[0].Path);
        Assert.Equal("Kiểm thử", plan.Profile.Name);
        Assert.Equal(large && encoding.StartsWith("utf8", StringComparison.Ordinal) ? 1 : 0, Counter(metrics, "Metadata.StreamReads"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DamagedSavedPlanIsInvalidPlanOnBothSidesOfTheThreshold(bool large)
    {
        using var f = new Fixture();
        string json = JsonSerializer.Serialize(Plan(f.Root, large ? 5000 : 3), Relaxed);
        string path = Path.Combine(f.Root, "..", "plan.json");
        File.WriteAllText(path, json[..(json.Length - 40)]); // cut short by a failed copy
        Assert.Equal(large, new FileInfo(path).Length >= T);
        var error = Assert.ThrowsAny<Exception>(() => SavedPlan.Read(path));
        Assert.Equal("InvalidPlan", Assert.IsType<CliInputException>(error).Code);
    }

    // ---------------------------------------------------------------- remote-snapshot.json header + compact large read-back

    private static MetadataSnapshot Meta(int i, JsonElement schema) => new(
        JsonSerializer.SerializeToElement(new { Revision = "R" + i, Title = "Bản vẽ " + i + " " + new string('x', 300), Tags = new object?[] { "ổ", null, 1.25 } }),
        JsonSerializer.SerializeToElement(new { Revision = "R" + i, Title = "Bản vẽ " + i }), schema, true, ObservedAt: DateTimeOffset.UnixEpoch.AddDays(i));
    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new[] { new { InternalName = "Revision", Title = "Revision", TypeAsString = "Text", Hidden = false, ReadOnlyField = false, FromBaseType = false } });
    private static JsonElement Basic(int i) => JsonSerializer.SerializeToElement(new { id = "item-" + i, createdBy = new { user = new { displayName = "Đặng Văn Ánh <x&y>" } }, size = i });

    [Fact]
    public async Task CompactAndIndentedSnapshotHeadersSkipTheRewriteAndALargeCompactSnapshotReadsBackEqual()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var files = Enumerable.Range(0, 2500).Select(i => Fixture.Remote($"Docs/Tệp {i}.pdf", [(byte)i], metadata: Meta(i, Schema)) with { Basic = Basic(i) }).ToArray();
        string fingerprint = "sha256-" + new string('c', 64);
        var inventory = new RemoteInventory(files, ["Docs"], []) { SnapshotFingerprint = fingerprint };
        var unchanged = inventory with { SnapshotChanged = false };
        string path = Path.Combine(workspace.DataRoot, "remote-snapshot.json");
        async Task<long> PublishAsync(RemoteInventory value)
        {
            using var metrics = IoMetrics.Begin("QaSnapshot");
            await RemoteSnapshot.PublishAsync(workspace, value, false, default);
            return Counter(metrics, "Remote.SnapshotWrites");
        }

        Assert.Equal(1, await PublishAsync(inventory));
        byte[] compact = File.ReadAllBytes(path);
        Assert.True(compact.Length > T, compact.Length.ToString());
        Assert.DoesNotContain((byte)'\n', compact);
        Assert.StartsWith("{\"SnapshotFingerprint\":\"" + fingerprint + "\",\"Files\":[", Encoding.UTF8.GetString(compact, 0, 200));
        Assert.Equal(0, await PublishAsync(unchanged));
        Assert.Equal(compact, File.ReadAllBytes(path));

        await JsonFiles.WriteAsync(path, inventory); // the indented form 1.4.1 wrote
        byte[] indented = File.ReadAllBytes(path);
        Assert.Contains((byte)'\n', indented);
        Assert.Equal(0, await PublishAsync(unchanged));
        Assert.Equal(indented, File.ReadAllBytes(path));

        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. compact]); // re-saved by an editor: not trusted, rebuilt
        Assert.Equal(1, await PublishAsync(unchanged));
        byte[] rebuilt = File.ReadAllBytes(path);
        Assert.StartsWith("{\"SnapshotFingerprint\":\"" + fingerprint + "\",\"Files\":[", Encoding.UTF8.GetString(rebuilt, 0, 200));
        Assert.Equal(0, await PublishAsync(unchanged));
        Assert.Equal(rebuilt, File.ReadAllBytes(path));

        using var read = IoMetrics.Begin("QaSnapshotRead");
        var back = JsonFiles.Read<RemoteInventory>(path)!;
        Assert.Equal(1, Counter(read, "Metadata.StreamReads"));
        Assert.Equal(fingerprint, back.SnapshotFingerprint);
        Assert.Equal(files.Length, back.Files.Count);
        for (int i = 0; i < files.Length; i++)
        {
            var (a, b) = (files[i], back.Files[i]);
            Assert.Equal((a.RelativePath, a.QuickXorHash, a.ETag, a.Metadata.ObservedAt), (b.RelativePath, b.QuickXorHash, b.ETag, b.Metadata.ObservedAt));
            Assert.True(JsonElement.DeepEquals(a.Basic, b.Basic) && JsonElement.DeepEquals(a.Metadata.Fields, b.Metadata.Fields) &&
                JsonElement.DeepEquals(a.Metadata.DisplayValues, b.Metadata.DisplayValues) && JsonElement.DeepEquals(a.Metadata.Columns, b.Metadata.Columns), a.RelativePath);
        }
    }

    // ---------------------------------------------------------------- remote-state: compact snapshots, incremental reads, damage

    private sealed class Tokens : ITokenProvider
    {
        public string? Account { get; init; }
        public string? CacheIdentity => Account;
        public Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false) => Task.FromResult("TEST-ONLY-TOKEN");
    }
    /// <summary>One library with <c>count</c> files and wide metadata, so the saved delta state is larger than the stream threshold.</summary>
    private sealed class BulkServer : HttpMessageHandler
    {
        private readonly int count;
        private readonly Dictionary<int, string> revisions = [];
        private readonly Dictionary<int, long> listChanges = [];
        private long version;
        public List<string> Requests { get; } = [];
        public BulkServer(int count) { this.count = count; for (int i = 1; i <= count; i++) revisions[i] = "A"; }
        public int MetadataCalls => Requests.Count(r => r.Contains("/_api/", StringComparison.Ordinal) && r.Contains("/items?", StringComparison.Ordinal));
        public void MetadataOnly(int id, string revision) { version++; revisions[id] = revision; listChanges[id] = version; }
        public static string FileName(int i) => $"Tệp {i:D5}.bin";
        private static object Item(int i) => new
        {
            id = "f" + i, name = FileName(i), size = 3, file = new { hashes = new { quickXorHash = Fixture.Remote("x", [1, 2, 3]).QuickXorHash } },
            parentReference = new { id = "root" }, sharepointIds = new { listItemId = i.ToString() }, eTag = "content-etag-" + i,
            createdDateTime = "2025-01-01T00:00:00Z", lastModifiedDateTime = "2026-01-01T00:00:00Z", webUrl = Fixture.Site + "/Docs/" + i,
            createdBy = new { user = new { displayName = "Đặng Văn Ánh" } }
        };
        private object Row(int i) => new
        {
            Id = i, Revision = revisions[i], Title = "Bản vẽ " + i + " " + new string('x', 200),
            FieldValuesAsText = new { Revision = revisions[i], Title = "Bản vẽ " + i }
        };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var uri = request.RequestUri!; string path = uri.AbsolutePath; string query = Uri.UnescapeDataString(uri.Query);
            lock (Requests) Requests.Add(uri.ToString());
            static Task<HttpResponseMessage> Json(object value) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") });
            if (path.Contains("/sites/contoso.sharepoint.com:", StringComparison.Ordinal)) return Json(new { id = "site" });
            if (path.EndsWith("/fields", StringComparison.Ordinal))
                return Json(new { value = new[] { new { Id = "Revision", InternalName = "Revision", EntityPropertyName = "Revision", Title = "Revision", TypeAsString = "Text", Hidden = false, ReadOnlyField = false, FromBaseType = false } } });
            if (path.Contains("/delta", StringComparison.Ordinal))
            {
                bool drive = path.Contains("/drives/", StringComparison.Ordinal);
                long since = query.Contains("cursor=", StringComparison.Ordinal) ? long.Parse(query[(query.IndexOf("cursor=", StringComparison.Ordinal) + 7)..].Split('&')[0]) : -1;
                object[] values = since >= 0
                    ? drive ? [] : listChanges.Where(c => c.Value > since).Select(c => (object)new { id = c.Key.ToString(), eTag = "list-" + c.Value }).ToArray()
                    : drive ? [new { id = "root", root = new { }, folder = new { } }, .. Enumerable.Range(1, count).Select(Item)]
                            : Enumerable.Range(1, count).Select(i => (object)new { id = i.ToString(), eTag = "list-0" }).ToArray();
                return Json(new Dictionary<string, object> { ["value"] = values, ["@odata.deltaLink"] = "https://graph.microsoft.com" + path + "?cursor=" + version });
            }
            if (path.EndsWith("/items", StringComparison.Ordinal))
            {
                IEnumerable<int> ids = revisions.Keys;
                if (query.Contains("$filter=", StringComparison.Ordinal))
                    ids = query[(query.IndexOf("$filter=", StringComparison.Ordinal) + 8)..].Split('&')[0].Split(" or ").Select(x => int.Parse(x.Replace("Id eq ", "", StringComparison.Ordinal)));
                return Json(new { value = ids.Order().Select(Row).ToArray() });
            }
            if (path.Contains("/lists(guid'", StringComparison.Ordinal) && path.EndsWith("')", StringComparison.Ordinal)) return Json(new { ItemCount = count });
            throw new InvalidOperationException("Unexpected test URL: " + uri);
        }
    }
    private static Task<RemoteInventory> InventoryAsync(SharePointReader reader, Workspace workspace) =>
        reader.GetInventoryAsync(Fixture.Site, [Fixture.Library], null, default, new InventoryReadOptions(workspace.DataRoot));
    /// <summary>The generation the saved cursor points at (the previous generation is kept next to it).</summary>
    private static string SnapshotPath(Workspace workspace)
    {
        string directory = Directory.GetDirectories(Path.Combine(workspace.DataRoot, "remote-state")).Single();
        using var cursor = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "cursor.json")));
        return Path.Combine(directory, "snapshots", cursor.RootElement.GetProperty("Generation").GetString() + ".json");
    }
    private static void Reindent(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true })) document.WriteTo(writer);
        File.WriteAllBytes(path, output.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeDeltaStateIsReusedIncrementallyWhetherCompactOrIndented(bool indented)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        using var server = new BulkServer(1500); var tokens = new Tokens { Account = "account-a" };
        using var reader = new SharePointReader(tokens, new HttpClient(server, false), new HttpClient());
        var first = await InventoryAsync(reader, workspace);
        Assert.Empty(first.Issues);
        string snapshot = SnapshotPath(workspace);
        byte[] saved = File.ReadAllBytes(snapshot);
        Assert.True(saved.Length > T, saved.Length.ToString());
        Assert.DoesNotContain((byte)'\n', saved);
        if (indented) Reindent(snapshot);
        int metadata = server.MetadataCalls;
        server.MetadataOnly(42, "B");
        RemoteInventory second;
        using (var metrics = IoMetrics.Begin("QaDelta"))
        {
            second = await InventoryAsync(reader, workspace);
            Assert.True(Counter(metrics, "Metadata.StreamReads") >= 1);
            Assert.Equal(0, Counter(metrics, "Remote.InvalidState"));
            Assert.Equal(0, Counter(metrics, "Remote.FullFallbacks"));
        }
        Assert.Empty(second.Issues);
        Assert.True(second.Reads!.Single().Incremental);
        Assert.Equal(metadata + 1, server.MetadataCalls);
        var before = first.Files.ToDictionary(x => x.ItemId);
        foreach (var file in second.Files)
        {
            var old = before[file.ItemId];
            Assert.Equal(old.RelativePath, file.RelativePath);
            Assert.Equal("Docs/" + BulkServer.FileName(int.Parse(file.ListItemId)), file.RelativePath);
            Assert.True(JsonElement.DeepEquals(old.Basic, file.Basic), file.RelativePath);
            Assert.Equal("Đặng Văn Ánh", file.Basic.GetProperty("createdBy").GetProperty("user").GetProperty("displayName").GetString());
            if (file.ListItemId == "42") Assert.Equal("B", file.Metadata.Fields.GetProperty("Revision").GetString());
            else Assert.True(JsonElement.DeepEquals(old.Metadata.Fields, file.Metadata.Fields) && JsonElement.DeepEquals(old.Metadata.DisplayValues, file.Metadata.DisplayValues), file.RelativePath);
        }
        // Unchanged third read: the compact generation written by the second read is reused as it is.
        string current = SnapshotPath(workspace); byte[] bytes = File.ReadAllBytes(current);
        var third = await InventoryAsync(reader, workspace);
        Assert.True(third.Reads!.Single().Incremental); Assert.False(third.SnapshotChanged);
        Assert.Equal(bytes, File.ReadAllBytes(SnapshotPath(workspace)));
    }

    /// <summary>One flipped bit inside an item name of a saved delta state (bit rot). Above the threshold this must read exactly as it
    /// does below it (and as 1.4.1 read it): the Compare completes. It must never end in an InvalidOperationException, which the
    /// error model treats as a programming fault (fatal dialog, CLI exit 1, tray agent exit) on every later Compare and logon check.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(1500)]
    public async Task DamagedDeltaStateNeverFaultsTheCompareOnEitherSideOfTheThreshold(int count)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        using var server = new BulkServer(count); var tokens = new Tokens { Account = "account-a" };
        using var reader = new SharePointReader(tokens, new HttpClient(server, false), new HttpClient());
        Assert.Empty((await InventoryAsync(reader, workspace)).Issues);
        string snapshot = SnapshotPath(workspace);
        byte[] bytes = File.ReadAllBytes(snapshot);
        Assert.Equal(count > 20, bytes.Length >= T);
        byte[] marker = Encoding.ASCII.GetBytes("\"name\":\"T\\u1EC7p 00012.bin\"");
        int at = bytes.AsSpan().IndexOf(marker);
        Assert.True(at >= 0, "marker not found");
        bytes[at + marker.Length - 7] |= 0x80; // '1' (0x31) becomes 0xB1: a stray UTF-8 continuation byte
        File.WriteAllBytes(snapshot, bytes);
        var again = await InventoryAsync(reader, workspace);
        Assert.Empty(again.Issues);
        Assert.Equal(count, again.Files.Count);
        var intact = Enumerable.Range(1, count).Where(i => i != 12).Select(i => "Docs/" + BulkServer.FileName(i)).ToHashSet();
        Assert.Equal(count - 1, again.Files.Count(x => intact.Contains(x.RelativePath)));
    }
    /// <summary>Related, outside the two findings: a stray high bit inside the fingerprint of remote-snapshot.json's header.</summary>
    [Fact]
    public async Task DamagedSnapshotFingerprintIsRewrittenNotAFault()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        string fingerprint = "sha256-" + new string('c', 64);
        var inventory = new RemoteInventory([Fixture.Remote("Docs/a.bin", [1])], ["Docs"], []) { SnapshotFingerprint = fingerprint };
        await RemoteSnapshot.PublishAsync(workspace, inventory, false, default);
        string path = Path.Combine(workspace.DataRoot, "remote-snapshot.json");
        byte[] bytes = File.ReadAllBytes(path);
        int at = bytes.AsSpan().IndexOf("sha256-"u8); Assert.True(at > 0);
        bytes[at + 10] |= 0x80; File.WriteAllBytes(path, bytes);
        var error = await Record.ExceptionAsync(() => RemoteSnapshot.PublishAsync(workspace, inventory with { SnapshotChanged = false }, false, default));
        Assert.True(error == null, error?.ToString());
        Assert.StartsWith("{\"SnapshotFingerprint\":\"" + fingerprint, Encoding.UTF8.GetString(File.ReadAllBytes(path), 0, 100));
    }
    /// <summary>Same damage seen through the Compare itself (DiffService.ScanAsync), on the large (stream) side of the threshold.</summary>
    [Fact]
    public async Task CompareCompletesAfterABitFlipInALargeDeltaState()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        using var server = new BulkServer(1500); var tokens = new Tokens { Account = "account-a" };
        using var reader = new SharePointReader(tokens, new HttpClient(server, false), new HttpClient());
        var service = new DiffService(reader);
        var first = await service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        Assert.Equal(1500, first.Entries.Count(e => e.Status == DiffStatus.MissingLocal));
        string snapshot = SnapshotPath(workspace);
        byte[] bytes = File.ReadAllBytes(snapshot);
        Assert.True(bytes.Length >= T);
        byte[] marker = Encoding.ASCII.GetBytes("\"name\":\"T\\u1EC7p 00042.bin\"");
        int at = bytes.AsSpan().IndexOf(marker); Assert.True(at >= 0);
        bytes[at + marker.Length - 7] |= 0x80;
        File.WriteAllBytes(snapshot, bytes);
        var error = await Record.ExceptionAsync(() => service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false));
        Assert.True(error == null, error?.ToString());
    }
    // ---------------------------------------------------------------- local-hash-cache.json

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LargeHashCacheIsStreamedAndStillServesSavedHashes(bool compact)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        Assert.True(NativeFileInfo.SupportsCache(f.Root)); // saved hashes exist only on a fixed NTFS volume (as HashCacheTests assumes)
        var real = await f.LocalAsync("Docs/Thư mục/thật.bin", RandomBytes(5000, 1));
        var first = LocalHashCache.Load(workspace);
        Assert.Equal(HashBasis.Fresh, (await first.ReadAsync(real.FullPath, false, default)).HashBasis);
        await first.SaveAsync(default);
        string path = Path.Combine(workspace.DataRoot, "local-hash-cache.json");
        Assert.DoesNotContain((byte)'\n', File.ReadAllBytes(path));
        var document = JsonFiles.Read<HashCacheDocument>(path)!;
        var entry = document.Entries.Values.Single();
        for (int i = 0; i < 2600; i++) { string relative = $"Docs/Tổng hợp/{i:D5}.bin"; document.Entries[SafePaths.Key(relative)] = entry with { RelativePath = relative }; }
        await JsonFiles.WriteAsync(path, document, default, compact);
        byte[] before = File.ReadAllBytes(path);
        Assert.True(before.Length > T, before.Length.ToString());
        using var metrics = IoMetrics.Begin("QaHashCache");
        var second = LocalHashCache.Load(workspace);
        Assert.Empty(second.Issues);
        Assert.Equal(1, Counter(metrics, "Metadata.StreamReads"));
        var again = await second.ReadAsync(real.FullPath, false, default);
        Assert.Equal((HashBasis.Saved, real.Hashes), (again.HashBasis, again.Hashes));
        await second.SaveAsync(default); // nothing changed: the large file is not rewritten
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // ---------------------------------------------------------------- metadata copies (SerializeToElement) through scan, apply and rescans

    private const string Title = "Bản vẽ <A&B> 'x' Đ – 𝄞";
    /// <summary>Serves what SharePoint really sends: unescaped UTF-8, HTML-sensitive characters, escapes and exponent numbers.</summary>
    private sealed class RawUtf8Handler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<(string Path, byte[] Body)> Bodies { get; } = [];
        private static readonly JsonSerializerOptions Raw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (response.Content.Headers.ContentType?.MediaType != "application/json") return response;
            var node = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
            string path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            static void Rest(JsonObject row)
            {
                row["Title"] = Title; row["Score"] = JsonNode.Parse("1.50E+3"); row["Tags"] = JsonNode.Parse("[\"ổ\",null,{\"k\":\"\\u00e9\\n\"}]");
                row["Escaped"] = "line\nnext\t\"q\" \\ /"; row["odata.etag"] = "\"1\""; row["Empty"] = null;
                row["FieldValuesAsText"]!.AsObject()["Title"] = Title;
            }
            static void Graph(JsonObject item) { if (item["file"] != null) item["createdBy"] = JsonNode.Parse("{\"user\":{\"displayName\":\"Đặng Văn Ánh <x&y>\"}}"); }
            if (path.EndsWith("/items", StringComparison.Ordinal)) foreach (var row in node["value"]!.AsArray()) Rest(row!.AsObject());
            else if (path.Contains("/items(", StringComparison.Ordinal)) Rest(node.AsObject());
            else if (path.EndsWith("/root/delta", StringComparison.Ordinal)) foreach (var item in node["value"]!.AsArray()) Graph(item!.AsObject());
            else if (path.StartsWith("/v1.0/drives/drive/", StringComparison.Ordinal)) Graph(node.AsObject());
            byte[] body = Encoding.UTF8.GetBytes(node.ToJsonString(Raw));
            lock (Bodies) Bodies.Add((path, body));
            var replaced = new HttpResponseMessage(response.StatusCode) { Content = new ByteArrayContent(body) };
            replaced.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            response.Dispose();
            return replaced;
        }
    }

    [Fact]
    public async Task MetadataCopiesEqualTheResponseThroughScanApplyAndANoOpRescanThatDoesNotRewriteTheManifest()
    {
        using var f = new Fixture(); var sp = new FakeSharePoint();
        byte[] big = RandomBytes(3 * 1024 * 1024 + 1, 7), medium = RandomBytes(70000, 8);
        sp.Put("big.bin", big); sp.Put("medium.bin", medium); sp.Put("one.bin", [7]);
        var raw = new RawUtf8Handler(sp.Api);
        using var reader = new SharePointReader(new Tokens(), new HttpClient(raw), new HttpClient(sp.Content));
        var library = Fixture.Library with { Id = "list", DriveId = "drive" };
        var service = new DiffService(reader);
        var scan = await service.ScanAsync(Fixture.Site, f.Root, [library], null, default);
        Assert.Equal(3, scan.Entries.Count(e => e.Status == DiffStatus.MissingLocal));

        // What 1.4.1 kept: Clone() of the page elements, compared semantically with the 1.5.0 copies.
        byte[] deltaBody, restBody;
        lock (raw.Bodies) { deltaBody = raw.Bodies.First(b => b.Path.EndsWith("/root/delta", StringComparison.Ordinal)).Body; restBody = raw.Bodies.First(b => b.Path.EndsWith("/items", StringComparison.Ordinal)).Body; }
        using var delta = JsonDocument.Parse(deltaBody); using var rest = JsonDocument.Parse(restBody);
        foreach (var entry in scan.Entries)
        {
            var remote = entry.Remote!;
            var item = delta.RootElement.GetProperty("value").EnumerateArray().Single(x => x.GetProperty("name").GetString() == remote.Name).Clone();
            var row = rest.RootElement.GetProperty("value").EnumerateArray().Single(x => x.GetProperty("Id").GetRawText() == remote.ListItemId).Clone();
            Assert.True(JsonElement.DeepEquals(item, remote.Basic), remote.Name);
            Assert.True(JsonElement.DeepEquals(row.GetProperty("FieldValuesAsText"), remote.Metadata.DisplayValues), remote.Name);
            var fields = row.EnumerateObject().Where(p => p.Name != "FieldValuesAsText" && !p.Name.StartsWith("odata.", StringComparison.Ordinal)).ToDictionary(p => p.Name, p => p.Value.Clone());
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(fields), remote.Metadata.Fields), remote.Name);
            AssertValues(remote);
        }

        var applied = await new SyncEngine(reader).ApplyAsync(scan, DiffService.SyncAll(scan.Entries), null, default);
        Assert.All(applied.Results, r => Assert.Equal("Verified", r.Status));
        Assert.Equal(big, File.ReadAllBytes(Path.Combine(f.Root, "Docs", "big.bin")));
        Assert.Equal(medium, File.ReadAllBytes(Path.Combine(f.Root, "Docs", "medium.bin")));
        var workspace = new Workspace(Fixture.Site, f.Root);
        Assert.DoesNotContain((byte)'\n', File.ReadAllBytes(Path.Combine(workspace.DataRoot, "installed-manifest.json")));
        var records = await ManifestStore.ReadAllAsync(workspace, default);
        foreach (var entry in scan.Entries)
        {
            var record = records[SafePaths.Key(entry.RelativePath)].Remote;
            Assert.True(JsonElement.DeepEquals(entry.Remote!.Basic, record.Basic) && JsonElement.DeepEquals(entry.Remote.Metadata.Fields, record.Metadata.Fields) &&
                JsonElement.DeepEquals(entry.Remote.Metadata.DisplayValues, record.Metadata.DisplayValues), entry.RelativePath);
            AssertValues(record);
        }

        var second = await service.ScanAsync(Fixture.Site, f.Root, [library], null, default, report: false);
        Assert.All(second.Entries, e => Assert.Equal(DiffStatus.Match, e.Status));
        // The apply recorded refreshed metadata (with ObservedAt); the first rescan records the scan's copy once, and from then on a
        // rescan of unchanged files must not rewrite the (potentially 300 MB) manifest.
        var third = await service.ScanAsync(Fixture.Site, f.Root, [library], null, default, report: false);
        Assert.Equal(0, third.Statistics!.Counters.GetValueOrDefault("Manifest.Checkpoints"));
    }
    private static void AssertValues(RemoteFile remote)
    {
        Assert.Equal(Title, remote.Metadata.Fields.GetProperty("Title").GetString());
        Assert.Equal("1.50E+3", remote.Metadata.Fields.GetProperty("Score").GetRawText());
        Assert.Equal("line\nnext\t\"q\" \\ /", remote.Metadata.Fields.GetProperty("Escaped").GetString());
        Assert.Equal("é\n", remote.Metadata.Fields.GetProperty("Tags")[2].GetProperty("k").GetString());
        Assert.Equal(JsonValueKind.Null, remote.Metadata.Fields.GetProperty("Empty").ValueKind);
        Assert.False(remote.Metadata.Fields.TryGetProperty("odata.etag", out _));
        Assert.Equal(Title, remote.Metadata.DisplayValues.GetProperty("Title").GetString());
        Assert.Equal("Đặng Văn Ánh <x&y>", remote.Basic.GetProperty("createdBy").GetProperty("user").GetProperty("displayName").GetString());
    }

    // ---------------------------------------------------------------- FileHashing.CopyHashAsync with the unbuffered output stream

    private sealed class RaggedStream(byte[] data, int start, int chunk, long stopAt = long.MaxValue, Exception? fault = null) : Stream
    {
        private long position = start;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Yield();
            if (position >= stopAt && fault != null) throw fault;
            int n = (int)Math.Min(Math.Min(buffer.Length, chunk), Math.Min(stopAt, data.Length) - position);
            if (n <= 0) return 0;
            data.AsSpan((int)position, n).CopyTo(buffer.Span); position += n; return n;
        }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1024 * 1024 - 1)]
    [InlineData(1024 * 1024)]
    [InlineData(1024 * 1024 + 1)]
    [InlineData(5 * 1024 * 1024 + 3)]
    public async Task UnbufferedCopyKeepsExactBytesAndHashesAroundTheChunkSize(int size)
    {
        using var f = new Fixture();
        byte[] data = RandomBytes(size, size);
        string source = Path.Combine(f.Root, "source.bin"); File.WriteAllBytes(source, data);
        var expected = Expected(data);
        string copy = Path.Combine(f.Root, "copy.bin");
        Assert.Equal(expected, await FileHashing.CopyHashAsync(source, copy, default));
        Assert.Equal(data, File.ReadAllBytes(copy));
        string verified = Path.Combine(f.Root, "verified.bin");
        Assert.Equal(expected, await FileHashing.CopyVerifiedAsync(source, verified, default));
        Assert.Equal(data, File.ReadAllBytes(verified));
        await using (var ragged = new RaggedStream(data, 0, 4093))
        {
            string fromStream = Path.Combine(f.Root, "stream.bin");
            Assert.Equal(expected, await FileHashing.CopyHashAsync(ragged, fromStream, default));
            Assert.Equal(data, File.ReadAllBytes(fromStream));
        }
        // SyncEngine reuses a local source into an existing, longer .partial with FileMode.Create: it must be truncated.
        string stale = Path.Combine(f.Root, "stale.partial"); File.WriteAllBytes(stale, RandomBytes(size + 2 * 1024 * 1024 + 7, 99));
        Assert.Equal(expected, await FileHashing.CopyHashAsync(source, stale, default, FileMode.Create));
        Assert.Equal(data, File.ReadAllBytes(stale));
        // CreateNew (cache → install temp, backups) never overwrites.
        await Assert.ThrowsAsync<IOException>(() => FileHashing.CopyHashAsync(source, copy, default));
        Assert.Equal(data, File.ReadAllBytes(copy));
    }

    // ---------------------------------------------------------------- DownloadWriter (64 KB buffer) and resume

    private static RecordingHandler Redirects() => new((req, n, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri($"https://download.example.test/url-{n}") } }));
    private static long From(HttpRequestMessage req) => req.Headers.Range?.Ranges.Single().From ?? 0;
    private static HttpResponseMessage Body(byte[] data, long from, Stream stream)
    {
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(stream) };
        if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, data.Length - 1, data.Length);
        return response;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    [InlineData(1024 * 1024 - 1)]
    [InlineData(1024 * 1024)]
    [InlineData(1024 * 1024 + 1)]
    [InlineData(3 * 1024 * 1024 + 5)]
    public async Task DownloadKeepsExactBytesAndHashesAroundEveryBufferBoundary(int size)
    {
        using var f = new Fixture();
        byte[] data = RandomBytes(size, size);
        var file = Fixture.Remote("Docs/x.bin", data);
        var content = new RecordingHandler((req, _, _) => Task.FromResult(Body(data, From(req), new RaggedStream(data, (int)From(req), 7919))));
        using var reader = new SharePointReader(new Tokens(), new HttpClient(Redirects()), new HttpClient(content));
        string partial = Path.Combine(f.Root, "x.partial");
        var result = await reader.DownloadAsync(file, partial, null, default);
        Assert.Equal((Expected(data), (long)size, 1), (result.Hashes, result.NetworkBytes, result.Attempts));
        Assert.Equal(data, File.ReadAllBytes(partial));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    [InlineData(1024 * 1024 + 1)]
    public async Task InterruptedDownloadResumesFromTheExactByteAcrossTheWriterBuffer(int cut)
    {
        using var f = new Fixture();
        byte[] data = RandomBytes(3 * 1024 * 1024 + 5, cut);
        var file = Fixture.Remote("Docs/x.bin", data);
        var reset = new IOException("connection reset (test)", new SocketException(10054));
        var content = new RecordingHandler((req, n, _) =>
            Task.FromResult(Body(data, From(req), new RaggedStream(data, (int)From(req), 7919, n == 1 ? cut : long.MaxValue, reset))));
        using var reader = new SharePointReader(new Tokens(), new HttpClient(Redirects()), new HttpClient(content)) { RetryDelay = TimeSpan.Zero };
        string partial = Path.Combine(f.Root, "x.partial");
        var result = await reader.DownloadAsync(file, partial, null, default);
        Assert.Equal((2, (long)cut), (result.Attempts, From(content.Requests[1])));
        Assert.Equal((Expected(data), (long)data.Length), (result.Hashes, result.NetworkBytes));
        Assert.Equal(data, File.ReadAllBytes(partial));
    }

    [Theory]
    [InlineData(65537)]
    [InlineData(1024 * 1024 + 1)]
    public async Task FailedDownloadLeavesEveryReceivedByteForTheNextSession(int cut)
    {
        using var f = new Fixture();
        byte[] data = RandomBytes(3 * 1024 * 1024 + 5, cut);
        var file = Fixture.Remote("Docs/x.bin", data);
        string partial = Path.Combine(f.Root, "x.partial");
        var reset = new IOException("connection reset (test)", new SocketException(10054));
        var failing = new RecordingHandler((req, _, _) => Task.FromResult(Body(data, From(req), new RaggedStream(data, (int)From(req), 7919, cut, reset))));
        using (var reader = new SharePointReader(new Tokens(), new HttpClient(Redirects()), new HttpClient(failing)) { ResumeAttempts = 1 })
            Assert.Equal("DownloadInterrupted", (await Assert.ThrowsAsync<OperationException>(() => reader.DownloadAsync(file, partial, null, default))).Code);
        Assert.Equal(data[..cut], File.ReadAllBytes(partial)); // the writer's buffer was flushed when it was disposed
        Assert.True(File.Exists(partial + ".json"));
        var healthy = new RecordingHandler((req, _, _) => Task.FromResult(Body(data, From(req), new RaggedStream(data, (int)From(req), 7919))));
        using var next = new SharePointReader(new Tokens(), new HttpClient(Redirects()), new HttpClient(healthy));
        var result = await next.DownloadAsync(file, partial, null, default);
        Assert.Equal(cut, From(Assert.Single(healthy.Requests)));
        Assert.Equal((Expected(data), (long)(data.Length - cut)), (result.Hashes, result.NetworkBytes));
        Assert.Equal(data, File.ReadAllBytes(partial));
    }

    // ---------------------------------------------------------------- committed/ and intents/ larger than the threshold

    [Fact]
    public async Task LargeCompactJournalAndIntentAreStreamedReplayedAndReported()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var local = await f.LocalAsync("Docs/b.bin", [9]);
        var wide = new MetadataSnapshot(JsonSerializer.SerializeToElement(Enumerable.Range(0, 3000).ToDictionary(i => "Trường" + i, i => "Giá trị " + i + " " + new string('x', 400))),
            JsonSerializer.SerializeToElement(new { Revision = "B" }), Schema, true, ObservedAt: DateTimeOffset.UnixEpoch);
        var remote = Fixture.Remote("Docs/a.bin", [1], metadata: wide) with { Basic = Basic(1) };
        var hashes = new FileHashes(1, remote.QuickXorHash!, new string('A', 64));
        string run = workspace.CreateRun();
        string journal = Path.Combine(run, "committed", JsonFiles.StableId(remote.RelativePath) + ".json");
        await JsonFiles.WriteAsync(journal, new CommitJournal(1, new InstalledRecord(remote.RelativePath, hashes.Sha256, remote.QuickXorHash, remote.ETag, DateTimeOffset.UnixEpoch, remote, "Downloaded"),
            hashes, new TransferResult(remote.RelativePath, "Verified", null, null, hashes.Sha256, remote.QuickXorHash, 1)), default, compact: true);
        string intent = Path.Combine(run, "intents", JsonFiles.StableId("Docs/b.bin") + ".json");
        await JsonFiles.WriteAsync(intent, new CommitIntent("Docs/b.bin", null, local.Hashes.Sha256, new string('B', 64), Fixture.Remote("Docs/b.bin", [2], metadata: wide)), default, compact: true);
        foreach (string path in new[] { journal, intent }) { byte[] bytes = File.ReadAllBytes(path); Assert.True(bytes.Length > T); Assert.DoesNotContain((byte)'\n', bytes); }
        using (var metrics = IoMetrics.Begin("QaRecover"))
        {
            await using (var session = await ManifestSession.OpenAsync(workspace, default))
            {
                var record = (await session.ReadAsync("Docs/a.bin", default))!;
                Assert.True(JsonElement.DeepEquals(remote.Metadata.Fields, record.Remote.Metadata.Fields));
                Assert.True(JsonElement.DeepEquals(remote.Basic, record.Remote.Basic));
                Assert.Equal("InterruptedCommit", Assert.Single(session.RecoveryIssues).Code);
            }
            Assert.True(Counter(metrics, "Metadata.StreamReads") >= 2);
            Assert.Equal(1, Counter(metrics, "Manifest.ReplayedCommits"));
        }
        Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(local.FullPath));
        var manifest = JsonFiles.Read<ManifestEnvelope>(Path.Combine(workspace.DataRoot, "installed-manifest.json"))!;
        Assert.Equal((2, 1L), (manifest.FormatVersion, manifest.LastSequence));
        Assert.Equal("Giá trị 2999 " + new string('x', 400), manifest.Records![SafePaths.Key("Docs/a.bin")].Remote.Metadata.Fields.GetProperty("Trường2999").GetString());
    }
}
