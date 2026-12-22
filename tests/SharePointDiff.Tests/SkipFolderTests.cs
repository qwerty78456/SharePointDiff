using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class SkipFolderTests : IDisposable
{
    private const string DocsId = "8f2c1a6e-3b4d-4c5e-9f60-718293a4b5c6";
    private static LibraryInfo Docs => new("{" + DocsId.ToUpperInvariant() + "}", "drive", "Documents", "/sites/review/Shared Documents", "Docs", 1);
    private static LibraryInfo Other => new("other", "drive-o", "Other", "/sites/review/Other", "Other", 1);
    private static readonly SkipFolderMatcher Default = SkipFolderMatcher.Create(SkipFolderSettings.Default, Fixture.Site, [Docs]);
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string dir = Path.Combine(Path.GetTempPath(), "spdiff-skip-" + Guid.NewGuid().ToString("N"));
    public SkipFolderTests()
    {
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(dir, "preferences.json"));
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous);
        Directory.Delete(dir, true);
    }

    private static SkipFolderRule Rule(string pattern, SkipFolderKind kind = SkipFolderKind.Text, bool matchCase = false, bool matchDiacritics = false,
        string? site = null, string? library = null) =>
        new() { Pattern = pattern, Kind = kind, MatchCase = matchCase, MatchDiacritics = matchDiacritics, Site = site, LibraryId = library };
    private static bool Skips(SkipFolderRule rule, string folder) =>
        SkipFolderMatcher.Create(new() { Rules = [rule] }, Fixture.Site, [Docs]).IsSkipped($"Docs/{folder}/a.txt", isFile: true);
    private static DiffEntry Entry(string path, DiffStatus status) => new()
    {
        RelativePath = path, Status = status, Remote = status == DiffStatus.LocalOnly ? null : Fixture.Remote(path, [1, 2]),
        Local = status == DiffStatus.MissingLocal ? null : new(path, path, new(1, "q", "sha"), DateTime.UtcNow)
    };
    private static T InCulture<T>(string name, Func<T> read)
    {
        var old = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = new CultureInfo(name);
        try { return read(); }
        finally { CultureInfo.CurrentCulture = old; }
    }

    // ---- skip-folders.json ----
    [Fact]
    public void DefaultIsOnWithRecordingsAndCreatesNoFile()
    {
        var settings = CatalogStore.SkipFolders();
        Assert.True(settings.Enabled);
        var rule = Assert.Single(settings.Rules);
        Assert.Equal(("Recordings", SkipFolderKind.Text, false, false), (rule.Pattern, rule.Kind, rule.MatchCase, rule.MatchDiacritics));
        Assert.True(rule.IsGlobal); Assert.True(rule.IsBuiltIn);
        Assert.Null(settings.FirstProblem());
        Assert.Empty(Directory.GetFileSystemEntries(dir));
        // The types are mutable: a changed default must not leak into the next one.
        rule.Pattern = "x";
        Assert.Equal("Recordings", Assert.Single(CatalogStore.SkipFolders().Rules).Pattern);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavedRulesSurviveARoundTripAndOtherCatalogsStayUntouched(bool withRules)
    {
        await CatalogStore.EditAsync<SkipFolderSettings>(CatalogStore.SkipFoldersPath, s =>
        {
            s.Enabled = withRules;
            var own = Rule(" Bản nháp ", matchDiacritics: true, site: "https://Contoso.sharepoint.com/sites/review/", library: "{" + DocsId.ToUpperInvariant() + "}");
            own.LibraryTitle = "Documents";
            s.Rules = withRules ? [own, Rule(@"Archive \d{4}", SkipFolderKind.Regex, matchCase: true)] : [];
        });
        Assert.Equal(Path.Combine(dir, "skip-folders.json"), CatalogStore.SkipFoldersPath);
        Assert.False(File.Exists(SettingsStore.PathName));
        await SettingsStore.UpdateAsync(p => p.Language = "en-US");
        Assert.DoesNotContain("Skip", await File.ReadAllTextAsync(SettingsStore.PathName));
        var saved = CatalogStore.SkipFolders();
        Assert.Equal(withRules, saved.Enabled);
        // An empty list is the user's choice: the removed default does not come back.
        if (!withRules) { Assert.Empty(saved.Rules); return; }
        Assert.Equal(("Bản nháp", SkipFolderKind.Text, false, true, "Documents"), (saved.Rules[0].Pattern, saved.Rules[0].Kind, saved.Rules[0].MatchCase, saved.Rules[0].MatchDiacritics, saved.Rules[0].LibraryTitle));
        Assert.Equal((Fixture.Site, DocsId), (saved.Rules[0].Site, saved.Rules[0].LibraryId));
        Assert.Equal((@"Archive \d{4}", SkipFolderKind.Regex, true), (saved.Rules[1].Pattern, saved.Rules[1].Kind, saved.Rules[1].MatchCase));
        Assert.True(saved.Rules[1].IsGlobal); Assert.False(saved.Rules[1].IsBuiltIn);
    }

    public static TheoryData<string> DamagedFiles()
    {
        static string One(string rule) => """{"Version":1,"Enabled":true,"Rules":[""" + rule + "]}";
        static string Regex(string pattern) => One(JsonSerializer.Serialize(new { Pattern = pattern, Kind = "Regex" }));
        return
        [
            "{ broken", "null", "{}", """{"Version":1}""", """{"Rules":[]}""", """{"Version":2,"Rules":[]}""", """{"Version":1,"Rules":null}""",
            One("null"), One("""{"Pattern":"x","Kind":7}"""), One("""{"Pattern":"x","Kind":"Glob"}"""), One("""{"Pattern":null}"""), One("""{"Pattern":" "}"""),
            One("""{"Pattern":"\ud800"}"""), One("""{"Pattern":"a/b"}"""), One("""{"Pattern":"a\\b"}"""),
            One($$"""{"Pattern":"{{new string('a', 257)}}"}"""), One(string.Join(",", Enumerable.Repeat("""{"Pattern":"x"}""", 201))),
            One("""{"Pattern":"x","Site":"https://contoso.sharepoint.com/sites/review"}"""), One("""{"Pattern":"x","LibraryId":"list"}"""),
            One("""{"Pattern":"x","Site":"https://contoso.sharepoint.com/sites/review","LibraryId":" "}"""), One("""{"Pattern":"x","Site":"https://example.com","LibraryId":"list"}"""),
            Regex("("), Regex("a)|(b"), Regex("(?=a)b"), Regex("(?<=a)b"), Regex(@"(a)\1"), Regex("(a{100}){100}"), Regex("a*"), Regex(".+"), Regex("a{2147483647}b")
        ];
    }
    /// <summary>One unusable rule fails the whole file (nothing is silently dropped), always as the repairable SettingsRead.
    /// "(?=a)b" guards against the NotSupportedException that CatalogStore.Read does not catch.</summary>
    [Theory]
    [MemberData(nameof(DamagedFiles))]
    public async Task DamagedFileIsSettingsReadNeverOverwrittenAndRepairable(string original)
    {
        string path = CatalogStore.SkipFoldersPath;
        await File.WriteAllTextAsync(path, original);
        var error = Assert.Throws<OperationException>(() => CatalogStore.SkipFolders());
        Assert.Equal(("SettingsRead", path), (error.Code, error.ItemPath));
        Assert.IsAssignableFrom<JsonException>(error.InnerException);
        await Assert.ThrowsAsync<OperationException>(() => CatalogStore.EditAsync<SkipFolderSettings>(path, s => s.Enabled = false));
        Assert.Equal(original, await File.ReadAllTextAsync(path));
        string? backup = await CatalogStore.RecoverAsync<SkipFolderSettings>(path);
        Assert.Equal(original, await File.ReadAllTextAsync(backup!));
        Assert.True(Assert.Single(CatalogStore.SkipFolders().Rules).IsBuiltIn);
        Assert.Null(await CatalogStore.RecoverAsync<SkipFolderSettings>(path));
    }

    [Fact]
    public async Task InvalidDraftIsRejectedAndConcurrentEditsMerge()
    {
        string path = CatalogStore.SkipFoldersPath;
        var draft = new SkipFolderSettings { Rules = [SkipFolderRule.Recordings, Rule("(", SkipFolderKind.Regex)] };
        Assert.Equal((1, SkipRuleProblem.Regex), draft.FirstProblem());
        Assert.Equal("SettingsWrite", (await Assert.ThrowsAsync<OperationException>(() =>
            CatalogStore.EditAsync<SkipFolderSettings>(path, s => s.Rules = draft.Rules))).Code);
        Assert.False(File.Exists(path));
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => CatalogStore.EditAsync<SkipFolderSettings>(path, s => s.Rules.Add(Rule("Folder " + i)))));
        Assert.Equal(7, CatalogStore.SkipFolders().Rules.Count);
    }

    // ---- Rules ----
    [Fact]
    public void CheckNamesTheProblem()
    {
        SkipRuleProblem? Text(string pattern) => SkipFolderSettings.Check(Rule(pattern));
        SkipRuleProblem? Regex(string pattern) => SkipFolderSettings.Check(Rule(pattern, SkipFolderKind.Regex));
        Assert.Null(Text("Bản ghi")); Assert.Null(Text(new string('a', 256)));
        Assert.Equal(SkipRuleProblem.Pattern, Text("")); Assert.Equal(SkipRuleProblem.Pattern, Text(new string('a', 257)));
        Assert.Equal(SkipRuleProblem.Pattern, Text("\ud800")); Assert.Equal(SkipRuleProblem.Pattern, Text("\u0301"));
        Assert.Equal(SkipRuleProblem.FolderName, Text("a/b")); Assert.Equal(SkipRuleProblem.FolderName, Text(@"a\b"));
        Assert.Equal(SkipRuleProblem.Rules, SkipFolderSettings.Check(null));
        Assert.Equal(SkipRuleProblem.Kind, SkipFolderSettings.Check(Rule("x", (SkipFolderKind)7)));
        Assert.Equal(SkipRuleProblem.Scope, SkipFolderSettings.Check(Rule("x", site: Fixture.Site)));
        Assert.Equal((-1, SkipRuleProblem.Rules), new SkipFolderSettings { Rules = null! }.FirstProblem());
        Assert.Equal((-1, SkipRuleProblem.Rules), new SkipFolderSettings { Rules = [.. Enumerable.Range(0, 201).Select(i => Rule("p" + i))] }.FirstProblem());
        foreach (string good in new[] { "Ban ghi.*", @"Archive \d{4}", ".*old.*", "^Rec$", "a|b", "(?i)abc", "(a+)+", @"\w{4}" }) Assert.True(Regex(good) == null, good);
        // "(?x)a # note" is valid alone but comments out the end of the whole-name wrapper.
        foreach (string bad in new[] { "(", "[a-", "*a", @"\", "a)|(b", "(?<=a)b", "(?!a)b", "(?>a+)b", @"(a)\1", @"\Ga", "(a{1000}){1000}", "(?x)a # note", "a{2147483647}b", "a{02147483647}b", "a{1000000000}b" })
            Assert.True(Regex(bad) == SkipRuleProblem.Regex, bad);
        foreach (string all in new[] { "a*", "x?", "a|", ".*", ".+", "^.*$", ".{2,}", "[^/]+", @".*\S.*" }) Assert.True(Regex(all) == SkipRuleProblem.MatchesEverything, all);
    }

    /// <summary>The Regex constructor writes a repeated letter out in full: these ended in OutOfMemoryException or took gigabytes while the user was still typing.</summary>
    [Theory]
    [InlineData("a{2147483647}b")]
    [InlineData("a{02147483647}b")]
    [InlineData("a{1000000000}b")]
    [InlineData("a{1000,}b")]
    [InlineData("a{2,1000}b")]
    [InlineData(@"\\{2147483647}b")] // an escaped backslash, repeated
    [InlineData("((((a{999}){999}){999}){999}){999}b")]
    public void HugeRepeatIsRefusedWithoutBuildingIt(string pattern)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(SkipRuleProblem.Regex, SkipFolderSettings.Check(Rule(pattern, SkipFolderKind.Regex)));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 50_000_000);
    }
    [Theory]
    [InlineData(@"\{12345\}", "{12345}")]       // escaped braces are text
    [InlineData(@"\\\{12345\}", @"\{12345}")]
    [InlineData("a{0003}", "aaa")]
    [InlineData("a{2,999}", "aaa")]
    [InlineData("{1000", "{1000")]
    public void BracesThatAreNoHugeRepeatStayUsable(string pattern, string folder)
    {
        Assert.Null(SkipFolderSettings.Check(Rule(pattern, SkipFolderKind.Regex)));
        Assert.Matches(SkipFolderText.CompileWholeName(Rule(pattern, SkipFolderKind.Regex)), folder);
    }

    [Theory]
    [InlineData("Recordings", "RECORDINGS", false, false, true)]
    [InlineData("Recordings", "Récordings", false, false, true)]
    [InlineData("Recordings", "Recordings-old", false, false, false)]
    [InlineData("Recordings", "My Recordings", false, false, false)]
    [InlineData("Recordings", "recordings", true, false, false)]
    [InlineData("Bản ghi", "Ban ghi", false, false, true)]
    [InlineData("Ban ghi", "BẢN GHI", false, false, true)]
    [InlineData("Bản ghi", "Ba\u0309n ghi", true, true, true)]
    [InlineData("Ba\u0309n ghi", "Bản ghi", true, true, true)]
    [InlineData("Ban ghi", "Bản ghi", false, true, false)]
    [InlineData("BẢN GHI", "bản ghi", false, true, true)]
    [InlineData("Đường dẫn", "duong dan", false, false, true)]
    [InlineData("de an", "Đề án", false, false, true)]
    [InlineData("đ", "d", false, true, false)]
    [InlineData("đ", "d", true, false, true)]
    public void TextRuleFolding(string pattern, string folder, bool matchCase, bool matchDiacritics, bool expected)
    {
        Assert.Equal(expected, Skips(Rule(pattern, matchCase: matchCase, matchDiacritics: matchDiacritics), folder));
        foreach (string culture in new[] { "tr-TR", "vi-VN" })
            Assert.Equal(expected, InCulture(culture, () => Skips(Rule(pattern, matchCase: matchCase, matchDiacritics: matchDiacritics), folder)));
    }

    [Theory]
    [InlineData(@"Archive \d{4}", "Archive 2024", false, true)]
    [InlineData(@"Archive \d{4}", "Old Archive 2024", false, false)]
    [InlineData(@"Archive \d{4}", "Archive 2024-b", false, false)]
    [InlineData("old", "Folder", false, false)]
    [InlineData(".*old.*", "Folder", false, true)]
    [InlineData("a|b", "ab", false, false)]
    [InlineData("a|b", "b", false, true)]
    [InlineData("^Rec$", "Rec", false, true)]
    [InlineData("^Rec$", "Rec\n", false, false)]
    [InlineData("b[aả]n ghi.*", "BA\u0309N GHI 1", false, true)]
    [InlineData("b[aả]n ghi.*", "BA\u0309N GHI 1", true, false)]
    [InlineData("RECORDINGS", "recordings", false, true)]
    public void RegexMatchesTheWholeName(string pattern, string folder, bool matchCase, bool expected)
    {
        Assert.Equal(expected, Skips(Rule(pattern, SkipFolderKind.Regex, matchCase), folder));
        Assert.Equal(expected, InCulture("tr-TR", () => Skips(Rule(pattern, SkipFolderKind.Regex, matchCase), folder)));
    }

    [Fact]
    public void CatastrophicPatternCannotHang()
    {
        var clock = Stopwatch.StartNew();
        Assert.False(Skips(Rule("(a+)+", SkipFolderKind.Regex), new string('a', 254) + "!"));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    }

    // ---- Paths ----
    [Theory]
    [InlineData("Docs/Recordings/a.mp4", true)]
    [InlineData("Docs/Kênh A/RECORDINGS/2026/a.mp4", true)]
    [InlineData("Docs/Récordings/a.mp4", true)]
    [InlineData("docs/Recordings/only-local.txt", true)]              // the library folder's spelling on disk
    [InlineData(@"Docs\Kênh A\Recordings\a.mp4", true)]
    [InlineData("Docs/Recordings.mp4", false)]
    [InlineData("Docs/Recordings", false)]                            // a file with that name
    [InlineData("Docs/My Recordings/a.mp4", false)]
    [InlineData("Docs/Recordings-old/a.mp4", false)]
    [InlineData("Docs/a.pdf", false)]
    [InlineData("Recordings/a.mp4", false)]                           // not a scanned library
    [InlineData("a.txt", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    [InlineData("/Recordings/a", false)]
    [InlineData("Docs//a", false)]
    [InlineData("Docs//Recordings/a", true)]
    [InlineData("Docs/", false)]
    [InlineData("Docs/Thiết kế / Design/Review_00000.pdf", false)]    // demo path; SafePaths.Parts would throw
    public void AnyFolderBelowTheLibraryRootSkips(string path, bool expected)
    {
        Assert.Equal(expected, Default.IsSkipped(path, isFile: true));
        Assert.Equal(expected, Default.IsSkipped(path, isFile: true)); // the cached answer
        foreach (var status in new[] { DiffStatus.MissingLocal, DiffStatus.DifferentHash, DiffStatus.DifferentSize, DiffStatus.LocalOnly, DiffStatus.Unverified, DiffStatus.Match, DiffStatus.Error })
            Assert.Equal(expected, Default.IsSkipped(Entry(path, status)));
    }

    [Fact]
    public void IssueOnlyEntryTestsItsLastSegmentAndTheLibraryFolderIsNeverTested()
    {
        static DiffEntry Issue(string path) => new() { RelativePath = path, Status = DiffStatus.Error, Issue = new("LinkBlocked", path) };
        Assert.True(Default.IsSkipped(Issue("Docs/Recordings"))); Assert.True(Default.IsSkipped(Issue("Docs/Recordings/2026")));
        Assert.False(Default.IsSkipped(Issue("Docs"))); Assert.False(Default.IsSkipped(Issue("."))); Assert.False(Default.IsSkipped(Issue("Docs/Other")));
        var own = SkipFolderMatcher.Create(SkipFolderSettings.Default, Fixture.Site, [Docs with { LocalFolder = "Recordings" }]);
        Assert.False(own.IsSkipped("Recordings/a.mp4", true)); Assert.True(own.IsSkipped("Recordings/2026/Recordings/a.mp4", true));
    }

    [Fact]
    public void LibraryRuleAppliesOnlyToItsLibraryAndSite()
    {
        const string a = "Docs/Nháp/x", b = "Other/Nháp/x";
        var rule = Rule("nhap", site: "https://CONTOSO.sharepoint.com/sites/Review/", library: DocsId.ToUpperInvariant());
        SkipFolderMatcher On(string site, params LibraryInfo[] libraries) => SkipFolderMatcher.Create(new() { Rules = [SkipFolderRule.Recordings, rule] }, site, libraries);
        var matcher = On(Fixture.Site, Docs, Other);
        Assert.True(matcher.IsSkipped(a, true)); Assert.False(matcher.IsSkipped(b, true));
        Assert.True(matcher.IsSkipped("Docs/Recordings/x", true)); Assert.True(matcher.IsSkipped("Other/Recordings/x", true));
        // The rule follows the library ID through a rename, and never applies to the same ID on another site.
        Assert.True(On(Fixture.Site, Docs with { Title = "Renamed" }).IsSkipped(a, true));
        Assert.False(On(Fixture.Site + "2", Docs, Other).IsSkipped(a, true)); Assert.True(On(Fixture.Site + "2", Docs).IsSkipped("Docs/Recordings/x", true));
    }

    [Fact]
    public void NothingToSkipReturnsTheSameList()
    {
        IReadOnlyList<DiffEntry> entries = [Entry("Docs/Recordings/a", DiffStatus.MissingLocal)];
        var elsewhere = Rule("Recordings", site: Fixture.Site + "2", library: DocsId);
        foreach (var settings in new[] { null, new() { Enabled = false }, new() { Rules = [] }, new() { Rules = null! }, new SkipFolderSettings { Rules = [elsewhere] } })
        {
            var matcher = SkipFolderMatcher.Create(settings, Fixture.Site, [Docs]);
            Assert.False(matcher.Enabled); Assert.False(matcher.IsSkipped(entries[0])); Assert.Same(entries, matcher.Active(entries));
        }
        Assert.Same(entries, SkipFolderMatcher.Create(SkipFolderSettings.Default, Fixture.Site, null).Active(entries));
        Assert.Empty(Default.Active(entries));
    }

    [Fact]
    public void SkippedEntriesAreNeverPlannedEvenInReplaceAll()
    {
        DiffEntry[] entries = [Entry("Docs/new", DiffStatus.MissingLocal), Entry("Docs/changed", DiffStatus.DifferentHash),
            Entry("Docs/Recordings/new", DiffStatus.MissingLocal), Entry("Docs/Recordings/changed", DiffStatus.DifferentHash)];
        var every = entries.Select(e => SafePaths.Key(e.RelativePath)).ToHashSet();
        static string[] Paths(SyncPlan plan) => plan.Items.Select(i => i.Entry.RelativePath).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Docs/changed", "Docs/new"], Paths(DiffService.Plan(Default.Active(entries), every, OverwriteMode.AllDifferences)));
        Assert.Equal(["Docs/changed", "Docs/new"], Paths(DiffService.SyncAll(Default.Active(entries))));
        Assert.Equal(4, DiffService.Plan(entries, every, OverwriteMode.AllDifferences).Items.Count);
    }

    /// <summary>Sync never touches more than the card counted, and honours rules saved after the check.</summary>
    [Fact]
    public void ActiveUnderOnlyEverRemovesEntries()
    {
        DiffEntry[] entries = [Entry("Docs/Recordings/r", DiffStatus.MissingLocal), Entry("Docs/Nháp/n", DiffStatus.MissingLocal), Entry("Docs/a", DiffStatus.MissingLocal)];
        var outcome = new CheckOutcome(Fixture.Scan("C:/unused", entries), [Docs], [], null!, new HashSet<string>());
        Assert.Same(outcome.Scan.Entries, outcome.Active); Assert.Equal(0, outcome.Skipped);
        outcome = outcome with { Active = Default.Active(entries) };
        Assert.Equal(1, outcome.Skipped);
        foreach (var now in new[] { null, new() { Enabled = false }, new() { Rules = [] }, SkipFolderSettings.Default })
            Assert.Equal(["Docs/Nháp/n", "Docs/a"], outcome.ActiveUnder(now).Select(e => e.RelativePath));
        Assert.Equal(["Docs/a"], outcome.ActiveUnder(new() { Rules = [Rule("nhap")] }).Select(e => e.RelativePath));
        Assert.Equal(3, outcome.Scan.Entries.Count);
    }
}
