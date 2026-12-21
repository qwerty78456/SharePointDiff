using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SharePointDiff.Core;

namespace SharePointDiff.App;

internal static class HistorySmoke
{
    // Runs the ordinary empty/populated window. The caller owns the isolated catalogs.
    public static async Task<bool> RunAsync(MainWindow window, MainViewModel vm, string output, HttpCounter requests)
    {
        if (!SettingsStore.IsRedirected) return false;
        Directory.CreateDirectory(output);
        var results = new Dictionary<string, object?>();
        try
        {
            var native = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().FirstOrDefault(m =>
                string.Equals(m.ModuleName, "wpfgfx_cor3.dll", StringComparison.OrdinalIgnoreCase));
            results["WpfNative"] = native?.FileName ?? throw new InvalidOperationException("WPF rendering module not found.");
#pragma warning disable IL3000 // An empty assembly location is exactly the single-file behavior under test.
            results["BundledCoreLibrary"] = typeof(object).Assembly.Location.Length == 0;
#pragma warning restore IL3000
            results["Site"] = vm.SiteUrl;
            results["Root"] = vm.LocalRoot;
            results["Profiles"] = vm.Profiles.Count;
            results["SelectedProfile"] = vm.ProfileIndex;
            results["Issues"] = vm.CatalogIssues.Select(e => e.ItemPath).ToArray();
            results["History"] = vm.Recent.Count();
            var dialog = new HistoryWindow(vm) { Owner = window };
            Exception? failure = null;
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (vm.Recent.FirstOrDefault() is not { } entry)
                    {
                        if (!dialog.Empty.IsVisible) throw new InvalidOperationException("Empty history message is missing.");
                        dialog.Close();
                        return;
                    }
                    var row = (TreeViewItem)dialog.Entries.ItemContainerGenerator.ContainerFromIndex(0);
                    row.IsExpanded = true; row.UpdateLayout(); row.IsSelected = true;
                    if (!dialog.Open.IsEnabled || !dialog.Remove.IsEnabled) throw new InvalidOperationException("Cannot open connection.");
                    if (entry.Libraries.Length > 0)
                    {
                        var child = (TreeViewItem)row.ItemContainerGenerator.ContainerFromIndex(0);
                        child.IsSelected = true;
                        if (!dialog.Open.IsEnabled || dialog.Remove.IsEnabled || !Equals(dialog.Open.Content, vm.L["OpenOneLibrary"]))
                            throw new InvalidOperationException("Wrong actions for single library.");
                    }
                    dialog.Open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { failure = ex; dialog.Close(); }
            }), DispatcherPriority.ApplicationIdle);
            dialog.ShowDialog();
            if (failure != null) throw new InvalidOperationException("History window check failed.", failure);
            results["CompareEnabledAfterOpen"] = vm.ScanCommand.CanExecute(null);
            // Settings → Technical information on a real (not demo) window: one instance, live samples, no file or network access
            // (the script compares the catalogs folder before and after; the HTTP counter below covers the network).
            var info = window.ShowTechnicalInfo();
            if (!ReferenceEquals(info, window.ShowTechnicalInfo())) throw new InvalidOperationException("A second technical window opened.");
            await Task.Delay(1300);
            results["TechnicalInfoTicks"] = info.Model.Ticks;
            if (info.Model.Ticks < 1 || info.Model.Sections.Count == 0) throw new InvalidOperationException("Technical information did not refresh.");
            info.Close();
            if (!info.Model.Disposed) throw new InvalidOperationException("Technical information kept sampling after it closed.");
            if (File.Exists(Path.Combine(output, "exercise-profile-save")))
            {
                // The harness holds the same lock while the desktop and CLI queue their writes.
                await File.WriteAllTextAsync(Path.Combine(output, "ready"), "");
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while (!File.Exists(Path.Combine(output, "go"))) await Task.Delay(20, deadline.Token);
                vm.AddProfileCommand.Execute(null);
                vm.ProfileName = "Desktop writer";
                vm.Tenant = "contoso.onmicrosoft.com";
                vm.Client = "11111111-1111-1111-1111-111111111111";
                vm.SaveProfileCommand.Execute(null);
                await File.WriteAllTextAsync(Path.Combine(output, "saving"), "");
                while (vm.Busy) await Task.Delay(20, deadline.Token);
                if (vm.Profiles.All(p => p.Name != "Desktop writer")) throw new InvalidOperationException(vm.Error);
            }
            results["HttpRequests"] = requests.Count;
            if (requests.Count != 0) throw new InvalidOperationException("Opening history made an HTTP request.");
            results["Passed"] = true;
        }
        catch (Exception ex) { results["Passed"] = false; results["Error"] = ex.ToString(); }
        await JsonFiles.WriteAsync(Path.Combine(output, "history-checks.json"), results);
        return (bool)results["Passed"]!;
    }
    internal sealed class HttpCounter : EventListener
    {
        private int count;
        internal int Count => Volatile.Read(ref count);
        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "System.Net.Http") EnableEvents(source, EventLevel.Informational);
        }
        protected override void OnEventWritten(EventWrittenEventArgs args)
        {
            if (args.EventName == "RequestStart") Interlocked.Increment(ref count);
        }
    }
}
