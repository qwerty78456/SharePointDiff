using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>QA (1.5.0): the installed digest handed over by ScanAsync must classify exactly like 1.4.1, which reloaded the manifest after the scan.</summary>
public sealed class DigestClassificationTests
{
    private static readonly string[] NoSample = [];
    private static readonly string[] Pin = ["list"];

    // ---- The 1.4.1 algorithm, copied verbatim from commit d93d54a (DiffService.Classify/Summarize on whole InstalledRecords) ----
    private static Dictionary<string, Provenance> Classify141(IEnumerable<DiffEntry> entries, IReadOnlyDictionary<string, InstalledRecord> installed)
    {
        var result = new Dictionary<string, Provenance>();
        foreach (var e in entries.Where(e => e.IsDifference && e.Local != null && e.Remote != null))
        {
            string key = SafePaths.Key(e.RelativePath);
            result[key] = !installed.TryGetValue(key, out var record) ? Provenance.Unknown
                : record.Sha256 == e.Local!.Hashes.Sha256 ? Provenance.Pristine
                : record.SharePointHash is { Length: > 0 } h && h == e.Remote!.QuickXorHash ? Provenance.Revert
                : Provenance.Conflict;
        }
        return result;
    }
    private static CheckSummary Summarize141(ScanResult scan, IReadOnlyDictionary<string, InstalledRecord> installed, int newLibraries, int failedLibraries, bool firstSync)
    {
        var plan = DiffService.SyncAll(scan.Entries);
        var provenance = Classify141(scan.Entries, installed);
        var replace = plan.Items.Where(x => x.Replace).ToArray(); var missing = plan.Items.Where(x => !x.Replace).ToArray();
        int Count(Provenance p) => replace.Count(x => provenance[SafePaths.Key(x.Entry.RelativePath)] == p);
        var sample = replace.Where(x => provenance[SafePaths.Key(x.Entry.RelativePath)] != Provenance.Pristine)
            .Select(x => x.Entry.RelativePath).Order(StringComparer.OrdinalIgnoreCase).Take(5).ToArray();
        return new(missing.Length, missing.Sum(x => x.Entry.Remote!.Size), replace.Length, replace.Sum(x => x.Entry.Remote!.Size),
            Count(Provenance.Pristine), Count(Provenance.Conflict), Count(Provenance.Revert), Count(Provenance.Unknown),
            replace.Count(x => string.IsNullOrEmpty(x.Entry.Remote!.QuickXorHash)),
            scan.Entries.Count(e => e.Status is DiffStatus.Error or DiffStatus.Unverified), scan.Entries.Count(e => e.Status == DiffStatus.LocalOnly),
            plan.Reused, plan.NetworkBytes, plan.BackupBytes, newLibraries, failedLibraries, firstSync, sample);
    }
    private static HashSet<string> Changed141(IEnumerable<DiffEntry> entries, IReadOnlyDictionary<string, InstalledRecord> installed) =>
        Classify141(entries, installed).Where(p => p.Value != Provenance.Pristine).Select(p => p.Key).ToHashSet();

    private static void SameSummary(CheckSummary expected, CheckSummary actual)
    {
        Assert.Equal(expected with { LocallyChangedSample = NoSample }, actual with { LocallyChangedSample = NoSample });
        Assert.Equal(expected.LocallyChangedSample, actual.LocallyChangedSample);
    }
    private static string Qx(byte[] bytes) { var q = new QuickXorHasher(); q.Append(bytes); return q.Finish(); }
    private static string ManifestPath(Workspace w) => Path.Combine(w.DataRoot, "installed-manifest.json");
    private static async Task WriteManifestAsync(Workspace workspace, IEnumerable<InstalledRecord> records, long sequence = 0)
    {
        var all = new ManifestRecords();
        foreach (var r in records) all[SafePaths.Key(r.Path)] = r;
        await JsonFiles.WriteAsync(ManifestPath(workspace), new ManifestEnvelope(2, sequence, all), default, compact: true);
    }
    /// <summary>Commits journals for <paramref name="commits"/> and then puts the manifest file back as it was: a crash after the journal, before the checkpoint.</summary>
    private static async Task CrashAfterJournalsAsync(Workspace workspace, IReadOnlyList<(RemoteFile Remote, FileHashes Hashes)> commits)
    {
        byte[]? before = File.Exists(ManifestPath(workspace)) ? await File.ReadAllBytesAsync(ManifestPath(workspace)) : null;
        using (SchemaStorage.Begin(workspace))
        {
            await using var session = await ManifestSession.OpenAsync(workspace, default);
            string run = workspace.CreateRun();
            await session.ReserveAsync(run, commits.Count, default);
            foreach (var (remote, hashes) in commits)
                await session.RecordCommitAsync(run, remote, hashes, new(remote.RelativePath, "Verified", null, null, hashes.Sha256, remote.QuickXorHash, 0), "Downloaded");
        }
        if (before == null) File.Delete(ManifestPath(workspace)); else await File.WriteAllBytesAsync(ManifestPath(workspace), before);
    }

    private enum Kind { MatchNoRecord, MatchStaleRecord, Missing, MissingWithRecord, Pristine, Revert, Conflict, Unknown, NullHashConflict, EmptyHashConflict,
        PristineNullHash, UnverifiedWithRecord, LocalOnly, PristineSize, RevertSize, CrashPristine, CrashRevert }

    /// <summary>Path spellings: plain, case variants on disk and in the record, NFD on disk and in the record while SharePoint is NFC.</summary>
    private static (string Remote, string Local, string Record) Spell(int i, int variant)
    {
        const string nfc = "Bản vẽ é"; string nfd = nfc.Normalize(NormalizationForm.FormD);
        return variant switch
        {
            1 => ($"Docs/Mixed{i}.Bin", $"Docs/MIXED{i}.bin", $"docs/mixed{i}.BIN"),
            2 => ($"Docs/{nfc} {i}.bin", $"Docs/{nfd} {i}.bin", $"Docs/{nfd} {i}.bin"),
            3 => ($"Docs/sub/Tệp {i}.bin", $"Docs/SUB/TỆP {i}.BIN", $"DOCS/Sub/tệp {i}.bin".Normalize(NormalizationForm.FormD)),
            _ => ($"Docs/f{i}.bin", $"Docs/f{i}.bin", $"Docs/f{i}.bin")
        };
    }

    private sealed record Mix(Fixture F, FakeRemote Remote, Workspace Workspace, Dictionary<string, Provenance> Expected);
    private static async Task<Mix> BuildMixAsync(int seed, int count, bool withManifest = true)
    {
        var rnd = new Random(seed);
        var f = new Fixture(); var remote = new FakeRemote(); var workspace = new Workspace(Fixture.Site, f.Root);
        var records = new List<InstalledRecord>(); var crash = new List<(RemoteFile, FileHashes)>(); var expected = new Dictionary<string, Provenance>(StringComparer.Ordinal);
        InstalledRecord Rec(string path, string sha, string? sph, string etag = "old") => new(path, sha, sph, etag, DateTimeOffset.UnixEpoch, Fixture.Remote(path, [0xEE], sph), "Downloaded");
        for (int i = 0; i < count; i++)
        {
            var kind = (Kind)rnd.Next(Enum.GetValues<Kind>().Length);
            var (rp, lp, recp) = Spell(i, rnd.Next(4));
            byte[] local = [(byte)i, 1, (byte)kind], other = [(byte)i, 3, (byte)kind];
            byte[] server = kind is Kind.PristineSize or Kind.RevertSize ? [(byte)i, 2, (byte)kind, 9] : [(byte)i, 2, (byte)kind];
            if (kind is Kind.MatchNoRecord or Kind.MatchStaleRecord) server = local;
            if (kind == Kind.LocalOnly) { await f.LocalAsync(lp, local); continue; }
            remote.Add(Fixture.Remote(rp, server, kind == Kind.UnverifiedWithRecord ? null : "auto"), server);
            if (kind is Kind.Missing or Kind.MissingWithRecord) { if (kind == Kind.MissingWithRecord) records.Add(Rec(recp, "GONE", Qx(other))); continue; }
            var mine = await f.LocalAsync(lp, local);
            Provenance? oracle = kind switch
            {
                Kind.Pristine or Kind.PristineSize or Kind.PristineNullHash or Kind.CrashPristine => Provenance.Pristine,
                Kind.Revert or Kind.RevertSize or Kind.CrashRevert => Provenance.Revert,
                Kind.Conflict or Kind.NullHashConflict or Kind.EmptyHashConflict => Provenance.Conflict,
                Kind.Unknown => Provenance.Unknown,
                _ => null
            };
            if (oracle is { } o) expected[SafePaths.Key(rp)] = o;
            string sha = mine.Hashes.Sha256;
            switch (kind)
            {
                case Kind.MatchStaleRecord: records.Add(Rec(recp, "STALE", Qx(other))); break;
                case Kind.Pristine or Kind.PristineSize: records.Add(Rec(recp, sha, Qx(other))); break;
                case Kind.Revert or Kind.RevertSize: records.Add(Rec(recp, "OLD-" + i, Qx(server))); break;
                case Kind.Conflict: records.Add(Rec(recp, "OLD-" + i, Qx(other))); break;
                case Kind.NullHashConflict: records.Add(Rec(recp, "OLD-" + i, null)); break;
                case Kind.EmptyHashConflict: records.Add(Rec(recp, "OLD-" + i, "")); break;
                case Kind.PristineNullHash: records.Add(Rec(recp, sha, null)); break;
                case Kind.UnverifiedWithRecord: records.Add(Rec(recp, "OLD-" + i, Qx(other))); break;
                case Kind.CrashPristine:
                    records.Add(Rec(recp, "OLD-" + i, Qx(other)));                                            // Conflict in the file...
                    crash.Add((Fixture.Remote(recp, local), mine.Hashes)); break;                              // ...Pristine after the journal replays
                case Kind.CrashRevert:
                    crash.Add((Fixture.Remote(recp, server), new FileHashes(server.Length, Qx(server), "JOURNAL-" + i))); break; // Unknown -> Revert
            }
        }
        if (withManifest) await WriteManifestAsync(workspace, records);
        if (withManifest && crash.Count > 0) await CrashAfterJournalsAsync(workspace, crash);
        return new(f, remote, workspace, expected);
    }

    /// <summary>The digest path (1.5.0) gives the same counts, sample and Locally changed keys as 1.4.1's reload after the scan,
    /// over mixes of pristine/revert/conflict/unknown, null and empty SharePoint hashes, stale records refreshed by ObserveMatches,
    /// journals replayed after a crash, and case or NFC/NFD spellings.</summary>
    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 60)]
    [InlineData(3, 90)]
    [InlineData(4, 90)]
    [InlineData(5, 120)]
    public async Task CheckDigestEqualsReloadedManifestClassification(int seed, int count)
    {
        var mix = await BuildMixAsync(seed, count);
        using var f = mix.F;
        var outcome = await new DiffService(mix.Remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.NotNull(outcome.Scan.Installed);
        var reloaded = await ManifestStore.ReadAllAsync(mix.Workspace, default); // what 1.4.1 read after the scan
        var expected = Summarize141(outcome.Scan, reloaded, outcome.NewLibraries.Count, outcome.Summary.FailedLibraries, outcome.Summary.FirstSync);
        SameSummary(expected, outcome.Summary);
        Assert.Equal(Changed141(outcome.Scan.Entries, reloaded).Order(StringComparer.Ordinal), outcome.LocallyChangedKeys.Order(StringComparer.Ordinal));
        // The digest is the manifest file as it stands after the scan, record for record.
        Assert.Equal(reloaded.Keys.Order(StringComparer.Ordinal), outcome.Scan.Installed!.Keys.Order(StringComparer.Ordinal));
        Assert.All(reloaded, p => Assert.Equal(InstalledDigest.Of(p.Value), outcome.Scan.Installed[p.Key]));
        // The InstalledRecord overloads (now routed through Digest) agree too.
        Assert.Equal(Classify141(outcome.Scan.Entries, reloaded).OrderBy(p => p.Key), DiffService.Classify(outcome.Scan.Entries, reloaded).OrderBy(p => p.Key));
        SameSummary(expected, DiffService.Summarize(outcome.Scan, reloaded, outcome.NewLibraries.Count, outcome.Summary.FailedLibraries, outcome.Summary.FirstSync));
        // An oracle independent of both versions: the provenance each path was built for, whatever its spelling on disk or in the record.
        Assert.Equal(mix.Expected.OrderBy(p => p.Key, StringComparer.Ordinal), DiffService.Classify(outcome.Scan.Entries, outcome.Scan.Installed).OrderBy(p => p.Key, StringComparer.Ordinal));
        // Sanity: the mix really covers every provenance.
        if (count >= 90) Assert.True(outcome.Summary.PristineUpdates > 0 && outcome.Summary.Reverts > 0 && outcome.Summary.Conflicts > 0 && outcome.Summary.Unknown > 0, outcome.Summary.ToString());
    }

    /// <summary>A journal replayed at the scan's manifest open must show up in the digest (1.4.1 saw it because the scan's checkpoint wrote it).</summary>
    [Fact]
    public async Task ReplayedJournalChangesTheDigestBeforeClassification()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var a = await f.LocalAsync("Docs/a.bin", [1]); var b = await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [5]), [5]); remote.Add(Fixture.Remote("Docs/b.bin", [6]), [6]);
        await WriteManifestAsync(workspace, [new("Docs/a.bin", "OLD", "x", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/a.bin", [0]))], 0);
        await CrashAfterJournalsAsync(workspace, [(Fixture.Remote("Docs/a.bin", [9]), a.Hashes), (Fixture.Remote("Docs/b.bin", [6]), new FileHashes(1, Qx([6]), "SHA-OF-6"))]);
        Assert.DoesNotContain("SHA-OF-6", await File.ReadAllTextAsync(ManifestPath(workspace))); // the file lags behind the journals
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        var p = DiffService.Classify(outcome.Scan.Entries, outcome.Scan.Installed!);
        Assert.Equal(Provenance.Pristine, p[SafePaths.Key("Docs/a.bin")]); // replayed record: the local bytes are the synced ones
        Assert.Equal(Provenance.Revert, p[SafePaths.Key("Docs/b.bin")]);   // replayed record: SharePoint is back at the synced hash
        Assert.Equal([SafePaths.Key("Docs/b.bin")], outcome.LocallyChangedKeys);
        Assert.Contains("SHA-OF-6", await File.ReadAllTextAsync(ManifestPath(workspace))); // and the scan checkpointed them
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(b.FullPath));
    }

    /// <summary>First sync: no manifest. Every difference is Unknown, FirstSync is set, and the digest holds only the matches the scan just recorded.</summary>
    [Fact]
    public async Task FirstSyncWithoutManifestClassifiesEveryDifferenceAsUnknown()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/same.bin", [1]); await f.LocalAsync("Docs/diff.bin", [2]); await f.LocalAsync("Docs/size.bin", [3]);
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote("Docs/same.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/diff.bin", [7]), [7]);
        remote.Add(Fixture.Remote("Docs/size.bin", [3, 3]), [3, 3]); remote.Add(Fixture.Remote("Docs/new.bin", [4]), [4]);
        Assert.False(File.Exists(ManifestPath(workspace)));
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.True(outcome.Summary.FirstSync);
        Assert.Equal((1, 2, 0, 0, 0, 2), (outcome.Summary.NewFiles, outcome.Summary.Updates, outcome.Summary.PristineUpdates, outcome.Summary.Reverts, outcome.Summary.Conflicts, outcome.Summary.Unknown));
        Assert.Equal([SafePaths.Key("Docs/same.bin")], outcome.Scan.Installed!.Keys);
        Assert.Equal(new[] { SafePaths.Key("Docs/diff.bin"), SafePaths.Key("Docs/size.bin") }, outcome.LocallyChangedKeys.Order(StringComparer.Ordinal));
        var reloaded = await ManifestStore.ReadAllAsync(workspace, default);
        SameSummary(Summarize141(outcome.Scan, reloaded, 0, 0, true), outcome.Summary);
    }

    /// <summary>First sync with nothing matching: no manifest is created by the scan and the digest is empty, not null.</summary>
    [Fact]
    public async Task FirstSyncWithoutMatchesLeavesNoManifestAndAnEmptyDigest()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/diff.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/diff.bin", [7]), [7]);
        var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        Assert.NotNull(scan.Installed); Assert.Empty(scan.Installed!);
        Assert.False(File.Exists(ManifestPath(workspace)));
        Assert.Equal([SafePaths.Key("Docs/diff.bin")], DiffService.LocallyChangedKeys(scan.Entries, scan.Installed));
    }

    /// <summary>A legacy v1 manifest (plain dictionary) is read, converted and digested the same way 1.4.1 classified it.</summary>
    [Fact]
    public async Task LegacyV1ManifestClassifiesTheSameThroughTheDigest()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var p = await f.LocalAsync("Docs/p.bin", [1]); await f.LocalAsync("Docs/r.bin", [2]); await f.LocalAsync("Docs/c.bin", [3]);
        var remote = new FakeRemote();
        foreach (var (path, b) in new[] { ("Docs/p.bin", (byte)11), ("Docs/r.bin", (byte)12), ("Docs/c.bin", (byte)13) }) remote.Add(Fixture.Remote(path, [b]), [b]);
        var legacy = new Dictionary<string, InstalledRecord>
        {
            [SafePaths.Key("Docs/p.bin")] = new("Docs/p.bin", p.Hashes.Sha256, "old", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/p.bin", [0])),
            [SafePaths.Key("Docs/r.bin")] = new("Docs/r.bin", "OLD", Qx([12]), "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/r.bin", [0])),
            [SafePaths.Key("Docs/c.bin")] = new("Docs/c.bin", "OLD", null, "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/c.bin", [0])),
        };
        await JsonFiles.WriteAsync(ManifestPath(workspace), legacy); // v1: the records at the root
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.True(File.Exists(ManifestPath(workspace) + ".v1.backup"));
        Assert.Equal((1, 1, 1, 0), (outcome.Summary.PristineUpdates, outcome.Summary.Reverts, outcome.Summary.Conflicts, outcome.Summary.Unknown));
        SameSummary(Summarize141(outcome.Scan, legacy, 0, 0, outcome.Summary.FirstSync), outcome.Summary);
    }

    /// <summary>report:false (the logon check) still returns the digest, and the digest includes the records ObserveMatches just refreshed.</summary>
    [Fact]
    public async Task ReportFalseScanReturnsTheDigestIncludingRefreshedMatches()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var a = await f.LocalAsync("Docs/a.bin", [1, 2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1, 2]), [1, 2]);
        await WriteManifestAsync(workspace, [new("Docs/a.bin", "STALE", "stale", "old", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/a.bin", [0]))]);
        var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        Assert.Null(scan.ReportDirectory); Assert.False(Directory.Exists(Path.Combine(workspace.DataRoot, "runs")));
        Assert.Equal(new InstalledDigest(a.Hashes.Sha256, Qx([1, 2])), scan.Installed![SafePaths.Key("Docs/a.bin")]);
        Assert.Equal(InstalledDigest.Of((await ManifestStore.ReadAllAsync(workspace, default))[SafePaths.Key("Docs/a.bin")]), scan.Installed[SafePaths.Key("Docs/a.bin")]);
    }

    /// <summary>scan.json never carries the digest: neither from ScanAsync nor from the agent, which writes its CheckAsync scan (digest set) at Sync.</summary>
    [Fact]
    public async Task ScanJsonNeverContainsTheDigest()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]); await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        await WriteManifestAsync(workspace, [new("Docs/b.bin", "OLD", "x", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/b.bin", [0]))]);
        var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default);
        Assert.Equal(2, scan.Installed!.Count);
        static void NoDigest(string file)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            Assert.DoesNotContain(doc.RootElement.EnumerateObject(), p => p.Name.Equals("Installed", StringComparison.OrdinalIgnoreCase));
            Assert.Null(JsonFiles.Read<ScanResult>(file)!.Installed);
        }
        NoDigest(Path.Combine(scan.ReportDirectory!, "scan.json"));
        // The agent's Sync path: ReportWriter.WriteScanAsync(outcome.Scan) with the digest attached.
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.NotEmpty(outcome.Scan.Installed!);
        string run = await ReportWriter.WriteScanAsync(workspace, outcome.Scan, default);
        NoDigest(Path.Combine(run, "scan.json"));
        Assert.DoesNotContain("\"Installed\"", JsonSerializer.Serialize(outcome.Scan, JsonFiles.MachineOptions));
        // with-expressions keep the digest (the window's partial view after Apply / recheck), serialization still drops it.
        var partial = outcome.Scan with { IsPartial = true };
        Assert.Same(outcome.Scan.Installed, partial.Installed);
    }

    /// <summary>A targeted comparison has no digest of its own; with the full scan's digest it classifies like a full scan, without it everything is "locally changed".</summary>
    [Fact]
    public async Task CompareFilesHasNoDigestAndUsesTheFullScans()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var p = await f.LocalAsync("Docs/p.bin", [1]); await f.LocalAsync("Docs/c.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/p.bin", [5]), [5]); remote.Add(Fixture.Remote("Docs/c.bin", [6]), [6]);
        await WriteManifestAsync(workspace, [new("Docs/p.bin", p.Hashes.Sha256, "x", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/p.bin", [0]))]);
        var service = new DiffService(remote);
        var full = await service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        var partial = await service.CompareFilesAsync(Fixture.Site, f.Root, [Fixture.Library], ["docs/P.BIN", "Docs/c.bin"], default, report: false);
        Assert.True(partial.IsPartial); Assert.Null(partial.Installed);
        Assert.Equal(new[] { SafePaths.Key("Docs/c.bin"), SafePaths.Key("Docs/p.bin") }, DiffService.LocallyChangedKeys(partial.Entries, partial.Installed).Order(StringComparer.Ordinal));
        Assert.Equal(DiffService.LocallyChangedKeys(full.Entries, full.Installed).Order(StringComparer.Ordinal),
            DiffService.LocallyChangedKeys(partial.Entries, full.Installed).Order(StringComparer.Ordinal));
        Assert.Equal([SafePaths.Key("Docs/c.bin")], DiffService.LocallyChangedKeys(partial.Entries, full.Installed));
    }

    /// <summary>MergeLocallyChanged: keys are normalized, Error/Unverified/Missing/Match entries clear their path (as a full scan would), others are kept.</summary>
    [Fact]
    public void MergeLocallyChangedNormalizesKeysAndClearsNonDifferences()
    {
        string nfc = "Docs/Bản vẽ.bin", nfd = nfc.Normalize(NormalizationForm.FormD);
        IReadOnlySet<string> previous = new HashSet<string>(StringComparer.Ordinal)
        { SafePaths.Key(nfc), SafePaths.Key("Docs/err"), SafePaths.Key("Docs/unv"), SafePaths.Key("Docs/gone"), SafePaths.Key("Docs/keep") };
        DiffEntry E(string path, DiffStatus status, bool local = true, bool remote = true) => new()
        {
            RelativePath = path, Status = status, Local = local ? new(path, path, new(1, "q", "S"), DateTime.UtcNow) : null,
            Remote = remote ? Fixture.Remote(path, [1], status == DiffStatus.Unverified ? null : "auto") : null,
            Issue = status == DiffStatus.Error ? new("LocalReadFailed", path) : null
        };
        var rechecked = new[] { E(nfd, DiffStatus.Match), E("docs/ERR", DiffStatus.Error, false, false), E("DOCS/unv", DiffStatus.Unverified), E("Docs/Gone", DiffStatus.MissingLocal, local: false) };
        var changed = DiffService.LocallyChangedKeys(rechecked, new Dictionary<string, InstalledDigest>());
        Assert.Empty(changed); // none of them is a difference
        var merged = DiffService.MergeLocallyChanged(previous, rechecked, changed);
        Assert.Equal([SafePaths.Key("Docs/keep")], merged);
        Assert.Equal(5, previous.Count);
        // No rechecked entries: a copy of the previous set.
        var same = DiffService.MergeLocallyChanged(previous, [], new HashSet<string>());
        Assert.NotSame(previous, same); Assert.Equal(previous.Order(StringComparer.Ordinal), same.Order(StringComparer.Ordinal));
        // A difference spelled NFD/lower-case comes back under the canonical key, exactly once.
        var diff = E(nfd.ToLowerInvariant(), DiffStatus.DifferentHash);
        var again = DiffService.MergeLocallyChanged(merged, [diff], DiffService.LocallyChangedKeys([diff], null));
        Assert.Equal(new[] { SafePaths.Key(nfc), SafePaths.Key("Docs/keep") }.Order(StringComparer.Ordinal), again.Order(StringComparer.Ordinal));
    }

    /// <summary>The window updates its digest from each successful TransferResult (NewSha256, SharePointHash). That must equal what the
    /// manifest recorded, or "Compare this file again" after an Apply would classify differently from the next full scan.</summary>
    [Fact]
    public async Task TransferResultHashesEqualTheManifestRecordTheWindowMirrors()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var old = await f.LocalAsync("Docs/replace.bin", [1]);
        var remote = new FakeRemote();
        var replace = Fixture.Remote("Docs/replace.bin", [2, 2]); remote.Add(replace, [2, 2]);
        var fresh = Fixture.Remote("Docs/New File.bin", [3]); remote.Add(fresh, [3]);
        var nohash = Fixture.Remote("Docs/nohash.bin", [4], hash: null); remote.Add(nohash, [4]);
        var late = Fixture.Remote("Docs/late.bin", [5], hash: null); remote.Add(late, [5]);
        var scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        remote.Files[late.ItemId] = Fixture.Remote("Docs/late.bin", [5]); // SharePoint publishes the hash for the same version after the scan
        var plan = DiffService.SyncAll(scan.Entries);
        Assert.Equal(4, plan.Items.Count);
        var applied = await new SyncEngine(remote).ApplyAsync(scan, plan, null, default);
        var window = new Dictionary<string, InstalledDigest>(scan.Installed!, StringComparer.Ordinal);
        foreach (var r in applied.Results.Where(r => r.Status is "Verified" or "DownloadedUnverified"))
            window[SafePaths.Key(r.Path)] = new(r.NewSha256!, r.SharePointHash);
        Assert.Equal(["Docs/New File.bin:Verified", "Docs/late.bin:Verified", "Docs/nohash.bin:DownloadedUnverified", "Docs/replace.bin:Verified"],
            applied.Results.Select(r => r.Path + ":" + r.Status).Order(StringComparer.Ordinal));
        Assert.Equal(Qx([5]), window[SafePaths.Key("Docs/late.bin")].SharePointHash);
        var manifest = DiffService.Digest(await ManifestStore.ReadAllAsync(workspace, default));
        Assert.Equal(manifest.OrderBy(p => p.Key, StringComparer.Ordinal), window.OrderBy(p => p.Key, StringComparer.Ordinal));
        // Then: edit locally and recheck, with the window's digest, equals a new full scan.
        await File.WriteAllBytesAsync(old.FullPath, [8, 8]);
        var partial = await new DiffService(remote).CompareFilesAsync(Fixture.Site, f.Root, [Fixture.Library], ["Docs/replace.bin"], default, report: false);
        var rescan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        Assert.Equal(DiffService.Classify(rescan.Entries, rescan.Installed!).Where(p => p.Key == SafePaths.Key("Docs/replace.bin")),
            DiffService.Classify(partial.Entries, window));
        Assert.Equal(Provenance.Revert, DiffService.Classify(partial.Entries, window)[SafePaths.Key("Docs/replace.bin")]);
    }

    /// <summary>A partial scan (CompareFilesAsync, or the window's view after Apply) never runs retention: no prune plan, old pristine backups and an orphan .partial survive.
    /// The same apply from a full scan does prune (positive control).</summary>
    [Fact]
    public async Task PartialScanApplyNeverRunsRetention()
    {
        const string A = "Docs/a.bin";
        using var m = new Mirror();
        await m.InstallAsync(A, Mirror.V(0));
        for (int k = 1; k <= 3; k++) await m.UpdateAsync(A, Mirror.V(k)); // backups v0, v1, v2: at the limit
        string cache = m.W.CacheRoot; Directory.CreateDirectory(cache);
        string orphan = Path.Combine(cache, "0123456789abcdef.bin.partial"); await File.WriteAllBytesAsync(orphan, [1]);
        // v4 on SharePoint; compare only this file and apply from that partial result.
        var v4 = Fixture.Remote(A, Mirror.V(4)); m.Remote.Add(v4, Mirror.V(4));
        var partial = await new DiffService(m.Remote).CompareFilesAsync(Fixture.Site, m.F.Root, [Fixture.Library], [A], default, report: false);
        Assert.True(partial.IsPartial); Assert.Equal(DiffStatus.DifferentHash, Assert.Single(partial.Entries).Status);
        var applied = await new SyncEngine(m.Remote).ApplyAsync(partial, DiffService.SyncAll(partial.Entries), null, default);
        Assert.Equal("Verified", Assert.Single(applied.Results).Status);
        Assert.Null(applied.Pruned);
        Assert.False(File.Exists(Path.Combine(applied.RunDirectory, "prune-plan.json"))); Assert.False(File.Exists(Path.Combine(applied.RunDirectory, "pruned.json")));
        Assert.Equal(4, m.Backups(A).Length); Assert.Empty(m.PrunedSha()); Assert.True(File.Exists(orphan));
        // The window's view after Apply: full scan "with { IsPartial = true }" — still no retention.
        var full = await new DiffService(m.Remote).ScanAsync(Fixture.Site, m.F.Root, [Fixture.Library], null, default, report: false);
        Assert.Equal(DiffStatus.Match, Assert.Single(full.Entries).Status);
        var v5 = Fixture.Remote(A, Mirror.V(5)); m.Remote.Add(v5, Mirror.V(5));
        var stale = await new DiffService(m.Remote).ScanAsync(Fixture.Site, m.F.Root, [Fixture.Library], null, default, report: false);
        var viewed = stale with { IsPartial = true };
        var second = await new SyncEngine(m.Remote).ApplyAsync(viewed, DiffService.SyncAll(viewed.Entries), null, default);
        Assert.Null(second.Pruned); Assert.Equal(5, m.Backups(A).Length); Assert.True(File.Exists(orphan));
        // Positive control: a full scan apply prunes the oldest pristine backups and the orphan partial.
        var v6 = Fixture.Remote(A, Mirror.V(6)); m.Remote.Add(v6, Mirror.V(6));
        var fullScan = await new DiffService(m.Remote).ScanAsync(Fixture.Site, m.F.Root, [Fixture.Library], null, default, report: false);
        var third = await new SyncEngine(m.Remote).ApplyAsync(fullScan, DiffService.SyncAll(fullScan.Entries), null, default);
        Assert.NotNull(third.Pruned); Assert.NotEmpty(m.PrunedSha()); Assert.False(File.Exists(orphan));
    }

    /// <summary>A manifest record that is JSON null (hand edit or damage). 1.4.1 only tripped on it when that path was a match or a
    /// difference; 1.5.0 builds the digest from every record, so it must not turn every scan into a programming fault.</summary>
    [Theory]
    [InlineData("DOCS/GHOST.BIN")] // a path this scan does not see: 1.4.1 never touched the record
    [InlineData("DOCS/B.BIN")]     // a difference: 1.4.1 only tripped on it in Classify (window, agent)
    public async Task NullManifestRecordDoesNotCrashEveryScan(string nullKey)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]); await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        await File.WriteAllTextAsync(ManifestPath(workspace), "{\"FormatVersion\":2,\"LastSequence\":0,\"Records\":{\"" + nullKey + "\":null}}");
        var ex = await Record.ExceptionAsync(() => new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin));
        Assert.True(ex is null or OperationException, "programming fault: " + ex);
    }
    /// <summary>Pre-existing (1.4.1 too): a null record on a path that matches faults in ObserveMatchesAsync.</summary>
    [Fact]
    public async Task NullManifestRecordOnAMatchingPath()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]);
        await File.WriteAllTextAsync(ManifestPath(workspace), "{\"FormatVersion\":2,\"LastSequence\":0,\"Records\":{\"DOCS/A.BIN\":null}}");
        var ex = await Record.ExceptionAsync(() => new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false));
        Assert.True(ex is null or OperationException, "programming fault: " + ex);
    }
}

/// <summary>The CLI JSON output never carries the digest. Settings are redirected (process-wide variable), so this runs outside the parallel collections.</summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class DigestCliOutputTests : IDisposable
{
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string dir = Path.Combine(Path.GetTempPath(), "spdiff-qaclassify-" + Guid.NewGuid().ToString("N"));
    public DigestCliOutputTests() { Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(dir, "preferences.json")); }
    public void Dispose() { Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous); Directory.Delete(dir, true); }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompareJsonHasNoInstalledDigest(bool targeted)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]); await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        var record = new InstalledRecord("Docs/b.bin", "OLD-SHA-FOR-QA", "OLD-QXH-FOR-QA", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/b.bin", [0]));
        var records = new ManifestRecords { [SafePaths.Key(record.Path)] = record };
        await JsonFiles.WriteAsync(Path.Combine(workspace.DataRoot, "installed-manifest.json"), new ManifestEnvelope(2, 0, records), default, compact: true);
        using var stdout = new StringWriter(); using var stderr = new StringWriter(); using var stdin = new StringReader("");
        var cli = new CommandLine(stdin, stdout, stderr, true, (_, _, _) => "test.log", "1.5.0")
        { Connect = (_, _, _, _) => Task.FromResult(new CliSession(remote, new string('A', 64), [])) };
        string[] args = ["compare", "--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com", "--client-id", "11111111-1111-1111-1111-111111111111"];
        if (targeted) args = [.. args, "--file", "Docs/b.bin"];
        int code = await cli.RunAsync([.. args, "--format", "json"], default);
        string text = stdout.ToString();
        Assert.True(code is 0 or 4, text + stderr);
        Assert.DoesNotContain("\"installed\"", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OLD-SHA-FOR-QA", text); Assert.DoesNotContain("OLD-QXH-FOR-QA", text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(targeted, doc.RootElement.GetProperty("data").GetProperty("isPartial").GetBoolean());
    }
}
