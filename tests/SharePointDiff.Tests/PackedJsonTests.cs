using System.Text;
using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>The per-file SharePoint JSON is kept in memory as UTF-8 text. These tests pin what must not change: the values, the comparisons and every byte on disk.</summary>
public sealed class PackedJsonTests
{
    /// <summary>What the 1.5.0 Core wrote for <see cref="Record"/> with JsonFiles.MachineOptions (captured from commit ccd9783).</summary>
    private const string Written150 = """{"Path":"Docs/T\u1EC7p.pdf","Sha256":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","SharePointHash":"hash","ETag":"\u0022etag\u0022","ObservedAt":"2026-01-02T03:04:05+07:00","Remote":{"SiteUrl":"https://contoso.sharepoint.com/sites/review","LibraryId":"list","DriveId":"drive","ItemId":"item","ListItemId":"7","RelativePath":"Docs/T\u1EC7p.pdf","Name":"T\u1EC7p.pdf","Size":3,"QuickXorHash":"hash","ETag":"\u0022etag\u0022","Created":"2026-01-02T03:04:05+07:00","Modified":"2026-01-02T03:04:05+07:00","WebUrl":"https://x/1","Basic":{"name":"\u0110\u1EB7ng \u003Cx\u0026y\u003E / \u00E9","n":1.50E+3},"Metadata":{"Fields":{"Revision":"B","Tags":[null,{}]},"DisplayValues":{},"Columns":[],"Complete":true,"Error":null,"ObservedAt":"2026-01-02T03:04:05+07:00"}},"Source":"Downloaded"}""";
    private static readonly DateTimeOffset Time = DateTimeOffset.Parse("2026-01-02T03:04:05+07:00");
    private static JsonElement E(string json) { using var document = JsonDocument.Parse(json); return document.RootElement.Clone(); }
    // Spaces, line breaks and escapes that no writer of ours produces, as in a hand-edited or indented file.
    private static InstalledRecord Record() => new("Docs/Tệp.pdf", new string('A', 64), "hash", "\"etag\"", Time,
        new("https://contoso.sharepoint.com/sites/review", "list", "drive", "item", "7", "Docs/Tệp.pdf", "Tệp.pdf", 3, "hash", "\"etag\"", Time, Time, "https://x/1",
            E("{ \"name\" : \"Đặng <x&y> \\/ \\u00e9\",\n \"n\" : 1.50E+3 }"), new(E("{ \"Revision\" : \"B\", \"Tags\" : [ null, { } ] }"), E("{}"), E("[]"), true, null, Time)), "Downloaded");

    [Theory]
    [InlineData("""{"a":"Đề án","b":[1,null,{"c":1.50E+3}]}""", "{ \"a\" : \"\\u0110\\u1ec1 án\",\r\n \"b\" : [ 1, null, { \"c\" : 1500 } ] }", """{"a":"Đề án","b":[1,null,{"c":1501}]}""")]
    [InlineData("""{"a":1,"b":2}""", """{"b":2,"a":1}""", """{"a":1}""")]
    [InlineData("null", " null ", "{}")]
    [InlineData("\"x\"", "\"\\u0078\"", "\"X\"")]
    public void PackedValuesReadBackAndMatchByContent(string json, string otherForm, string different)
    {
        JsonElement value = E(json), same = E(otherForm), other = E(different);
        var packed = new PackedJson(value, other);
        Assert.Equal(value.GetRawText(), packed.First.GetRawText()); Assert.Equal(other.GetRawText(), packed.Second.GetRawText());
        Assert.True(JsonElement.DeepEquals(value, packed.First));
        Assert.True(packed.Matches(new(value, other)));
        Assert.True(packed.Matches(new(same, other))); Assert.True(new PackedJson(same, other).Matches(packed));
        Assert.False(packed.Matches(new(other, other))); Assert.False(packed.Matches(new(value, value)));
        Assert.False(packed.Matches(new(value))); Assert.False(new PackedJson(value).Matches(packed));
        // The boundary between the two values counts, not only the joined text.
        Assert.False(new PackedJson(E("1"), E("23")).Matches(new(E("12"), E("3")))); Assert.NotEqual(new PackedJson(E("1"), E("23")), new PackedJson(E("12"), E("3")));
    }
    [Fact]
    public void AnUndefinedElementStaysUndefinedAndIsNeverWritten()
    {
        var file = Record().Remote with { Basic = default, Metadata = new(default, default, default, false) };
        Assert.Equal((JsonValueKind.Undefined, JsonValueKind.Undefined, JsonValueKind.Undefined), (file.Basic.ValueKind, file.Metadata.Fields.ValueKind, file.Metadata.DisplayValues.ValueKind));
        Assert.True(default(PackedJson).Matches(new(default, default)));
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(file.Metadata, JsonFiles.MachineOptions));
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(file with { Metadata = Record().Remote.Metadata }, JsonFiles.MachineOptions));
        var half = file.Metadata with { DisplayValues = E("{\"a\":1}") };
        Assert.Equal(JsonValueKind.Undefined, half.Fields.ValueKind);
        half = half with { Fields = E("[2]") };
        Assert.Equal(("[2]", "{\"a\":1}"), (half.Fields.GetRawText(), half.DisplayValues.GetRawText()));
    }
    /// <summary>Property order, escaping and indentation: a file written now is the file 1.5.0 wrote.</summary>
    [Fact]
    public void RecordJsonIsByteIdenticalToVersion150()
    {
        Assert.Equal(Written150, JsonSerializer.Serialize(Record(), JsonFiles.MachineOptions));
        // The same text, indented; only a date's plus sign is escaped when it is written as a string.
        Assert.Equal(JsonSerializer.Serialize(E(Written150), JsonFiles.Options).Replace("\\u002B", "+"), JsonSerializer.Serialize(Record(), JsonFiles.Options));
        foreach (string text in new[] { Written150, JsonSerializer.Serialize(Record(), JsonFiles.Options) })
            Assert.Equal(Written150, JsonSerializer.Serialize(JsonSerializer.Deserialize<InstalledRecord>(text, JsonFiles.Options), JsonFiles.MachineOptions));
    }
    [Fact]
    public async Task ManifestWrittenBy150IsRewrittenByteIdentical()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        string schema = SchemaStorage.Hash(E("[]")), path = Path.Combine(workspace.DataRoot, "installed-manifest.json");
        await File.WriteAllTextAsync(Path.Combine(workspace.DataRoot, "schemas", schema + ".json"), "[]");
        string record = Written150.Replace("\"Columns\":[]", "\"Columns\":{\"SchemaRef\":\"" + schema + "\"}");
        string key = JsonSerializer.Serialize(SafePaths.Key("Docs/Tệp.pdf"));
        byte[] original = Encoding.UTF8.GetBytes("{\"FormatVersion\":2,\"LastSequence\":5,\"Records\":{" + key + ":" + record + ",\"DOCS/B\":" + record + "}}");
        await File.WriteAllBytesAsync(path, original);
        using var metrics = IoMetrics.Begin("Rewrite");
        await using (var session = await ManifestSession.OpenAsync(workspace, default))
            await session.PutAsync((await session.ReadAsync("Docs/Tệp.pdf", default))!, default); // the same record: only makes a checkpoint due
        Assert.Equal(1, metrics.Snapshot().Counters["Manifest.Checkpoints"]);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }
    /// <summary>A 1.4.1 manifest is indented, so its text differs from a fresh scan: unchanged records must still count as unchanged.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IndentedManifestGivesTheSameObserveDecisions(bool compact)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        string path = Path.Combine(workspace.DataRoot, "installed-manifest.json");
        static RemoteFile File1(string name, string revision) => Fixture.Remote("Docs/" + name, [1]) with
        {
            ItemId = name, ListItemId = "1", Basic = JsonSerializer.SerializeToElement(new { id = name, by = new { user = "Đặng Văn Ánh <x&y>" } }),
            Metadata = new(JsonSerializer.SerializeToElement(new { Revision = revision, Tags = new object?[] { "ổ", null, 1.25 } }), JsonSerializer.SerializeToElement(new { Revision = "B" }), E("[]"), true, ObservedAt: Time)
        };
        var files = new[] { "a", "b", "c" }.Select(n => File1(n, "B")).ToArray();
        var records = new ManifestRecords(files.ToDictionary(x => SafePaths.Key(x.RelativePath), x => new InstalledRecord(x.RelativePath, "SHA", x.QuickXorHash, x.ETag, Time, x, "Downloaded")));
        await JsonFiles.WriteAsync(path, new ManifestEnvelope(2, 1, records), default, compact);
        byte[] before = await File.ReadAllBytesAsync(path);
        async Task<long> ObserveAsync(params RemoteFile[] scanned)
        {
            using var metrics = IoMetrics.Begin("Observe");
            await using (var session = await ManifestSession.OpenAsync(workspace, default))
                await session.ObserveMatchesAsync(scanned.Select(x => new DiffEntry { RelativePath = x.RelativePath, Status = DiffStatus.Match, Remote = x, Local = new(x.RelativePath, "", new(1, x.QuickXorHash!, "SHA"), default) }), default);
            return metrics.Snapshot().Counters.GetValueOrDefault("Manifest.Checkpoints");
        }
        Assert.Equal(0, await ObserveAsync([.. files.Select(x => File1(x.Name, "B"))]));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(1, await ObserveAsync(File1("a", "B"), File1("b", "C"), File1("c", "B")));
        var after = await ManifestStore.ReadAllAsync(workspace, default);
        Assert.Equal(["Docs/b"], after.Values.Where(r => r.ObservedAt != Time).Select(r => r.Path));
        Assert.Equal(("C", "Downloaded"), (after[SafePaths.Key("Docs/b")].Remote.Metadata.Fields.GetProperty("Revision").GetString(), after[SafePaths.Key("Docs/b")].Source));
    }
    [Fact]
    public async Task ReportsHoldTheSameValues()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); var source = Record().Remote;
        var schema = E("""[{"InternalName":"Revision","Title":"Bản","TypeAsString":"Text"},{"InternalName":"Tags","Title":"Thẻ","TypeAsString":"MultiChoice"}]""");
        var file = source with { Metadata = source.Metadata with { Columns = schema, DisplayValues = E("""{"Revision":"B shown"}""") } };
        var entry = new DiffEntry { RelativePath = file.RelativePath, Remote = file, Status = DiffStatus.MissingLocal };
        string run = await ReportWriter.WriteScanAsync(workspace, Fixture.Scan(f.Root, entry), default);
        await JsonFiles.WriteAsync(Path.Combine(run, "plan.json"), DiffService.Plan([entry], new HashSet<string> { SafePaths.Key(file.RelativePath) }, OverwriteMode.KeepLocal));
        foreach (var remote in new[] { E(File.ReadAllText(Path.Combine(run, "scan.json"))).GetProperty("Entries")[0].GetProperty("Remote"), E(File.ReadAllText(Path.Combine(run, "plan.json"))).GetProperty("Items")[0].GetProperty("Entry").GetProperty("Remote") })
        {
            Assert.True(JsonElement.DeepEquals(file.Basic, remote.GetProperty("Basic")));
            Assert.True(JsonElement.DeepEquals(file.Metadata.Fields, remote.GetProperty("Metadata").GetProperty("Fields")));
            Assert.True(JsonElement.DeepEquals(file.Metadata.DisplayValues, remote.GetProperty("Metadata").GetProperty("DisplayValues")));
        }
        string[] csv = await File.ReadAllLinesAsync(Path.Combine(run, "metadata.csv"));
        Assert.Equal("\"Docs/Tệp.pdf\",\"Revision\",\"Bản\",\"Text\",\"\"\"B\"\"\",\"B shown\",\"True\"", csv[1]);
        Assert.Equal("\"Docs/Tệp.pdf\",\"Tags\",\"Thẻ\",\"MultiChoice\",\"[ null, { } ]\",\"\",\"True\"", csv[2]);
    }
    [Fact]
    public void RemoteFileEqualityIsByContent()
    {
        var columns = E("[]"); RemoteFile Make(string basic, string fields) => Record().Remote with { Basic = E(basic), Metadata = new(E(fields), E("{}"), columns, true) };
        Assert.Equal(Make("{\"a\":1}", "{}"), Make("{\"a\":1}", "{}")); Assert.Equal(Make("{\"a\":1}", "{}").GetHashCode(), Make("{\"a\":1}", "{}").GetHashCode());
        Assert.NotEqual(Make("{\"a\":1}", "{}"), Make("{\"a\":2}", "{}")); Assert.NotEqual(Make("{\"a\":1}", "{}"), Make("{\"a\":1}", "[]"));
    }
}
