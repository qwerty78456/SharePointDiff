using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>The parser behind Settings → Guide and documentation, and the documents embedded in the EXE: they may only use what the parser reads, and every link must lead somewhere.</summary>
public sealed class MarkdownTests
{
    private static readonly string Root = FindRoot();
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        Assert.NotNull(dir); return dir!.FullName;
    }
    private static XDocument Project => XDocument.Load(Path.Combine(Root, "src", "SharePointDiff.App", "SharePointDiff.App.csproj"));
    /// <summary>The help/ items of the project file, by document name ("docs/Verification.md"), with the file each one embeds.</summary>
    private static Dictionary<string, string> Embedded()
    {
        var documents = new Dictionary<string, string>(StringComparer.Ordinal); string app = Path.Combine(Root, "src", "SharePointDiff.App");
        foreach (var item in Project.Descendants("EmbeddedResource"))
        {
            if ((string?)item.Attribute("Include") is not { } include || (string?)item.Attribute("LogicalName") is not { } name || !name.StartsWith("help/") || include.StartsWith('@')) continue;
            string pattern = Path.GetFullPath(Path.Combine(app, include));
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(pattern)!, Path.GetFileName(pattern)))
                documents.Add(name["help/".Length..].Replace("%(Filename)", Path.GetFileNameWithoutExtension(file)).Replace("%(Extension)", Path.GetExtension(file)), file);
        }
        return documents;
    }
    private static MdBlock One(string text) => Assert.Single(MarkdownLite.Parse(text).Blocks);
    private static string Show(IEnumerable<MdInline> inlines) => string.Concat(inlines.Select(x => x switch
    {
        MdLink l => $"<{l.Text}|{l.Target}{(l.Bold ? "|b" : "")}>", MdText { Code: true } t => $"`{t.Text}`{(t.Bold ? "b" : "")}", MdText { Bold: true } t => $"[b:{t.Text}]", MdText t => t.Text, _ => "?"
    }));
    private static string Show(IEnumerable<MdBlock> blocks) => string.Join(" / ", blocks.Select(b => b switch
    {
        MdHeading h => $"H{h.Level}({Show(h.Inlines)})", MdParagraph p => $"P({Show(p.Inlines)})", MdCode c => $"C{c.Info}({c.Text.Replace("\n", "~")})", MdQuote q => $"Q({Show(q.Blocks)})",
        MdList l => $"{(l.Ordered ? "O" + l.Start : "U")}({string.Join(", ", l.Items.Select(i => Show(i)))})",
        MdTable t => $"T({string.Join("|", t.Header.Select(Show))}; {string.Join("; ", t.Rows.Select(r => string.Join("|", r.Select(Show))))})", _ => "?"
    }));

    [Theory]
    [InlineData("a\nb\n\nc", "P(a b) / P(c)")]
    [InlineData("# A\n## B `c`\ntext\n### C#", "H1(A) / H2(B `c`) / P(text) / H3(C#)")]
    [InlineData("#5 is no heading", "P(#5 is no heading)")]
    [InlineData("```text\n# a\n\n- b\n```\nend", "Ctext(# a~~- b) / P(end)")]
    [InlineData("~~~powershell\n```\n~~~", "Cpowershell(```)")]
    [InlineData("```\nnever closed", "C(never closed)")]
    [InlineData("Intro:\n- a\n- b\n\n- c", "P(Intro:) / U(P(a), P(b), P(c))")]
    [InlineData("Intro:\n1. a\n2. b", "P(Intro:) / O1(P(a), P(b))")]
    [InlineData("In\n2026. a year", "P(In 2026. a year)")]
    [InlineData("3. c\n4. d", "O3(P(c), P(d))")]
    [InlineData("- a\n  1. x\n  2. y\n\n  more\n- b", "U(P(a) / O1(P(x), P(y)) / P(more), P(b))")]
    [InlineData("- a\n\n  | h | i |\n  |---|---|\n  | 1 | 2 |\n\n- b", "U(P(a) / T(h|i; 1|2), P(b))")]
    [InlineData("- a\n  - b\n    - c\n- d", "U(P(a) / U(P(b) / U(P(c))), P(d))")]
    [InlineData("- a\n\n  ```text\n    x\n  ```", "U(P(a) / Ctext(  x))")]
    [InlineData("| a | b |\n|---|:-:|\n| `x|y` | **z** |\n| only |\n| 1 | 2 | 3 |\nafter", "T(a|b; `x|y`|[b:z]; only|; 1|2) / P(after)")]
    [InlineData("| not a table |", "P(| not a table |)")]
    [InlineData("> a\n>\n> b", "Q(P(a) / P(b))")]
    public void BlocksParse(string text, string expected)
    {
        Assert.Equal(expected, Show(MarkdownLite.Parse(text).Blocks));
        Assert.Equal(expected, Show(MarkdownLite.Parse("\uFEFF" + text.Replace("\n", "\r\n")).Blocks));
    }

    [Theory]
    [InlineData("a `b **c**` d", "a `b **c**` d")]
    [InlineData("**a `b` c** d", "[b:a ]`b`b[b: c] d")]
    [InlineData("**[Tải](x.md)**", "<Tải|x.md|b>")]
    [InlineData("see [a b](docs/x.md#c), end", "see <a b|docs/x.md#c>, end")]
    [InlineData("(https://example.com/a?b=1).", "(<https://example.com/a?b=1|https://example.com/a?b=1>).")]
    [InlineData("`https://contoso.sharepoint.com/sites/A`", "`https://contoso.sharepoint.com/sites/A`")]
    [InlineData("xhttp://a", "xhttp://a")]
    [InlineData("**open", "**open")]
    [InlineData("a ` b", "a ` b")]
    [InlineData("[a] (b) [c](d e) ![i](p.png)", "[a] (b) [c](d e) ![i](p.png)")]
    [InlineData(@"%LOCALAPPDATA%\SharePointDiff and sp_chuanhoa\cauhinh\cauhinh.json", @"%LOCALAPPDATA%\SharePointDiff and sp_chuanhoa\cauhinh\cauhinh.json")]
    [InlineData("*_SPDiff, <guid> & a_b_c, x@example.com", "*_SPDiff, <guid> & a_b_c, x@example.com")]
    public void InlinesParse(string text, string expected) => Assert.Equal(expected, Show(Assert.IsType<MdParagraph>(One(text)).Inlines));

    [Fact]
    public void LanguageMarkersSplitTopLevelBlocks()
    {
        var document = MarkdownLite.Parse("# Both\n<!-- lang:vi -->\nmột\n\n```text\n<!-- lang:en -->\n```\n- a\n  <!-- lang:en -->\n\nhai\n<!--lang:en-->\none\n\n<!-- lang:all -->\nlast\n\n<!-- a comment -->");
        Assert.True(document.HasLanguages);
        Assert.Equal("H1(Both) / P(một) / Ctext(<!-- lang:en -->) / U(P(a) / P(<!-- lang:en -->)) / P(hai) / P(last) / P(<!-- a comment -->)", Show(document.For(DocLanguage.Vietnamese)));
        Assert.Equal("H1(Both) / P(one) / P(last) / P(<!-- a comment -->)", Show(document.For(DocLanguage.English)));
        var unmarked = MarkdownLite.Parse("a\n\nb"); Assert.False(unmarked.HasLanguages);
        Assert.Equal(unmarked.Blocks, unmarked.For(DocLanguage.English));
    }

    [Theory]
    [InlineData("8. Kiểm tra khi đăng nhập Windows", "8-kiểm-tra-khi-đăng-nhập-windows")]
    [InlineData("4.1. Tùy chọn kiểm tra, dữ liệu và đọc/ghi", "41-tùy-chọn-kiểm-tra-dữ-liệu-và-đọcghi")]
    [InlineData("The ⚙ Settings menu", "the--settings-menu")]
    [InlineData("a_b-c `d`", "a_b-c-d")]
    public void SlugsMatchGitHub(string heading, string anchor)
    {
        var blocks = MarkdownLite.Parse($"# {heading}\n## {heading}").Blocks.Cast<MdHeading>().ToArray();
        Assert.Equal([anchor, anchor + "-1"], blocks.Select(b => b.Anchor));
    }

    [Fact]
    public void PlainTextIsNeverMarkdown()
    {
        Assert.Equal("Cplain(# a~-----) / Cplain(    b **c**)", Show(MarkdownLite.Plain("# a\r\n-----\r\n\r\n\r\n    b **c**  \r\n").Blocks));
    }

    [Theory]
    [InlineData("README.md", "https://learn.microsoft.com/x?view=1", DocLinkKind.External, "https://learn.microsoft.com/x?view=1")]
    [InlineData("README.md", "http://example.com", DocLinkKind.External, "http://example.com/")]
    [InlineData("README.md", "HTTPS://EXAMPLE.com/a", DocLinkKind.External, "https://example.com/a")]
    [InlineData("README.md", "#a%C3%A0", DocLinkKind.Anchor, "README.md#aà")]
    [InlineData("README.md", "LICENSE", DocLinkKind.Document, "LICENSE#")]
    [InlineData("README.md", "./docs/Verification.md#x", DocLinkKind.Document, "docs/Verification.md#x")]
    [InlineData("docs/releases/v1.5.0.md", "../Verification.md", DocLinkKind.Document, "docs/Verification.md#")]
    [InlineData("README.md", "../Verification.md", DocLinkKind.Inert, "")]
    [InlineData("README.md", "docs/missing.md", DocLinkKind.Inert, "")]
    [InlineData("README.md", "javascript:alert(1)", DocLinkKind.Inert, "")]
    [InlineData("README.md", "file:///C:/Windows/notepad.exe", DocLinkKind.Inert, "")]
    [InlineData("README.md", @"C:\Windows\notepad.exe", DocLinkKind.Inert, "")]
    [InlineData("README.md", @"\\server\share\x.exe", DocLinkKind.Inert, "")]
    [InlineData("README.md", "//evil.example/x", DocLinkKind.Inert, "")]
    [InlineData("README.md", "mailto:a@b.c", DocLinkKind.Inert, "")]
    [InlineData("README.md", "ms-settings:privacy", DocLinkKind.Inert, "")]
    [InlineData("README.md", "https://user:pw@example.com/", DocLinkKind.Inert, "")]
    [InlineData("README.md", "../../../LICENSE", DocLinkKind.Inert, "")]
    [InlineData("README.md", "%2e%2e/%2e%2e/LICENSE", DocLinkKind.Inert, "")]
    public void LinkPolicy(string current, string target, DocLinkKind kind, string expected)
    {
        string[] names = ["README.md", "LICENSE", "docs/Verification.md", "docs/releases/v1.5.0.md"];
        var link = DocLinks.Resolve(current, target, path => names.FirstOrDefault(n => n.Equals(path, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(kind, link.Kind);
        Assert.Equal(expected, kind switch { DocLinkKind.External => link.Uri!.AbsoluteUri, DocLinkKind.Inert => "", _ => link.Document + "#" + link.Anchor });
    }

    /// <summary>The documents are our own, but a slip in one of them must not hang the window or overflow the stack.</summary>
    [Fact]
    public async Task HostileInputEnds()
    {
        static string Repeat(string s, int n) => string.Concat(Enumerable.Repeat(s, n));
        string[] cases =
        [
            "- a\n    b\n   - c\n  - d\n - e\n- f", // a marker indented less than its first sibling block: the prototype never got past it
            Repeat("[[[[a](", 40000), Repeat("**a `b ", 40000), string.Join('\n', Enumerable.Range(0, 3000).Select(i => new string('>', i % 400 + 1) + " x")),
            string.Join('\n', Enumerable.Range(0, 1500).Select(i => new string(' ', i * 2) + "- x")), "|a|b|\n|---|---|\n" + string.Join('\n', Enumerable.Repeat(new string('|', 2000), 200)), "```\n" + Repeat("x\n", 100000),
            .. RandomDocuments(400)
        ];
        // The limit is generous on purpose: it separates "ends" from "never ends", also on a busy machine.
        await Task.Run(() => { foreach (string text in cases) Assert.NotEmpty(MarkdownLite.Parse(text).Blocks); }).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal("U(P(a) / P(b) / U(P(c), P(d), P(e)), P(f))", Show(MarkdownLite.Parse(cases[0]).Blocks));
    }
    private static IEnumerable<string> RandomDocuments(int count)
    {
        var random = new Random(16); string[] pieces = ["- ", "1. ", "2. ", "> ", "# ", "|", "|---|", "```", "~~~", " ", "  ", "   ", "\n", "\n", "\n\n", "a", "**", "`", "[a](b)", "<!-- lang:vi -->"];
        for (int i = 0; i < count; i++) { var text = new StringBuilder("a\n"); for (int j = 0; j < 60; j++) text.Append(pieces[random.Next(pieces.Length)]); yield return text.ToString(); }
    }

    /// <summary>What the parser would show as raw markup: images, HTML, italics, setext or deep headings, rules, reference links, other bullets, long fences.</summary>
    [Fact]
    public void EmbeddedDocumentsUseOnlySupportedMarkdown()
    {
        var line = new Regex(@"^\s*([-*_])(\s*\1){2,}\s*$|^\s*=+\s*$|^\s*[*+] |^#{4,} |^\s+#{1,6} |^\s*\[[^\]]+\]:|^\s*(````|~~~~)|^\t|\t");
        var inline = new Regex(@"\*\*|\]\(|\]\[|!\[|</?[A-Za-z][^>]*>|<!--|(?<![\w*\\])\*[^\s*][^*]*\*(?![\w*])|(?<!\w)_[^\s_][^_]*_(?!\w)|~~|&(#\d+|[a-zA-Z]+);|\\[\\`*_\[\]#|]");
        var found = new List<string>();
        foreach (var (name, file) in Embedded().Where(d => d.Key.EndsWith(".md", StringComparison.Ordinal)))
        {
            string text = File.ReadAllText(file); bool code = false; int number = 0;
            foreach (string raw in text.ReplaceLineEndings("\n").Split('\n'))
            {
                number++;
                if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal) || raw.TrimStart().StartsWith("~~~", StringComparison.Ordinal)) { code = !code; if (!line.IsMatch(raw)) continue; }
                if (!code && line.IsMatch(raw)) found.Add($"{name}:{number} {raw}");
            }
            if (code) found.Add(name + " has a code block without an end");
            foreach (var (at, runs) in Runs(MarkdownLite.Parse(text).Blocks))
                foreach (var t in runs.OfType<MdText>().Where(t => !t.Code)) if (inline.Match(t.Text) is { Success: true } m) found.Add($"{name}:{at} {m.Value} in: {t.Text}");
        }
        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }
    private static IEnumerable<(int Line, IReadOnlyList<MdInline> Inlines)> Runs(IEnumerable<MdBlock> blocks)
    {
        foreach (var b in blocks)
        {
            if (b is MdHeading h) yield return (b.Line, h.Inlines);
            if (b is MdParagraph p) yield return (b.Line, p.Inlines);
            if (b is MdTable t) foreach (var cell in t.Header.Concat(t.Rows.SelectMany(r => r))) yield return (b.Line, cell);
            foreach (var nested in Runs(b switch { MdQuote q => q.Blocks, MdList l => l.Items.SelectMany(i => i), _ => [] })) yield return nested;
        }
    }

    [Fact]
    public void EmbeddedLinksResolve()
    {
        var documents = Embedded(); string? Find(string path) => documents.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));
        var parsed = documents.Where(d => d.Key.EndsWith(".md", StringComparison.Ordinal)).ToDictionary(d => d.Key, d => MarkdownLite.Parse(File.ReadAllText(d.Value)));
        var broken = new List<string>(); int links = 0;
        foreach (var (name, document) in parsed)
            foreach (var block in document.Blocks)
                foreach (var (_, runs) in Runs([block]))
                    foreach (var link in runs.OfType<MdLink>())
                    {
                        links++; var to = DocLinks.Resolve(name, link.Target, Find);
                        bool ok = to.Kind != DocLinkKind.Inert;
                        // The heading must be on screen in the language the link is read in; a link outside the halves is read in both.
                        if (ok && to.Anchor.Length > 0)
                            foreach (var language in block.Language == DocLanguage.All ? [DocLanguage.Vietnamese, DocLanguage.English] : new[] { block.Language })
                                ok &= parsed[to.Document].For(language).OfType<MdHeading>().Any(h => h.Anchor == to.Anchor);
                        if (!ok) broken.Add($"{name}:{block.Line} [{link.Text}]({link.Target})");
                    }
        Assert.True(broken.Count == 0, string.Join(Environment.NewLine, broken)); Assert.True(links > 30);
    }

    /// <summary>The guide opens with the three steps, in both languages, and names its buttons as the window does.</summary>
    [Fact]
    public void GuideStartsWithThreeStepsInBothLanguages()
    {
        var guide = MarkdownLite.Parse(File.ReadAllText(Path.Combine(Root, "README.md"))); Assert.True(guide.HasLanguages);
        Assert.Single(guide.Blocks, b => b is MdHeading { Level: 1 });
        foreach (var (language, resx) in new[] { (DocLanguage.Vietnamese, "Strings.vi-VN.resx"), (DocLanguage.English, "Strings.en-US.resx") })
        {
            var texts = XDocument.Load(Path.Combine(Root, "src", "SharePointDiff.App", "Resources", resx)).Root!.Elements("data").ToDictionary(x => (string)x.Attribute("name")!, x => x.Element("value")!.Value);
            var blocks = guide.For(language).ToArray();
            var steps = blocks.OfType<MdList>().First(); Assert.True(steps.Ordered); Assert.Equal(3, steps.Items.Count);
            Assert.True(Array.IndexOf(blocks, steps) <= 4, "Something stands before the three steps");
            // A path such as "⚙ Settings → Advanced" names several controls. A name must be the whole text of its control: "Download" does not cover a button renamed to "Down".
            static string Name(string text) => text.Replace("{0}", "").Trim(' ', '⚙', '…', ':');
            var bold = Runs(blocks).SelectMany(r => r.Inlines).OfType<MdText>().Where(t => t.Bold).SelectMany(t => t.Text.Split(" → ")).Select(Name).ToHashSet(StringComparer.Ordinal);
            foreach (string key in new[] { "Connection", "Browse", "Connect", "Compare", "Apply", "SetUpSignIn", "SkipFolders", "Overwrite", "ReplaceAll", "SkipRulesEnabled", "SkipRuleKindText", "SkipRuleKindRegex",
                "SkipRulesMenu", "ProfileMenu", "StartWithWindows", "DocsMenu", "TechnicalInfoMenu", "AdvancedMenu", "OpenReports", "ForgetSignIn", "RehashAllLocal", "ReadAllRemote", "IdleVerification", "RecheckFile", "FilterLocallyChanged", "Details", "HashDetails", "SaveProfile", "UseThisCopy", "CardSync",
                "Settings", "Stop", "KeepLocal", "SelectFiles", "SelectVisible", "History", "OpenConnection", "OpenOneLibrary", "RemoveHistory", "ImportLegacy", "RepairCatalog", "New", "SaveChanges", "LastChecked", "TechCopy", "CopyError", "TechnicalDetails",
                "CardDetails", "CardLater", "CardRetry", "CardSignIn", "TrayCheckNow", "TrayExit" })
                Assert.True(bold.Contains(Name(texts[key])), $"{language}: the guide does not name \"{texts[key]}\" ({key})");
        }
    }

    [Fact]
    public void AppProjectEmbedsTheDocumentSet()
    {
        var project = Project; var items = project.Descendants("EmbeddedResource").Where(i => ((string?)i.Attribute("LogicalName"))?.StartsWith("help/") == true).ToArray();
        // Without it MSBuild takes a name such as guide.vi.md for a translation and moves the file into a satellite assembly.
        Assert.All(items, i => Assert.Equal("false", (string?)i.Attribute("WithCulture")));
        var documents = Embedded(); string version = project.Descendants("Version").Single().Value;
        foreach (string name in new[] { "README.md", "CHANGELOG.md", "LICENSE", "THIRD-PARTY-NOTICES.md", "docs/Verification.md", "samples/settings.example.json", "docs/releases/v1.0.0.md", $"docs/releases/v{version.Split('-')[0]}.md" }) Assert.Contains(name, documents.Keys);
        var target = Assert.Single(project.Descendants("Target"), t => (string?)t.Attribute("Name") == "EmbedRuntimeNotices");
        Assert.Equal("help/DOTNET-THIRD-PARTY-NOTICES.txt", (string?)Assert.Single(target.Descendants("EmbeddedResource")).Attribute("LogicalName"));
    }

    /// <summary>The ZIP holds only the files on the allowlist of Package.ps1, so the README there may link to nothing else by a relative path.</summary>
    [Fact]
    public void ReadmeLinksResolveInsideTheZip()
    {
        string script = File.ReadAllText(Path.Combine(Root, "scripts", "Package.ps1"));
        var files = Regex.Matches(Regex.Match(script, @"\$files = @\(([^)]*)\)").Groups[1].Value, @"['""]([^'""]+)['""]").Select(m => m.Groups[1].Value).ToArray();
        Assert.Contains("README.md", files);
        Assert.All(files.Where(f => !f.Contains('$') && f != "SharePointDiff.exe"), f => Assert.True(File.Exists(Path.Combine(Root, f)), f));
        foreach (var (line, runs) in Runs(MarkdownLite.Parse(File.ReadAllText(Path.Combine(Root, "README.md"))).Blocks))
            foreach (var link in runs.OfType<MdLink>())
                Assert.True(DocLinks.Resolve("README.md", link.Target, path => files.FirstOrDefault(f => f == path)).Kind != DocLinkKind.Inert, $"README.md:{line} leads outside the ZIP: {link.Target}");
    }
}
