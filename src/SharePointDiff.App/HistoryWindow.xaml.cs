using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SharePointDiff.Core;

namespace SharePointDiff.App;

public sealed record LibraryChoice(HistoryEntry Entry, HistoryLibrary Library);
public sealed record HistoryGroup(HistoryEntry Entry, string ProfileLabel)
{
    public IEnumerable<LibraryChoice> Children => Entry.Libraries.OrderBy(l => l.Title).Select(l => new LibraryChoice(Entry, l));
}

public partial class HistoryWindow : Window
{
    private readonly MainViewModel vm;
    private LocalizationService L => vm.L;
    public HistoryWindow(MainViewModel vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        Refresh();
    }

    private void Refresh()
    {
        Entries.ItemsSource = vm.Recent.Select(e => new HistoryGroup(e, vm.Profiles.FirstOrDefault(p => p.Id == e.ProfileId)?.Name ?? L["ChooseMissingProfile"])).ToArray();
        Empty.Visibility = Entries.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Problems.Children.Clear();
        foreach (var issue in vm.CatalogIssues)
        {
            Problems.Children.Add(new TextBlock { Text = vm.IssueText(issue), TextWrapping = TextWrapping.Wrap });
            if (issue.InnerException is JsonException)
            {
                var button = new Button { Content = L.Format("RepairCatalog", Path.GetFileName(issue.ItemPath)), HorizontalAlignment = HorizontalAlignment.Left };
                button.Click += async (_, _) => await PerformAsync(async () =>
                {
                    string path = issue.ItemPath!;
                    if (!Confirm(L.Format("ConfirmRepair", path))) return;
                    string? backup = path == CatalogStore.ProfilesPath ? await CatalogStore.RecoverAsync<ProfileCatalog>(path)
                        : path == CatalogStore.HistoryPath ? await CatalogStore.RecoverAsync<ConnectionHistory>(path)
                        : path == CatalogStore.SkipFoldersPath ? await CatalogStore.RecoverAsync<SkipFolderSettings>(path)
                        : await CatalogStore.RecoverAsync<Preferences>(path);
                    vm.ReloadCatalogs();
                    if (backup != null) MessageBox.Show(this, L.Format("CatalogBackup", backup), Title);
                });
                Problems.Children.Add(button);
            }
        }
        UpdateActions();
    }

    private void UpdateActions()
    {
        Open.IsEnabled = Entries.SelectedItem != null;
        Remove.IsEnabled = Entries.SelectedItem is HistoryGroup;
        Open.Content = Entries.SelectedItem is LibraryChoice ? L["OpenOneLibrary"] : L["OpenConnection"];
    }

    private void SelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => UpdateActions();

    private void OpenSelected(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is HistoryGroup group) vm.OpenHistory(group.Entry, null);
        else if (Entries.SelectedItem is LibraryChoice child) vm.OpenHistory(child.Entry, child.Library.Id);
        else return;
        DialogResult = true;
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void RemoveSelected(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is HistoryGroup group)
            await PerformAsync(() => vm.RemoveHistoryAsync(group.Entry));
    }

    private async void Import(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L["ImportLegacy"], Filter = "JSON (*.json)|*.json", InitialDirectory = SettingsStore.Folder };
        if (dialog.ShowDialog(this) != true) return;
        await PerformAsync(async () =>
        {
            var preview = await Task.Run(() => LegacyImport.Preview(dialog.FileName));
            string details = string.Join(Environment.NewLine, preview.Source.Profiles.Select(p => $"{p.Name}   {p.TenantId}   {p.ClientId}"));
            if (!Confirm(L.Format("ImportPreview", details, preview.Source.SiteUrl, preview.Source.LocalRoot, preview.Selection?.Included.Count ?? 0))) return;
            await preview.ImportAsync();
            vm.ReloadCatalogs();
        });
    }

    private async Task PerformAsync(Func<Task> action)
    {
        IsEnabled = false;
        try { await action(); Refresh(); }
        catch (Exception ex) when (ex is OperationException or IOException or UnauthorizedAccessException)
        {
            var op = ex as OperationException;
            MainViewModel.SaveLog(L, ex, Title, op?.ItemPath); // the message box has no room for technical details
            MessageBox.Show(this, L["Error" + (op?.Code ?? "FileIoError")] + Environment.NewLine + op?.ItemPath, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { IsEnabled = true; }
    }
}
