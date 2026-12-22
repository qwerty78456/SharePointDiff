using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>Old Compare reports are deleted, and nothing else under runs/.</summary>
public sealed class ScanReportTests
{
    private static string Runs(Workspace w) => Path.Combine(w.DataRoot, "runs");
    private static string Run(Workspace w, string name, params string[] files)
    {
        string run = Path.Combine(Runs(w), name); Directory.CreateDirectory(run);
        foreach (string file in files) { string path = Path.Combine(run, file); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{}"); }
        return run;
    }
    private static async Task<string> ReportAsync(Workspace w, string name, bool partial = false)
    {
        string written = await ReportWriter.WriteScanAsync(w, Fixture.Scan(w.LocalRoot) with { IsPartial = partial }, default), run = Path.Combine(Runs(w), name);
        Directory.Move(written, run); return run;
    }
    private static string Name(int day, string id = "aaaaaa") => $"202601{day:00}_120000_{id}";
    private static string[] Left(Workspace w) => Directory.GetDirectories(Runs(w)).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task CompareKeepsTheThreeNewestFullReports()
    {
        using var f = new Fixture(); var fake = new FakeRemote(); byte[] bytes = [1]; fake.Add(Fixture.Remote("Docs/a.bin", bytes), bytes);
        var w = new Workspace(Fixture.Site, f.Root);
        for (int day = 1; day <= 5; day++) await ReportAsync(w, Name(day));
        var scan = await new DiffService(fake).ScanAsync(Fixture.Site, f.Root, fake.Libraries, null, default);
        Assert.Equal([Name(4), Name(5), Path.GetFileName(scan.ReportDirectory!)], Left(w));
        Assert.Equal(["diff.csv", "metadata.csv", "scan.json"], Directory.GetFiles(scan.ReportDirectory!).Select(Path.GetFileName).Order());
        Assert.Equal(3, scan.Statistics!.Counters["Reports.Deleted"]); Assert.True(scan.Statistics.Counters["Reports.DeletedBytes"] > 0);
    }
    [Fact]
    public async Task TargetedCompareAndLogonCheckDeleteNothing()
    {
        using var f = new Fixture(); var fake = new FakeRemote(); byte[] bytes = [1]; fake.Add(Fixture.Remote("Docs/a.bin", bytes), bytes);
        var w = new Workspace(Fixture.Site, f.Root);
        for (int day = 1; day <= 5; day++) await ReportAsync(w, Name(day));
        await new DiffService(fake).ScanAsync(Fixture.Site, f.Root, fake.Libraries, null, default, report: false);
        Assert.Equal(5, Left(w).Length);
        await new DiffService(fake).CompareFilesAsync(Fixture.Site, f.Root, fake.Libraries, ["Docs/a.bin"], default);
        Assert.Equal(6, Left(w).Length);
    }
    [Fact]
    public async Task PartialAndUnfinishedReportsNeverPushOutAFullOne()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        await ReportAsync(w, Name(1)); await ReportAsync(w, Name(2), partial: true); Run(w, Name(3), "scan.json." + new string('a', 32) + ".tmp"); Run(w, Name(4));
        for (int day = 5; day <= 7; day++) await ReportAsync(w, Name(day));
        for (int day = 8; day <= 11; day++) await ReportAsync(w, Name(day), partial: true);
        string current = Run(w, Name(12), "scan.json");
        ScanReports.Prune(w, current);
        // Everything older than the third newest full report goes, whatever it is; everything newer stays.
        Assert.Equal(Enumerable.Range(5, 8).Select(d => Name(d)), Left(w));
    }
    [Fact]
    public async Task ApplyRunsAndUnexpectedContentAreNeverTouched()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        string[] foreign = ["plan.json", "results.json", "backups/Docs/a.bin", "backup-meta/x.json", "committed/x.json", "intents/x.json", "replaced/x.bin", "journal-range.json", "errors/x.json", "note.txt", "~$diff.csv", "scan.json.bak", "SCAN.JSON", "plan.json." + new string('a', 32) + ".tmp"];
        for (int i = 0; i < foreign.Length; i++)
            if (foreign[i] == "SCAN.JSON") Run(w, Name(1, $"{i:x6}"), "SCAN.JSON"); else Run(w, Name(1, $"{i:x6}"), "scan.json", "diff.csv", "metadata.csv", foreign[i]);
        Run(w, "20260101", "scan.json"); Run(w, "my reports", "scan.json"); Run(w, "20260101_120000_aaaaaa_old", "scan.json"); File.WriteAllText(Path.Combine(Runs(w), "x.txt"), "x");
        string empty = Run(w, Name(1, "eeeeee")); Directory.CreateDirectory(Path.Combine(Run(w, Name(1, "dddddd"), "scan.json"), "diff.csv"));
        string skipped = Run(w, Name(1, "cccccc"), "scan.json", "diff.csv", "metadata.csv", "cli-skipped.json");
        for (int day = 5; day <= 7; day++) await ReportAsync(w, Name(day));
        var before = Directory.GetFiles(Runs(w), "*", SearchOption.AllDirectories).Where(p => !p.StartsWith(skipped)).Order().ToArray(); int folders = Left(w).Length;
        ScanReports.Prune(w, Path.Combine(Runs(w), Name(7)));
        Assert.False(Directory.Exists(empty)); Assert.False(Directory.Exists(skipped)); Assert.Equal(folders - 2, Left(w).Length);
        Assert.Equal(before, Directory.GetFiles(Runs(w), "*", SearchOption.AllDirectories).Order());
    }
    [Theory, InlineData("diff.csv"), InlineData("metadata.csv"), InlineData("scan.json")]
    public async Task ReportInUseIsKeptAndTriedAgain(string open)
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        for (int day = 1; day <= 5; day++) await ReportAsync(w, Name(day));
        string current = Path.Combine(Runs(w), Name(5));
        using (File.Open(Path.Combine(Runs(w), Name(2), open), FileMode.Open, FileAccess.Read, FileShare.Read)) ScanReports.Prune(w, current);
        Assert.Equal([Name(2), Name(3), Name(4), Name(5)], Left(w)); Assert.Equal(3, Directory.GetFiles(Path.Combine(Runs(w), Name(2))).Length);
        ScanReports.Prune(w, current);
        Assert.Equal([Name(3), Name(4), Name(5)], Left(w));
    }
    [Fact]
    public async Task CurrentReportStaysWhenTheClockWasWrong()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        for (int day = 10; day <= 13; day++) await ReportAsync(w, Name(day));
        string current = await ReportAsync(w, Name(1));
        ScanReports.Prune(w, current);
        Assert.Equal([Name(1), Name(12), Name(13)], Left(w));
    }
    [Fact]
    public async Task LinkedFoldersAreNotFollowed()
    {
        using var f = new Fixture(); var w = new Workspace(Fixture.Site, f.Root);
        string outside = Path.Combine(Path.GetDirectoryName(f.Root)!, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "scan.json"), "{}");
        for (int day = 5; day <= 7; day++) await ReportAsync(w, Name(day));
        string link = Path.Combine(Runs(w), Name(1));
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); Assert.Equal(0, p.ExitCode); }
        try { ScanReports.Prune(w, Path.Combine(Runs(w), Name(7))); Assert.True(Directory.Exists(link)); Assert.True(File.Exists(Path.Combine(outside, "scan.json"))); }
        finally { Directory.Delete(link); }
    }
    [Fact]
    public async Task ApplyDeletesOldReportsEvenWhenTheDiskIsFull()
    {
        using var f = new Fixture(); var fake = new FakeRemote(); byte[] bytes = [1]; var remote = Fixture.Remote("Docs/a.bin", bytes); fake.Add(remote, bytes);
        var w = new Workspace(Fixture.Site, f.Root);
        for (int day = 1; day <= 5; day++) await ReportAsync(w, Name(day));
        var entry = new DiffEntry { RelativePath = remote.RelativePath, Remote = remote, Status = DiffStatus.MissingLocal };
        var scan = Fixture.Scan(f.Root, entry); var plan = Fixture.Plan(new WorkItem(entry, false));
        var huge = new DiffEntry { RelativePath = remote.RelativePath, Remote = remote with { Size = long.MaxValue / 4 }, Status = DiffStatus.MissingLocal };
        Assert.Equal("DiskFull", (await Assert.ThrowsAsync<OperationException>(() => new SyncEngine(fake).ApplyAsync(scan, Fixture.Plan(new WorkItem(huge, false)), null, default))).Code);
        Assert.Equal([Name(3), Name(4), Name(5)], Left(w).Where(n => n.StartsWith("202601"))); await ReportAsync(w, Name(6));
        var result = await new SyncEngine(fake).ApplyAsync(scan, plan, null, default);
        Assert.Equal("Verified", result.Results.Single().Status);
        Assert.Equal([Name(4), Name(5), Name(6)], Left(w).Where(n => n.StartsWith("202601")));
        Assert.True(File.Exists(Path.Combine(result.RunDirectory, "plan.json"))); Assert.Equal(5, Left(w).Length);
    }
}
