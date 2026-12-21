using System.Windows;

namespace SharePointDiff.App;

/// <summary>Settings → "Check technical information…": modeless, so it can stay open while Compare or Apply runs.</summary>
public partial class TechnicalInfoWindow : Window
{
    internal TechnicalInfoViewModel Model { get; }
    public TechnicalInfoWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = Model = new TechnicalInfoViewModel(vm);
        IsVisibleChanged += (_, _) => Model.SetLive(IsVisible);
        Closed += (_, _) => Model.Dispose();
    }
    // IsCancel alone closes only dialogs; this window is modeless.
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
