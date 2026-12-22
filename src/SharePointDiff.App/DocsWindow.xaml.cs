using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using SharePointDiff.Core;

namespace SharePointDiff.App;

// ToString is what a screen reader says for a list entry.
internal sealed record DocEntry(string Title, string Name) { public override string ToString() => Title; }
internal sealed record DocHeading(string Text, Thickness Indent, Block Target) { public override string ToString() => Text; }

/// <summary>Settings → "Guide and documentation…" (F1): the documents inside the EXE, in the UI language. Modeless; it reads no file and sends nothing.</summary>
public partial class DocsWindow : Window
{
    private readonly LocalizationService l;
    private readonly Stack<(string Name, double Offset)> history = new();
    private IReadOnlyList<(MdHeading Heading, Block Block)> headings = [];
    private bool showing;
    internal string Current { get; private set; } = "";
    /// <summary>Hands an http(s) address to the default browser; false when Windows has none. A smoke run replaces it, so no test starts a browser.</summary>
    internal Func<Uri, bool> OpenExternal { get; set; } = static uri =>
    {
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); return true; }
        catch (Win32Exception) { return false; }
    };
    public DocsWindow(MainViewModel vm)
    {
        InitializeComponent(); DataContext = vm; l = vm.L;
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 32));
        l.PropertyChanged += LanguageChanged; Closed += (_, _) => l.PropertyChanged -= LanguageChanged;
        ListDocuments(); Display(DocStore.Guide);
    }
    /// <param name="remember">True for a link: Back returns to where it was clicked.</param>
    internal void Navigate(string name, string anchor = "", bool remember = false)
    {
        if (remember) history.Push((Current, Scroller?.VerticalOffset ?? 0)); else history.Clear();
        Display(name); if (anchor.Length > 0) GoTo(anchor);
    }
    internal void Activate(DocLink link)
    {
        Problem.Text = "";
        if (link.Kind == DocLinkKind.Anchor) GoTo(link.Anchor);
        else if (link.Kind == DocLinkKind.Document) Navigate(link.Document, link.Anchor, remember: true);
        else if (link is { Kind: DocLinkKind.External, Uri: { } uri } && !OpenExternal(uri)) Problem.Text = l.Format("DocsLinkFailed", uri.AbsoluteUri);
    }
    private ScrollViewer? Scroller => Viewer.Template?.FindName("PART_ContentHost", Viewer) as ScrollViewer;
    private void ListDocuments()
    {
        DocEntry[] entries = [new(l["DocsGuide"], DocStore.Guide), new(l.Format("DocsWhatsNew", DocStore.Version), DocStore.ReleaseNotes), new(l["DocsChangelog"], DocStore.Changelog),
            new(l["DocsVerification"], DocStore.Verification), new(l["DocsLicense"], DocStore.License), new(l["DocsNotices"], DocStore.Notices)];
        // A build without release notes for its version simply has no such entry.
        showing = true; DocList.ItemsSource = entries.Where(e => DocStore.Find(e.Name) != null).ToArray(); showing = false;
    }
    private void Display(string name)
    {
        showing = true; Current = name; Problem.Text = "";
        DocList.SelectedItem = DocList.Items.OfType<DocEntry>().FirstOrDefault(e => e.Name == name); // none for a document that only links lead to
        (Viewer.Document, headings) = MarkdownFlow.Build(DocStore.Load(name).For(l.CultureName == "en-US" ? DocLanguage.English : DocLanguage.Vietnamese), target => DocLinks.Resolve(name, target, DocStore.Find),
            link => link.Uri is { } uri ? l.Format("DocsOpensBrowser", uri.AbsoluteUri) : null, Activate);
        Scroller?.ScrollToTop(); // the viewer keeps the offset of the document before
        Contents.ItemsSource = headings.Where(h => h.Heading.Level is 2 or 3).Select(h => new DocHeading(MarkdownLite.PlainText(h.Heading.Inlines), new Thickness(h.Heading.Level == 2 ? 0 : 14, 0, 0, 0), h.Block)).ToArray();
        BackButton.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed; showing = false;
    }
    private void GoTo(string anchor) { if (headings.FirstOrDefault(h => h.Heading.Anchor == anchor).Block is { } block) ScrollTo(block); }
    private void ScrollTo(Block heading)
    {
        // The document is laid out piece by piece, so the heading is brought into view first; that alone leaves it at the lower edge.
        heading.BringIntoView(); var document = Viewer.Document;
        Dispatcher.BeginInvoke(() =>
        {
            if (Scroller is not { } scroller || Viewer.Document != document) return;
            var place = heading.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (!place.IsEmpty) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + place.Top - 12);
        }, DispatcherPriority.Background);
    }
    private void DocumentChosen(object sender, SelectionChangedEventArgs e) { if (!showing && DocList.SelectedItem is DocEntry entry) Navigate(entry.Name); }
    private void HeadingChosen(object sender, SelectionChangedEventArgs e) { if (!showing && Contents.SelectedItem is DocHeading heading) ScrollTo(heading.Target); }
    private void HeadingClicked(object sender, MouseButtonEventArgs e) { if (((FrameworkElement)sender).DataContext is DocHeading heading) ScrollTo(heading.Target); }
    private void GoBack(object sender, RoutedEventArgs e)
    {
        var (name, offset) = history.Pop(); Display(name);
        Dispatcher.BeginInvoke(() => { if (Current == name) Scroller?.ScrollToVerticalOffset(offset); }, DispatcherPriority.Background);
    }
    // Switch raises Item[] too; one rebuild is enough. The halves differ in length, so the document starts at the top again.
    private void LanguageChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(LocalizationService.CultureName)) { ListDocuments(); Display(Current); } }
    // IsCancel alone closes only dialogs; this window is modeless.
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
