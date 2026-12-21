using System.Text;
using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>Helpers for the manifest durability tests (1.5.0: throttled checkpoints, streamed manifest I/O).</summary>
internal static class ManifestFixtures
{
    public static string ManifestPath(Workspace w) => Path.Combine(w.DataRoot, "installed-manifest.json");
    public static RemoteFile Remote(string path, int i, string etag = "etag-1") => Fixture.Remote(path, BitConverter.GetBytes(i), etag: etag);
    public static FileHashes Hashes(RemoteFile r) => new(r.Size, r.QuickXorHash!, "SHA-" + SafePaths.Key(r.RelativePath) + "-" + r.ETag);
    public static InstalledRecord Record(RemoteFile r, string? sha = null) => new(r.RelativePath, sha ?? Hashes(r).Sha256, r.QuickXorHash, r.ETag, DateTimeOffset.UnixEpoch, r, "Downloaded");
    public static Task CommitAsync(ManifestSession s, string run, RemoteFile r)
    {
        var h = Hashes(r);
        return s.RecordCommitAsync(run, r, h, new(r.RelativePath, "Verified", null, null, h.Sha256, r.QuickXorHash, 0), "Downloaded");
    }
    public static string JournalPath(string run, string relative) => Path.Combine(run, "committed", JsonFiles.StableId(relative) + ".json");
    /// <summary>About 9.5 KB per record, so 200 records exceed <see cref="JsonFiles.StreamReadThreshold"/>.</summary>
    public static ManifestRecords Large(int count, string folder = "Docs")
    {
        var values = JsonSerializer.SerializeToElement(Enumerable.Range(0, 40).ToDictionary(i => "Field" + i, i => "Value " + i + " " + new string('x', 90)));
        var schema = JsonSerializer.SerializeToElement(new[] { new { InternalName = "Field0", Title = "Field 0", TypeAsString = "Text", Hidden = false, ReadOnlyField = false, FromBaseType = false } });
        var records = new ManifestRecords();
        for (int i = 0; i < count; i++)
        {
            var remote = Fixture.Remote(folder + "/File " + i + ".pdf", [(byte)i], metadata: new(values, values, schema, true, ObservedAt: DateTimeOffset.UnixEpoch));
            records[SafePaths.Key(remote.RelativePath)] = Record(remote);
        }
        return records;
    }
    /// <summary>The v2 file as 1.5.0 writes it: compact, columns as SchemaRef into schemas/.</summary>
    public static async Task<byte[]> WriteV2Async(Workspace w, ManifestRecords records, long sequence = 7, int version = 2)
    {
        await JsonFiles.WriteAsync(ManifestPath(w), new ManifestEnvelope(version, sequence, records), default, compact: true);
        return await File.ReadAllBytesAsync(ManifestPath(w));
    }
    public static ManifestEnvelope? Envelope(Workspace w) => JsonFiles.Read<ManifestEnvelope>(ManifestPath(w));
    public static async Task<T> EventuallyAsync<T>(Func<Task<T?>> read, TimeSpan timeout) where T : class
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            if (await read() is { } value) return value;
            if (DateTime.UtcNow > until) throw new TimeoutException("condition not reached in " + timeout);
            await Task.Delay(200);
        }
    }
    /// <summary>A cache entry (bin + stamp) whose stamp names the fixture library.</summary>
    public static async Task<string> CacheEntryAsync(Workspace w, RemoteFile r)
    {
        string bin = w.CachePath(r);
        await File.WriteAllBytesAsync(bin, [1, 2, 3]);
        await File.WriteAllTextAsync(bin + ".verified.json", "{\"LibraryId\":\"list\"}");
        return bin;
    }
}

public sealed class ManifestDurabilityTests
{
    // ---------------- Checkpoint throttling and crash durability ----------------

    /// <summary>1.5.0 rewrites the manifest at most once a minute: a process that dies between checkpoints must lose nothing,
    /// and the next reservation must never reuse a sequence of the replayed journals (even without commit-sequence.json).</summary>
    [Fact]
    public async Task CrashBetweenCheckpointsLosesNoCommitAndTheNextReservationSkipsReplayedSequences()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        string path = ManifestFixtures.ManifestPath(w), run = w.CreateRun();
        var files = Enumerable.Range(0, 5).Select(i => ManifestFixtures.Remote("Docs/f" + i, i)).ToArray();
        byte[] beforeLastCheckpoint;
        await using (var s = await ManifestSession.OpenAsync(w, default))
        {
            await s.ReserveAsync(run, files.Length, default);
            foreach (var file in files.Take(3)) await ManifestFixtures.CommitAsync(s, run, file);
            await s.FlushAsync();
            foreach (var file in files.Skip(3)) await ManifestFixtures.CommitAsync(s, run, file);
            // The interval has not elapsed: the file still holds the first checkpoint only.
            beforeLastCheckpoint = await File.ReadAllBytesAsync(path);
        }
        Assert.Equal(5, ManifestFixtures.Envelope(w)!.LastSequence);

        // The process died before its final checkpoint, and the counter file is gone as well.
        await File.WriteAllBytesAsync(path, beforeLastCheckpoint);
        var crashed = ManifestFixtures.Envelope(w)!;
        Assert.Equal((3L, 3), (crashed.LastSequence, crashed.Records!.Count));
        File.Delete(Path.Combine(w.DataRoot, "commit-sequence.json"));
        using (var metrics = IoMetrics.Begin("QaReplay"))
        await using (var s = await ManifestSession.OpenAsync(w, default))
        {
            Assert.Equal(2, metrics.Snapshot().Counters["Manifest.ReplayedCommits"]);
            Assert.Empty(s.RecoveryIssues);
            foreach (var file in files) Assert.Equal(ManifestFixtures.Hashes(file).Sha256, (await s.ReadAsync(file.RelativePath, default))!.Sha256);
            string next = w.CreateRun();
            await s.ReserveAsync(next, 3, default);
            Assert.Equal(6, JsonFiles.Read<JournalRange>(Path.Combine(next, "journal-range.json"))!.First);
        }
        var merged = ManifestFixtures.Envelope(w)!;
        Assert.Equal((5L, 5), (merged.LastSequence, merged.Records!.Count));
    }

    [Fact]
    public async Task DisposeWritesTheFinalCheckpointWithoutAnExplicitFlush()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var file = ManifestFixtures.Remote("Docs/a", 1);
        await using (var s = await ManifestSession.OpenAsync(w, default))
        {
            await s.ReserveAsync(run, 1, default);
            await ManifestFixtures.CommitAsync(s, run, file);
            Assert.False(File.Exists(ManifestFixtures.ManifestPath(w))); // throttled: no checkpoint per commit any more
        }
        var envelope = ManifestFixtures.Envelope(w)!;
        Assert.Equal((2, 1L), (envelope.FormatVersion, envelope.LastSequence));
        Assert.Equal(ManifestFixtures.Hashes(file).Sha256, envelope.Records![SafePaths.Key(file.RelativePath)].Sha256);
        Assert.True(File.Exists(ManifestFixtures.JournalPath(run, file.RelativePath)));
    }

    /// <summary>The digest a scan hands to Classify must include journals replayed after a crash before the first checkpoint
    /// (with 1.5.0 a run shorter than a minute never writes the manifest until it ends).</summary>
    [Fact]
    public async Task ScanAfterACrashBeforeTheFirstCheckpointClassifiesWithTheReplayedJournals()
    {
        using var f = new Fixture(); var remote = new FakeRemote();
        var a = Fixture.Remote("Docs/a", [1, 1]); var b = Fixture.Remote("Docs/b", [2, 2]);
        remote.Add(a, [1, 1]); remote.Add(b, [2, 2]);
        var entries = new[] { a, b }.Select(x => new DiffEntry { RelativePath = x.RelativePath, Remote = x, Status = DiffStatus.MissingLocal }).ToArray();
        var applied = await new SyncEngine(remote).ApplyAsync(Fixture.Scan(f.Root, entries), Fixture.Plan(entries.Select(e => new WorkItem(e, false)).ToArray()), null, default);
        Assert.All(applied.Results, r => Assert.Equal("Verified", r.Status));
        var w = new Workspace(Fixture.Site, f.Root);
        File.Delete(ManifestFixtures.ManifestPath(w)); // only the committed/ journals survived

        remote.Add(Fixture.Remote("Docs/a", [3, 3, 3], etag: "etag-2"), [3, 3, 3]);
        remote.Add(Fixture.Remote("Docs/b", [4, 4, 4], etag: "etag-2"), [4, 4, 4]);
        await File.WriteAllBytesAsync(Path.Combine(f.Root, "Docs", "b"), [9]);
        var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default);
        var provenance = DiffService.Classify(scan.Entries, scan.Installed!);
        Assert.Equal(Provenance.Pristine, provenance[SafePaths.Key("Docs/a")]);
        Assert.Equal(Provenance.Conflict, provenance[SafePaths.Key("Docs/b")]);
        Assert.Equal(2, ManifestFixtures.Envelope(w)!.LastSequence);
    }

    /// <summary>A Compare that finds nothing new must not rewrite the (possibly 300 MB) manifest, neither in the scan nor at dispose.</summary>
    [Fact]
    public async Task CompareWithoutChangesNeverRewritesTheManifest()
    {
        using var f = new Fixture(); var remote = new FakeRemote();
        var files = Enumerable.Range(0, 3).Select(i => Fixture.Remote("Docs/n" + i, [(byte)i, 1])).ToArray();
        foreach (var file in files) remote.Add(file, [(byte)int.Parse(file.Name[1..]), 1]);
        var entries = files.Select(x => new DiffEntry { RelativePath = x.RelativePath, Remote = x, Status = DiffStatus.MissingLocal }).ToArray();
        await new SyncEngine(remote).ApplyAsync(Fixture.Scan(f.Root, entries), Fixture.Plan(entries.Select(e => new WorkItem(e, false)).ToArray()), null, default);
        var w = new Workspace(Fixture.Site, f.Root); string path = ManifestFixtures.ManifestPath(w);
        byte[] bytes = await File.ReadAllBytesAsync(path); var written = File.GetLastWriteTimeUtc(path);
        for (int i = 0; i < 2; i++)
        {
            var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default);
            Assert.All(scan.Entries, e => Assert.Equal(DiffStatus.Match, e.Status));
            Assert.Equal(3, scan.Installed!.Count);
            Assert.False(scan.Statistics!.Counters.ContainsKey("Manifest.Checkpoints"));
        }
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task DuplicateSequencesInUnmergedJournalsFailClosedAndLeaveTheManifestAlone()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] manifest = await ManifestFixtures.WriteV2Async(w, new ManifestRecords(), sequence: 4);
        foreach (var (run, file) in new[] { ("run-a", ManifestFixtures.Remote("Docs/a", 1)), ("run-b", ManifestFixtures.Remote("Docs/b", 2)) })
        {
            var h = ManifestFixtures.Hashes(file);
            await JsonFiles.WriteAsync(ManifestFixtures.JournalPath(Path.Combine(w.DataRoot, "runs", run), file.RelativePath),
                new CommitJournal(5, ManifestFixtures.Record(file), h, new(file.RelativePath, "Verified", null, null, h.Sha256, file.QuickXorHash, 0)), default, compact: true);
        }
        var error = await Assert.ThrowsAsync<OperationException>(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", error.Code);
        Assert.Equal(manifest, await File.ReadAllBytesAsync(ManifestFixtures.ManifestPath(w)));
    }

    // ---------------- Concurrency ----------------

    [Fact]
    public async Task DigestAndSnapshotStayConsistentWhileTwoWorkersCommit()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var files = Enumerable.Range(0, 120).Select(i => ManifestFixtures.Remote("Docs/c" + i, i)).ToArray();
        var expected = files.ToDictionary(x => SafePaths.Key(x.RelativePath), x => ManifestFixtures.Hashes(x).Sha256);
        await using var s = await ManifestSession.OpenAsync(w, default);
        await s.ReserveAsync(run, files.Length, default);
        bool done = false; var counts = new List<int>();
        var reader = Task.Run(async () =>
        {
            while (!Volatile.Read(ref done))
            {
                var digest = await s.DigestAsync(default);
                var snapshot = await s.SnapshotAsync(default);
                Assert.True(digest.Count <= snapshot.Count);
                foreach (var (key, value) in digest) { Assert.Equal(expected[key], value.Sha256); Assert.Equal(expected[key], snapshot[key].Sha256); }
                counts.Add(digest.Count);
            }
        });
        await Task.WhenAll(files.Chunk(60).Select(chunk => Task.Run(async () => { foreach (var file in chunk) await ManifestFixtures.CommitAsync(s, run, file); })));
        Volatile.Write(ref done, true); await reader;
        Assert.True(counts.Zip(counts.Skip(1)).All(p => p.First <= p.Second), "digest went backwards");
        var final = await s.DigestAsync(default);
        Assert.Equal(expected.Count, final.Count);
        Assert.All(expected, p => Assert.Equal(p.Value, final[p.Key].Sha256));
    }

    // ---------------- 1.5.0 manifest reading (text path below 1 MiB, stream path above) ----------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyV1ManifestAboveTheStreamThresholdIsReadBackedUpAndUpgraded(bool sharedSchema)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string path = ManifestFixtures.ManifestPath(w);
        var records = ManifestFixtures.Large(200);
        var v1 = new Dictionary<string, InstalledRecord>(records, StringComparer.Ordinal);
        if (sharedSchema) await JsonFiles.WriteAsync(path, v1); // v1 records with SchemaRef columns (written inside the data root)
        else await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(v1, JsonFiles.Options)); // true v1: inline columns
        byte[] original = await File.ReadAllBytesAsync(path);
        Assert.True(original.Length >= JsonFiles.StreamReadThreshold);
        Assert.Equal(sharedSchema, Encoding.UTF8.GetString(original).Contains("SchemaRef"));
        using (var metrics = IoMetrics.Begin("QaLegacyLoad"))
        {
            var (loaded, sequence, legacy) = ManifestSession.Load(w);
            Assert.Equal((true, 0L, records.Count), (legacy, sequence, loaded.Count));
            Assert.Equal(StringComparer.Ordinal, loaded.Comparer);
            Assert.Equal(2, metrics.Snapshot().Counters["Metadata.StreamReads"]); // envelope probe + legacy dictionary
            string key = SafePaths.Key("Docs/File 123.pdf");
            Assert.True(JsonElement.DeepEquals(records[key].Remote.Metadata.Fields, loaded[key].Remote.Metadata.Fields));
            Assert.True(JsonElement.DeepEquals(records[key].Remote.Metadata.Columns, loaded[key].Remote.Metadata.Columns));
        }
        await using (await ManifestSession.OpenAsync(w, default)) { }
        Assert.Equal(original, await File.ReadAllBytesAsync(path + ".v1.backup"));
        var upgraded = ManifestFixtures.Envelope(w)!;
        Assert.Equal((2, records.Count), (upgraded.FormatVersion, upgraded.Records!.Count));
        Assert.False(ManifestSession.Load(w).Legacy);
        await using (await ManifestSession.OpenAsync(w, default)) { }
        Assert.Equal(original, await File.ReadAllBytesAsync(path + ".v1.backup"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public async Task FutureFormatVersionIsMetadataStoreCorruptOnBothReadPathsAndIsNeverRewritten(int count)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] bytes = await ManifestFixtures.WriteV2Async(w, ManifestFixtures.Large(count), version: 3);
        Assert.Equal(count > 1, bytes.Length >= JsonFiles.StreamReadThreshold);
        Assert.Equal("MetadataStoreCorrupt", Assert.Throws<OperationException>(() => ManifestSession.Load(w)).Code);
        Assert.Equal("MetadataStoreCorrupt", (await Assert.ThrowsAsync<OperationException>(() => ManifestSession.OpenAsync(w, default))).Code);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(ManifestFixtures.ManifestPath(w)));
        Assert.False(File.Exists(ManifestFixtures.ManifestPath(w) + ".v1.backup"));
    }

    /// <summary>Text path (below 1 MiB) and stream path (above) must fail the same way on a damaged manifest, and never overwrite it.</summary>
    [Fact]
    public async Task DamagedManifestFailsTheSameWayOnBothReadPathsAndIsLeftUntouched()
    {
        var failures = new List<(string Case, Type Type, string? Code)>();
        foreach (var (name, count, damage) in new (string, int, Func<byte[], byte[]>)[]
        {
            ("small-truncated", 1, b => b[..(b.Length / 2)]), ("large-truncated", 200, b => b[..(b.Length / 2)]),
            ("large-garbage-tail", 200, b => [.. b, (byte)'x']), ("empty", 1, _ => []), ("whitespace", 1, _ => "  \r\n"u8.ToArray()),
        })
        {
            using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
            byte[] damaged = damage(await ManifestFixtures.WriteV2Async(w, ManifestFixtures.Large(count)));
            await File.WriteAllBytesAsync(ManifestFixtures.ManifestPath(w), damaged);
            var error = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
            Assert.NotNull(error);
            failures.Add((name, error!.GetType(), (error as OperationException)?.Code));
            Assert.Equal(damaged, await File.ReadAllBytesAsync(ManifestFixtures.ManifestPath(w)));
            Assert.False(File.Exists(ManifestFixtures.ManifestPath(w) + ".v1.backup"));
        }
        Assert.Single(failures.Select(x => (x.Type, x.Code)).Distinct());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public async Task ManifestWithAUtf8BomIsReadOnBothPaths(int count)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        var records = ManifestFixtures.Large(count);
        byte[] bytes = await ManifestFixtures.WriteV2Async(w, records, sequence: 11);
        await File.WriteAllBytesAsync(ManifestFixtures.ManifestPath(w), [0xEF, 0xBB, 0xBF, .. bytes]);
        var (loaded, sequence, legacy) = ManifestSession.Load(w);
        Assert.Equal((records.Count, 11L, false), (loaded.Count, sequence, legacy));
        await using var s = await ManifestSession.OpenAsync(w, default);
        Assert.NotNull(await s.ReadAsync("Docs/File 0.pdf", default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedSchemaProblemInAStreamedManifestIsMetadataStoreCorrupt(bool corrupt)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] bytes = await ManifestFixtures.WriteV2Async(w, ManifestFixtures.Large(200));
        Assert.True(bytes.Length >= JsonFiles.StreamReadThreshold);
        string schema = Assert.Single(Directory.GetFiles(Path.Combine(w.DataRoot, "schemas")));
        if (corrupt) await File.WriteAllTextAsync(schema, "[{\"InternalName\":\"Other\"}]"); else File.Delete(schema);
        Assert.Equal("MetadataStoreCorrupt", Assert.Throws<OperationException>(() => ManifestSession.Load(w)).Code);
        Assert.Equal("MetadataStoreCorrupt", (await Assert.ThrowsAsync<OperationException>(() => ManifestSession.OpenAsync(w, default))).Code);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(ManifestFixtures.ManifestPath(w)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadedRecordsKeepOrdinalKeysSoCaseVariantsStayDistinct(bool large)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        var records = large ? ManifestFixtures.Large(200) : new ManifestRecords();
        records["DOCS/CASE.TXT"] = ManifestFixtures.Record(Fixture.Remote("Docs/Case.txt", [1]), "SHA-UPPER");
        records["DOCS/case.txt"] = ManifestFixtures.Record(Fixture.Remote("Docs/case.txt", [2]), "SHA-LOWER");
        await ManifestFixtures.WriteV2Async(w, records);
        var (loaded, _, _) = ManifestSession.Load(w);
        Assert.Equal(StringComparer.Ordinal, loaded.Comparer);
        Assert.Equal(records.Count, loaded.Count);
        Assert.Equal(("SHA-UPPER", "SHA-LOWER"), (loaded["DOCS/CASE.TXT"].Sha256, loaded["DOCS/case.txt"].Sha256));
        Assert.False(loaded.ContainsKey("docs/case.txt"));
        await using var s = await ManifestSession.OpenAsync(w, default);
        Assert.Equal("SHA-UPPER", (await s.ReadAsync("docs/CASE.txt", default))!.Sha256); // SafePaths.Key folds case
        Assert.Equal(records.Count, (await s.DigestAsync(default)).Count);
    }

    // ---------------- Retention: CacheCandidates now calls ManifestSession.Load ----------------

    [Theory]
    [InlineData("v1-large")]
    [InlineData("v2-large")]
    [InlineData("v2-small")]
    public async Task RetentionFallbackReadsEveryManifestShapeAndKeepsCacheItReferences(string shape)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        var records = ManifestFixtures.Large(shape.EndsWith("large") ? 200 : 1);
        var referenced = records.Values.First().Remote;
        if (shape.StartsWith("v1")) await JsonFiles.WriteAsync(ManifestFixtures.ManifestPath(w), new Dictionary<string, InstalledRecord>(records));
        else await ManifestFixtures.WriteV2Async(w, records);
        string kept = await ManifestFixtures.CacheEntryAsync(w, referenced);
        string superseded = await ManifestFixtures.CacheEntryAsync(w, Fixture.Remote("Docs/gone.bin", [7, 7]));
        var scan = Fixture.Scan(f.Root) with { Libraries = [Fixture.Library] };
        var pruned = await Retention.PruneAsync(w, w.CreateRun(), scan);
        Assert.Null(pruned.CacheSkippedReason);
        Assert.True(File.Exists(kept) && File.Exists(kept + ".verified.json"));
        Assert.False(File.Exists(superseded));
        Assert.Contains(pruned.Deleted, d => d.Path == superseded);
    }

    [Theory]
    [InlineData("future")]
    [InlineData("future-large")]
    [InlineData("truncated")]
    [InlineData("truncated-large")]
    [InlineData("missing-schema")]
    public async Task RetentionKeepsEveryCacheEntryWhenTheManifestCannotBeRead(string damage)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        int count = damage.EndsWith("large") ? 200 : 1;
        byte[] bytes = await ManifestFixtures.WriteV2Async(w, ManifestFixtures.Large(count), version: damage.StartsWith("future") ? 3 : 2);
        if (damage.StartsWith("truncated")) await File.WriteAllBytesAsync(ManifestFixtures.ManifestPath(w), bytes[..(bytes.Length / 2)]);
        if (damage == "missing-schema") foreach (string schema in Directory.GetFiles(Path.Combine(w.DataRoot, "schemas"))) File.Delete(schema);
        string cache = await ManifestFixtures.CacheEntryAsync(w, Fixture.Remote("Docs/gone.bin", [7, 7]));
        var scan = Fixture.Scan(f.Root) with { Libraries = [Fixture.Library] };
        var pruned = await Retention.PruneAsync(w, w.CreateRun(), scan);
        Assert.Equal("manifest unreadable", pruned.CacheSkippedReason);
        Assert.True(File.Exists(cache) && File.Exists(cache + ".verified.json"));
        Assert.Empty(pruned.Deleted);
    }

    // ---------------- LibraryMappingHistory slim hints ----------------

    [Theory]
    [InlineData("v1-small")]
    [InlineData("v1-large")]
    [InlineData("v2-small")]
    [InlineData("v2-large")]
    [InlineData("v2-indented")]
    [InlineData("v2-bom")]
    [InlineData("v2-missing-schema")]
    public async Task PreviousFolderIsFoundInEveryManifestShape(string shape)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string path = ManifestFixtures.ManifestPath(w);
        var records = ManifestFixtures.Large(shape.EndsWith("large") ? 200 : 1, folder: "Old");
        if (shape.StartsWith("v1")) await JsonFiles.WriteAsync(path, new Dictionary<string, InstalledRecord>(records));
        else if (shape == "v2-indented") await JsonFiles.WriteAsync(path, new ManifestEnvelope(2, 3, records)); // as 1.4.1 wrote it
        else await ManifestFixtures.WriteV2Async(w, records);
        if (shape == "v2-bom") await File.WriteAllBytesAsync(path, [0xEF, 0xBB, 0xBF, .. await File.ReadAllBytesAsync(path)]);
        if (shape == "v2-missing-schema") foreach (string schema in Directory.GetFiles(Path.Combine(w.DataRoot, "schemas"))) File.Delete(schema);
        if (shape.EndsWith("large")) Assert.True(new FileInfo(path).Length >= JsonFiles.StreamReadThreshold);
        var connection = await new DiffService(new FakeRemote()).ConnectWithWarningsAsync(Fixture.Site, f.Root, default);
        var warning = Assert.Single(connection.Warnings);
        Assert.Equal(("list", "Docs", "Old"), (warning.LibraryId, warning.CurrentFolder, Assert.Single(warning.PreviousFolders)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ManifestOfAnotherSiteALooseFileOrAFutureFormatGivesNoPreviousFolder(int version)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        var records = new ManifestRecords();
        var other = Fixture.Remote("Elsewhere/a.pdf", [1]) with { SiteUrl = "https://contoso.sharepoint.com/sites/other" };
        var loose = Fixture.Remote("root.pdf", [2]);
        var future = Fixture.Remote("Old/b.pdf", [3]);
        records[SafePaths.Key(other.RelativePath)] = ManifestFixtures.Record(other);
        records[SafePaths.Key(loose.RelativePath)] = ManifestFixtures.Record(loose);
        if (version > 2) records[SafePaths.Key(future.RelativePath)] = ManifestFixtures.Record(future); // an unknown format is never used as a hint
        await ManifestFixtures.WriteV2Async(w, records, version: version);
        var connection = await new DiffService(new FakeRemote()).ConnectWithWarningsAsync(Fixture.Site, f.Root, default);
        Assert.Empty(connection.Warnings);
    }

    // ---------------- Findings (expected to fail on the 1.5.0 working tree) ----------------

    /// <summary>FINDING: a damaged installed-manifest.json (or committed/ journal) escapes as JsonException, which the App and CLI
    /// treat as a programming fault (fatal dialog, exit 1), while a damaged schema is MetadataStoreCorrupt (exit 5). Same in 1.4.1.</summary>
    [Theory]
    [InlineData("truncated-small")]
    [InlineData("truncated-large")]
    [InlineData("empty")]
    [InlineData("future-format-with-another-shape")]
    public async Task FindingDamagedManifestIsAnExpectedMetadataStoreCorruptFailure(string damage)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] bytes = await ManifestFixtures.WriteV2Async(w, ManifestFixtures.Large(damage.EndsWith("large") ? 200 : 1));
        await File.WriteAllBytesAsync(ManifestFixtures.ManifestPath(w), damage switch
        {
            "empty" => [],
            "future-format-with-another-shape" => "{\"FormatVersion\":3,\"LastSequence\":1,\"Records\":[{\"Key\":\"DOCS/A\"}]}"u8.ToArray(),
            _ => bytes[..(bytes.Length / 2)],
        });
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
        var scan = await Record.ExceptionAsync(() => new DiffService(new FakeRemote()).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(scan).Code);
    }

    [Fact]
    public async Task FindingDamagedCommitJournalIsAnExpectedMetadataStoreCorruptFailure()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        await using (var s = await ManifestSession.OpenAsync(w, default)) { await s.ReserveAsync(run, 1, default); await ManifestFixtures.CommitAsync(s, run, ManifestFixtures.Remote("Docs/a", 1)); }
        File.Delete(ManifestFixtures.ManifestPath(w)); // crash before the first checkpoint
        string journal = ManifestFixtures.JournalPath(run, "Docs/a");
        byte[] bytes = await File.ReadAllBytesAsync(journal);
        await File.WriteAllBytesAsync(journal, bytes[..(bytes.Length / 2)]);
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
    }
}

[CollectionDefinition(nameof(ManifestTimerCollection), DisableParallelization = true)]
public sealed class ManifestTimerCollection { }

/// <summary>These tests change <see cref="ManifestSession.CheckpointInterval"/> and wait for the 5 s checkpoint timer.</summary>
[Collection(nameof(ManifestTimerCollection))]
public sealed class ManifestTimerTests
{
    private static async Task WithIntervalAsync(TimeSpan interval, Func<Task> body)
    {
        var saved = ManifestSession.CheckpointInterval;
        ManifestSession.CheckpointInterval = interval;
        try { await body(); } finally { ManifestSession.CheckpointInterval = saved; }
    }

    [Fact]
    public Task TimerCheckpointsOnlyAfterTheIntervalWhileTheSessionIsOpen() => WithIntervalAsync(TimeSpan.FromHours(1), async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        await using var s = await ManifestSession.OpenAsync(w, default);
        await s.ReserveAsync(run, 1, default);
        await ManifestFixtures.CommitAsync(s, run, ManifestFixtures.Remote("Docs/a", 1));
        await Task.Delay(TimeSpan.FromSeconds(6.5)); // at least one 5 s tick
        Assert.False(File.Exists(ManifestFixtures.ManifestPath(w)), "checkpointed before the interval");
        ManifestSession.CheckpointInterval = TimeSpan.Zero;
        // Only File.Exists while the timer may write: a reader without FileShare.Delete would make its rename fail.
        await ManifestFixtures.EventuallyAsync(() => Task.FromResult(File.Exists(ManifestFixtures.ManifestPath(w)) ? "" : null), TimeSpan.FromSeconds(12));
        var envelope = ManifestFixtures.Envelope(w)!;
        Assert.Equal((1L, 1), (envelope.LastSequence, envelope.Records!.Count));
    });

    [Fact]
    public Task TimerCheckpointsAfterCheckpointCommitsChangesBeforeTheInterval() => WithIntervalAsync(TimeSpan.FromHours(1), async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        var records = Enumerable.Range(0, ManifestSession.CheckpointCommits).Select(i => ManifestFixtures.Record(ManifestFixtures.Remote("Docs/p" + i, i))).ToArray();
        await using var s = await ManifestSession.OpenAsync(w, default);
        foreach (var record in records[..^1]) await s.PutAsync(record, default);
        await Task.Delay(TimeSpan.FromSeconds(6.5));
        Assert.False(File.Exists(ManifestFixtures.ManifestPath(w)), "checkpointed below the commit threshold");
        await s.PutAsync(records[^1], default);
        await ManifestFixtures.EventuallyAsync(() => Task.FromResult(File.Exists(ManifestFixtures.ManifestPath(w)) ? "" : null), TimeSpan.FromSeconds(12));
        Assert.Equal(ManifestSession.CheckpointCommits, ManifestFixtures.Envelope(w)!.Records!.Count);
    });

    /// <summary>A failed timer checkpoint surfaces as ManifestWriteFailed on the next call and at dispose (or is attached to the
    /// primary failure); every journaled commit is still recovered by the next open.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TimerCheckpointFailureSurfacesOnTheNextCallAndJournalsStayRecoverable(bool primary) => WithIntervalAsync(TimeSpan.Zero, async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var a = ManifestFixtures.Remote("Docs/a", 1); var b = ManifestFixtures.Remote("Docs/b", 2);
        var s = await ManifestSession.OpenAsync(w, default);
        await s.ReserveAsync(run, 3, default);
        await ManifestFixtures.CommitAsync(s, run, a);
        await s.FlushAsync();
        var primaryFailure = new InvalidOperationException("primary");
        using (new FileStream(ManifestFixtures.ManifestPath(w), FileMode.Open, FileAccess.Read, FileShare.Read)) // no FileShare.Delete: the atomic replace fails
        {
            await ManifestFixtures.CommitAsync(s, run, b);
            var failure = await ManifestFixtures.EventuallyAsync(async () =>
            {
                try { await s.ReadAsync(a.RelativePath, default); return null; }
                catch (OperationException ex) { return ex; }
            }, TimeSpan.FromSeconds(12));
            Assert.Equal("ManifestWriteFailed", failure.Code);
            Assert.Equal("ManifestWriteFailed", (await Assert.ThrowsAsync<OperationException>(() => s.FlushAsync())).Code);
            if (primary) s.PrimaryFailure = primaryFailure;
            var disposed = await Record.ExceptionAsync(async () => await s.DisposeAsync());
            if (primary)
            {
                Assert.Null(disposed);
                Assert.Contains("ManifestWriteFailed", (string)primaryFailure.Data["ManifestCheckpointFailure"]!);
            }
            else Assert.Equal("ManifestWriteFailed", Assert.IsType<OperationException>(disposed).Code);
        }
        Assert.Equal(1, ManifestFixtures.Envelope(w)!.LastSequence);
        await using (var reopened = await ManifestSession.OpenAsync(w, default))
        {
            Assert.NotNull(await reopened.ReadAsync(b.RelativePath, default));
            Assert.Empty(reopened.RecoveryIssues);
        }
        Assert.Equal(2, ManifestFixtures.Envelope(w)!.LastSequence);
    });

    /// <summary>FINDING: RecordCommitAsync runs after File.Replace. When a timer checkpoint failed earlier it refuses before writing
    /// the committed/ journal, so a verified, already installed file gets no durable record (InterruptedCommit next time).</summary>
    [Fact]
    public Task FindingCommitAfterATimerFailureIsStillJournaled() => WithIntervalAsync(TimeSpan.Zero, async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var a = ManifestFixtures.Remote("Docs/a", 1); var b = ManifestFixtures.Remote("Docs/b", 2); var c = ManifestFixtures.Remote("Docs/c", 3);
        var s = await ManifestSession.OpenAsync(w, default);
        s.PrimaryFailure = new InvalidOperationException("stopped");
        await s.ReserveAsync(run, 3, default);
        await ManifestFixtures.CommitAsync(s, run, a);
        await s.FlushAsync();
        using (new FileStream(ManifestFixtures.ManifestPath(w), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await ManifestFixtures.CommitAsync(s, run, b);
            await ManifestFixtures.EventuallyAsync(async () =>
            {
                try { await s.ReadAsync(a.RelativePath, default); return null; }
                catch (OperationException ex) { return ex; }
            }, TimeSpan.FromSeconds(12));
            // The engine calls this after the file was swapped into the mirror and verified.
            var error = await Record.ExceptionAsync(() => ManifestFixtures.CommitAsync(s, run, c));
            Assert.Equal("ManifestWriteFailed", Assert.IsType<OperationException>(error).Code);
            await s.DisposeAsync();
        }
        Assert.True(File.Exists(ManifestFixtures.JournalPath(run, c.RelativePath)), "installed file has no committed/ journal");
    });
}
