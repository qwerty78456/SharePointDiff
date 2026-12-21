using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>Verifier helpers (copied from the tester's ManifestFixtures helpers).</summary>
internal static class ManifestDamageFixtures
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
}

public sealed class ManifestDamageTests
{
    // ---------------- Finding 1 (tester's tests, copied) ----------------

    [Theory]
    [InlineData("truncated-small")]
    [InlineData("truncated-large")]
    [InlineData("empty")]
    [InlineData("future-format-with-another-shape")]
    public async Task FindingDamagedManifestIsAnExpectedMetadataStoreCorruptFailure(string damage)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] bytes = await ManifestDamageFixtures.WriteV2Async(w, ManifestDamageFixtures.Large(damage.EndsWith("large") ? 200 : 1));
        await File.WriteAllBytesAsync(ManifestDamageFixtures.ManifestPath(w), damage switch
        {
            "empty" => [],
            "future-format-with-another-shape" => "{\"FormatVersion\":3,\"LastSequence\":1,\"Records\":[{\"Key\":\"DOCS/A\"}]}"u8.ToArray(),
            _ => bytes[..(bytes.Length / 2)],
        });
        byte[] damaged = await File.ReadAllBytesAsync(ManifestDamageFixtures.ManifestPath(w));
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
        var scan = await Record.ExceptionAsync(() => new DiffService(new FakeRemote()).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(scan).Code);
        Assert.Equal(damaged, await File.ReadAllBytesAsync(ManifestDamageFixtures.ManifestPath(w))); // never overwritten
    }

    [Fact]
    public async Task FindingDamagedCommitJournalIsAnExpectedMetadataStoreCorruptFailure()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        await using (var s = await ManifestSession.OpenAsync(w, default)) { await s.ReserveAsync(run, 1, default); await ManifestDamageFixtures.CommitAsync(s, run, ManifestDamageFixtures.Remote("Docs/a", 1)); }
        File.Delete(ManifestDamageFixtures.ManifestPath(w)); // crash before the first checkpoint
        string journal = ManifestDamageFixtures.JournalPath(run, "Docs/a");
        byte[] bytes = await File.ReadAllBytesAsync(journal);
        await File.WriteAllBytesAsync(journal, bytes[..(bytes.Length / 2)]);
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
    }

    // ---------------- Finding 1 (verifier's extra cases) ----------------

    /// <summary>The same damage reached through the other two stores that ManifestSession reads without translation:
    /// a damaged intents/ record and a damaged journal-range.json. Both are read at every open (scan, apply, agent check).</summary>
    [Theory]
    [InlineData("intent")]
    [InlineData("journal-range")]
    public async Task VerifierDamagedIntentOrJournalRangeIsMetadataStoreCorrupt(string which)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        string target = which == "intent" ? Path.Combine(run, "intents", JsonFiles.StableId("Docs/a") + ".json") : Path.Combine(run, "journal-range.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, "{\"RelativePath\":\"Docs/a\",\"NewSha2");
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
        Assert.Equal("{\"RelativePath\":\"Docs/a\",\"NewSha2", await File.ReadAllTextAsync(target));
    }

    /// <summary>A damaged commit-sequence.json is read by ReserveAsync before the first transfer: Sync must stop with an expected
    /// failure (the CLI's exit 5, a Problem card in the agent) and must not have touched the mirror.</summary>
    [Fact]
    public async Task VerifierDamagedCommitCounterStopsApplyAsExpectedFailureBeforeAnyMirrorWrite()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); var remote = new FakeRemote();
        var a = Fixture.Remote("Docs/a", [1, 2, 3]); remote.Add(a, [1, 2, 3]);
        await File.WriteAllTextAsync(Path.Combine(w.DataRoot, "commit-sequence.json"), "{\"First\":1,\"La");
        var entries = new[] { new DiffEntry { RelativePath = a.RelativePath, Remote = a, Status = DiffStatus.MissingLocal } };
        var error = await Record.ExceptionAsync(() => new SyncEngine(remote).ApplyAsync(Fixture.Scan(f.Root, entries), Fixture.Plan([new WorkItem(entries[0], false)]), null, default));
        Assert.False(File.Exists(Path.Combine(f.Root, "Docs", "a")));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(error).Code);
    }

    /// <summary>A damaged manifest reached through Sync (SyncEngine.ApplyAsync opens the session before any transfer).</summary>
    [Fact]
    public async Task VerifierDamagedManifestStopsApplyAsExpectedFailureBeforeAnyMirrorWrite()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); var remote = new FakeRemote();
        var a = Fixture.Remote("Docs/a", [1, 2, 3]); remote.Add(a, [1, 2, 3]);
        byte[] bytes = await ManifestDamageFixtures.WriteV2Async(w, ManifestDamageFixtures.Large(1));
        await File.WriteAllBytesAsync(ManifestDamageFixtures.ManifestPath(w), bytes[..(bytes.Length / 2)]);
        var entries = new[] { new DiffEntry { RelativePath = a.RelativePath, Remote = a, Status = DiffStatus.MissingLocal } };
        var error = await Record.ExceptionAsync(() => new SyncEngine(remote).ApplyAsync(Fixture.Scan(f.Root, entries), Fixture.Plan([new WorkItem(entries[0], false)]), null, default));
        Assert.False(File.Exists(Path.Combine(f.Root, "Docs", "a")));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(error).Code);
        Assert.Equal(bytes[..(bytes.Length / 2)], await File.ReadAllBytesAsync(ManifestDamageFixtures.ManifestPath(w)));
    }

    /// <summary>Retention and the library-mapping hint already tolerate a damaged manifest; with the fix they still do
    /// (they catch both JsonException and MetadataStoreCorrupt).</summary>
    [Fact]
    public async Task VerifierRetentionStillSkipsCacheCleanupOnADamagedManifest()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        byte[] bytes = await ManifestDamageFixtures.WriteV2Async(w, ManifestDamageFixtures.Large(1));
        await File.WriteAllBytesAsync(ManifestDamageFixtures.ManifestPath(w), bytes[..(bytes.Length / 2)]);
        var gone = Fixture.Remote("Docs/gone.bin", [7, 7]);
        string bin = w.CachePath(gone);
        await File.WriteAllBytesAsync(bin, [1, 2, 3]);
        await File.WriteAllTextAsync(bin + ".verified.json", "{\"LibraryId\":\"list\"}");
        var pruned = await Retention.PruneAsync(w, w.CreateRun(), Fixture.Scan(f.Root) with { Libraries = [Fixture.Library] });
        Assert.Equal("manifest unreadable", pruned.CacheSkippedReason);
        Assert.True(File.Exists(bin));
    }

    /// <summary>Scope note: a manifest that is valid JSON but has the wrong shape in a way JsonException does not cover.
    /// FormatVersion 2 with Records null falls to the legacy path, where ManifestDictionaryConverter calls EnumerateObject on null.</summary>
    [Fact]
    public async Task VerifierV2EnvelopeWithNullRecordsIsMetadataStoreCorrupt()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        await File.WriteAllTextAsync(ManifestDamageFixtures.ManifestPath(w), "{\"FormatVersion\":2,\"LastSequence\":5,\"Records\":null}");
        var open = await Record.ExceptionAsync(() => ManifestSession.OpenAsync(w, default));
        Assert.Equal("MetadataStoreCorrupt", Assert.IsType<OperationException>(open).Code);
    }
}

[CollectionDefinition(nameof(ManifestDamageTimerCollection), DisableParallelization = true)]
public sealed class ManifestDamageTimerCollection { }

[Collection(nameof(ManifestDamageTimerCollection))]
public sealed class ManifestDamageTimerTests
{
    private static async Task WithIntervalAsync(TimeSpan interval, Func<Task> body)
    {
        var saved = ManifestSession.CheckpointInterval;
        ManifestSession.CheckpointInterval = interval;
        try { await body(); } finally { ManifestSession.CheckpointInterval = saved; }
    }

    /// <summary>Finding 2 (tester's test, copied). CheckpointInterval = 0 makes the 1.5.0 timer checkpoint at every 5 s tick
    /// whenever something is dirty, which is exactly what the 1.4.1 timer did (FlushAsync on every tick).</summary>
    [Fact]
    public Task FindingCommitAfterATimerFailureIsStillJournaled() => WithIntervalAsync(TimeSpan.Zero, async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var a = ManifestDamageFixtures.Remote("Docs/a", 1); var b = ManifestDamageFixtures.Remote("Docs/b", 2); var c = ManifestDamageFixtures.Remote("Docs/c", 3);
        var s = await ManifestSession.OpenAsync(w, default);
        s.PrimaryFailure = new InvalidOperationException("stopped");
        await s.ReserveAsync(run, 3, default);
        await ManifestDamageFixtures.CommitAsync(s, run, a);
        await s.FlushAsync();
        using (new FileStream(ManifestDamageFixtures.ManifestPath(w), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await ManifestDamageFixtures.CommitAsync(s, run, b);
            await ManifestDamageFixtures.EventuallyAsync(async () =>
            {
                try { await s.ReadAsync(a.RelativePath, default); return null; }
                catch (OperationException ex) { return ex; }
            }, TimeSpan.FromSeconds(12));
            var error = await Record.ExceptionAsync(() => ManifestDamageFixtures.CommitAsync(s, run, c));
            Assert.Equal("ManifestWriteFailed", Assert.IsType<OperationException>(error).Code);
            await s.DisposeAsync();
        }
        Assert.True(File.Exists(ManifestDamageFixtures.JournalPath(run, c.RelativePath)), "installed file has no committed/ journal");
        // With the journal the next open replays c and reports nothing interrupted.
        await using var reopened = await ManifestSession.OpenAsync(w, default);
        Assert.NotNull(await reopened.ReadAsync(c.RelativePath, default));
        Assert.Empty(reopened.RecoveryIssues);
    });

    /// <summary>End-to-end shape of finding 2 through SyncEngine: an intent written before the swap, then a commit refused
    /// after the swap. Next open: InterruptedCommit for a correct file, and the file's manifest record is absent.</summary>
    [Fact]
    public Task VerifierRefusedCommitLeavesAnInterruptedCommitForACorrectFile() => WithIntervalAsync(TimeSpan.Zero, async () =>
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root); string run = w.CreateRun();
        var a = ManifestDamageFixtures.Remote("Docs/a", 1); var b = ManifestDamageFixtures.Remote("Docs/b", 2); var c = ManifestDamageFixtures.Remote("Docs/c", 3);
        var s = await ManifestSession.OpenAsync(w, default);
        s.PrimaryFailure = new InvalidOperationException("stopped");
        await s.ReserveAsync(run, 3, default);
        await ManifestDamageFixtures.CommitAsync(s, run, a);
        await s.FlushAsync();
        // The engine writes the intent, swaps the file in, verifies it, then calls RecordCommitAsync.
        await JsonFiles.WriteAsync(Path.Combine(run, "intents", JsonFiles.StableId(c.RelativePath) + ".json"),
            new CommitIntent(c.RelativePath, null, null, ManifestDamageFixtures.Hashes(c).Sha256, c), default, compact: true);
        Directory.CreateDirectory(Path.Combine(f.Root, "Docs")); await File.WriteAllBytesAsync(Path.Combine(f.Root, "Docs", "c"), BitConverter.GetBytes(3));
        using (new FileStream(ManifestDamageFixtures.ManifestPath(w), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await ManifestDamageFixtures.CommitAsync(s, run, b);
            await ManifestDamageFixtures.EventuallyAsync(async () =>
            {
                try { await s.ReadAsync(a.RelativePath, default); return null; }
                catch (OperationException ex) { return ex; }
            }, TimeSpan.FromSeconds(12));
            await Record.ExceptionAsync(() => ManifestDamageFixtures.CommitAsync(s, run, c));
            await s.DisposeAsync();
        }
        await using var reopened = await ManifestSession.OpenAsync(w, default);
        Assert.NotNull(await reopened.ReadAsync(b.RelativePath, default)); // b was journaled before the failure
        Assert.DoesNotContain(reopened.RecoveryIssues, i => i.Code == "InterruptedCommit" && i.Path == c.RelativePath);
        Assert.NotNull(await reopened.ReadAsync(c.RelativePath, default));
    });
}
