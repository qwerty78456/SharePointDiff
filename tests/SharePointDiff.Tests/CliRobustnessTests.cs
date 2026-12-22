using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>QA verifier (1.5.0, area "cli"): reproductions of the tester's findings on library-selection.json and Explain,
/// plus extra checks of the fix and of the behaviour it must keep.</summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class CliRobustnessTests : IDisposable
{
    private const string Client = "11111111-1111-1111-1111-111111111111";
    private const string UnicodeFile = "Docs/Bản vẽ 東京.txt";
    private const string Generic = "The operation could not complete. Check the diagnostic log or report.";
    private static string Account => new('A', 64);
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string settings = Path.Combine(Path.GetTempPath(), "spdiff-qacliv-" + Guid.NewGuid().ToString("N"));

    public CliRobustnessTests()
    {
        Directory.CreateDirectory(settings);
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(settings, "preferences.json"));
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous);
        if (Directory.Exists(settings)) Directory.Delete(settings, true);
    }

    // ---- Finding 1: library-selection.json that parses but holds nulls (tester's tests, copied verbatim) -------------

    /// <summary>Control: a selection that is not JSON is AgentNotReady unless --library is given (unchanged since 1.4.1).</summary>
    [Fact]
    public async Task DamagedLibrarySelectionIsAgentNotReadyUnlessLibraryIsGiven()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string selection = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(selection, "{ not json");
        var failed = await Run(remote, ["compare", .. Connection(mirror)]);
        Assert.Equal(2, failed.Code);
        Assert.Equal("AgentNotReady", failed.Error);
        Assert.Equal(selection, failed.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Contains("--library", failed.Json.GetProperty("error").GetProperty("reason").GetString());
        Assert.Equal(0, remote.InventoryCalls);
        var explicitLibrary = await Run(remote, ["compare", "--library", "LIST", .. Connection(mirror)]);
        Assert.Equal(0, explicitLibrary.Code);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(selection));
    }

    [Theory]
    [InlineData("{\"Known\":[\"list\"],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    [InlineData("{\"Known\":[\"list\"],\"Included\":[\"list\",null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    public async Task LibrarySelectionWithNullIdIsAgentNotReady(string content)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        await File.WriteAllTextAsync(Path.Combine(dataRoot, LibrarySelectionStore.FileName), content);
        var result = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.Equal("AgentNotReady", result.Error);
        Assert.Equal(2, result.Code);
        Assert.Equal(0, remote.Downloads);
    }

    [Fact]
    public async Task NullIncludedSelectionDoesNotWidenApplyScope()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Docs/in.txt", [1]), [1]);
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string selection = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(selection, "{\"Known\":[\"list\",\"other\"],\"Included\":[\"list\"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var scoped = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.Equal(0, scoped.Code);
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")));
        File.Delete(Path.Combine(mirror.Root, "Docs", "in.txt"));
        await File.WriteAllTextAsync(selection, "{\"Known\":[\"list\",\"other\"],\"Included\":null,\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var damaged = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")), "a damaged selection widened apply to the excluded library");
        Assert.Equal(2, damaged.Code);
        Assert.Equal("AgentNotReady", damaged.Error);
    }

    [Fact]
    public async Task MainWindowSelectionMergeHealsNullIds()
    {
        using var mirror = new Fixture();
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        string path = Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(path, "{\"Known\":[\"list\",null],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        LibrarySelection? before;
        try { before = LibrarySelectionStore.Read(workspace.DataRoot); } catch (OperationException) { before = null; }
        var merged = LibrarySelectionStore.Merge(before, [Fixture.Library], [Fixture.Library], DateTimeOffset.Now);
        await LibrarySelectionStore.WriteAsync(workspace, merged, default);
        Assert.Equal(["list"], LibrarySelectionStore.Read(workspace.DataRoot)!.Included);
    }

    [Fact]
    public async Task CheckAsyncWithNullSelectionIdIsAgentNotReady()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        await File.WriteAllTextAsync(Path.Combine(dataRoot, LibrarySelectionStore.FileName), "{\"Known\":null,\"Included\":[\"list\"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => new DiffService(remote).CheckAsync(Fixture.Site, mirror.Root, null, CancellationToken.None));
        Assert.Equal("AgentNotReady", Assert.IsType<OperationException>(ex).Code);
    }

    // ---- Finding 1: verifier's extra checks ----------------------------------------------------------------------------

    /// <summary>"{}" is the commonest hand-edit residue: both lists null. CLI must not widen to every library, the logon check must not fault.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Known\":[\"list\"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    [InlineData("{\"Known\":[\"list\"],\"Included\":[\" \"],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}")]
    [InlineData("null")]
    public async Task ParsedButInvalidSelectionIsAgentNotReadyEverywhere(string content)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string path = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        await File.WriteAllTextAsync(path, content);
        var applied = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")), "a damaged selection widened apply");
        Assert.Equal((2, "AgentNotReady"), (applied.Code, applied.Error));
        Assert.Equal(path, applied.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Equal(0, remote.InventoryCalls);
        var check = await Assert.ThrowsAnyAsync<Exception>(() => new DiffService(remote).CheckAsync(Fixture.Site, mirror.Root, null, CancellationToken.None));
        Assert.Equal("AgentNotReady", Assert.IsType<OperationException>(check).Code);
        Assert.Equal(content, await File.ReadAllTextAsync(path)); // the CLI and the check never rewrite it
    }

    /// <summary>The AgentNotReady hint ("pass --library") must actually work for the null-ID shape, and the CLI leaves the file alone.</summary>
    [Fact]
    public async Task ExplicitLibraryBypassesNullIdSelection()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string dataRoot = Workspace.DataRootFor(Fixture.Site, mirror.Root);
        Directory.CreateDirectory(dataRoot);
        string path = Path.Combine(dataRoot, LibrarySelectionStore.FileName);
        const string content = "{\"Known\":[\"list\"],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}";
        await File.WriteAllTextAsync(path, content);
        var applied = await Run(remote, ["apply", "--library", "LIST", .. Connection(mirror)]);
        Assert.Equal(0, applied.Code);
        Assert.Equal(1, remote.Downloads);
        Assert.Equal(content, await File.ReadAllTextAsync(path));
    }

    /// <summary>After the main window heals the file, the CLI uses the healed group: the other library stays excluded.</summary>
    [Fact]
    public async Task HealedSelectionScopesTheCliAgain()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        var other = new LibraryInfo("other", "drive2", "Other", "/sites/review/Other", "Other", 1);
        remote.Libraries.Add(other);
        remote.Add(Fixture.Remote("Docs/in.txt", [1]), [1]);
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        await File.WriteAllTextAsync(Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName),
            "{\"Known\":[null],\"Included\":[\"list\",null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        LibrarySelection? before;
        try { before = LibrarySelectionStore.Read(workspace.DataRoot); } catch (OperationException) { before = null; }
        await LibrarySelectionStore.WriteAsync(workspace, LibrarySelectionStore.Merge(before, [Fixture.Library, other], [Fixture.Library], DateTimeOffset.Now), default);
        var applied = await Run(remote, ["apply", .. Connection(mirror)]);
        Assert.Equal(0, applied.Code);
        Assert.True(File.Exists(Path.Combine(mirror.Root, "Docs", "in.txt")));
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")));
    }

    /// <summary>Legacy import with a null-ID selection imports nothing (SettingsRead before the fix, AgentNotReady after; both are handled by the history window).</summary>
    [Fact]
    public async Task LegacyImportWithNullIdSelectionImportsNothing()
    {
        string mirrorRoot = Path.Combine(settings, "mirror");
        Directory.CreateDirectory(mirrorRoot);
        string legacy = Path.Combine(settings, "settings.json");
        await JsonFiles.WriteAsync(legacy, new UserSettings
        {
            Profiles = [new("Legacy", "contoso.onmicrosoft.com", Client)], SiteUrl = Fixture.Site, LocalRoot = mirrorRoot
        });
        var workspace = new Workspace(Fixture.Site, mirrorRoot);
        await File.WriteAllTextAsync(Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName),
            "{\"Known\":[\"list\"],\"Included\":[null],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}");
        var error = Assert.Throws<OperationException>(() => LegacyImport.Preview(legacy));
        Assert.Contains(error.Code, new[] { "SettingsRead", "AgentNotReady" });
        Assert.False(File.Exists(CatalogStore.ProfilesPath));
        Assert.False(File.Exists(CatalogStore.HistoryPath));
    }

    /// <summary>Valid files written by Merge (every version since 1.1.0) still read unchanged, GUIDs in any casing included.</summary>
    [Fact]
    public async Task ValidSelectionsStillRead()
    {
        using var mirror = new Fixture();
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        string guid = Guid.NewGuid().ToString("B").ToUpperInvariant();
        await File.WriteAllTextAsync(Path.Combine(workspace.DataRoot, LibrarySelectionStore.FileName),
            $"{{\"Known\":[\"{guid}\",\"list\"],\"Included\":[],\"ComparedAt\":\"2026-12-01T00:00:00Z\"}}");
        var read = LibrarySelectionStore.Read(workspace.DataRoot)!;
        Assert.Equal([guid, "list"], read.Known);
        Assert.Empty(read.Included);
        Assert.Null(LibrarySelectionStore.Read(Path.Combine(workspace.DataRoot, "missing")));
    }

    // ---- Finding 2: Explain (tester's tests, copied verbatim) -----------------------------------------------------------

    [Fact]
    public void ExplainCoversEveryCodeTheCliCanPrint()
    {
        var explain = typeof(CommandLine).GetMethod("Explain", BindingFlags.NonPublic | BindingFlags.Static)!;
        var codes = SourceCodes("SharePointDiff.Core", "SharePointDiff.Cli");
        Assert.Contains("BackgroundCheckOff", codes); Assert.Contains("PinnedTargetChanged", codes); Assert.Contains("MetadataStoreCorrupt", codes);
        string[] appOnly = ["PinnedHistoryMissing", "PinnedProfileMissing", "PinnedLibraryMissing", "ImportProfileConflict", "HashCacheMismatch",
            "DeltaExpired", "SelectionCancelled"];
        var generic = codes.Except(appOnly).Where(c => (string)explain.Invoke(null, [c])! == Generic).ToArray();
        Assert.True(generic.Length == 0, "Explain falls back to the generic text for: " + string.Join(", ", generic));
    }

    [Fact]
    public async Task StoppedApplyTextNamesTheReason()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        remote.OnDownload = _ => throw new OperationException("MetadataStoreCorrupt");
        var result = await Run(remote, ["apply", .. Connection(mirror)], json: false);
        Assert.Equal(5, result.Code);
        string line = result.Stderr.Split('\n').Single(l => l.StartsWith("Apply stopped:", StringComparison.Ordinal));
        Assert.DoesNotContain(Generic, line);
    }

    // ---- Finding 2: verifier's extra checks ----------------------------------------------------------------------------

    /// <summary>Every Explain text stays printable ASCII (the CLI promise), including any added by the fix.</summary>
    [Fact]
    public void ExplainTextsAreAscii()
    {
        var explain = typeof(CommandLine).GetMethod("Explain", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (string code in SourceCodes("SharePointDiff.Core", "SharePointDiff.Cli"))
            Assert.All((string)explain.Invoke(null, [code])!, c => Assert.True(c is >= ' ' and <= '~', $"non-ASCII in {code}"));
    }

    /// <summary>End to end: an interrupted replacement found by a CLI compare is explained, not reported as an unknown failure (exit 4).</summary>
    [Fact]
    public async Task InterruptedCommitIsExplainedInCliCompare()
    {
        using var mirror = new Fixture();
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        var local = await mirror.LocalAsync("Docs/a.txt", [9]);
        var remote = new FakeRemote();
        var file = Fixture.Remote(local.RelativePath, [1]);
        remote.Add(file, [1]);
        string run = workspace.CreateRun();
        await JsonFiles.WriteAsync(Path.Combine(run, "intents", JsonFiles.StableId(local.RelativePath) + ".json"),
            new CommitIntent(local.RelativePath, null, "old", "new", file));
        var result = await Run(remote, ["compare", .. Connection(mirror)], json: false);
        Assert.Equal(4, result.Code);
        string line = result.Stderr.Split('\n').Single(l => l.Contains("[InterruptedCommit:", StringComparison.Ordinal));
        Assert.DoesNotContain(Generic, line);
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(local.FullPath));
    }

    // ---- helpers ------------------------------------------------------------------------------------------

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        Assert.NotNull(dir); return dir!.FullName;
    }

    /// <summary>Same extraction as ResourceTests.EveryErrorCodeHasLocalizedString, over the given projects.</summary>
    private static SortedSet<string> SourceCodes(params string[] projects)
    {
        var direct = new[]
        {
            @"OperationException\(\s*""(\w+)""", @"(?:issues|Issues)\.Add\(new\(""(\w+)""", @"(?:Issue|problem)\s*\??=\s*new\(""(\w+)""",
            @"\?\s*new\(""(\w+)""", @"new OperationIssue\(""(\w+)""", @"FailAsync\(\w+, \w+, ""(\w+)""\)"
        };
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string project in projects)
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", project), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
                foreach (string line in File.ReadLines(file))
                {
                    foreach (string pattern in direct) foreach (Match m in Regex.Matches(line, pattern)) codes.Add(m.Groups[1].Value);
                    foreach (string anchor in new[] { "op.Code", "?.Code ??", "OperationException(status", "Code: \"", "ShowProblem(" })
                        for (int at = line.IndexOf(anchor, StringComparison.Ordinal); at >= 0; at = line.IndexOf(anchor, at + anchor.Length, StringComparison.Ordinal))
                        {
                            string tail = line[at..]; int stop = tail.IndexOfAny([';', '}']); if (stop >= 0) tail = tail[..stop];
                            foreach (Match m in Regex.Matches(tail, @"""([A-Z][A-Za-z]+)""")) codes.Add(m.Groups[1].Value);
                        }
                }
        codes.RemoveWhere(c => c is "Applying" or "Hashing" or "Downloading" or "Verified" or "Error");
        return codes;
    }

    /// <summary>The folder rules belong to the window and the tray agent. The command line reads every file of the chosen libraries,
    /// so scripts, exit codes and saved plans do not depend on them, not even on a damaged file.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{\"Version\":1,\"Enabled\":true,\"Rules\":[{\"Pattern\":\"Recordings\"}]}")]
    [InlineData("{ broken")]
    public async Task CliIgnoresSkipFolders(string? rules)
    {
        if (rules != null) await File.WriteAllTextAsync(CatalogStore.SkipFoldersPath, rules);
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote("Docs/Recordings/x.mp4", [1, 2]), [1, 2]);
        var compared = await Run(remote, ["compare", "--exit-code", .. Connection(mirror)]);
        Assert.Equal(10, compared.Code);
        var entry = Assert.Single(compared.Json.GetProperty("data").GetProperty("entries").EnumerateArray());
        Assert.Equal(("Docs/Recordings/x.mp4", "MissingLocal"), (entry.GetProperty("path").GetString(), entry.GetProperty("status").GetString()));
        Assert.Equal(0, (await Run(remote, ["apply", .. Connection(mirror)])).Code);
        Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(Path.Combine(mirror.Root, "Docs", "Recordings", "x.mp4")));
        Assert.Equal(rules, File.Exists(CatalogStore.SkipFoldersPath) ? await File.ReadAllTextAsync(CatalogStore.SkipFoldersPath) : null);
    }

    private static string[] Connection(Fixture f) =>
        ["--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com", "--client-id", Client];

    private sealed record RunResult(int Code, string Text, string Stderr)
    {
        public JsonElement Json { get { using var doc = JsonDocument.Parse(Text); return doc.RootElement.Clone(); } }
        public string? Error => Json.GetProperty("error").GetProperty("code").GetString();
    }

    private static async Task<RunResult> Run(FakeRemote remote, string[] args, bool json = true)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader("");
        var cli = new CommandLine(stdin, stdout, stderr, true, (_, _, _) => "test.log", "1.5.0")
        {
            Connect = (_, _, _, _) => Task.FromResult(new CliSession(remote, Account, []))
        };
        int code = await cli.RunAsync(json ? [.. args, "--format", "json"] : args, CancellationToken.None);
        return new(code, stdout.ToString(), stderr.ToString());
    }
}
