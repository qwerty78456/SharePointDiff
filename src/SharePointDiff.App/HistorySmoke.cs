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
            results["LastChecked"] = vm.LastCheckedText;
            var dialog = new HistoryWindow(vm) { Owner = window };
            Exception? failure = null;
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    string problems = string.Join(Environment.NewLine, dialog.Problems.Children.OfType<TextBlock>().Select(t => t.Text));
                    if (vm.CatalogIssues.Any(e => !problems.Contains(vm.L["Error" + e.Code]) || problems.Contains(e.Code) || e.InnerException != null && problems.Contains(e.InnerException.Message)))
                        throw new InvalidOperationException("The history window must name a damaged file in words, without codes: " + problems);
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
            // Opening a connection never compared anything here; a folder without a finished comparison has no "last checked" line.
            if (window.LastCheckedLine.IsVisible != vm.LastCheckedText.Length > 0) throw new InvalidOperationException("The last check line does not follow its text.");
            if (window.SetUpSignInButton.Visibility == Visibility.Visible != vm.NeedsProfile || vm.NeedsProfile == vm.ProfileIndex >= 0) throw new InvalidOperationException("The sign-in set-up button must show exactly when no profile is selected.");
            // The selector is hidden while the only profile is the one in use; the notice that no profile exists may only appear when none does.
            results["ProfileChoice"] = window.ProfileChoice.Visibility == Visibility.Visible;
            if (window.ProfileChoice.Visibility == Visibility.Visible != (vm.Profiles.Count > 1 || vm.Profiles.Count == 1 && vm.NeedsProfile) || vm.ProfileNotice.Length > 0 != (vm.Profiles.Count == 0)) throw new InvalidOperationException("The connection panel does not fit the saved profiles: " + vm.ProfileNotice);
            // The reports of earlier sessions can be opened without a new Compare, for example to restore a file.
            results["ReportsFolder"] = vm.OpenReportsCommand.CanExecute(null);
            if (vm.OpenReportsCommand.CanExecute(null) != (vm.SiteUrl.Length > 0 && Directory.Exists(Workspace.DataRootFor(vm.SiteUrl, vm.LocalRoot)))) throw new InvalidOperationException("The reports folder must be available exactly when it exists.");
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            UiSmoke.Save(window, Path.Combine(output, "window.png"));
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
            // Settings → Skip folders: opening and cancelling writes nothing (the script compares the folder) and asks nobody.
            var rules = window.OpenSkipRules(modal: false);
            results["SkipFolders"] = vm.SkipFolders; results["SkipRules"] = rules.Model.Rules.Count; results["SkipLibraries"] = rules.Model.Libraries.Count; results["SkipRulesProblem"] = rules.Model.Error;
            if (rules.Model.Error.Length > 0 != (vm.SkipFoldersIssue != null) || window.SkipFoldersBox.IsChecked != vm.SkipFolders) throw new InvalidOperationException("Skip rules are not shown as they were read.");
            if (vm.SkipFoldersIssue != null)
            {
                // The user's rules are unknown now: the window says so, and Save may not replace them with the rules shown (the script compares the file).
                if (!vm.Error.Contains(vm.L["SkipRulesFallback"])) throw new InvalidOperationException("The main window does not say that only the default rule applies: " + vm.Error);
                rules.Model.Recordings = !rules.Model.Recordings;
                if (await rules.Model.SaveAsync() || !rules.Model.Error.Contains(vm.L["SkipRulesNotSaved"])) throw new InvalidOperationException("Rules were saved over a file that could not be read.");
            }
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            UiSmoke.Save(rules, Path.Combine(output, "rules.png")); rules.Close();
            // Settings → Guide and documentation: every document comes out of the EXE, which stands alone in its folder here. No browser, no request, no file.
            var docs = window.ShowDocs(); int asked = 0; docs.OpenExternal = _ => { asked++; return true; };
            foreach (string name in DocStore.Names) { docs.Navigate(name); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); if (docs.Current != name || docs.Viewer.Document.Blocks.Count == 0) throw new InvalidOperationException("Document missing: " + name); }
            docs.Navigate(DocStore.RuntimeNotices);
            if (!new System.Windows.Documents.TextRange(docs.Viewer.Document.ContentStart, docs.Viewer.Document.ContentEnd).Text.TrimStart().StartsWith(".NET Runtime uses third-party libraries", StringComparison.Ordinal) || asked != 0) throw new InvalidOperationException("The .NET runtime notices are not in the EXE.");
            docs.Navigate(DocStore.Guide); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            UiSmoke.Save(docs, Path.Combine(output, "docs.png")); docs.Close();
            results["Documents"] = DocStore.Names;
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
            // After the count, because requests to the stand-in for SharePoint are counted as well. A Compare must not wipe the message that the user's rules are not in force.
            if (vm.SkipFoldersIssue != null && vm.Recent.FirstOrDefault() is { } opened)
            {
                var outcome = DemoData.Outcome();
                vm.LoadAgentScan(outcome with { Scan = outcome.Scan with { SiteUrl = opened.Site, LocalRoot = opened.Root } }, SmokeSharePoint.Reader(), opened);
                vm.ScanCommand.Execute(null);
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while (vm.Busy) await Task.Delay(20, limit.Token);
                if (vm.StatusText != vm.L.Format("ScanComplete", 0, 0) || !vm.Error.Contains(vm.L.Format("ScanIssues", 1))) throw new InvalidOperationException("The synthetic Compare did not end as planned: " + vm.StatusText + " " + vm.Error);
                results["FallbackAfterCompare"] = vm.Error.Contains(vm.L["SkipRulesFallback"]);
                if (results["FallbackAfterCompare"] is not true) throw new InvalidOperationException("After a Compare nothing says that only the default rule applies: " + vm.Error);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                UiSmoke.Save(window, Path.Combine(output, "window-compared.png"));
            }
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
