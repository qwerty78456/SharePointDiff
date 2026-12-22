using System.Windows;

namespace SharePointDiff.App;

/// <summary>Settings → "Sign-in and profile…": the fields IT gives the user once. Everything it shows and does belongs to the main view-model.
/// It edits a copy: only Save and "Sign out" change anything, so Close is a cancel.</summary>
public partial class ProfileWindow : Window
{
    private readonly MainViewModel vm;
    public ProfileWindow(MainViewModel vm)
    {
        this.vm = vm; vm.BeginProfileEdit();
        InitializeComponent();
        DataContext = vm;
    }
    private async void Save(object sender, RoutedEventArgs e)
    {
        if (await vm.SaveProfileAsync()) Close(); // else Problem says why
    }
    // Also used by "Sign out": the click closes the dialog first, then the command runs and the main window shows its result.
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
