using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

public sealed class ManifestOptimizationTests
{
    private sealed class RecordingStream : Stream
    {
        public long Total { get; private set; }
        public int Writes { get; private set; }
        public long Largest { get; private set; }
        public override void Write(byte[] buffer, int offset, int count) => Record(count);
        public override void Write(ReadOnlySpan<byte> buffer) => Record(buffer.Length);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { Record(buffer.Length); return ValueTask.CompletedTask; }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) { Record(count); return Task.CompletedTask; }
        private void Record(int count) { if (count == 0) return; Writes++; Total += count; Largest = Math.Max(Largest, count); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => Total; public override long Position { get => Total; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
    private static ManifestRecords LargeRecords(int count)
    {
        var values = JsonSerializer.SerializeToElement(Enumerable.Range(0, 40).ToDictionary(i => "Field" + i, i => "Value " + i + " " + new string('x', 90)));
        var schema = JsonSerializer.SerializeToElement(new[] { new { InternalName = "Field0", Title = "Field 0", TypeAsString = "Text", Hidden = false, ReadOnlyField = false, FromBaseType = false } });
        var records = new ManifestRecords();
        for (int i = 0; i < count; i++)
        {
            var remote = Fixture.Remote("Docs/File " + i + ".pdf", [(byte)i], metadata: new(values, values, schema, true, ObservedAt: DateTimeOffset.UnixEpoch));
            records[SafePaths.Key(remote.RelativePath)] = new(remote.RelativePath, new string('A', 64), remote.QuickXorHash, remote.ETag, DateTimeOffset.UnixEpoch, remote, "Downloaded");
        }
        return records;
    }
    /// <summary>A checkpoint must stream: version 1.4.1 built the whole ~300 MB manifest in one pooled buffer before writing a byte.</summary>
    [Fact]
    public async Task CheckpointStreamsTheManifestInsteadOfBuildingItInMemory()
    {
        var stream = new RecordingStream();
        await JsonSerializer.SerializeAsync(stream, new ManifestEnvelope(2, 7, LargeRecords(2000)), JsonFiles.MachineOptions);
        Assert.True(stream.Total > 8_000_000, "manifest too small for the test: " + stream.Total);
        Assert.True(stream.Writes > 50 && stream.Largest <= 1024 * 1024, $"not streamed: {stream.Writes} writes, largest {stream.Largest} of {stream.Total} bytes");
    }
    /// <summary>A large manifest is parsed from the file stream (no whole-file string), including the indented form 1.4.1 wrote.</summary>
    [Fact]
    public async Task LargeIndentedManifestIsStreamedAndReadBack()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var records = LargeRecords(1500);
        string path = Path.Combine(workspace.DataRoot, "installed-manifest.json");
        await JsonFiles.WriteAsync(path, new ManifestEnvelope(2, 42, records)); // indented, as 1.4.1 wrote it
        long length = new FileInfo(path).Length;
        Assert.True(length > JsonFiles.StreamReadThreshold);
        using var metrics = IoMetrics.Begin("ManifestLoad"); using var scope = SchemaStorage.Begin(workspace);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var (loaded, sequence, legacy) = ManifestSession.Load(workspace);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal((records.Count, 42L, false), (loaded.Count, sequence, legacy));
        var sample = SafePaths.Key("Docs/File 777.pdf");
        Assert.True(JsonElement.DeepEquals(records[sample].Remote.Metadata.Fields, loaded[sample].Remote.Metadata.Fields));
        Assert.Equal(records[sample].Sha256, loaded[sample].Sha256);
        Assert.Equal(1, metrics.Snapshot().Counters["Metadata.StreamReads"]);
        // Reading the text first cost about 2x the file as a string, 2x again for its builder and 3x for transcoding.
        Assert.True(allocated < 3 * length, $"allocated {allocated:N0} bytes to load a {length:N0}-byte manifest");
    }
    [Fact]
    public async Task SharedSchemaIsReadOnlyOnceAcrossManyJournalOrBackupRecordsInOneOperation()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); var remote = Fixture.Remote("Docs/a", [1]);
        string record = Path.Combine(workspace.DataRoot, "sample-record.json");
        await JsonFiles.WriteAsync(record, new InstalledRecord(remote.RelativePath, "sha", remote.QuickXorHash, remote.ETag, DateTimeOffset.Now, remote));
        using var metrics = IoMetrics.Begin("SchemaReads"); using var schemas = SchemaStorage.Begin(workspace);
        for (int i = 0; i < 100; i++) Assert.NotNull(JsonFiles.Read<InstalledRecord>(record));
        Assert.Equal(101, metrics.Snapshot().Counters["Metadata.Reads"]);
    }
    [Fact]
    public async Task ApplyLoadsManifestOnceAndCheckpointsInBatchesWithOneSharedSchema()
    {
        using var f = new Fixture(); var remote = new FakeRemote();
        var files = Enumerable.Range(0, 120).Select(i => Fixture.Remote("Docs/" + i, [(byte)i])).ToArray();
        foreach (var file in files) remote.Add(file, [(byte)int.Parse(file.Name)]);
        var entries = files.Select(file => new DiffEntry { RelativePath = file.RelativePath, Remote = file, Status = DiffStatus.MissingLocal }).ToArray();
        var result = await new SyncEngine(remote).ApplyAsync(Fixture.Scan(f.Root, entries), Fixture.Plan(entries.Select(e => new WorkItem(e, false)).ToArray()), null, default);
        Assert.All(result.Results, r => Assert.Equal("Verified", r.Status));
        var workspace = new Workspace(Fixture.Site, f.Root);
        var io = JsonFiles.Read<IoStatistics>(Path.Combine(result.RunDirectory, "io.json"))!;
        Assert.Equal(1, io.Counters["Manifest.Loads"]);
        // Durability comes from the committed/ journals; the whole manifest is rewritten once at the end, not every 50 commits.
        Assert.Equal(1, io.Counters["Manifest.Checkpoints"]);
        Assert.Single(Directory.GetFiles(Path.Combine(workspace.DataRoot, "schemas"), "*.json"));
        var records = await ManifestStore.ReadAllAsync(workspace, default);
        Assert.Equal(120, records.Count);
        Assert.All(records.Values, r => Assert.Equal("B", r.Remote.Metadata.Fields.GetProperty("Revision").GetString()));
        string manifestText = File.ReadAllText(Path.Combine(workspace.DataRoot, "installed-manifest.json"));
        Assert.StartsWith("{\"FormatVersion\":2,\"LastSequence\":", manifestText); Assert.DoesNotContain("TypeAsString", manifestText);
        Assert.DoesNotContain("\n", manifestText); // machine file: written compactly
    }

    [Fact]
    public async Task ReplaysEveryUnmergedRunInSequenceAndDoesNotReplayOlderJournalOverCheckpoint()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var old = Fixture.Remote("Docs/a", [1]); var latest = old with { ETag = "latest" };
        var h = new FileHashes(1, old.QuickXorHash!, "SHA");
        async Task Journal(string run, long sequence, RemoteFile remote)
        {
            var record = new InstalledRecord(remote.RelativePath, h.Sha256, remote.QuickXorHash, remote.ETag, DateTimeOffset.Now, remote);
            await JsonFiles.WriteAsync(Path.Combine(run, "committed", JsonFiles.StableId(remote.RelativePath) + ".json"),
                new CommitJournal(sequence, record, h, new(remote.RelativePath, "Verified", null, null, h.Sha256, remote.QuickXorHash, 0)));
        }
        await Journal(Path.Combine(workspace.DataRoot, "runs", "z-earlier"), 1, old);
        await Journal(Path.Combine(workspace.DataRoot, "runs", "a-later"), 2, latest);
        await using (var session = await ManifestSession.OpenAsync(workspace, default))
            Assert.Equal("latest", (await session.ReadAsync(old.RelativePath, default))!.ETag);
        await using (var session = await ManifestSession.OpenAsync(workspace, default))
            Assert.Equal("latest", (await session.ReadAsync(old.RelativePath, default))!.ETag);
        Assert.Equal(2, JsonFiles.Read<ManifestEnvelope>(Path.Combine(workspace.DataRoot, "installed-manifest.json"))!.LastSequence);
    }

    [Fact]
    public async Task LegacyManifestIsPreservedByteForByteAndTypedMetadataStillRoundTrips()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var remote = Fixture.Remote("Docs/a", [1]);
        var record = new InstalledRecord("Docs/a", "sha", remote.QuickXorHash, remote.ETag, DateTimeOffset.Now, remote);
        string path = Path.Combine(workspace.DataRoot, "installed-manifest.json");
        // A true v1 file has an inline schema, serialized outside the workspace context.
        byte[] original = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, InstalledRecord> { [SafePaths.Key(record.Path)] = record }, JsonFiles.Options);
        await File.WriteAllBytesAsync(path, original);
        await using (await ManifestSession.OpenAsync(workspace, default)) { }
        Assert.Equal(original, await File.ReadAllBytesAsync(path + ".v1.backup"));
        var installed = (await ManifestStore.ReadAllAsync(workspace, default)).Values.Single();
        Assert.Equal(JsonValueKind.Array, installed.Remote.Metadata.Fields.GetProperty("PeopleId").ValueKind);
        Assert.Equal("term", installed.Remote.Metadata.Fields.GetProperty("Taxonomy").GetProperty("TermGuid").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCorruptSharedSchemaFailsClosedInsteadOfDroppingMetadata(bool corrupt)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var remote = Fixture.Remote("Docs/a", [1]);
        await ManifestStore.SaveAsync(workspace, remote, new(1, remote.QuickXorHash!, "sha"), default);
        string schema = Directory.GetFiles(Path.Combine(workspace.DataRoot, "schemas")).Single();
        if (corrupt) await File.WriteAllTextAsync(schema, "{broken"); else File.Delete(schema);
        var error = await Assert.ThrowsAsync<OperationException>(() => ManifestStore.ReadAllAsync(workspace, default));
        Assert.Equal("MetadataStoreCorrupt", error.Code);
    }
    [Fact]
    public async Task InterruptedIntentOnlyObservesAndNeverRestoresOverUserEdits()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var local = await f.LocalAsync("Docs/a", [9]); var remote = Fixture.Remote("Docs/a", [1]);
        string run = workspace.CreateRun();
        await JsonFiles.WriteAsync(Path.Combine(run, "intents", JsonFiles.StableId(local.RelativePath) + ".json"),
            new CommitIntent(local.RelativePath, null, "old", "new", remote));
        await using (var session = await ManifestSession.OpenAsync(workspace, default))
            Assert.Equal("InterruptedCommit", Assert.Single(session.RecoveryIssues).Code);
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(local.FullPath));
        Assert.True(File.Exists(Path.Combine(run, "recovery-reviewed.json")));
    }
}
