using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SharePointDiff.App;

/// <summary>Settings → "Skip folders…": which folder names to leave out. Nothing changes before Save.</summary>
public partial class SkipRulesWindow : Window
{
    internal SkipRulesViewModel Model { get; }
    public SkipRulesWindow(MainViewModel main)
    {
        Model = new(main);
        InitializeComponent();
        DataContext = Model;
        MaxHeight = Math.Min(760, SystemParameters.WorkArea.Height - 32);
        SizeChanged += GrowFromTheMiddle;
    }
    /// <summary>The window grows with its rules. With a fixed top edge its buttons would end up below the screen, so it keeps its middle, but never rises above the screen.</summary>
    private void GrowFromTheMiddle(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || !e.HeightChanged || e.PreviousSize.Height == 0) return;
        double screenTop = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea.Top / VisualTreeHelper.GetDpi(this).DpiScaleY;
        Top = Math.Max(Math.Min(Top, screenTop), Top - (e.NewSize.Height - e.PreviousSize.Height) / 2);
    }
    private void AddRule(object sender, RoutedEventArgs e) { if (Model.Add()) PatternBox.Focus(); }
    /// <summary>Enter adds the rule instead of doing nothing.</summary>
    private void PatternKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Model.Add(); e.Handled = true; } }
    private void RemoveRule(object sender, RoutedEventArgs e) => Model.Remove(((SkipRuleRow)((FrameworkElement)sender).DataContext).Rule);
    private async void Save(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try { if (await Model.SaveAsync()) Close(); }
        finally { IsEnabled = true; }
    }
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
