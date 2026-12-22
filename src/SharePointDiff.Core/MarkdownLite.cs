using System.Globalization;
using System.Text;

namespace SharePointDiff.Core;

// The documents embedded in the app (README, release notes, ...) as blocks the documentation window can draw. No I/O and no HTML.
// It reads exactly the Markdown those documents use (MarkdownTests keeps them inside it); anything else stays literal text.

public enum DocLanguage { All, Vietnamese, English }

public abstract record MdInline;
/// <summary>Literal text; Code is a `code span` (never parsed further).</summary>
public sealed record MdText(string Text, bool Bold = false, bool Code = false) : MdInline;
public sealed record MdLink(string Text, string Target, bool Bold = false) : MdInline;

public abstract record MdBlock { public DocLanguage Language { get; init; } public int Line { get; init; } }
public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines, string Anchor) : MdBlock;
public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;
/// <summary>Fenced code (Info = powershell, text, ...) or, with Info "plain", one chunk of a plain-text document.</summary>
public sealed record MdCode(string Info, string Text) : MdBlock;
public sealed record MdList(bool Ordered, int Start, IReadOnlyList<IReadOnlyList<MdBlock>> Items) : MdBlock;
public sealed record MdTable(IReadOnlyList<IReadOnlyList<MdInline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;
public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

public sealed record MdDocument(IReadOnlyList<MdBlock> Blocks)
{
    /// <summary>Blocks for one UI language: the ones marked for it plus the unmarked ones.</summary>
    public IEnumerable<MdBlock> For(DocLanguage language) => Blocks.Where(b => b.Language == DocLanguage.All || b.Language == language);
    public bool HasLanguages => Blocks.Any(b => b.Language != DocLanguage.All);
}

public static class MarkdownLite
{
    public const int MaxDepth = 8, MaxLabel = 300, MaxTarget = 2000, MaxInline = 20000;

    /// <summary>A text file shown as it is (LICENSE, the runtime's notices): one block per group of lines, no Markdown at all.</summary>
    public static MdDocument Plain(string text)
    {
        var blocks = new List<MdBlock>(); var chunk = new List<string>(); string[] lines = Lines(text); int first = 0;
        for (int i = 0; i <= lines.Length; i++)
        {
            if (i < lines.Length && lines[i].Trim().Length > 0) { if (chunk.Count == 0) first = i; chunk.Add(lines[i].TrimEnd()); continue; }
            if (chunk.Count > 0) { blocks.Add(new MdCode("plain", string.Join('\n', chunk)) { Line = first + 1 }); chunk.Clear(); }
        }
        return new(blocks);
    }

    public static MdDocument Parse(string text)
    {
        var parser = new Parser(Lines(text));
        var blocks = parser.Blocks(0, parser.Count, 0, 0);
        // Anchors as GitHub makes them, over the whole file, so links written for GitHub also work here.
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < blocks.Count; i++)
            if (blocks[i] is MdHeading h)
            {
                string slug = Slug(PlainText(h.Inlines));
                blocks[i] = h with { Anchor = seen.TryGetValue(slug, out int n) ? slug + "-" + n : slug };
                seen[slug] = n + 1;
            }
        return new(blocks);
    }

    public static string PlainText(IEnumerable<MdInline> inlines) => string.Concat(inlines.Select(x => x is MdLink l ? l.Text : ((MdText)x).Text));

    /// <summary>GitHub's heading anchor: lower case, letters/digits/marks/hyphen/underscore kept, spaces to hyphens.</summary>
    public static string Slug(string heading)
    {
        var b = new StringBuilder();
        foreach (char c in heading.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant())
            if (c == ' ') b.Append('-');
            else if (char.IsLetterOrDigit(c) || c is '-' or '_' || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) b.Append(c);
        return b.ToString();
    }

    private static string[] Lines(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>`code`, **bold**, [label](target) and bare http(s) addresses; everything else is literal.</summary>
    public static List<MdInline> Inlines(string s, bool bold = false)
    {
        var result = new List<MdInline>(); var text = new StringBuilder();
        if (s.Length > MaxInline) { result.Add(new MdText(s, bold)); return result; } // far beyond any real paragraph: shown as it is
        void Flush() { if (text.Length > 0) { result.Add(new MdText(text.ToString(), bold)); text.Clear(); } }
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (c == '`')
            {
                int end = s.IndexOf('`', i + 1);
                if (end > i + 1) { Flush(); result.Add(new MdText(s[(i + 1)..end], bold, Code: true)); i = end + 1; continue; }
            }
            else if (c == '*' && !bold && i + 1 < s.Length && s[i + 1] == '*')
            {
                int end = BoldEnd(s, i + 2);
                if (end > i + 2) { Flush(); result.AddRange(Inlines(s[(i + 2)..end], true)); i = end + 2; continue; }
            }
            else if (c == '[' && (i == 0 || s[i - 1] != '!') && TryLink(s, i, out string label, out string target, out int length))
            {
                Flush(); result.Add(new MdLink(label, target, bold)); i += length; continue;
            }
            else if (c == 'h' && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && TryUrl(s, i, out string url))
            {
                Flush(); result.Add(new MdLink(url, url, bold)); i += url.Length; continue;
            }
            text.Append(c); i++;
        }
        Flush(); return result;
    }
    private static int BoldEnd(string s, int from)
    {
        for (int i = from; i + 1 < s.Length; i++)
        {
            if (s[i] == '`') { int end = s.IndexOf('`', i + 1); if (end > 0) { i = end; continue; } }
            if (s[i] == '*' && s[i + 1] == '*') return i;
        }
        return -1;
    }
    private static bool TryLink(string s, int at, out string label, out string target, out int length)
    {
        label = target = ""; length = 0;
        // Bounded look-ahead keeps a line of stray brackets linear: a label is at most MaxLabel characters, a target MaxTarget.
        int close = s.IndexOf(']', at + 1, Math.Min(MaxLabel, s.Length - at - 1));
        if (close <= at + 1 || close + 1 >= s.Length || s[close + 1] != '(') return false;
        int end = s.IndexOf(')', close + 2, Math.Min(MaxTarget, s.Length - close - 2));
        if (end <= close + 2) return false;
        label = s[(at + 1)..close]; target = s[(close + 2)..end];
        if (label.Contains('[') || target.Any(ch => char.IsWhiteSpace(ch) || ch is '(' or '<' or '>' or '"')) return false;
        length = end - at + 1; return true;
    }
    private static bool TryUrl(string s, int at, out string url)
    {
        url = "";
        int scheme = string.CompareOrdinal(s, at, "https://", 0, 8) == 0 ? 8 : string.CompareOrdinal(s, at, "http://", 0, 7) == 0 ? 7 : 0;
        if (scheme == 0) return false;
        int end = at + scheme;
        while (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] is not ('<' or '>' or '`' or '"' or '|')) end++;
        while (end > at + scheme && s[end - 1] is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']') end--;
        if (end == at + scheme) return false;
        url = s[at..end]; return true;
    }

    private sealed class Parser(string[] lines)
    {
        private DocLanguage language;
        public int Count => lines.Length;
        private static int Indent(string line) { int n = 0; while (n < line.Length && line[n] == ' ') n++; return n; }
        private static bool Blank(string line) => line.AsSpan().Trim().Length == 0;
        private static string Cut(string line, int indent) => line.Length >= indent && Indent(line) >= indent ? line[indent..] : line.TrimStart(' ');

        private static bool Language(string line, out DocLanguage value)
        {
            value = DocLanguage.All; string t = line.Trim();
            if (!t.StartsWith("<!--", StringComparison.Ordinal) || !t.EndsWith("-->", StringComparison.Ordinal)) return false;
            switch (t[4..^3].Replace(" ", "")) { case "lang:vi": value = DocLanguage.Vietnamese; return true; case "lang:en": value = DocLanguage.English; return true; case "lang:all": return true; default: return false; }
        }
        private static string? Fence(string line) => line.StartsWith("```", StringComparison.Ordinal) ? "```" : line.StartsWith("~~~", StringComparison.Ordinal) ? "~~~" : null;
        private static int Heading(string line)
        {
            int n = 0; while (n < line.Length && line[n] == '#') n++;
            return n is >= 1 and <= 6 && n < line.Length && line[n] == ' ' ? n : 0;
        }
        /// <summary>"- " or "12. ": (ordered, first number, characters to skip); null when the line is not a list item.</summary>
        private static (bool Ordered, int Number, int Width)? Marker(string line)
        {
            if (line.StartsWith("- ", StringComparison.Ordinal)) return (false, 1, 2);
            int d = 0; while (d < line.Length && d < 4 && char.IsAsciiDigit(line[d])) d++;
            return d > 0 && d + 1 < line.Length && line[d] == '.' && line[d + 1] == ' ' ? (true, int.Parse(line[..d], CultureInfo.InvariantCulture), d + 2) : null;
        }
        internal static List<string> Cells(string row)
        {
            var cells = new List<string>(); var cell = new StringBuilder(); bool code = false; string t = row.Trim();
            for (int i = t.StartsWith('|') ? 1 : 0; i < t.Length; i++)
            {
                if (t[i] == '`') code = !code;
                if (t[i] == '|' && !code) { cells.Add(cell.ToString().Trim()); cell.Clear(); } else cell.Append(t[i]);
            }
            if (cell.ToString().Trim().Length > 0) cells.Add(cell.ToString().Trim());
            return cells;
        }
        private static bool Separator(string line)
        {
            if (!line.StartsWith('|')) return false; var cells = Cells(line);
            return cells.Count > 0 && cells.All(c => c.Length > 0 && c.Trim(':').Length > 0 && c.Trim(':').All(ch => ch == '-'));
        }
        private bool StartsBlock(int at, int to, int indent, bool top, bool afterParagraph)
        {
            string line = Cut(lines[at], indent);
            if (Fence(line) != null || line.StartsWith('>') || (top && (Heading(line) > 0 || Language(line, out _)))) return true;
            if (line.StartsWith('|') && at + 1 < to && Separator(Cut(lines[at + 1], indent))) return true;
            // As in CommonMark, only a list that starts at 1 may interrupt a paragraph ("2026. ..." at the start of a wrapped line stays text).
            return Marker(line) is { } m && (!afterParagraph || !m.Ordered || m.Number == 1);
        }

        public List<MdBlock> Blocks(int from, int to, int indent, int depth)
        {
            var blocks = new List<MdBlock>(); bool top = depth == 0;
            void Add(MdBlock block, int line) => blocks.Add(block with { Line = line + 1, Language = top ? language : DocLanguage.All });
            for (int i = from; i < to;)
            {
                if (Blank(lines[i])) { i++; continue; }
                string line = Cut(lines[i], indent);
                if (top && Language(line, out var marked)) { language = marked; i++; continue; }
                if (Fence(line) is { } fence)
                {
                    int j = i + 1; var code = new List<string>();
                    while (j < to && !Cut(lines[j], indent).TrimEnd().Equals(fence, StringComparison.Ordinal)) code.Add(Cut(lines[j++], indent));
                    Add(new MdCode(line[fence.Length..].Trim(), string.Join('\n', code)), i); i = Math.Min(j + 1, to); continue;
                }
                if (top && Heading(line) is > 0 and var level)
                {
                    Add(new MdHeading(level, Inlines(line[level..].Trim()), ""), i); i++; continue;
                }
                if (line.StartsWith('|') && i + 1 < to && Separator(Cut(lines[i + 1], indent)))
                {
                    var header = Cells(line).Select(c => (IReadOnlyList<MdInline>)Inlines(c)).ToList(); var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>(); int j = i + 2;
                    for (; j < to && !Blank(lines[j]) && Cut(lines[j], indent).StartsWith('|'); j++)
                    {
                        var cells = Cells(Cut(lines[j], indent)).Select(c => (IReadOnlyList<MdInline>)Inlines(c)).ToList();
                        while (cells.Count < header.Count) cells.Add([]);
                        rows.Add(cells.Count > header.Count ? cells.GetRange(0, header.Count) : cells);
                    }
                    Add(new MdTable(header, rows), i); i = j; continue;
                }
                if (line.StartsWith('>'))
                {
                    int j = i; var inner = new List<string>();
                    for (; j < to && Cut(lines[j], indent).StartsWith('>'); j++) { string q = Cut(lines[j], indent)[1..]; inner.Add(q.StartsWith(' ') ? q[1..] : q); }
                    Add(new MdQuote(depth >= MaxDepth ? [new MdParagraph(Inlines(string.Join(' ', inner)))] : new Parser([.. inner]).Blocks(0, inner.Count, 0, depth + 1)), i); i = j; continue;
                }
                if (Marker(line) is { } first && depth < MaxDepth)
                {
                    var items = new List<IReadOnlyList<MdBlock>>(); int start = i;
                    // Not compared with indent: a marker indented less than its first sibling block must still be consumed here, or this loop never advances.
                    while (i < to && !Blank(lines[i]) && Marker(Cut(lines[i], indent)) is { } m && m.Ordered == first.Ordered)
                    {
                        // The item owns its line and every following line that is blank or indented deeper.
                        int j = i + 1; while (j < to && (Blank(lines[j]) || Indent(lines[j]) > indent)) j++;
                        int end = j; while (end > i + 1 && Blank(lines[end - 1])) end--;
                        var content = new List<MdBlock> { new MdParagraph(Inlines(Cut(lines[i], indent)[m.Width..].Trim())) { Line = i + 1 } };
                        if (end > i + 1) { int child = i + 1; while (Blank(lines[child])) child++; content.AddRange(Blocks(i + 1, end, Indent(lines[child]), depth + 1)); }
                        items.Add(content); i = j;
                    }
                    Add(new MdList(first.Ordered, first.Number, items), start); continue;
                }
                {
                    int j = i + 1; var text = new StringBuilder(line.Trim());
                    while (j < to && !Blank(lines[j]) && !StartsBlock(j, to, indent, top, true)) text.Append(' ').Append(lines[j++].Trim());
                    Add(new MdParagraph(Inlines(text.ToString())), i); i = j;
                }
            }
            return blocks;
        }
    }
}

public enum DocLinkKind { Inert, Anchor, Document, External }
public sealed record DocLink(DocLinkKind Kind, string Document = "", string Anchor = "", Uri? Uri = null);

/// <summary>Decides what a link in an embedded document may do. Documents are named by their repo path with '/' ("docs/Verification.md").</summary>
public static class DocLinks
{
    public static DocLink Resolve(string current, string target, Func<string, string?> find)
    {
        if (target.StartsWith('#')) return new(DocLinkKind.Anchor, current, Fragment(target[1..]));
        if (target.Contains(':') || target.StartsWith("//", StringComparison.Ordinal) || target.Contains('\\'))
            // Only the web: no file:, mailto:, ms-settings:, UNC or drive paths. The scheme is compared after Uri has parsed it.
            return System.Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.Host.Length > 0 && uri.UserInfo.Length == 0
                ? new(DocLinkKind.External, Uri: uri) : new(DocLinkKind.Inert);
        int hash = target.IndexOf('#'); string path = hash < 0 ? target : target[..hash], anchor = hash < 0 ? "" : Fragment(target[(hash + 1)..]);
        var parts = new List<string>(current.Split('/')[..^1]);
        foreach (string part in Fragment(path).Split('/'))
        {
            if (part is "" or ".") continue;
            if (part != "..") { parts.Add(part); continue; }
            if (parts.Count == 0) return new(DocLinkKind.Inert);
            parts.RemoveAt(parts.Count - 1);
        }
        return find(string.Join('/', parts)) is { } document ? new(DocLinkKind.Document, document, anchor) : new(DocLinkKind.Inert);
    }
    private static string Fragment(string value) { try { return System.Uri.UnescapeDataString(value).Normalize(NormalizationForm.FormC); } catch (UriFormatException) { return value; } }
}
