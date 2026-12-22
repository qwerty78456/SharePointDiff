using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>NTFS allows half a surrogate pair in a name. Such a file is reported; it used to stop every Compare with a programming fault.</summary>
public sealed class InvalidUnicodeNameTests
{
    [Fact]
    public async Task BadLocalNamesAreReportedAndEverythingElseIsCompared()
    {
        using var f = new Fixture(); var fake = new FakeRemote(); byte[] bytes = [1, 2];
        var same = Fixture.Remote("Docs/same.bin", bytes); fake.Add(same, bytes); await f.LocalAsync("Docs/same.bin", bytes);
        var missing = Fixture.Remote("Docs/missing.bin", bytes); fake.Add(missing, bytes);
        File.WriteAllText(Path.Combine(f.Root, "loose\ud800.txt"), "x"); File.WriteAllText(Path.Combine(f.Root, "Docs", "\udc00file.txt"), "x");
        string folder = Path.Combine(f.Root, "Docs", "a\ud83dfolder"); Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "inside.txt"), "x");
        Directory.CreateDirectory(Path.Combine(f.Root, "other\ud800")); // not a selected library, like any other folder there
        var scan = await new DiffService(fake).ScanAsync(Fixture.Site, f.Root, fake.Libraries, null, default);
        string[] expected = ["Docs/[U+DC00]file.txt", "Docs/a[U+D83D]folder", "loose[U+D800].txt"];
        Assert.Equal(expected, scan.Issues.Where(i => i.Code == "InvalidPath").Select(i => i.Path).Order(StringComparer.Ordinal)); Assert.Equal(3, scan.Issues.Count);
        Assert.Equal(expected, scan.Entries.Where(e => e.Status == DiffStatus.Error).Select(e => e.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(DiffStatus.Match, scan.Entries.Single(e => e.RelativePath == "Docs/same.bin").Status);
        using var report = JsonDocument.Parse(File.ReadAllText(Path.Combine(scan.ReportDirectory!, "scan.json"))); Assert.Equal(3, report.RootElement.GetProperty("Issues").GetArrayLength());
        Assert.Contains("[U+D800]", File.ReadAllText(Path.Combine(scan.ReportDirectory!, "diff.csv")));

        // The plan leaves them alone, and a download into the same folder works although a bad name lies beside it.
        var plan = DiffService.SyncAll(scan.Entries); Assert.Equal("Docs/missing.bin", plan.Items.Single().Entry.RelativePath);
        var applied = await new SyncEngine(fake).ApplyAsync(scan, plan, null, default); Assert.Equal("Verified", applied.Results.Single().Status);
        Assert.True(File.Exists(Path.Combine(f.Root, "loose\ud800.txt"))); Assert.True(File.Exists(Path.Combine(f.Root, "Docs", "\udc00file.txt"))); Assert.True(File.Exists(Path.Combine(folder, "inside.txt")));

        // "Compare this file again" on such a row, and on its neighbour.
        var again = await new DiffService(fake).CompareFilesAsync(Fixture.Site, f.Root, fake.Libraries, [.. expected[..2], "Docs/same.bin"], default);
        Assert.Equal(DiffStatus.Match, again.Entries.Single(e => e.RelativePath == "Docs/same.bin").Status);
        Assert.True(SkipFolderMatcher.Create(SkipFolderSettings.Default, Fixture.Site, fake.Libraries).Active(scan.Entries).Count == scan.Entries.Count);
    }
    [Fact]
    public async Task LogonCheckReportsABadNameInsteadOfFailing()
    {
        using var f = new Fixture(); var fake = new FakeRemote(); byte[] bytes = [1]; fake.Add(Fixture.Remote("Docs/a.bin", bytes), bytes); await f.LocalAsync("Docs/a.bin", bytes);
        File.WriteAllText(Path.Combine(f.Root, "Docs", "bad\ud800.txt"), "x");
        var outcome = await new DiffService(fake).CheckAsync(Fixture.Site, f.Root, null, default, [LibrarySelectionStore.Id(Fixture.Library.Id)]);
        Assert.Equal("Docs/bad[U+D800].txt", outcome.Scan.Issues.Single().Path); Assert.Equal(1, outcome.Summary.Review); Assert.False(outcome.Summary.HasWork);
    }
    [Fact]
    public void MirrorRootWithABadNameIsRefused()
    {
        using var f = new Fixture(); string root = Path.Combine(f.Root, "x\ud800"); Directory.CreateDirectory(root);
        Assert.Equal("InvalidRoot", Assert.Throws<OperationException>(() => new Workspace(Fixture.Site, root)).Code); Assert.False(Directory.Exists(root + "_SPDiff"));
    }
    [Fact]
    public void PrintableAlwaysHasAKey()
    {
        // Not a theory: xUnit replaces invalid characters in the arguments of a case.
        foreach (var (name, shown) in new[] { ("a\ud800b", "a[U+D800]b"), ("\udc00\ud800", "[U+DC00][U+D800]"), ("x\uffff\ufffe", "x[U+FFFF][U+FFFE]"), ("T\u1ec7p \ud83d\ude00", "T\u1ec7p \ud83d\ude00") })
        {
            Assert.Equal(shown, SafePaths.Printable(name)); Assert.NotNull(SafePaths.TryKey(shown));
        }
    }
    [Fact]
    public void EveryCodeUnitCanBeShown()
    {
        for (int c = 0; c <= 0xFFFF; c++) Assert.NotNull(SafePaths.TryKey(SafePaths.Printable("a" + (char)c)));
    }
}
