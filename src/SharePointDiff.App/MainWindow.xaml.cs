using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SharePointDiff.App;

public partial class MainWindow : Window
{
    private MainViewModel Model => (MainViewModel)DataContext;
    private void ShowHistory(object sender, RoutedEventArgs e) => new HistoryWindow(Model) { Owner = this }.ShowDialog();
    private void ShowProfile(object sender, RoutedEventArgs e) => OpenProfile();
    /// <param name="modal">False only for the smoke run, which cannot continue behind a dialog.</param>
    internal ProfileWindow OpenProfile(bool modal = true)
    {
        var dialog = new ProfileWindow(Model) { Owner = this };
        if (modal) dialog.ShowDialog(); else dialog.Show();
        return dialog;
    }
    private void ShowSkipRules(object sender, RoutedEventArgs e) => OpenSkipRules();
    /// <param name="modal">False only for the smoke runs.</param>
    internal SkipRulesWindow OpenSkipRules(bool modal = true)
    {
        Model.ReloadSkipFolders(); // the file may have been repaired or edited since this window read it
        var dialog = new SkipRulesWindow(Model) { Owner = this };
        if (modal) dialog.ShowDialog(); else dialog.Show();
        return dialog;
    }
    /// <summary>Clears the selection, which hides the details pane. The tick of the file is not touched.</summary>
    private void CloseDetails(object sender, RoutedEventArgs e) => Model.SelectedRow = null;
    /// <summary>Mouse only: Tab and Space reach the check box itself as before.</summary>
    private void TickCellClicked(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is FileRow { CanSelect: true } row) row.Selected = !row.Selected;
        e.Handled = true;
    }
    private TechnicalInfoWindow? technical;
    private void ShowTechnicalInfo(object sender, RoutedEventArgs e) => ShowTechnicalInfo();
    /// <summary>One modeless window per main window; it closes and minimizes with its owner.</summary>
    internal TechnicalInfoWindow ShowTechnicalInfo()
    {
        // Activate alone leaves a minimized window minimized (it has no taskbar button to restore it from).
        if (technical != null) { if (technical.WindowState == WindowState.Minimized) technical.WindowState = WindowState.Normal; technical.Activate(); return technical; }
        technical = new TechnicalInfoWindow(Model) { Owner = this };
        technical.Closed += (_, _) => technical = null;
        technical.Show();
        return technical;
    }
    private DocsWindow? docs;
    private void ShowDocs(object sender, RoutedEventArgs e) => ShowDocs();
    /// <summary>Same pattern: one window, which keeps the document it shows when F1 is pressed again.</summary>
    internal DocsWindow ShowDocs()
    {
        if (docs != null) { if (docs.WindowState == WindowState.Minimized) docs.WindowState = WindowState.Normal; docs.Activate(); return docs; }
        docs = new DocsWindow(Model) { Owner = this };
        docs.Closed += (_, _) => docs = null;
        docs.Show();
        return docs;
    }

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent(); DataContext = vm;
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Help, (_, _) => ShowDocs())); // F1
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 32));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 32));
        Loaded += (_, _) => FitHeight(); SizeChanged += (_, _) => FitHeight(); ConnectionCard.SizeChanged += (_, _) => FitHeight(); BottomCard.SizeChanged += (_, _) => FitHeight();
        Closing += (_, e) => { if (vm.Busy) { vm.CancelCommand.Execute(null); e.Cancel = true; } else vm.Dispose(); };
    }
    private double tilesHeight;
    /// <summary>The buttons, the status line and two rows of the list stay visible at every window size. On a low window first the spacing shrinks; then the error text
    /// scrolls in fewer lines (three at least), the tiles disappear, and at last the connection card scrolls. Sizes that are still those of the old spacing do not matter: the new spacing
    /// changes the bottom card, which calls this again. The result does not depend on what is hidden now, so it settles.</summary>
    private void FitHeight()
    {
        if (!IsLoaded || VisualTreeHelper.GetChildrenCount(this) == 0) return;
        bool low = ActualHeight < 800;
        Page.Margin = low ? new(24, 12, 24, 12) : new(24, 20, 24, 18); HeaderBar.Margin = new(0, 0, 0, low ? 8 : 20);
        ConnectionBorder.Margin = Toolbar.Margin = new(0, 0, 0, low ? 8 : 12); SummaryTiles.Margin = new(0, 0, -8, low ? 8 : 14);
        BottomCard.Margin = new(0, low ? 8 : 14, 0, 0); BottomCard.Padding = low ? new(16, 10, 16, 10) : new(16, 14, 16, 14);
        FilesGrid.RowHeight = low ? 32 : 40; ErrorDetailPanel.MaxHeight = Math.Clamp(72 + (ActualHeight - MinHeight) * 0.45, 72, 170);
        const double fewestErrorLines = 60, mostErrorLines = 180;
        double card = ConnectionCard.DesiredSize.Height, list = 42 + 2 * FilesGrid.RowHeight + 4; // the column header and two rows
        if (SummaryTiles.IsVisible) tilesHeight = SummaryTiles.DesiredSize.Height;
        double free = ((FrameworkElement)VisualTreeHelper.GetChild(this, 0)).ActualHeight - Page.Margin.Top - Page.Margin.Bottom - HeaderBar.DesiredSize.Height - Toolbar.DesiredSize.Height - list
            - (ConnectionBorder.DesiredSize.Height - ConnectionScroll.DesiredSize.Height) - card - (BottomCard.DesiredSize.Height - ErrorArea.DesiredSize.Height);
        double gap = ErrorArea.IsVisible ? ErrorArea.Margin.Bottom : 0, text = ErrorArea.IsVisible ? ErrorText.DesiredSize.Height : 0;
        bool tiles = free - gap - Math.Min(text, fewestErrorLines) >= tilesHeight;
        if (tiles) free -= tilesHeight;
        ErrorArea.MaxHeight = Math.Clamp(free - gap, fewestErrorLines, mostErrorLines);
        free -= gap + Math.Min(text, ErrorArea.MaxHeight);
        SummaryTiles.Visibility = tiles ? Visibility.Visible : Visibility.Collapsed;
        ConnectionScroll.MaxHeight = free < 0 ? Math.Max(60, card + free) : double.PositiveInfinity;
    }
}
