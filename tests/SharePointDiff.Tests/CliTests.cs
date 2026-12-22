using System.Text.Json;
using SharePointDiff.Cli;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

public sealed class CliTests
{
    private const string Client = "11111111-1111-1111-1111-111111111111";
    private static string Account => new('A', 64);
    private const string UnicodeFile = "Docs/Bản vẽ 東京.txt";

    [Fact]
    public async Task MappingWarningAppearsInCompareJsonAndConflictStopsBeforeInventory()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        string report = Path.Combine(workspace.DataRoot, "runs", "20261215", "scan.json");
        await JsonFiles.WriteAsync(report, new { SiteUrl = Fixture.Site, Libraries = new[] { Fixture.Library with { LocalFolder = "Old" } } });
        var compared = await Run(remote, ["compare", .. Connection(mirror)]);
        Assert.Equal(0, compared.Code);
        Assert.Equal("Old", Assert.Single(Assert.Single(compared.Data.GetProperty("mappingWarnings").EnumerateArray())
            .GetProperty("previousFolders").EnumerateArray()).GetString());
        Assert.Contains("library-mappings.json", compared.Stderr);

        remote.ResetCounters();
        remote.Libraries[0] = Fixture.Library with { Id = "new" };
        var conflict = await Run(remote, ["compare", .. Connection(mirror)]);
        Assert.Equal(5, conflict.Code);
        Assert.Equal("LibraryFolderCollision", conflict.Error);
        Assert.Equal("Docs (list, new)", conflict.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Equal(0, remote.InventoryCalls);
    }

    [Fact]
    public async Task CompareHasAsciiJsonAndReadsNoRemoteContent()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1, 2, 3]), [1, 2, 3]);
        await mirror.LocalAsync("Docs/keep.txt", [9]);
        var result = await Run(remote, ["compare", "--exit-code", .. Connection(mirror)]);

        Assert.Equal(10, result.Code);
        Assert.All(result.Text, c => Assert.True(char.IsAscii(c)));
        var data = result.Data;
        var entry = data.GetProperty("entries").EnumerateArray().First(e => e.GetProperty("status").GetString() == "MissingLocal");
        Assert.Equal(UnicodeFile, entry.GetProperty("path").GetString());
        Assert.Equal(3, data.GetProperty("estimate").GetProperty("networkBytes").GetInt64());
        Assert.Equal(0, remote.Downloads);
        Assert.True(File.Exists(Path.Combine(result.Json.GetProperty("reportDirectory").GetString()!, "metadata.csv")));
    }

    [Theory]
    [InlineData("keep", false, false, true)]
    [InlineData("selected", true, false, false)]
    [InlineData("all", true, true, true)]
    [InlineData("ask", true, false, true)]
    public async Task ApplyModesLeaveLocalOnlyAlone(string mode, bool replaceA, bool replaceB, bool add)
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        var a = await mirror.LocalAsync("Docs/a.txt", [1]);
        var b = await mirror.LocalAsync("Docs/b.txt", [2]);
        var localOnly = await mirror.LocalAsync("Docs/local.txt", [8]);
        remote.Add(Fixture.Remote(a.RelativePath, [3]), [3]);
        remote.Add(Fixture.Remote(b.RelativePath, [4]), [4]);
        remote.Add(Fixture.Remote(UnicodeFile, [5]), [5]);
        string[] files = mode == "selected" ? ["--file", a.RelativePath] : [];
        var result = await Run(remote, ["apply", "--overwrite", mode, ..files, ..Connection(mirror)],
            redirected: mode != "ask", input: "y\nn\n");

        Assert.Equal(0, result.Code);
        Assert.Equal(new byte[] { replaceA ? (byte)3 : (byte)1 }, await File.ReadAllBytesAsync(a.FullPath));
        Assert.Equal(new byte[] { replaceB ? (byte)4 : (byte)2 }, await File.ReadAllBytesAsync(b.FullPath));
        Assert.Equal(new byte[] { 8 }, await File.ReadAllBytesAsync(localOnly.FullPath));
        Assert.Equal(add, File.Exists(Path.Combine(mirror.Root, UnicodeFile)));
        foreach (var row in result.Data.GetProperty("transfers").EnumerateArray().Where(r => r.GetProperty("backupPath").ValueKind == JsonValueKind.String))
        {
            string backup = row.GetProperty("backupPath").GetString()!;
            Assert.Equal(row.GetProperty("oldSha256").GetString(), (await FileHashing.ComputeAsync(backup)).Sha256);
        }
        if (mode == "ask") Assert.Contains("Replace this file?", result.Stderr);
    }

    [Fact]
    public async Task ApprovedPlanSkipsChangedFilesAndNeverAddsNewCandidates()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        var old = await mirror.LocalAsync("Docs/edit.txt", [3]);
        remote.Add(Fixture.Remote(old.RelativePath, [4]), [4]);
        remote.Add(Fixture.Remote("Docs/remote.txt", [7]), [7]);
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        const string reuse = "Docs/local-reuse.txt";
        var other = await mirror.LocalAsync(reuse, [1]);
        string path = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "approved.json");
        var compared = await Run(remote, ["compare", "--overwrite", "all", "--save-plan", path, ..Connection(mirror)]);
        Assert.Equal(0, compared.Code);
        Assert.Equal(0, remote.Downloads);
        string planText = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("Metadata", planText);
        Assert.DoesNotContain("ReusePath", planText);

        await File.WriteAllBytesAsync(old.FullPath, [5]);
        var changed = Fixture.Remote("Docs/remote.txt", [7], etag: "same-hash-new-version");
        remote.Add(changed, [7]);
        remote.Add(Fixture.Remote("Docs/never-selected.txt", [6]), [6]);
        var applied = await Run(remote, ["apply", "--plan", path]);

        Assert.Equal(4, applied.Code);
        Assert.Equal(["FileChanged", "RemoteChanged"], applied.Data.GetProperty("skipped").EnumerateArray()
            .Select(r => r.GetProperty("code").GetString()!).Order().ToArray());
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(Path.Combine(mirror.Root, UnicodeFile)));
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(other.FullPath));
        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(old.FullPath));
        Assert.False(File.Exists(Path.Combine(mirror.Root, "Docs/never-selected.txt")));
        Assert.Equal(0, remote.Downloads);
        Assert.True(File.Exists(Path.Combine(applied.Json.GetProperty("reportDirectory").GetString()!, "cli-skipped.json")));
    }

    [Fact]
    public async Task WrongAccountAndWrongFolderAreRejectedBeforeInventory()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        string parent = Path.GetDirectoryName(mirror.Root)!;
        string path = Path.Combine(parent, "approved.json");
        Assert.Equal(0, (await Run(remote, ["compare", "--save-plan", path, ..Connection(mirror)])).Code);

        var wrongAccount = await Run(remote, ["apply", "--plan", path], account: new('B', 64));
        Assert.Equal(3, wrongAccount.Code);
        Assert.Equal("PlanAccountChanged", wrongAccount.Error);

        Directory.Move(mirror.Root, Path.Combine(parent, "old-mirror"));
        Directory.CreateDirectory(mirror.Root);
        var wrongFolder = await Run(remote, ["apply", "--plan", path]);
        Assert.Equal(2, wrongFolder.Code);
        Assert.Equal("PlanWorkspaceChanged", wrongFolder.Error);
        Assert.Equal(1, remote.InventoryCalls);
        Assert.Equal(0, remote.Downloads);
    }

    [Fact]
    public async Task ApplyRejectsVersionChangedAfterScanEvenWithSameHashInCache()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        var file = Fixture.Remote(UnicodeFile, [1]);
        remote.Add(file, [1]);
        Assert.Equal(0, (await Run(remote, ["apply", ..Connection(mirror)])).Code);
        File.Delete(Path.Combine(mirror.Root, UnicodeFile));
        remote.OnRefresh = _ => remote.Add(file with { ETag = "metadata-edit" }, [1]);
        var applied = await Run(remote, ["apply", ..Connection(mirror)]);
        Assert.Equal(4, applied.Code);
        Assert.Equal("RemoteChanged", applied.Data.GetProperty("transfers")[0].GetProperty("error").GetString());
        Assert.False(File.Exists(Path.Combine(mirror.Root, UnicodeFile)));
        Assert.Equal(1, remote.Downloads);
    }

    [Fact]
    public async Task RedirectedAskRefusesToConnectAndLockedWorkspaceReportsPath()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        int connectCalls = 0;
        var ask = await Run(remote, ["apply", "--overwrite", "ask", ..Connection(mirror)], onConnect: _ => connectCalls++);
        Assert.Equal(2, ask.Code);
        Assert.Equal(0, connectCalls);
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        using var lease = WorkspaceLock.Acquire(workspace);
        var locked = await Run(remote, ["apply", ..Connection(mirror)], onConnect: allowBrowser => Assert.False(allowBrowser), lockWait: TimeSpan.Zero);
        Assert.Equal(5, locked.Code);
        Assert.Equal("WorkspaceBusy", locked.Error);
        Assert.Equal(workspace.LockPath, locked.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Equal(0, remote.InventoryCalls);
    }

    [Fact]
    public async Task UserCancellationWritesApplyReportForCompletedFiles()
    {
        using var mirror = new Fixture();
        using var stop = new CancellationTokenSource();
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote(UnicodeFile, [1]), [1]);
        remote.OnDownload = _ => stop.Cancel();
        var result = await Run(remote, ["apply", ..Connection(mirror)], ct: stop.Token);
        Assert.Equal(130, result.Code);
        Assert.True(File.Exists(Path.Combine(result.Json.GetProperty("reportDirectory").GetString()!, "results.json")));
        Assert.False(File.Exists(Path.Combine(mirror.Root, UnicodeFile)));
    }

    [Fact]
    public async Task FileListRejectsUnsafePathWithLineNumber()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        string path = Path.Combine(Path.GetDirectoryName(mirror.Root)!, "file list.txt");
        await File.WriteAllLinesAsync(path, [UnicodeFile, "../outside.txt"]);
        var result = await Run(remote, ["apply", "--files-from", path, ..Connection(mirror)]);
        Assert.Equal(2, result.Code);
        Assert.Equal("InvalidFilePath", result.Error);
        Assert.EndsWith(", line 2", result.Json.GetProperty("error").GetProperty("path").GetString());
        Assert.Equal(0, remote.InventoryCalls);
    }

    private static string[] Connection(Fixture f) =>
        ["--site", Fixture.Site, "--root", f.Root, "--tenant", "contoso.onmicrosoft.com", "--client-id", Client];

    [Fact]
    public async Task CompareFileUsesTargetedReadAndLeavesFullInventoryUntouched()
    {
        using var f = new Fixture();
        var remote = new FakeRemote();
        var file = Fixture.Remote("Docs/Thử #1.png", [1, 2]);
        remote.Add(file, [1, 2]);
        await f.LocalAsync("Docs/Other.bin", [3, 4]);
        var result = await Run(remote, ["compare", "--file", file.RelativePath, ..Connection(f)]);
        Assert.Equal(0, result.Code);
        Assert.Equal(0, remote.InventoryCalls);
        Assert.Equal(0, remote.Downloads);
        Assert.DoesNotContain("Other.bin", result.Text);
        Assert.False(File.Exists(Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json")));
    }

    private sealed record RunResult(int Code, string Text, string Stderr)
    {
        public JsonElement Json
        {
            get { using var doc = JsonDocument.Parse(Text); return doc.RootElement.Clone(); }
        }
        public JsonElement Data => Json.GetProperty("data");
        public string? Error => Json.GetProperty("error").GetProperty("code").GetString();
    }

    private static async Task<RunResult> Run(FakeRemote remote, string[] args, bool redirected = true, string input = "",
        string? account = null, Action<bool>? onConnect = null, CancellationToken ct = default, TimeSpan? lockWait = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader(input);
        var cli = new CommandLine(stdin, stdout, stderr, redirected, (_, _, _) => "test.log", "1.3.0")
        {
            LockWait = lockWait ?? TimeSpan.FromMinutes(2),
            Connect = (_, _, interactive, _) =>
            {
                onConnect?.Invoke(interactive);
                return Task.FromResult(new CliSession(remote, account ?? Account, []));
            }
        };
        int code = await cli.RunAsync([..args, "--format", "json"], ct);
        return new(code, stdout.ToString(), stderr.ToString());
    }
}
