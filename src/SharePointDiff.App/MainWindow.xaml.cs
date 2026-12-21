using System.Windows;

namespace SharePointDiff.App;

public partial class MainWindow : Window
{
    private void ShowHistory(object sender, RoutedEventArgs e) => new HistoryWindow((MainViewModel)DataContext) { Owner = this }.ShowDialog();
    private TechnicalInfoWindow? technical;
    private void ShowTechnicalInfo(object sender, RoutedEventArgs e) => ShowTechnicalInfo();
    /// <summary>One modeless window per main window; it closes and minimizes with its owner.</summary>
    internal TechnicalInfoWindow ShowTechnicalInfo()
    {
        // Activate alone leaves a minimized window minimized (it has no taskbar button to restore it from).
        if (technical != null) { if (technical.WindowState == WindowState.Minimized) technical.WindowState = WindowState.Normal; technical.Activate(); return technical; }
        technical = new TechnicalInfoWindow((MainViewModel)DataContext) { Owner = this };
        technical.Closed += (_, _) => technical = null;
        technical.Show();
        return technical;
    }

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent(); DataContext = vm;
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 32));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 32));
        Closing += (_, e) => { if (vm.Busy) { vm.CancelCommand.Execute(null); e.Cancel = true; } else vm.Dispose(); };
    }
}
