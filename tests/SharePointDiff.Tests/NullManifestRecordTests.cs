using System.Text.Json;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>QA verifier (1.5.0, area "classify"): a JSON null record in installed-manifest.json (hand edit or damage).
/// The app never writes one, but 1.4.1 tolerated it unless the path was compared; 1.5.0 digests every record at the end of each scan.</summary>
public sealed class NullManifestRecordTests
{
    private static readonly string[] Pin = ["list"];
    private static string ManifestPath(Workspace w) => Path.Combine(w.DataRoot, "installed-manifest.json");
    private static Task WriteRawAsync(Workspace w, string json) => File.WriteAllTextAsync(ManifestPath(w), json);
    private static string NullRecords(params string[] keys) =>
        "{\"FormatVersion\":2,\"LastSequence\":0,\"Records\":{" + string.Join(",", keys.Select(k => "\"" + k + "\":null")) + "}}";
    private static void NotAFault(Exception? ex) => Assert.True(ex is null or OperationException, "programming fault: " + ex);

    // ---- The tester's reproductions (adversarial testing of 1.5.0) ----

    [Theory]
    [InlineData("DOCS/GHOST.BIN")] // a path this scan does not see
    [InlineData("DOCS/B.BIN")]     // a difference
    public async Task NullManifestRecordDoesNotCrashTheLogonCheck(string nullKey)
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]); await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        await WriteRawAsync(workspace, NullRecords(nullKey));
        NotAFault(await Record.ExceptionAsync(() => new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin)));
    }

    /// <summary>Pre-existing in 1.4.1: a null record on a matching path faults in ObserveMatchesAsync.</summary>
    [Fact]
    public async Task NullManifestRecordOnAMatchingPath()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/a.bin", [1]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]);
        await WriteRawAsync(workspace, NullRecords("DOCS/A.BIN"));
        NotAFault(await Record.ExceptionAsync(() => new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false)));
    }

    // ---- Verifier's additional coverage ----

    /// <summary>The window's Compare (report: true) with a null record on a path nobody compares. Only differences, no match: the checkpoint
    /// has nothing to write, so this isolates DigestAsync.</summary>
    [Fact]
    public async Task WindowCompareWithAnUnrelatedNullRecord()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]); remote.Add(Fixture.Remote("Docs/new.bin", [4]), [4]);
        await WriteRawAsync(workspace, NullRecords("ELSEWHERE/GHOST.BIN"));
        ScanResult? scan = null;
        NotAFault(await Record.ExceptionAsync(async () => scan = await new DiffService(remote).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default)));
        Assert.NotNull(scan!.Installed);
        Assert.DoesNotContain(scan.Installed!.Values, v => v is null);
        Assert.Equal(Provenance.Unknown, DiffService.Classify(scan.Entries, scan.Installed)[SafePaths.Key("Docs/b.bin")]);
    }

    /// <summary>A null record classifies like no record: Unknown, counted as Unknown, listed as locally changed. Same as an absent key.</summary>
    [Fact]
    public async Task NullRecordOnADifferenceClassifiesAsUnknown()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        await WriteRawAsync(workspace, NullRecords("DOCS/B.BIN"));
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.Equal((1, 0, 0, 0, 1), (outcome.Summary.Updates, outcome.Summary.PristineUpdates, outcome.Summary.Reverts, outcome.Summary.Conflicts, outcome.Summary.Unknown));
        Assert.Equal([SafePaths.Key("Docs/b.bin")], outcome.LocallyChangedKeys);
        // The legacy overloads (InstalledRecord) agree once the manifest is read through ManifestStore.
        var reread = await ManifestStore.ReadAllAsync(workspace, default);
        Assert.DoesNotContain(reread.Values, v => v is null);
        Assert.Equal(Provenance.Unknown, DiffService.Classify(outcome.Scan.Entries, reread)[SafePaths.Key("Docs/b.bin")]);
    }

    /// <summary>A null record next to real ones: the real records keep classifying (Pristine), the matched path is refreshed,
    /// and the checkpoint the match causes writes a manifest without the null entry that 1.4.1 and 1.5.0 both read back.</summary>
    [Fact]
    public async Task NullRecordNextToRealRecordsIsDroppedAndTheRestSurvive()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var a = await f.LocalAsync("Docs/a.bin", [1]); var p = await f.LocalAsync("Docs/p.bin", [5]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.bin", [1]), [1]); remote.Add(Fixture.Remote("Docs/p.bin", [6]), [6]);
        var records = new ManifestRecords { [SafePaths.Key("Docs/p.bin")] = new("Docs/p.bin", p.Hashes.Sha256, "old", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/p.bin", [0]), "Downloaded") };
        await JsonFiles.WriteAsync(ManifestPath(workspace), new ManifestEnvelope(2, 0, records), default, compact: true);
        string json = await File.ReadAllTextAsync(ManifestPath(workspace));
        await File.WriteAllTextAsync(ManifestPath(workspace), json.Replace("\"Records\":{", "\"Records\":{\"DOCS/GHOST.BIN\":null,"));
        Assert.Contains("\"DOCS/GHOST.BIN\":null", await File.ReadAllTextAsync(ManifestPath(workspace)));
        var outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin);
        Assert.Equal(Provenance.Pristine, DiffService.Classify(outcome.Scan.Entries, outcome.Scan.Installed!)[SafePaths.Key("Docs/p.bin")]);
        Assert.Empty(outcome.LocallyChangedKeys);
        var after = await ManifestStore.ReadAllAsync(workspace, default);
        Assert.Equal(new[] { SafePaths.Key("Docs/a.bin"), SafePaths.Key("Docs/p.bin") }, after.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(a.Hashes.Sha256, after[SafePaths.Key("Docs/a.bin")].Sha256);
        Assert.DoesNotContain("GHOST", await File.ReadAllTextAsync(ManifestPath(workspace)));
    }

    /// <summary>Pre-existing in 1.4.1: Apply on a full scan runs retention, whose cache cleanup reads every record's Remote.</summary>
    [Fact]
    public async Task ApplyWithRetentionAndAnUnrelatedNullRecord()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/new.bin", [4, 4]), [4, 4]);
        await WriteRawAsync(workspace, NullRecords("ELSEWHERE/GHOST.BIN"));
        var service = new DiffService(remote);
        ScanResult? scan = null;
        NotAFault(await Record.ExceptionAsync(async () => scan = await service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false)));
        Assert.False(scan!.IsPartial);
        ApplyResult? applied = null;
        NotAFault(await Record.ExceptionAsync(async () => applied = await new SyncEngine(remote).ApplyAsync(scan, DiffService.SyncAll(scan.Entries), null, default)));
        Assert.Equal("Verified", Assert.Single(applied!.Results).Status);
        Assert.NotNull(applied.Pruned); // retention did run
        Assert.Equal(new byte[] { 4, 4 }, await File.ReadAllBytesAsync(Path.Combine(f.Root, "Docs", "new.bin")));
    }

    /// <summary>A legacy v1 manifest (records at the root) with a null value: converted, the exact bytes kept in .v1.backup, no fault.</summary>
    [Fact]
    public async Task LegacyV1ManifestWithANullRecord()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        var p = await f.LocalAsync("Docs/p.bin", [5]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/p.bin", [6]), [6]);
        var legacy = new Dictionary<string, InstalledRecord?>
        {
            [SafePaths.Key("Docs/p.bin")] = new("Docs/p.bin", p.Hashes.Sha256, "old", "e", DateTimeOffset.UnixEpoch, Fixture.Remote("Docs/p.bin", [0])),
            ["DOCS/GHOST.BIN"] = null
        };
        await File.WriteAllTextAsync(ManifestPath(workspace), JsonSerializer.Serialize(legacy, JsonFiles.Options));
        byte[] original = await File.ReadAllBytesAsync(ManifestPath(workspace));
        CheckOutcome? outcome = null;
        NotAFault(await Record.ExceptionAsync(async () => outcome = await new DiffService(remote).CheckAsync(Fixture.Site, f.Root, null, default, Pin)));
        Assert.Equal(original, await File.ReadAllBytesAsync(ManifestPath(workspace) + ".v1.backup"));
        Assert.Equal(Provenance.Pristine, DiffService.Classify(outcome!.Scan.Entries, outcome.Scan.Installed!)[SafePaths.Key("Docs/p.bin")]);
    }
}

/// <summary>The CLI: a null record must not make compare exit 1 (programming fault).</summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class NullManifestRecordCliTests : IDisposable
{
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string dir = Path.Combine(Path.GetTempPath(), "spdiff-qaclassifyv-" + Guid.NewGuid().ToString("N"));
    public NullManifestRecordCliTests() { Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(dir, "preferences.json")); }
    public void Dispose() { Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous); Directory.Delete(dir, true); }

    [Fact]
    public async Task CliCompareWithAnUnrelatedNullRecordDoesNotExit1()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Docs/b.bin", [2]);
        var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/b.bin", [3]), [3]);
        await File.WriteAllTextAsync(Path.Combine(workspace.DataRoot, "installed-manifest.json"), "{\"FormatVersion\":2,\"LastSequence\":0,\"Records\":{\"DOCS/GHOST.BIN\":null}}");
        using var stdout = new StringWriter(); using var stderr = new StringWriter(); using var stdin = new StringReader("");
        var cli = new CommandLine(stdin, stdout, stderr, true, (_, _, _) => "test.log", "1.5.0")
        { Connect = (_, _, _, _) => Task.FromResult(new CliSession(remote, new string('A', 64), [])) };
        int code = await cli.RunAsync(["compare", "--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com",
            "--client-id", "11111111-1111-1111-1111-111111111111", "--format", "json"], default);
        Assert.True(code is 0 or 4, $"exit {code}: {stdout}{stderr}");
    }
}
