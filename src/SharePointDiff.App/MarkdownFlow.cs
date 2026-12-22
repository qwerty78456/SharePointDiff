using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>Turns the blocks of an embedded document into a FlowDocument. No image, no HTML, no navigation engine: a link is a Hyperlink without NavigateUri,
/// so WPF cannot follow it by itself; its Click calls back and the window decides.</summary>
internal sealed class MarkdownFlow
{
    private static readonly FontFamily Text = new("Segoe UI"), Mono = new("Consolas");
    // The application-wide TextBlock style does not reach a Run, so the colours are set here.
    private static readonly Brush Ink = Brush("#172C43"), Muted = Brush("#52657B"), Accent = Brush("#126A70"), Tint = Brush("#F0F4F8"), Line = Brush("#DFE7EF"), Bar = Brush("#CBD5E1");
    private static readonly TextMarkerStyle[] Bullets = [TextMarkerStyle.Disc, TextMarkerStyle.Circle, TextMarkerStyle.Square];
    private readonly Func<string, DocLink> resolve;
    private readonly Func<DocLink, string?> tip;
    private readonly Action<DocLink> open;
    private readonly List<(MdHeading, Block)> headings = [];
    private MarkdownFlow(Func<string, DocLink> resolve, Func<DocLink, string?> tip, Action<DocLink> open) { this.resolve = resolve; this.tip = tip; this.open = open; }
    private static SolidColorBrush Brush(string color) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); return b; }

    public static (FlowDocument Document, IReadOnlyList<(MdHeading Heading, Block Block)> Headings) Build(IEnumerable<MdBlock> blocks, Func<string, DocLink> resolve, Func<DocLink, string?> tip, Action<DocLink> open)
    {
        // FlowDocument justifies text unless told otherwise.
        var document = new FlowDocument
        {
            FontFamily = Text, FontSize = 14, Foreground = Ink, Background = Brushes.White, PagePadding = new Thickness(24, 16, 24, 24),
            TextAlignment = TextAlignment.Left, IsOptimalParagraphEnabled = false, IsHyphenationEnabled = false
        };
        var builder = new MarkdownFlow(resolve, tip, open);
        foreach (var block in blocks) document.Blocks.Add(builder.Convert(block, 0));
        return (document, builder.headings);
    }

    private Block Convert(MdBlock block, int depth)
    {
        switch (block)
        {
            case MdHeading h:
                var title = new Paragraph { FontSize = h.Level switch { 1 => 24, 2 => 20, 3 => 16, _ => 14 }, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, h.Level <= 2 ? 22 : 16, 0, 8), KeepWithNext = true, Tag = h.Anchor };
                Fill(title.Inlines, h.Inlines); headings.Add((h, title)); return title;
            case MdParagraph p:
                var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, depth == 0 ? 10 : 4) };
                Fill(paragraph.Inlines, p.Inlines); return paragraph;
            case MdCode c:
                bool plain = c.Info == "plain";
                var code = new Paragraph { FontFamily = Mono, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 10), Padding = plain ? new Thickness(0) : new Thickness(10, 8, 10, 8), Background = plain ? null : Tint };
                string[] lines = c.Text.Split('\n');
                for (int i = 0; i < lines.Length; i++) { if (i > 0) code.Inlines.Add(new LineBreak()); code.Inlines.Add(new Run(lines[i])); }
                return code;
            case MdQuote q:
                var quote = new Section { BorderBrush = Bar, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 2, 0, 2), Margin = new Thickness(0, 0, 0, 10), Foreground = Muted };
                foreach (var inner in q.Blocks) quote.Blocks.Add(Convert(inner, depth + 1));
                return quote;
            case MdList l:
                var list = new List { MarkerStyle = l.Ordered ? TextMarkerStyle.Decimal : Bullets[depth % Bullets.Length], StartIndex = Math.Max(1, l.Start), Margin = new Thickness(0, 0, 0, depth == 0 ? 10 : 2), Padding = new Thickness(24, 0, 0, 0) };
                foreach (var item in l.Items) { var li = new ListItem(); foreach (var inner in item) li.Blocks.Add(Convert(inner, depth + 1)); list.ListItems.Add(li); }
                return list;
            case MdTable t:
                var table = new Table { CellSpacing = 0, BorderBrush = Line, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 4, 0, 12), FontSize = 13 };
                // Columns do not size to their content in a FlowDocument: each is weighted by its longest cell, within limits.
                for (int column = 0; column < t.Header.Count; column++)
                {
                    int longest = t.Rows.Select(r => r[column]).Append(t.Header[column]).Max(cell => MarkdownLite.PlainText(cell).Length);
                    table.Columns.Add(new TableColumn { Width = new GridLength(Math.Clamp(longest, 10, 60), GridUnitType.Star) });
                }
                var group = new TableRowGroup(); table.RowGroups.Add(group); group.Rows.Add(Row(t.Header, true));
                foreach (var row in t.Rows) group.Rows.Add(Row(row, false));
                return table;
            default: throw new InvalidOperationException("Unknown block " + block.GetType().Name);
        }
    }
    private TableRow Row(IReadOnlyList<IReadOnlyList<MdInline>> cells, bool header)
    {
        var row = new TableRow { Background = header ? Tint : null, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal };
        foreach (var cell in cells)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0) }; Fill(paragraph.Inlines, cell);
            row.Cells.Add(new TableCell(paragraph) { Padding = new Thickness(8, 5, 8, 5), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1) });
        }
        return row;
    }
    private void Fill(InlineCollection target, IEnumerable<MdInline> inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is MdLink link && resolve(link.Target) is { Kind: not DocLinkKind.Inert } to)
            {
                var hyperlink = new Hyperlink(new Run(link.Text)) { Tag = to, ToolTip = tip(to), Foreground = Accent, FontWeight = link.Bold ? FontWeights.SemiBold : FontWeights.Normal };
                hyperlink.Click += (_, e) => { e.Handled = true; open(to); };
                target.Add(hyperlink); continue;
            }
            var text = inline as MdText ?? new MdText(((MdLink)inline).Text, inline is MdLink { Bold: true }); var run = new Run(text.Text);
            if (text.Bold) run.FontWeight = FontWeights.SemiBold;
            if (text.Code) { run.FontFamily = Mono; run.FontSize = 13; run.Background = Tint; }
            target.Add(run);
        }
    }
}
