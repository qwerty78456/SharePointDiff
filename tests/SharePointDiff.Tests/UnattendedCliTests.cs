using System.Text.Json;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>Runs without a person at the screen: a mirror in use, a history file that cannot be used, a mirror on a network share.</summary>
[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class UnattendedCliTests : IDisposable
{
    private const string Client = "11111111-1111-1111-1111-111111111111";
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string settings = Path.Combine(Path.GetTempPath(), "spdiff-unattended-" + Guid.NewGuid().ToString("N"));

    public UnattendedCliTests()
    {
        Directory.CreateDirectory(settings);
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(settings, "preferences.json"));
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous);
        if (Directory.Exists(settings)) Directory.Delete(settings, true);
    }

    // ---- A mirror in use ----------------------------------------------------------------------------

    [Fact]
    public async Task BusyMirrorIsWaitedForAndSaysSoOnce()
    {
        using var mirror = new Fixture(); var remote = Remote();
        var held = WorkspaceLock.Acquire(new Workspace(Fixture.Site, mirror.Root));
        var release = Task.Run(async () => { await Task.Delay(1500); held.Dispose(); });
        var result = await Run(remote, ["apply", .. OneOff(mirror)]);
        await release;
        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(Path.Combine(mirror.Root, "Docs", "a.txt")));
        Assert.Single(result.Stderr.Split('\n'), l => l.Contains("in use", StringComparison.Ordinal));
    }

    /// <summary>Another operation cannot take the mirror while the command asks its questions, so the finished Compare is never wasted.</summary>
    [Fact]
    public async Task MirrorStaysLockedFromCompareToApply()
    {
        using var mirror = new Fixture(); var remote = Remote();
        var local = await mirror.LocalAsync("Docs/edit.txt", [1]); remote.Add(Fixture.Remote(local.RelativePath, [2]), [2]);
        var workspace = new Workspace(Fixture.Site, mirror.Root); WorkspaceLock? intruder = null; string? refused = null;
        var answers = new Answers(() =>
        {
            try { intruder = WorkspaceLock.Acquire(workspace); } catch (OperationException ex) { refused = ex.Code; }
            return "y";
        });
        var result = await Run(remote, ["apply", "--overwrite", "ask", .. OneOff(mirror)], input: answers);
        intruder?.Dispose();
        Assert.Equal("WorkspaceBusy", refused);
        Assert.Equal(0, result.Code);
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(local.FullPath));
        WorkspaceLock.Acquire(workspace).Dispose(); // released at the end
    }

    [Fact]
    public async Task MirrorThatStaysBusyEndsAsBeforeAndCtrlCEndsTheWait()
    {
        using var mirror = new Fixture(); var remote = Remote();
        using var held = WorkspaceLock.Acquire(new Workspace(Fixture.Site, mirror.Root));
        var busy = await Run(remote, ["compare", .. OneOff(mirror)], lockWait: TimeSpan.FromMilliseconds(700));
        Assert.Equal((5, "WorkspaceBusy"), (busy.Code, busy.Error));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var cancelled = await Run(remote, ["compare", .. OneOff(mirror)], ct: stop.Token);
        Assert.Equal((130, "Cancelled"), (cancelled.Code, cancelled.Error));
        Assert.Equal(0, remote.InventoryCalls);
    }

    /// <summary>The help names the wait, so a change of one must change the other.</summary>
    [Theory]
    [InlineData("libraries")]
    [InlineData("compare")]
    [InlineData("apply")]
    public async Task HelpNamesTheWait(string command)
    {
        var help = await Run(new FakeRemote(), [command, "--help"]);
        var cli = new CommandLine(TextReader.Null, TextWriter.Null, TextWriter.Null, true, (_, _, _) => "", "x");
        Assert.Contains($"waits up to {cli.LockWait.TotalMinutes:0} minutes", help.Text);
    }

    [Fact]
    public async Task HeldLockMustBeForTheSameMirrorAndStillOpen()
    {
        using var mirror = new Fixture(); using var other = new Fixture(); var service = new DiffService(Remote());
        using var wrong = WorkspaceLock.Acquire(new Workspace(Fixture.Site, other.Root));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConnectWithWarningsAsync(Fixture.Site, mirror.Root, default, wrong));
        var closed = WorkspaceLock.Acquire(new Workspace(Fixture.Site, mirror.Root)); closed.Dispose();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ScanAsync(Fixture.Site, mirror.Root, [Fixture.Library], null, default, held: closed));
    }

    // ---- history.json -------------------------------------------------------------------------------

    [Fact]
    public async Task HistoryThatIsBusyAfterTheCompareKeepsTheResult()
    {
        using var mirror = new Fixture(); var remote = Remote(); await ProfileAsync(); FileStream? held = null;
        var hook = new Hook(remote, () => held = new FileStream(CatalogStore.HistoryPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        var result = await Run(hook, ["compare", .. Saved(mirror)]);
        held!.Dispose();
        Assert.Equal(0, result.Code);
        Assert.Equal(1, result.Json.GetProperty("data").GetProperty("counts").GetProperty("MissingLocal").GetInt32());
        var warning = Assert.Single(result.Json.GetProperty("warnings").EnumerateArray());
        Assert.Equal("SettingsBusy", warning.GetProperty("code").GetString());
        Assert.StartsWith(CatalogStore.HistoryPath, warning.GetProperty("path").GetString());
        Assert.Contains("SettingsBusy", result.Stderr);
    }

    [Fact]
    public async Task DamagedHistoryDoesNotStopACompareThatNamesItsConnection()
    {
        using var mirror = new Fixture(); var remote = Remote(); await ProfileAsync();
        await File.WriteAllTextAsync(CatalogStore.HistoryPath, "{ broken");
        var result = await Run(remote, ["compare", .. Saved(mirror)]);
        Assert.Equal(0, result.Code);
        var warning = Assert.Single(result.Json.GetProperty("warnings").EnumerateArray());
        Assert.Equal("SettingsRead", warning.GetProperty("code").GetString());
        Assert.Contains("every library is in scope", warning.GetProperty("message").GetString());
        Assert.Equal("{ broken", await File.ReadAllTextAsync(CatalogStore.HistoryPath));
    }

    /// <summary>The saved group is unknown, so installing more libraries would widen it without a word. Only --library or --file decide: the group of the window is another one.</summary>
    [Fact]
    public async Task DamagedHistoryNeverWidensAnApplyOrASavedPlan()
    {
        using var mirror = new Fixture(); var remote = Remote(); await ProfileAsync();
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        await File.WriteAllTextAsync(CatalogStore.HistoryPath, "{ broken");
        await LibrarySelectionStore.WriteAsync(new Workspace(Fixture.Site, mirror.Root), new(["list", "other"], ["list", "other"], DateTimeOffset.Now), default);
        string plan = Path.Combine(settings, "plan.json");
        foreach (string[] command in new[] { new[] { "apply" }, ["compare", "--save-plan", plan] })
        {
            var refused = await Run(remote, [.. command, .. Saved(mirror)]);
            Assert.Equal((2, "SettingsRead"), (refused.Code, refused.Error));
            Assert.Contains("--library", refused.Json.GetProperty("error").GetProperty("reason").GetString());
            Assert.DoesNotContain("every library is in scope", Assert.Single(refused.Json.GetProperty("warnings").EnumerateArray()).GetProperty("message").GetString());
        }
        Assert.False(File.Exists(plan)); Assert.Equal(0, remote.InventoryCalls);
        Assert.Equal(0, (await Run(remote, ["apply", "--file", "Docs/a.txt", .. Saved(mirror)])).Code);
        File.Delete(Path.Combine(mirror.Root, "Docs", "a.txt"));
        Assert.Equal(0, (await Run(remote, ["apply", "--library", "list", .. Saved(mirror)])).Code);
        Assert.True(File.Exists(Path.Combine(mirror.Root, "Docs", "a.txt")));
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")));
        Assert.Equal("{ broken", await File.ReadAllTextAsync(CatalogStore.HistoryPath));
    }

    /// <summary>The window compared fewer libraries. "Everything matches" (exit 0) must not be said of those only.</summary>
    [Fact]
    public async Task DamagedHistoryNeverNarrowsACompare()
    {
        using var mirror = new Fixture(); var remote = new FakeRemote(); await ProfileAsync();
        var local = await mirror.LocalAsync("Docs/a.txt", [5]); remote.Add(Fixture.Remote(local.RelativePath, [5]), [5]);
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        await LibrarySelectionStore.WriteAsync(new Workspace(Fixture.Site, mirror.Root), new(["list", "other"], ["list"], DateTimeOffset.Now), default);
        Assert.Equal(10, (await Run(remote, ["compare", "--exit-code", "--library", "list", "--library", "other", .. Saved(mirror)])).Code);
        await File.WriteAllTextAsync(CatalogStore.HistoryPath, "{ broken");
        Assert.Equal(10, (await Run(remote, ["compare", "--exit-code", .. Saved(mirror)])).Code);
    }

    [Fact]
    public async Task BusyHistoryIsStillReadForTheSavedLibraries()
    {
        using var mirror = new Fixture(); var remote = Remote(); await ProfileAsync();
        remote.Libraries.Add(new("other", "drive2", "Other", "/sites/review/Other", "Other", 1));
        remote.Add(Fixture.Remote("Other/out.txt", [2]) with { LibraryId = "other", DriveId = "drive2" }, [2]);
        Assert.Equal(0, (await Run(remote, ["compare", "--library", "list", .. Saved(mirror)])).Code);
        using var held = new FileStream(CatalogStore.HistoryPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var result = await Run(remote, ["apply", .. Saved(mirror)]);
        Assert.Equal(0, result.Code);
        Assert.Equal("SettingsBusy", Assert.Single(result.Json.GetProperty("warnings").EnumerateArray()).GetProperty("code").GetString());
        Assert.True(File.Exists(Path.Combine(mirror.Root, "Docs", "a.txt")));
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Other", "out.txt")));
    }

    /// <summary>Without --site or --root the connection itself comes from the file: there is nothing to go on with.</summary>
    [Fact]
    public async Task DamagedHistoryStillStopsACommandThatNeedsIt()
    {
        using var mirror = new Fixture(); await ProfileAsync(); await File.WriteAllTextAsync(CatalogStore.HistoryPath, "{ broken");
        var result = await Run(Remote(), ["compare", "--site", Fixture.Site]);
        Assert.Equal((2, "SettingsRead"), (result.Code, result.Error));
    }

    // ---- A mirror on a network share ----------------------------------------------------------------

    /// <summary>Uses the administrative share of this PC, so nothing leaves it. Without access to that share there is nothing to test.</summary>
    [Fact]
    public async Task NetworkShareMirrorIsUpdatedAndBackedUp()
    {
        using var mirror = new Fixture(); string? unc = Share(mirror.Root); if (unc == null) return;
        var remote = Remote(); var local = await mirror.LocalAsync("Docs/edit.txt", [1]); remote.Add(Fixture.Remote(local.RelativePath, [2]), [2]);
        string[] connection = ["--site", Fixture.Site, "--root", unc, "--tenant", "contoso.onmicrosoft.com", "--client-id", Client];
        var result = await Run(remote, ["apply", "--overwrite", "all", .. connection]);
        Assert.Equal(0, result.Code);
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(local.FullPath));
        Assert.True(File.Exists(Path.Combine(mirror.Root, "Docs", "a.txt")));
        string backup = result.Json.GetProperty("data").GetProperty("transfers").EnumerateArray().Select(t => t.GetProperty("backupPath").GetString()).Single(p => p != null)!;
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(backup));
    }

    [Fact]
    public async Task FullNetworkShareIsDiskFull()
    {
        using var mirror = new Fixture(); string? unc = Share(mirror.Root); if (unc == null) return;
        var huge = new DiffEntry { RelativePath = "Docs/huge.bin", Status = DiffStatus.MissingLocal, Remote = Fixture.Remote("Docs/huge.bin", [1]) with { Size = long.MaxValue / 8 } };
        var ex = await Assert.ThrowsAsync<OperationException>(() => new SyncEngine(new FakeRemote()).ApplyAsync(Fixture.Scan(unc, huge), Fixture.Plan(new WorkItem(huge, false)), null, default));
        Assert.Equal("DiskFull", ex.Code);
    }

    [Fact]
    public void FreeSpaceOfAMissingFolderIsAnExpectedFailure()
    {
        using var mirror = new Fixture();
        Assert.True(NativeFileInfo.FreeBytes(mirror.Root) > 0);
        string deep = mirror.Root; while (deep.Length < 300) deep = Path.Combine(deep, new string('x', 40));
        Directory.CreateDirectory(deep); Assert.True(NativeFileInfo.FreeBytes(deep) > 0); // also where Windows long paths are off
        if (Share(deep) is { } share) Assert.True(NativeFileInfo.FreeBytes(share) > 0);
        Assert.Throws<IOException>(() => NativeFileInfo.FreeBytes(Path.Combine(mirror.Root, "missing")));
    }

    // ---- Who sees the console -------------------------------------------------------------------------

    [Theory]
    // A normal console window, Windows Terminal, and both with the output sent to a file.
    [InlineData("c", "c", "c", ConsoleWindow.Visible, true, true, true, true, false, false)]
    [InlineData("c", "c", "c", ConsoleWindow.Terminal, true, true, true, true, false, false)]
    [InlineData("c", "r", "c", ConsoleWindow.Visible, true, true, false, false, false, false)]
    [InlineData("r", "c", "c", ConsoleWindow.Terminal, true, true, false, false, false, false)]
    // No console (Windows 11 24H2 without a parent console), a hidden console, and one stream sent to a file there.
    [InlineData("n", "n", "n", ConsoleWindow.None, true, true, false, false, true, true)]
    [InlineData("c", "c", "c", ConsoleWindow.Hidden, true, true, false, false, true, true)]
    [InlineData("c", "r", "c", ConsoleWindow.Hidden, true, true, false, false, false, true)]
    [InlineData("n", "r", "r", ConsoleWindow.None, true, true, false, false, false, false)]
    // A task in the background session has a console window that no screen shows.
    [InlineData("c", "c", "c", ConsoleWindow.Visible, false, false, false, false, true, true)]
    // SSH: someone reads the terminal, but a browser would open on a desktop nobody sees.
    [InlineData("c", "c", "c", ConsoleWindow.Terminal, false, false, true, false, false, false)]
    // The PC is locked.
    [InlineData("c", "c", "c", ConsoleWindow.Visible, true, false, true, false, false, false)]
    public void BrowserAndOutputFollowWhoCanSeeTheConsole(string input, string output, string error, ConsoleWindow window, bool userSession, bool desktopInUse,
        bool ask, bool browser, bool outputLost, bool errorLost)
    {
        static StandardStream Of(string s) => s switch { "c" => StandardStream.Console, "r" => StandardStream.Redirected, _ => StandardStream.None };
        var host = new ConsoleHost(Of(input), Of(output), Of(error), window, userSession, desktopInUse);
        Assert.Equal((ask, browser, outputLost, errorLost), (host.CanAsk, host.CanOpenBrowser, host.OutputIsLost, host.ErrorIsLost));
    }

    /// <summary>In an SSH terminal questions work and sign-in uses the saved session only.</summary>
    [Fact]
    public async Task TerminalWithoutADesktopAsksButNeverSignsInWithTheBrowser()
    {
        using var mirror = new Fixture(); var remote = Remote();
        var local = await mirror.LocalAsync("Docs/edit.txt", [1]); remote.Add(Fixture.Remote(local.RelativePath, [2]), [2]);
        bool? browser = null;
        var result = await Run(remote, ["apply", "--overwrite", "ask", .. OneOff(mirror)], input: new StringReader("y\n"), allowBrowser: false, onConnect: b => browser = b);
        Assert.Equal(0, result.Code); Assert.False(browser);
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(local.FullPath));
        Assert.DoesNotContain("Signing in", result.Stderr);
    }

    [Fact]
    public async Task OutputNobodySeesGoesToAFileAndOldRunsAreRemoved()
    {
        string logs = Path.Combine(settings, "logs"); Directory.CreateDirectory(logs);
        for (int i = 0; i < 25; i++)
            foreach (string kind in new[] { "out", "err" })
                File.WriteAllText(Path.Combine(logs, OutputCopy.BaseName(new DateTime(2026, 1, 1).AddDays(i), 7) + "." + kind + ".txt"), "old");
        foreach (string mine in new[] { "cli-notes.txt", "error-1.txt" }) File.WriteAllText(Path.Combine(logs, mine), "keep");
        string path = Path.Combine(logs, OutputCopy.BaseName(new DateTime(2026, 12, 23), 8) + ".out.txt");
        using var console = new StringWriter();
        using (var copy = new OutputCopy(console, () => path))
        {
            Assert.False(File.Exists(path)); // nothing to say, no file
            var cli = new CommandLine(TextReader.Null, copy, TextWriter.Null, true, (_, _, _) => "test.log", "1.6.1");
            Assert.Equal(0, await cli.RunAsync(["profile", "list", "--format", "json"], default));
        }
        Assert.Equal(console.ToString(), await File.ReadAllTextAsync(path));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path)); Assert.Equal(0, json.RootElement.GetProperty("exitCode").GetInt32());
        var left = Directory.GetFiles(logs, "cli-2*").Select(p => Path.GetFileName(p)!).ToArray();
        Assert.Equal(1 + 2 * (OutputCopy.KeepRuns - 1), left.Length);
        Assert.DoesNotContain(left, n => string.CompareOrdinal(n, "cli-20260106") < 0);
        Assert.True(File.Exists(Path.Combine(logs, "cli-notes.txt"))); Assert.True(File.Exists(Path.Combine(logs, "error-1.txt")));
    }

    [Theory]
    [InlineData("blocked folder")]
    [InlineData("unusable settings path")]
    public void OutputFileThatCannotBeWrittenDoesNotStopTheCommand(string why)
    {
        string blocked = Path.Combine(settings, "logs"); File.WriteAllText(blocked, "a file where the folder should be");
        using var console = new StringWriter();
        using var copy = new OutputCopy(console, () => why == "blocked folder" ? Path.Combine(blocked, "cli.out.txt") : throw new ArgumentNullException("path1"));
        copy.WriteLine("one"); copy.WriteLine("two");
        Assert.Equal("one" + Environment.NewLine + "two" + Environment.NewLine, console.ToString());
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private static string? Share(string path)
    {
        string unc = @"\\localhost\" + path[0] + "$" + path[2..];
        return Directory.Exists(unc) ? unc : null;
    }
    private static FakeRemote Remote() { var remote = new FakeRemote(); remote.Add(Fixture.Remote("Docs/a.txt", [5]), [5]); return remote; }
    private static Task ProfileAsync() => CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, c => c.Save(new("Main", "contoso.onmicrosoft.com", Client)));
    private static string[] OneOff(Fixture f) => ["--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com", "--client-id", Client];
    private static string[] Saved(Fixture f) => ["--site", Fixture.Site, "--root", f.Root, "--profile", "Main"];

    private sealed class Answers(Func<string> answer) : TextReader { public override string ReadLine() => answer(); }
    private sealed class Hook(FakeRemote inner, Action beforeInventory) : IRemoteReader
    {
        public Task<IReadOnlyList<LibraryInfo>> GetLibrariesAsync(string site, IReadOnlyDictionary<string, string> maps, CancellationToken ct) => inner.GetLibrariesAsync(site, maps, ct);
        public Task<RemoteInventory> GetInventoryAsync(string site, IReadOnlyList<LibraryInfo> libraries, IProgress<OperationProgress>? progress, CancellationToken ct)
        { beforeInventory(); return inner.GetInventoryAsync(site, libraries, progress, ct); }
        public Task<RemoteFile> RefreshAsync(RemoteFile file, CancellationToken ct) => inner.RefreshAsync(file, ct);
        public Task<DownloadResult> DownloadAsync(RemoteFile file, string partial, IProgress<OperationProgress>? progress, CancellationToken ct) => inner.DownloadAsync(file, partial, progress, ct);
    }

    private sealed record RunResult(int Code, string Text, string Stderr)
    {
        public JsonElement Json { get { using var doc = JsonDocument.Parse(Text); return doc.RootElement.Clone(); } }
        public string? Error => Json.GetProperty("error").GetProperty("code").GetString();
    }
    private static async Task<RunResult> Run(IRemoteReader remote, string[] args, TextReader? input = null, TimeSpan? lockWait = null, bool allowBrowser = true,
        Action<bool>? onConnect = null, CancellationToken ct = default)
    {
        using var stdout = new StringWriter(); using var stderr = new StringWriter();
        var cli = new CommandLine(input ?? new StringReader(""), stdout, stderr, input == null, (_, _, _) => "test.log", "1.6.1")
        {
            Connect = (_, _, browser, _) => { onConnect?.Invoke(browser); return Task.FromResult(new CliSession(remote, new('A', 64), [])); },
            LockWait = lockWait ?? TimeSpan.FromMinutes(2), AllowBrowser = allowBrowser
        };
        int code = await cli.RunAsync([.. args, "--format", "json"], ct);
        return new(code, stdout.ToString(), stderr.ToString());
    }
}
