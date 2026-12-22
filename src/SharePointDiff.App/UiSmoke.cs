using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>Opt-in rendering/integration harness on synthetic data, not a production operation.</summary>
internal static class UiSmoke
{
    public static async Task<bool> RunAsync(MainWindow window, MainViewModel vm, string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        try
        {
            if (!vm.Demo) throw new InvalidOperationException("UI smoke requires --demo");
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (App.HasFatalError) throw new InvalidOperationException("Fatal startup error; UI test must fail");
            var grid = window.FilesGrid;
            checks["SyntheticRows"] = vm.Rows.Count;
            var diagnostics = new List<object>();
            for (int i = 0; i < Math.Min(8, grid.Items.Count); i++)
            {
                grid.ScrollIntoView(grid.Items[i]); grid.UpdateLayout();
                var row = grid.ItemContainerGenerator.ContainerFromIndex(i) as DataGridRow;
                var pathText = row == null ? null : Descendants<TextBlock>(row).FirstOrDefault(t => t.Text == (row.Item as FileRow)?.Path);
                if (pathText == null || pathText.Foreground.ToString() == "#FFFFFFFF") throw new InvalidOperationException("File row text is white or missing");
                diagnostics.Add(new
                {
                    Index = i,
                    ItemType = row?.Item?.GetType().Name,
                    DataContextType = row?.DataContext?.GetType().Name,
                    ModelPath = (row?.Item as FileRow)?.Path,
                    Texts = row == null ? [] : Descendants<TextBlock>(row).Select(t => new { t.Text, t.ActualWidth, t.ActualHeight, Foreground = t.Foreground.ToString() }).ToArray()
                });
            }
            await JsonFiles.WriteAsync(Path.Combine(directory, "row-diagnostics.json"), diagnostics);
            // Size columns show text but must sort by bytes: 4.0 MB above 4.1 KB when sorted largest first.
            var sizeRows = new[] { 4_100L, 4_000_000L, 4_000_000_000L }.Select(size => new FileRow(new()
            {
                RelativePath = $"Engineering/Sort/{size}.bin", Status = DiffStatus.Match,
                Local = new($"Engineering/Sort/{size}.bin", $"Engineering/Sort/{size}.bin", new(size, "q", "s"), DateTime.UtcNow)
            }, vm.L, () => (OverwriteMode)vm.ModeIndex, () => { })).ToArray();
            foreach (var row in sizeRows) vm.Rows.Add(row);
            var localColumn = grid.Columns.First(c => c.SortMemberPath == "LocalBytes");
            // A mouse click on a header ends in ButtonBase.OnClick, which DataGridColumnHeader overrides to sort; call exactly that.
            var localHeader = Descendants<DataGridColumnHeader>(window).First(h => h.Column == localColumn);
            var onClick = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new InvalidOperationException("ButtonBase.OnClick not found");
            onClick.Invoke(localHeader, null); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            onClick.Invoke(localHeader, null); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var sorted = vm.FilesView.Cast<FileRow>().Select(r => r.LocalBytes).ToArray();
            bool descending = sorted.Zip(sorted.Skip(1)).All(p => Comparer<long?>.Default.Compare(p.First, p.Second) >= 0);
            var order = vm.FilesView.Cast<FileRow>().ToList();
            checks["SizeSortNumeric"] = descending && localColumn.SortDirection == System.ComponentModel.ListSortDirection.Descending &&
                order.IndexOf(sizeRows[2]) < order.IndexOf(sizeRows[1]) && order.IndexOf(sizeRows[1]) < order.IndexOf(sizeRows[0]) && sorted[^1] == null;
            if (checks["SizeSortNumeric"] is not true) throw new InvalidOperationException("Size column does not sort by bytes");
            foreach (var row in sizeRows) vm.Rows.Remove(row);
            vm.FilesView.SortDescriptions.Clear(); foreach (var column in grid.Columns) column.SortDirection = null;
            var first = vm.Rows.First(x => x.CanSelect); first.Selected = true;
            await Idle(window);
            // WPF now and then leaves the hidden row header of one row visible. It must not move that row or bring up a horizontal scroll bar.
            var headed = Descendants<DataGridRow>(grid).First(r => r.IsVisible); var rowHeader = Descendants<DataGridRowHeader>(headed).First(); var visibility = rowHeader.ReadLocalValue(UIElement.VisibilityProperty);
            rowHeader.Visibility = Visibility.Visible; await Idle(window);
            double shift = Box(Descendants<DataGridCell>(headed).First(), headed).Left;
            if (shift > 0.5 || Descendants<ScrollViewer>(grid).First().ComputedHorizontalScrollBarVisibility == Visibility.Visible) throw new InvalidOperationException($"A visible row header moves its row by {shift}");
            rowHeader.ClearValue(UIElement.VisibilityProperty); checks["RowsStayAligned"] = true;
            // Files whose bytes are already on this computer: say so instead of "about 0 B".
            var chosen = vm.Rows.Where(r => r.Selected).ToArray(); var known = vm.Rows.Where(r => r.Entry is { Status: DiffStatus.MissingLocal, ReusePath: null }).Take(2).ToArray();
            foreach (var row in chosen) row.Selected = false; known[0].Selected = true; known[0].Entry.ReusePath = "D:\\copy"; vm.RefreshPlanForSmoke(); await Idle(window);
            if (vm.Estimate != vm.L.Format("EstimateLocal", 1, 0)) throw new InvalidOperationException("Copies on this computer are not named: " + vm.Estimate);
            known[1].Selected = true; vm.RefreshPlanForSmoke(); await Idle(window);
            if (vm.Estimate != vm.L.Format("EstimateReuse", 2, 0, FileRow.FormatBytes(known[1].Entry.Remote!.Size, vm.L.Culture), 1)) throw new InvalidOperationException("Download and copies are not told apart: " + vm.Estimate);
            known[0].Entry.ReusePath = null; known[0].Selected = known[1].Selected = false; foreach (var row in chosen) row.Selected = true; vm.RefreshPlanForSmoke(); await Idle(window); checks["EstimateNamesLocalCopies"] = true;
            // Nothing selected: five equal tiles over the full-width list, and no details pane.
            CheckTiles(window, vm);
            if (vm.SelectedRow != null || window.DetailsPane.IsVisible) throw new InvalidOperationException("Details pane shown without a selection");
            double fullWidth = grid.ActualWidth;
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language; await Idle(window);
                if (vm.Details.Length > 0 || vm.SelectedPath.Length > 0) throw new InvalidOperationException("Text is offered for the hidden details pane");
                Save(window, Path.Combine(directory, language == 0 ? "vi-list.png" : "en-list.png"));
            }
            // Ticking works on the whole cell and never selects the row or opens the pane; Tab + Space on the box itself still works.
            grid.ScrollIntoView(first); grid.UpdateLayout();
            var tick = Descendants<CheckBox>((DependencyObject)grid.ItemContainerGenerator.ContainerFromItem(first)).Single();
            foreach (bool expected in new[] { false, true })
            {
                var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                tick.RaiseEvent(click); await Idle(window);
                if (first.Selected != expected || tick.IsChecked != expected || !click.Handled || vm.SelectedRow != null || window.DetailsPane.IsVisible)
                    throw new InvalidOperationException("Ticking a file must change its tick only");
            }
            var source = PresentationSource.FromVisual(window)!;
            foreach (bool expected in new[] { false, true })
            {
                foreach (var key in new[] { Keyboard.KeyDownEvent, Keyboard.KeyUpEvent }) tick.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = key });
                await Idle(window);
                if (first.Selected != expected || !tick.Focusable) throw new InvalidOperationException("Space no longer ticks a file");
            }
            checks["TickDoesNotOpenDetails"] = true;
            vm.SelectedRow = first; await Idle(window);
            if (!window.DetailsPane.IsVisible || window.DetailsPane.ActualWidth < 240 || grid.ActualWidth > fullWidth - 240 || !Descendants<TextBlock>(window.DetailsPane).Any(t => t.IsVisible && t.Text == first.Path))
                throw new InvalidOperationException("Details pane did not open for the selected file");
            window.DetailsClose.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle(window);
            if (vm.SelectedRow != null || grid.SelectedItem != null || window.DetailsPane.IsVisible || !first.Selected || Math.Abs(grid.ActualWidth - fullWidth) > 1)
                throw new InvalidOperationException("Closing the details pane must clear the selection, keep the tick and give the width back");
            grid.SelectedItem = first; await Idle(window);
            if (!window.DetailsPane.IsVisible || vm.SelectedRow != first) throw new InvalidOperationException("The same file could not be opened again");
            checks["DetailsPaneFollowsSelection"] = true;
            var permissionReports = new[] { new TokenPermissionReport("https://graph.microsoft.com", true, ["AllSites.FullControl", "Sites.Read.All", "openid", "profile", "email"], ["AllSites.FullControl"]),
                new TokenPermissionReport("https://contoso.sharepoint.com", true, ["AllSites.FullControl", "Sites.Read.All"], ["AllSites.FullControl"]) };
            vm.SetLocalizedError(() => PermissionMessages.Format(vm.L, permissionReports));
            foreach (var language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language;
                window.Width = Math.Min(1320, SystemParameters.WorkArea.Width - 32); window.Height = Math.Min(880, SystemParameters.WorkArea.Height - 32);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Save(window, Path.Combine(directory, language == 0 ? "vi-wide.png" : "en-wide.png"));
                if (!first.Selected) throw new InvalidOperationException("Selection lost during language change");
                // The technical footer moved behind Settings → Technical information.
                if (Descendants<TextBlock>(window).Any(t => t.IsVisible && (t.Text == vm.HashSummary || t.Text == vm.L["BackupNotice"])))
                    throw new InvalidOperationException("The technical footer is still shown in the main window");
                CheckHeader(window, vm);
                if (!window.SettingsMenu.IsVisible) throw new InvalidOperationException("Settings menu missing");
                foreach (var (item, text) in new[] { (window.SkipRulesItem, vm.L["SkipRulesMenu"]), (window.ProfileItem, vm.L["ProfileMenu"]), (window.StartupItem, vm.L["StartWithWindows"]), (window.DocsItem, vm.L["DocsMenu"]), (window.TechnicalInfoItem, vm.L["TechnicalInfoMenu"]), (window.AdvancedItem, vm.L["AdvancedMenu"]),
                    (window.RehashItem, vm.L["RehashAllLocal"]), (window.ReadAllRemoteItem, vm.L["ReadAllRemote"]), (window.IdleItem, vm.L["IdleVerification"]), (window.ReportsItem, vm.L["OpenReports"]) })
                    if (item.Header as string != text) throw new InvalidOperationException("Settings menu entry not localized: " + item.Name);
                if (window.VietnameseItem.IsChecked != (language == 0) || window.EnglishItem.IsChecked != (language == 1)) throw new InvalidOperationException("The language menu does not mark the current language");
                if (System.Windows.Automation.AutomationProperties.GetName(window.DetailsClose) != vm.L["Close"]) throw new InvalidOperationException("The close button of the details pane has no name");
                CheckAlignment(window);
                await CheckMenuAsync(window, Path.Combine(directory, language == 0 ? "vi-menu" : "en-menu"));
                // Numbers follow the UI language everywhere: summary tiles and the size cells of rows already on screen.
                string total = vm.SummaryStats[0].Value.ToString("N0", vm.L.Culture), size = FileRow.FormatBytes(42_000, vm.L.Culture), otherSize = language == 0 ? "42.0 KB" : "42,0 KB";
                bool hasTotal = Descendants<TextBlock>(window).Any(t => t.IsVisible && t.Text == total), hasSize = Descendants<TextBlock>(grid).Any(t => t.IsVisible && t.Text == size),
                    hasOther = Descendants<TextBlock>(grid).Any(t => t.IsVisible && t.Text == otherSize);
                if (!hasTotal || !hasSize || hasOther)
                    throw new InvalidOperationException($"Numbers are not formatted in the UI language ({total}: {hasTotal}, {size}: {hasSize}, {otherSize}: {hasOther}); visible: " +
                        string.Join(" | ", Descendants<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length is > 0 and < 12).Select(t => t.Text).Distinct().Take(60)));
                if (!vm.Error.StartsWith(vm.L["PermissionsCurrent"]) || !vm.Error.Contains(vm.L["PermissionsRemove"]) || !vm.Error.Contains("AllSites.FullControl") || !vm.Error.Contains("AllSites.Read"))
                    throw new InvalidOperationException("Permission error did not list granted/required/rejected scopes in the current language");
            }
            checks["PermissionErrorRelocalizes"] = true;
            // The language entries work as a pair, and choosing the current language again keeps its mark. OnClick is what a click ends in.
            var choose = typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, []) ?? throw new InvalidOperationException("MenuItem.OnClick not found");
            foreach (var (item, index) in new[] { (window.EnglishItem, 1), (window.VietnameseItem, 0), (window.EnglishItem, 1) })
            {
                choose.Invoke(item, null); await Idle(window);
                if (vm.LanguageIndex != index || window.EnglishItem.IsChecked != (index == 1) || window.VietnameseItem.IsChecked != (index == 0)) throw new InvalidOperationException("The language menu does not switch or mark the language");
            }
            checks["LanguageMenu"] = true;
            vm.SetLocalizedError(() => "");
            vm.RehashAllLocal = true; vm.ReadAllRemote = true;
            foreach (var language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (!vm.RehashAllLocal || !vm.ReadAllRemote || !window.RehashItem.IsChecked || !window.ReadAllRemoteItem.IsChecked || !first.Selected) throw new InvalidOperationException("Full-check options or selection lost on language switch");
                if (vm.L["SavedHash"] == "SavedHash" || vm.L["ReadAllRemote"] == "ReadAllRemote") throw new InvalidOperationException("Missing optimization labels");
            }
            vm.RehashAllLocal = false; vm.ReadAllRemote = false;
            checks["OptimizationOptionsRelocalizeAndPreserveSelection"] = true;

            var failure = new OperationIssue("DownloadSizeMismatch", "Docs/Size_mismatch.pptx",
                Diagnostic: new("DownloadHeaders", ExpectedBytes: 112898696, ObservedBytes: 112904447, HttpStatus: 200, BytesRead: 0));
            var failedRow = new FileRow(new() { RelativePath = failure.Path, Status = DiffStatus.Error, Issue = failure },
                vm.L, () => (OverwriteMode)vm.ModeIndex, () => { });
            vm.Rows.Add(failedRow);
            grid.SelectedItem = failedRow;
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                string message = vm.L["ErrorDownloadSizeMismatch"];
                string size = vm.L.Format("TransferBytes", 112898696, 112904447);
                if (failedRow.CanSelect || !Descendants<TextBlock>(window).Any(t => t.IsVisible && t.Text.Contains(message) && t.Text.Contains(size)) ||
                    !Descendants<Button>(window).Any(b => b.IsVisible && b.Content as string == vm.L["RecheckFile"]))
                    throw new InvalidOperationException("Failed-row message, size details, or recheck action did not render");
                Save(window, Path.Combine(directory, language == 0 ? "vi-transfer-error.png" : "en-transfer-error.png"));
            }
            vm.Rows.Remove(failedRow);
            vm.SelectedRow = first;
            checks["TransferFailureDetailsRelocalize"] = true;
            long lastRelief = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
            var background = vm.BackgroundWorkForSmokeAsync();
            await Task.Delay(150);
            if (!vm.Busy) throw new InvalidOperationException("Background work did not begin");
            vm.LanguageIndex = 0; vm.Filter = "Review_09999"; vm.FilesView.Refresh();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            vm.LanguageIndex = 1;
            if (!first.Selected || vm.FilesView.Cast<object>().Count() != 1) throw new InvalidOperationException("UI interaction failed during background work");
            vm.CancelCommand.Execute(null); await background.WaitAsync(TimeSpan.FromSeconds(2));
            if (vm.Busy) throw new InvalidOperationException("Stop did not release the UI");
            // An operation that has ended gives its memory back (MemoryRelief: a blocking, compacting gen2), also when it was stopped.
            for (int i = 0; GC.GetGCMemoryInfo(GCKind.FullBlocking).Index == lastRelief && i < 100; i++) await Task.Delay(50);
            var relief = GC.GetGCMemoryInfo(GCKind.FullBlocking);
            checks["MemoryReliefAfterOperation"] = relief.Index > lastRelief && relief.Generation == 2 && relief.Compacted;
            if (checks["MemoryReliefAfterOperation"] is not true) throw new InvalidOperationException("No full collection ran after the operation ended");
            vm.Filter = ""; checks["LanguageFilterAndStopDuringBackgroundWork"] = true;
            checks["FooterMovedToSettings"] = true;
            // Settings stays usable while work runs, so memory can be watched during Apply.
            background = vm.BackgroundWorkForSmokeAsync();
            await Task.Delay(150);
            if (!vm.Busy || !window.SettingsMenu.IsEnabled || !window.TechnicalInfoItem.IsEnabled || !window.DocsItem.IsEnabled || !window.LanguageMenu.IsEnabled) throw new InvalidOperationException("Settings menu disabled during work");
            await Idle(window);
            if (window.SkipRulesItem.IsEnabled || window.SkipFoldersBox.IsEnabled || window.ProfileItem.IsEnabled || window.StartupItem.IsEnabled || window.RehashItem.IsEnabled || window.ReadAllRemoteItem.IsEnabled || window.IdleItem.IsEnabled) throw new InvalidOperationException("Settings that change the work can be chosen during work");
            var info = window.ShowTechnicalInfo();
            if (!ReferenceEquals(info, window.ShowTechnicalInfo()) || Application.Current.Windows.OfType<TechnicalInfoWindow>().Count() != 1 || info.Owner != window)
                throw new InvalidOperationException("Technical information must be one window owned by the main window");
            await Task.Delay(1300);
            if (info.Model.Ticks < 1) throw new InvalidOperationException("Technical information is not refreshed by its timer");
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var rows = info.Model.Sections.SelectMany(s => s.Rows).ToArray();
                if (info.Title != vm.L["TechnicalInfo"] || !rows.Any(r => r.Label == vm.L["TechWorkingSet"] && r.Value.Length > 0) ||
                    !rows.Any(r => r.Label == vm.L["TechLastScanFile"] && r.Value == vm.L["TechNotCompared"]))
                    throw new InvalidOperationException("Technical information is incomplete, not localized, or touched files in demo");
                Save(info, Path.Combine(directory, language == 0 ? "vi-technical.png" : "en-technical.png"));
            }
            // A primary button label is white on the accent colour while enabled (the app-wide TextBlock style made it dark on teal).
            var copyLabel = Descendants<TextBlock>(Descendants<Button>(info).First(b => b.Content as string == vm.L["TechCopy"])).First();
            if (copyLabel.Foreground is not SolidColorBrush { Color: var labelColor } || labelColor != Colors.White)
                throw new InvalidOperationException("Primary button label is not white: " + copyLabel.Foreground);
            var applyButton = Descendants<Button>(window).First(b => b.Content as string == vm.L["Apply"]);
            if (applyButton.IsEnabled || Descendants<TextBlock>(applyButton).First().Foreground is not SolidColorBrush { Color: var disabledColor } || disabledColor == Colors.White)
                throw new InvalidOperationException("The disabled Apply button must keep a dark label on its grey background");
            // The Button template paints a light background on hover and press (by TargetName, over the accent): the label must stay readable.
            var copyButton = Descendants<Button>(info).First(b => b.Content as string == vm.L["TechCopy"]);
            foreach (var (owner, name) in new[] { (typeof(UIElement), "IsMouseOverPropertyKey"), (typeof(ButtonBase), "IsPressedPropertyKey") })
            {
                var key = (DependencyPropertyKey)owner.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                copyButton.SetValue(key, true); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var back = (Descendants<Border>(copyButton).First().Background as SolidColorBrush)?.Color; var fore = (Descendants<TextBlock>(copyButton).First().Foreground as SolidColorBrush)?.Color;
                copyButton.ClearValue(key); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                if (back is not { } b || fore is not { } f || Contrast(b, f) < 4.5)
                    throw new InvalidOperationException($"Primary button label unreadable with {key.DependencyProperty.Name}: {fore} on {back}");
            }
            checks["PrimaryButtonHoverPressedReadable"] = true;
            // Settings → Technical information brings back a window the user minimized (Activate alone does not restore it).
            info.WindowState = WindowState.Minimized; await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (!ReferenceEquals(window.ShowTechnicalInfo(), info) || info.WindowState != WindowState.Normal)
                throw new InvalidOperationException("Technical information stayed minimized after the menu was chosen again");
            string report = info.Model.BuildReport(); // never the real clipboard here: it would overwrite the user's
            if (!report.Contains(vm.HashSummary) || !report.Contains(vm.L["TechPrivateBytes"])) throw new InvalidOperationException("Technical report incomplete");
            checks["TechnicalInfoTicks"] = info.Model.Ticks;
            vm.CancelCommand.Execute(null); await background.WaitAsync(TimeSpan.FromSeconds(2));
            info.Close(); await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (!info.Model.Disposed || Application.Current.Windows.OfType<TechnicalInfoWindow>().Any()) throw new InvalidOperationException("Technical information did not close cleanly");
            checks["TechnicalInfoWindow"] = true;
            checks["LanguageSelectionPreserved"] = true;
            checks["VietnameseResources"] = new LocalizationService()["Compare"];
            window.Width = Math.Min(1000, SystemParameters.WorkArea.Width - 32); window.Height = Math.Min(740, SystemParameters.WorkArea.Height - 32);
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language; vm.SelectedRow = first; await Idle(window);
                CheckHeader(window, vm); CheckAlignment(window); CheckBottomBar(window, vm);
                if (!window.SettingsMenu.IsVisible || window.SettingsMenu.ActualWidth <= 0 || Box(window.SettingsMenu, window).Right > window.ActualWidth) throw new InvalidOperationException("Header is clipped at the compact size");
                Save(window, Path.Combine(directory, language == 0 ? "vi-compact.png" : "en-compact.png"));
                if (!window.DetailsPane.IsVisible || Descendants<ScrollViewer>(grid).First().ComputedHorizontalScrollBarVisibility == Visibility.Visible || grid.Columns[0].ActualWidth < 40)
                    throw new InvalidOperationException("The file list does not fit beside the details pane at the compact size");
                vm.SelectedRow = null; await Idle(window); CheckTiles(window, vm);
            }
            checks["AppNameLocalized"] = true; checks["SummaryTiles"] = vm.SummaryStats.Count; checks["ControlsAligned"] = true; checks["BottomBarFits"] = true;
            Save(window, Path.Combine(directory, "en-compact-150.png"), 1.5);
            Save(window, Path.Combine(directory, "en-compact-200.png"), 2);
            // Many libraries wrap inside the card: no horizontal scroll bar, no overlap, and an underscore in a title is shown.
            var extra = Enumerable.Range(1, 13).Select(i => new LibraryRow(DemoData.Library with { Id = "demo" + i, DriveId = "demo" + i, Title = "Thư_viện tài liệu " + i, LocalFolder = "Library" + i })).ToArray();
            foreach (var row in extra) vm.Libraries.Add(row);
            await Idle(window);
            var boxes = Descendants<CheckBox>(window.LibraryList).Where(c => c.IsVisible).Select(c => Box(c, window.LibraryList)).ToArray();
            DependencyObject host = window.LibraryList; while (host is not ScrollViewer) host = VisualTreeHelper.GetParent(host);
            if (boxes.Length != 14 || ((ScrollViewer)host).ComputedHorizontalScrollBarVisibility == Visibility.Visible || boxes.Select(r => Math.Round(r.Top)).Distinct().Count() < 2 ||
                boxes.Any(r => r.Left < -0.5 || r.Right > window.LibraryList.ActualWidth + 0.5) || boxes.Any(a => boxes.Any(c => a != c && a.IntersectsWith(Rect.Inflate(c, -1, -1)))) || grid.ActualHeight < 100) // about the header and two rows, which FitHeight keeps on a low window
                throw new InvalidOperationException("Library check boxes must wrap inside the card and leave room for the file list");
            if (!Descendants<TextBlock>(window.LibraryList).Any(t => t.Text == extra[0].Title)) throw new InvalidOperationException("An underscore in a library title is not shown");
            CheckAlignment(window); checks["LibraryListWraps"] = true;
            Save(window, Path.Combine(directory, "en-libraries.png"));
            foreach (var row in extra) vm.Libraries.Remove(row);
            await Idle(window);
            await CheckSkipFoldersAsync(window, vm, directory); checks["SkipFoldersHideCountAndPlanNothing"] = true;
            await CheckSkipRulesAsync(window, vm, directory); checks["SkipRulesWindow"] = true;
            await CheckRulesWindowOnLowScreenAsync(window, vm); checks["SkipRulesWindowStaysOnLowScreen"] = true;
            await CheckDocsAsync(window, vm, directory); checks["DocsWindow"] = true; checks["DocsDocuments"] = DocStore.Names.Count;
            int realized = Enumerable.Range(0, grid.Items.Count).Count(i => grid.ItemContainerGenerator.ContainerFromIndex(i) != null);
            checks["RealizedRows"] = realized;
            if (realized >= 500) throw new InvalidOperationException("Row virtualization is not active");
            vm.ModeIndex = 1;
            var watch = Stopwatch.StartNew(); vm.SelectVisibleCommand.Execute(null); watch.Stop();
            checks["SelectVisibleMilliseconds"] = watch.ElapsedMilliseconds;
            checks["SelectedRows"] = vm.Rows.Count(x => x.Selected);
            if (watch.Elapsed > TimeSpan.FromSeconds(3)) throw new InvalidOperationException("Selection blocked UI too long");
            vm.ModeIndex = 2;
            checks["AllDifferencePlan"] = vm.CurrentPlan.Replacements;
            vm.Filter = "Review_09999"; vm.FilesView.Refresh();
            checks["FilteredRows"] = vm.FilesView.Cast<object>().Count();
            checks["AllModeIncludesHiddenDifferences"] = vm.CurrentPlan.Replacements == 1000;
            if (vm.CurrentPlan.Replacements != 1000) throw new InvalidOperationException("All mode was limited by UI filter");
            vm.Filter = ""; vm.LanguageIndex = 0; window.Width = Math.Min(1320, SystemParameters.WorkArea.Width - 32); window.Height = Math.Min(880, SystemParameters.WorkArea.Height - 32);
            if (App.HasFatalError) throw new InvalidOperationException("Fatal UI error; UI test must fail");
            checks["StartWithWindowsDisabledInDemo"] = !vm.CanStartWithWindows;
            if (vm.CanStartWithWindows) throw new InvalidOperationException("Startup toggle must be disabled in demo");
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language; vm.ConnectionExpanded = false; await Idle(window);
                if (!window.ConnectionSummaryLine.IsVisible || !window.ConnectionSummaryLine.Text.Contains("contoso.sharepoint.com/sites/Engineering") || !window.ConnectionSummaryLine.Text.Contains(DemoData.Root))
                    throw new InvalidOperationException("The closed connection panel does not say from where to where");
                vm.ConnectionExpanded = true; await Idle(window);
                if (window.ConnectionSummaryLine.Text.Length > 0 || window.ProfileChoice.IsVisible || window.SetUpSignInButton.IsVisible) throw new InvalidOperationException("The connection panel shows more than one profile needs");
                CheckAlignment(window);
                Save(window, Path.Combine(directory, language == 0 ? "vi-connection.png" : "en-connection.png"));
                // A second profile brings the selector back; the dialog under Settings holds the fields.
                vm.Profiles.Add(new("Fabrikam", "fabrikam.onmicrosoft.com", "11111111-1111-1111-1111-111111111111")); await Idle(window);
                if (!window.ProfileChoice.IsVisible) throw new InvalidOperationException("Two profiles, but no way to choose one");
                CheckAlignment(window); Save(window, Path.Combine(directory, language == 0 ? "vi-connection-profiles.png" : "en-connection-profiles.png"));
                vm.Profiles.RemoveAt(1);
                var dialog = window.OpenProfile(modal: false); await Idle(window);
                if (dialog.Title != vm.L["Profile"] || dialog.Owner != window || dialog.ProfileBox.SelectedIndex != 0) throw new InvalidOperationException("The profile dialog is incomplete or not localized");
                CheckAlignment(dialog); Save(dialog, Path.Combine(directory, language == 0 ? "vi-profile.png" : "en-profile.png"));
                dialog.Close(); await Idle(window);
            }
            if (Application.Current.Windows.OfType<ProfileWindow>().Any() || vm.Rows.Count != 10000) throw new InvalidOperationException("The profile dialog stayed open or changed the comparison");
            checks["ConnectionPanelAndProfileDialog"] = true; vm.ConnectionExpanded = false;
            await CheckLowWindowAsync(window, vm, directory); checks["ListAndButtonsVisibleInLowWindow"] = true;
            await CheckPlanIsReleasedAsync(window, directory); checks["ApplyReleasesOldPlan"] = true;
            await CheckProfileEditingAsync(window, vm); checks["ProfileDialogEditsACopy"] = true; // last: it ends with an empty list
            checks["Passed"] = true;
        }
        catch (Exception ex) { checks["Passed"] = false; checks["Error"] = ex.ToString(); }
        await JsonFiles.WriteAsync(Path.Combine(directory, "ui-checks.json"), checks);
        return checks["Passed"] is true;
    }
    /// <summary>Rows in a skipped folder are neither listed, counted nor planned, not even by "Replace all differences"; clearing the box brings them back at once.</summary>
    private static async Task CheckSkipFoldersAsync(MainWindow window, MainViewModel vm, string directory)
    {
        var remote = vm.Rows.First(r => r.Entry.Remote != null).Entry.Remote!; var local = vm.Rows.First(r => r.Entry.Local != null).Entry.Local!;
        FileRow Row(string path, DiffStatus status) => new(new()
        {
            RelativePath = path, Status = status,
            Remote = status == DiffStatus.LocalOnly ? null : remote with { RelativePath = path, Name = Path.GetFileName(path), ItemId = path, ListItemId = path },
            Local = status == DiffStatus.MissingLocal ? null : local with { RelativePath = path, FullPath = path }
        }, vm.L, () => (OverwriteMode)vm.ModeIndex, () => { });
        FileRow[] hidden = [Row("Engineering/Recordings/Họp tuần.mp4", DiffStatus.MissingLocal), Row("Engineering/Kênh A/RECORDINGS/2026/a.mp4", DiffStatus.DifferentHash),
            Row("Engineering/Récordings/b.mp4", DiffStatus.LocalOnly), Row("Engineering/recordings/c.mp4", DiffStatus.Unverified),
            .. Enumerable.Range(1, 1244).Select(i => Row($"Engineering/General/Recordings/{i:0000}.mp4", DiffStatus.MissingLocal))];
        FileRow[] kept = [Row("Engineering/Recordings.mp4", DiffStatus.MissingLocal), Row("Engineering/My Recordings/d.mp4", DiffStatus.DifferentHash), Row("Recordings/e.mp4", DiffStatus.MissingLocal)];
        int total = vm.SummaryStats[0].Value, missing = vm.CurrentPlan.Missing, language = vm.LanguageIndex;
        if (!vm.SkipFolders || window.SkipFoldersBox.IsChecked != true || !window.SkipFoldersBox.IsEnabled || window.SkipFoldersBox.Content as string != vm.L["SkipFolders"]) throw new InvalidOperationException("Skipping must be on by default, without a count while nothing is skipped");
        foreach (var row in hidden.Concat(kept)) vm.Rows.Add(row);
        vm.ModeIndex = 1; vm.SelectVisibleCommand.Execute(null); bool touched = hidden[1].Selected; // differences can be ticked in this mode; a skipped one must not be
        vm.ModeIndex = 2;
        foreach (int each in new[] { 0, 1 })
        {
            vm.LanguageIndex = each; await Idle(window);
            var shown = vm.FilesView.Cast<FileRow>().ToHashSet(); var plan = vm.CurrentPlan;
            if (hidden.Any(shown.Contains) || !kept.All(shown.Contains) || vm.SummaryStats[0].Value != total + 3 || plan.Missing != missing + 2 || plan.Replacements != 1001 || plan.Items.Any(i => hidden.Any(h => ReferenceEquals(h.Entry, i.Entry))))
                throw new InvalidOperationException($"Skipped folders are listed, counted or planned: total {vm.SummaryStats[0].Value}, new {plan.Missing}, replaced {plan.Replacements}");
            if (window.SkipFoldersBox.Content as string != (each == 0 ? "Bỏ qua thư mục (1.248 tệp)" : "Skip folders (1,248 files)") || vm.SkippedCount != 1248) throw new InvalidOperationException("The skip box does not show how many files it hides: " + window.SkipFoldersBox.Content);
            CheckAlignment(window); CheckBottomBar(window, vm);
            Save(window, Path.Combine(directory, each == 0 ? "vi-skip.png" : "en-skip.png"));
        }
        window.SkipFoldersBox.IsChecked = false; await Idle(window);
        var everything = vm.FilesView.Cast<FileRow>().ToHashSet();
        if (touched || vm.SkipFolders || !hidden.All(everything.Contains) || vm.SummaryStats[0].Value != total + 3 + hidden.Length || vm.CurrentPlan.Replacements != 1002 || vm.CurrentPlan.Missing != missing + 2 + 1245 || window.SkipFoldersBox.Content as string != vm.L["SkipFolders"])
            throw new InvalidOperationException("Clearing the skip box must bring the files back without a new Compare");
        vm.SelectedRow = hidden[0]; await Idle(window);
        if (!window.DetailsPane.IsVisible) throw new InvalidOperationException("A file that is shown again cannot be opened");
        window.SkipFoldersBox.IsChecked = true; await Idle(window);
        if (vm.SelectedRow != null || window.DetailsPane.IsVisible || vm.CurrentPlan.Replacements != 1001) throw new InvalidOperationException("A skipped file stayed open or planned after the box was ticked again");
        foreach (var row in hidden.Concat(kept)) vm.Rows.Remove(row);
        vm.ModeIndex = 1; vm.ClearVisibleCommand.Execute(null); vm.ModeIndex = 0; vm.SelectVisibleCommand.Execute(null); vm.LanguageIndex = language; // as before: every missing file ticked, no difference
        if (vm.SkippedCount != 0 || vm.SummaryStats[0].Value != total || vm.CurrentPlan.Missing != missing) throw new InvalidOperationException("The skip check did not restore the list");
    }
    /// <summary>The rules window, driven through its controls: what it refuses, the live count, Cancel, Save and the switch.</summary>
    private static async Task CheckSkipRulesAsync(MainWindow window, MainViewModel vm, string directory)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        int language = vm.LanguageIndex; bool existed = File.Exists(CatalogStore.SkipFoldersPath);
        foreach (int each in new[] { 0, 1 })
        {
            vm.LanguageIndex = each; var dialog = window.OpenSkipRules(modal: false); var model = dialog.Model; await Idle(window);
            if (dialog.Owner != window || dialog.Title != vm.L["SkipRulesTitle"] || !dialog.Note.IsVisible || dialog.Note.Text != vm.L["SkipRulesNote"] || !dialog.Note.Text.Contains(vm.L["SkipFolders"]) || dialog.EnabledBox.IsChecked != true || dialog.RecordingsBox.IsChecked != true ||
                model.Rules.Count != 0 || model.Libraries.Single().Title != "Engineering" || !dialog.AddForm.IsVisible || dialog.NeedsConnection.IsVisible || dialog.ErrorLine.IsVisible || dialog.TextKind.IsChecked != true || dialog.RegexHint.IsVisible || model.OtherSites.Length > 0 || dialog.PreviewLine.Text != vm.L.Format("SkipRulesPreview", 0))
                throw new InvalidOperationException("The rules window does not start with the default rule and a simple form");
            CheckAlignment(dialog); Save(dialog, Path.Combine(directory, each == 0 ? "vi-rules.png" : "en-rules.png"));
            void Refused(string pattern, string message)
            {
                dialog.PatternBox.Text = pattern; Click(dialog.AddButton);
                if (dialog.ErrorLine.Text != message || model.Rules.Count != 0) throw new InvalidOperationException($"The rule \"{pattern}\" was not refused: {dialog.ErrorLine.Text}");
            }
            Refused("", vm.L["SkipRuleEmpty"]); Refused("a/b", vm.L["SkipRulePath"]);
            dialog.RegexKind.IsChecked = true; await Idle(window);
            if (!dialog.RegexHint.IsVisible || dialog.ErrorLine.IsVisible || dialog.AccentBox.IsEnabled || dialog.AccentBox.IsChecked != true || !dialog.CaseBox.IsEnabled) throw new InvalidOperationException("The form does not follow the kind of rule");
            Refused("(", vm.L["SkipRuleInvalidRegex"]); Refused("(?<=a)b", vm.L["SkipRuleInvalidRegex"]); Refused(".*", vm.L["SkipRuleMatchesAll"]);
            // The count follows the typing, before the rule is added.
            dialog.PatternBox.Text = each == 0 ? @"tài liệu\s*" : @"T.*u\s"; await Idle(window);
            string preview = vm.L.Format("SkipRulesPreview", 6666);
            if (dialog.PreviewLine.Text != preview || dialog.ErrorLine.IsVisible || vm.SkippedCount != 0) throw new InvalidOperationException("The rules window does not count what the draft skips: " + dialog.PreviewLine.Text);
            Click(dialog.AddButton); await Idle(window);
            dialog.TextKind.IsChecked = true; dialog.AccentBox.IsChecked = true; dialog.CaseBox.IsChecked = true; dialog.PatternBox.Text = "Nháp"; Click(dialog.AddButton);
            dialog.PatternBox.Text = " Nháp "; Click(dialog.AddButton); await Idle(window); // the same rule again
            if (model.Rules.Count != 2 || dialog.PatternBox.Text.Length > 0 || model.Rules.Any(r => r.Library != "Engineering" || r.Rule.IsGlobal) || model.Rules[1].Kind != string.Join(" · ", vm.L["SkipRuleKindText"], vm.L["SkipRuleMatchCase"], vm.L["SkipRuleMatchDiacritics"]))
                throw new InvalidOperationException("The rules were not added or not described");
            dialog.RegexKind.IsChecked = true; dialog.PatternBox.Text = "("; Click(dialog.AddButton); await Idle(window); // the tallest state for the picture
            CheckAlignment(dialog); Save(dialog, Path.Combine(directory, each == 0 ? "vi-rules-filled.png" : "en-rules-filled.png"));
            // On a low screen the middle scrolls; Save and the reason for a refusal stay in view.
            double height = dialog.MaxHeight; dialog.MaxHeight = 420; await Idle(window);
            if (height > SystemParameters.WorkArea.Height || dialog.ActualHeight > 421 || Box(dialog.SaveButton, dialog).Bottom > dialog.ActualHeight || !dialog.ErrorLine.IsVisible || Box(dialog.ErrorLine, dialog).Bottom > Box(dialog.SaveButton, dialog).Top)
                throw new InvalidOperationException("The rules window does not fit a low screen");
            Save(dialog, Path.Combine(directory, each == 0 ? "vi-rules-low.png" : "en-rules-low.png")); dialog.MaxHeight = height;
            // A typed rule that cannot be used stops Save instead of getting lost.
            Click(dialog.SaveButton); await Idle(window);
            if (!dialog.IsVisible || vm.SkippedCount != 0) throw new InvalidOperationException("Save ignored a rule that cannot be used");
            dialog.PatternBox.Text = ""; Click(dialog.SaveButton); await Idle(window);
            vm.ModeIndex = 2;
            if (dialog.IsVisible || vm.SkippedCount != 6666 || vm.SummaryStats[0].Value != 3334 || vm.CurrentPlan.Replacements != 333 || window.SkipFoldersBox.Content as string != vm.L.Format("SkipFoldersCount", 6666)) throw new InvalidOperationException("Saved rules do not apply to the open list");
            vm.ModeIndex = 0;
            // Cancel throws the draft away; a removed rule and the switch take effect at Save.
            dialog = window.OpenSkipRules(modal: false); await Idle(window); dialog.EnabledBox.IsChecked = false; Click(Descendants<Button>(dialog).First(b => b.IsCancel)); await Idle(window);
            if (dialog.IsVisible || !vm.SkipFolders || vm.SkippedCount != 6666) throw new InvalidOperationException("Cancel saved the rules");
            dialog = window.OpenSkipRules(modal: false); await Idle(window);
            Click(Descendants<Button>(dialog.RuleList).First()); dialog.EnabledBox.IsChecked = false; await Idle(window);
            if (dialog.Model.Rules.Count != 1 || dialog.PreviewLine.Text != vm.L.Format("SkipRulesPreview", 0) || dialog.PatternBox.IsEnabled) throw new InvalidOperationException("The switch does not turn the rules off");
            Click(dialog.SaveButton); await Idle(window);
            if (vm.SkipFolders || window.SkipFoldersBox.IsEnabled || window.SkipFoldersBox.IsChecked != false || vm.SkippedCount != 0 || vm.SkipFoldersHint != vm.L["SkipFoldersOffHint"]) throw new InvalidOperationException("With skipping turned off the box must be clear and disabled");
            if (await vm.SaveSkipFoldersAsync(SkipFolderSettings.Default) != null || !vm.SkipFolders || !window.SkipFoldersBox.IsEnabled || vm.SummaryStats[0].Value != 10000 || vm.CurrentPlan.Missing != 1000) throw new InvalidOperationException("The default rules did not come back");
            // The choice of a closed window that is still in memory must not clear the choice of the next one, as a named radio group would.
            var closed = window.OpenSkipRules(modal: false); await Idle(window); closed.RegexKind.IsChecked = true; await Idle(window); closed.Close();
            dialog = window.OpenSkipRules(modal: false); await Idle(window);
            if (dialog.TextKind.IsChecked != true || dialog.RegexKind.IsChecked != false || dialog.Model.IsRegex) throw new InvalidOperationException("The rules window opens without a kind of rule after it was closed with the other kind");
            dialog.Close(); GC.KeepAlive(closed);
        }
        vm.LanguageIndex = language; await Idle(window);
        if (Application.Current.Windows.OfType<SkipRulesWindow>().Any() || File.Exists(CatalogStore.SkipFoldersPath) && !existed) throw new InvalidOperationException("The rules window stayed open or wrote a file in demo");
    }
    /// <summary>The rules window grows with every rule. On a screen as low as a common laptop's its buttons must not end up below the work area; that screen is only simulated here.</summary>
    private static async Task CheckRulesWindowOnLowScreenAsync(MainWindow window, MainViewModel vm)
    {
        var area = SystemParameters.WorkArea; var (left, top, width, height) = (window.Left, window.Top, window.Width, window.Height);
        foreach (double work in new[] { 672d, 728d }) // Full HD at 150 %, and 1366 x 768
        {
            window.Width = window.MinWidth; window.Height = Math.Max(window.MinHeight, work - 32); window.Left = area.Left; window.Top = area.Top + Math.Max(0, (work - window.Height) / 2); await Idle(window);
            var dialog = window.OpenSkipRules(modal: false); dialog.MaxHeight = Math.Min(dialog.MaxHeight, work - 32); await Idle(window);
            for (int i = 1; i <= 5; i++)
            {
                dialog.Model.Pattern = "Thư mục " + i; if (!dialog.Model.Add()) throw new InvalidOperationException("Rule not added: " + dialog.Model.Error);
                await Idle(window); double bottom = dialog.Top - area.Top + dialog.ActualHeight;
                if (dialog.Top < area.Top - 0.5 || bottom > work + 0.5) throw new InvalidOperationException($"With {i} rules the rules window ends at {bottom:0} on a screen of {work:0}");
            }
            dialog.Close();
        }
        window.Width = width; window.Height = height; window.Left = left; window.Top = top; await Idle(window);
        if (vm.SkipSettings.Rules.Count != 1) throw new InvalidOperationException("Closing the rules window saved its rules");
    }
    /// <summary>On a low window neither a long error nor the open connection panel may hide the list, the buttons or the status line. What is visible is measured: a list that is pushed
    /// under the bottom card still has its ActualHeight.</summary>
    private static async Task CheckLowWindowAsync(MainWindow window, MainViewModel vm, string directory)
    {
        var (language, width, height) = (vm.LanguageIndex, window.Width, window.Height); var outcome = DemoData.Outcome();
        vm.LoadAgentScan(outcome with { Scan = outcome.Scan with { LocalRoot = directory } }, null); // as after a Compare: a folder that exists (no hint about it) and the line with the last check
        void Detail(string text) => typeof(MainViewModel).GetProperty(nameof(MainViewModel.ErrorDetail))!.SetValue(vm, text); // a real error always comes with details, which take a line of their own
        void Measure(string state, bool connectNeeded = false)
        {
            var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0); Rect list = Box(window.FilesGrid, client), card = Box(window.BottomCard, client), connect = Box(Descendants<Button>(window.ConnectionCard).First(b => b.Content as string == vm.L["Connect"]), client);
            double visible = Math.Min(list.Bottom, card.Top) - list.Top, needed = 42 + 2 * window.FilesGrid.RowHeight; // the header and two rows
            if (visible < needed || card.Bottom > client.ActualHeight + 0.5 || Box(window.StatusLine, client).Bottom > client.ActualHeight || Box(window.ApplyButton, client).Bottom > client.ActualHeight || connectNeeded && connect.Bottom > Box(window.ConnectionScroll, client).Bottom + 0.5)
                throw new InvalidOperationException($"{window.ActualWidth:0}x{window.ActualHeight:0}, {vm.L.CultureName}, {vm.Libraries.Count} libraries, {state}: {visible:0} px of the list are visible, {needed:0} needed; the bottom card ends at {card.Bottom:0} of {client.ActualHeight:0}, the connect button at {connect.Bottom:0} of {Box(window.ConnectionScroll, client).Bottom:0}");
        }
        var extra = Enumerable.Range(1, 13).Select(i => new LibraryRow(DemoData.Library with { Id = "low" + i, Title = "Thư viện tài liệu " + i })).ToArray();
        foreach (int each in new[] { 0, 1 })
        foreach (var (w, h) in new[] { (960d, 680d), (1366d, 696d) })
        foreach (bool many in new[] { false, true })
        {
            vm.LanguageIndex = each; window.Width = w; window.Height = h; if (many) foreach (var row in extra) vm.Libraries.Add(row);
            vm.ConnectionExpanded = true; await Idle(window); Measure("panel open"); vm.ConnectionExpanded = false;
            vm.SetLocalizedError(() => vm.L.Format("ScanIssues", 20) + Environment.NewLine + string.Join(Environment.NewLine, Enumerable.Range(1, 20).Select(i => vm.L["ErrorFileIoError"] + ": Engineering/" + i)));
            Detail("details"); await Idle(window); Measure("20 issues"); if (!many && w == 960) Save(window, Path.Combine(directory, each == 0 ? "vi-low-error.png" : "en-low-error.png"));
            vm.ConnectionExpanded = true; await Idle(window); Measure("20 issues, panel open");
            vm.SetLocalizedError(() => vm.L["ErrorSignInRequired"] + Environment.NewLine + DemoData.Site); await Idle(window); Measure("sign-in error, panel open", connectNeeded: true);
            vm.SetLocalizedError(() => ""); Detail(""); vm.ConnectionExpanded = false; foreach (var row in extra) vm.Libraries.Remove(row);
            await Idle(window); if (!window.SummaryTiles.IsVisible) throw new InvalidOperationException("The tiles do not come back when there is room again");
        }
        vm.LanguageIndex = language; window.Width = width; window.Height = height; await Idle(window);
    }
    /// <summary>Closing the profile dialog is a cancel, saving the same registration keeps the connection and the list, and only another registration asks for a new connection.</summary>
    private static async Task CheckProfileEditingAsync(MainWindow window, MainViewModel vm)
    {
        var click = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!; // a click: the event and the command
        async Task Press(ProfileWindow dialog, string key) { click.Invoke(Descendants<Button>(dialog).First(b => b.Content as string == vm.L[key]), null); await Idle(window); await Idle(window); }
        void Kept(string after)
        {
            if (vm.ProfileIndex != 0 || vm.Rows.Count != 10000 || vm.Libraries.Count != 1 || vm.ConnectionExpanded) throw new InvalidOperationException($"{after} must keep the connection and the list: profile {vm.ProfileIndex}, {vm.Rows.Count} rows, {vm.Libraries.Count} libraries");
        }
        async Task<ProfileWindow> OpenAsync()
        {
            var opened = window.OpenProfile(modal: false); await Idle(window); var saved = vm.Profiles[0];
            if (opened.ProfileBox.SelectedIndex != 0 || (vm.ProfileName, vm.Tenant, vm.Client) != (saved.Name, saved.TenantId, saved.ClientId) || opened.Problem.IsVisible) throw new InvalidOperationException($"The profile dialog does not start from the saved profile: {vm.ProfileName} | {vm.Tenant} | {vm.Client}");
            return opened;
        }
        Kept("Before the test the window");
        vm.Profiles.Add(new("Fabrikam", "fabrikam.onmicrosoft.com", "11111111-1111-1111-1111-111111111111"));
        var dialog = await OpenAsync(); dialog.ProfileBox.SelectedIndex = 1; await Idle(window); if (vm.Tenant != "fabrikam.onmicrosoft.com") throw new InvalidOperationException("The dialog does not show the chosen profile");
        await Press(dialog, "Close"); Kept("Looking at another profile"); vm.Profiles.RemoveAt(1);
        dialog = await OpenAsync(); await Press(dialog, "New");
        if (dialog.ProfileBox.SelectedIndex != -1 || vm.ProfileName.Length + vm.Tenant.Length + vm.Client.Length > 0) throw new InvalidOperationException("New does not empty the fields");
        Kept("New"); await Press(dialog, "Close"); Kept("New, then Close");
        dialog = await OpenAsync(); await Press(dialog, "SaveProfile"); if (dialog.IsVisible) throw new InvalidOperationException("Not saved: " + vm.ProfileProblem); Kept("Saving without a change");
        dialog = await OpenAsync(); vm.ProfileName = "Contoso 2"; await Press(dialog, "SaveProfile"); if (dialog.IsVisible || vm.Profiles.Single().Name != "Contoso 2") throw new InvalidOperationException("The new name was not saved"); Kept("A new name");
        // The selector beside the connect button must still name the profile in use: replacing the saved item once left it blank.
        vm.Profiles.Add(new("Fabrikam", "fabrikam.onmicrosoft.com", "11111111-1111-1111-1111-111111111111")); var selector = window.ProfileChoice.Children.OfType<ComboBox>().Single();
        foreach (string name in new[] { "Contoso 2", "Contoso 3" })
        {
            dialog = await OpenAsync(); vm.ProfileName = name; await Press(dialog, "SaveProfile"); Kept("Saving one of two profiles");
            if (selector.SelectedIndex != 0 || !ReferenceEquals(selector.SelectedItem, vm.Profiles[0]) || vm.Profiles[0].Name != name) throw new InvalidOperationException($"The profile selector is blank after saving: {selector.SelectedIndex}, {selector.SelectedItem}");
        }
        vm.Profiles.RemoveAt(1);
        dialog = await OpenAsync(); vm.ProfileName = "x"; vm.Tenant = "typo.example"; vm.Client = "x"; await Press(dialog, "Close"); Kept("Typing, then Close");
        // A wrong field is named in the dialog, which covers the main window; the message goes with the next key.
        dialog = await OpenAsync(); string client = vm.Client, tenant = vm.Tenant;
        foreach (var (name, domain, id, key) in new[] { (" ", tenant, client, "ProfileNameNeeded"), ("A", "a b", client, "ProfileTenantInvalid"), ("A", tenant, client[1..], "ProfileClientInvalid") })
        {
            vm.ProfileName = name; vm.Tenant = domain; vm.Client = id; await Press(dialog, "SaveProfile");
            if (!dialog.Problem.IsVisible || dialog.Problem.Text != vm.L[key] || vm.Error.Length > 0) throw new InvalidOperationException($"The wrong field is not named ({key}): {dialog.Problem.Text}");
            vm.ProfileName += "b"; await Idle(window); if (dialog.Problem.IsVisible) throw new InvalidOperationException("The message stays while the user corrects the field");
        }
        vm.ProfileName = "Contoso"; vm.Tenant = tenant; vm.Client = "22222222-2222-2222-2222-222222222222"; await Press(dialog, "SaveProfile");
        if (dialog.IsVisible || vm.Rows.Count != 0 || vm.Libraries.Count != 0 || !vm.ConnectionExpanded || vm.StatusText != vm.L["Ready"]) throw new InvalidOperationException("Another registration must open the connection panel with an empty list and the status Ready");
    }
    /// <summary>The list and the error text that remain after a download run must not hold on to the old plan, or the memory collection frees nothing. The run is real, on a folder inside the
    /// output directory; <see cref="SmokeSharePoint"/> lets every file fail, so that every row is replaced and the error text is shown.</summary>
    private static async Task CheckPlanIsReleasedAsync(MainWindow window, string directory)
    {
        string mirror = Path.Combine(directory, "apply", "mirror"); Directory.CreateDirectory(mirror);
        var vm = new MainViewModel(true); var old = LoadMissing(vm, mirror); await vm.ApplyForSmokeAsync();
        if (vm.Rows.Count != old.Length || vm.Rows.Any(r => r.Entry.Status != DiffStatus.Error) || vm.Error.Length == 0) throw new InvalidOperationException("The synthetic download run did not end as planned: " + vm.Error);
        for (int i = 0; old.Any(r => r.IsAlive) && i < 20; i++) { await Task.Delay(50); await Idle(window); await MemoryRelief.AfterOperationAsync(); }
        int alive = old.Count(r => r.IsAlive); if (alive > 0) throw new InvalidOperationException($"{alive} of {old.Length} old entries are still referenced after a download run");
        GC.KeepAlive(vm); vm.Dispose();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] LoadMissing(MainViewModel vm, string mirror)
    {
        var outcome = DemoData.Outcome(); var missing = outcome.Scan.Entries.Where(e => e.Status == DiffStatus.MissingLocal).Take(20).ToArray();
        vm.LoadAgentScan(outcome with { Scan = outcome.Scan with { LocalRoot = mirror, Entries = missing } }, SmokeSharePoint.Reader());
        return [.. missing.Select(e => new WeakReference(e))];
    }
    /// <summary>The documentation window: every embedded document in both languages, where a link may lead, and Back. No browser is started.</summary>
    private static async Task CheckDocsAsync(MainWindow window, MainViewModel vm, string directory)
    {
        int language = vm.LanguageIndex; var opened = new List<Uri>();
        ApplicationCommands.Help.Execute(null, window); // what F1 does
        var docs = window.ShowDocs(); await Idle(window);
        if (Application.Current.Windows.OfType<DocsWindow>().Count() != 1 || docs.Owner != window || docs.Current != DocStore.Guide || !ApplicationCommands.Help.InputGestures.OfType<KeyGesture>().Any(g => g.Key == Key.F1))
            throw new InvalidOperationException("F1 must open one documentation window with the user guide");
        docs.OpenExternal = uri => { opened.Add(uri); return true; };
        var scroller = Descendants<ScrollViewer>(docs.Viewer).First();
        async Task Settle() { await Task.Delay(150); await Idle(docs); }
        foreach (int each in new[] { 0, 1 })
        {
            docs.Navigate(DocStore.Guide); vm.LanguageIndex = each; await Idle(docs);
            string own = each == 0 ? "Bắt đầu nhanh" : "Quick start", other = each == 0 ? "Quick start" : "Bắt đầu nhanh";
            string[] names = docs.DocList.Items.OfType<DocEntry>().Select(e => e.Title).ToArray(), headings = docs.Contents.Items.OfType<DocHeading>().Select(h => h.Text).ToArray();
            if (docs.Title != vm.L["DocsTitle"] || !names.SequenceEqual([vm.L["DocsGuide"], vm.L.Format("DocsWhatsNew", DocStore.Version), vm.L["DocsChangelog"], vm.L["DocsVerification"], vm.L["DocsLicense"], vm.L["DocsNotices"]]) ||
                docs.DocList.SelectedIndex != 0 || !headings.Contains(own) || headings.Contains(other) || docs.BackButton.IsVisible)
                throw new InvalidOperationException("The guide is not shown in the UI language: " + string.Join(" | ", names.Concat(headings)));
            Save(docs, Path.Combine(directory, each == 0 ? "vi-docs.png" : "en-docs.png"));
            // A heading chosen in the contents list goes to the top of the page.
            var last = docs.Contents.Items.OfType<DocHeading>().Last(h => h.Text.Contains(each == 0 ? "Dùng dòng lệnh" : "Command line")); docs.Contents.SelectedItem = last; await Settle();
            double top = last.Target.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top;
            if (scroller.VerticalOffset < 1000 || top < -1 || top > 60) throw new InvalidOperationException($"The chosen heading is not at the top: {top:0} at {scroller.VerticalOffset:0}");
            Save(docs, Path.Combine(directory, each == 0 ? "vi-docs-heading.png" : "en-docs-heading.png"));
            foreach (string name in DocStore.Names)
            {
                docs.Navigate(name); await Idle(docs);
                var document = docs.Viewer.Document; var links = Logical<Hyperlink>(document).ToArray();
                if (docs.Current != name || document.Blocks.Count == 0 || scroller.VerticalOffset > 1 || links.Any(l => l.NavigateUri != null || l.Tag is not DocLink { Kind: not DocLinkKind.Inert } link || link.Kind == DocLinkKind.External != l.ToolTip is string))
                    throw new InvalidOperationException("Document not shown, not from its top, or with a link that is not under control: " + name);
                if (name is DocStore.Changelog or DocStore.Verification or DocStore.Notices || name == DocStore.ReleaseNotes) Save(docs, Path.Combine(directory, (each == 0 ? "vi-docs-" : "en-docs-") + Path.GetFileNameWithoutExtension(name).ToLowerInvariant() + ".png"));
            }
            // The runtime's notices are inside the EXE and follow the app's own on one page.
            docs.Navigate(DocStore.Notices); string notices = new TextRange(docs.Viewer.Document.ContentStart, docs.Viewer.Document.ContentEnd).Text;
            if (!notices.Contains("Microsoft.Identity.Client") || !notices.Contains(".NET Runtime uses third-party libraries")) throw new InvalidOperationException("Third-party notices are incomplete");
            // A link inside the documents opens here, Back returns to the place it was clicked; only a web address reaches the opener.
            docs.Navigate(DocStore.Changelog); await Idle(docs); opened.Clear();
            var inside = Logical<Hyperlink>(docs.Viewer.Document).First(l => l.Tag is DocLink { Kind: DocLinkKind.Document }); string to = ((DocLink)inside.Tag).Document; inside.DoClick(); await Settle();
            if (docs.Current != to || !docs.BackButton.IsVisible || docs.BackButton.Content as string != vm.L["DocsBack"] || opened.Count != 0) throw new InvalidOperationException("A link between documents does not open here: " + docs.Current);
            docs.BackButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Settle();
            if (docs.Current != DocStore.Changelog || docs.BackButton.IsVisible) throw new InvalidOperationException("Back does not return to the document");
            Logical<Hyperlink>(docs.Viewer.Document).First(l => l.Tag is DocLink { Kind: DocLinkKind.External }).DoClick();
            if (opened.Count != 1 || opened[0].Scheme != "https") throw new InvalidOperationException("A web link does not reach the browser once");
            foreach (string target in new[] { "file:///C:/Windows/notepad.exe", @"C:\Windows\notepad.exe", "javascript:alert(1)", "ms-settings:privacy" }) docs.Activate(DocLinks.Resolve(docs.Current, target, DocStore.Find));
            if (opened.Count != 1 || docs.Current != DocStore.Changelog || docs.Problem.Text.Length > 0) throw new InvalidOperationException("A link that is not a web address did something");
            docs.OpenExternal = _ => false; docs.Activate(DocLinks.Resolve(docs.Current, "https://example.com/a", DocStore.Find));
            if (docs.Problem.Text != vm.L.Format("DocsLinkFailed", "https://example.com/a")) throw new InvalidOperationException("Nothing is said when no browser opens");
            docs.OpenExternal = uri => { opened.Add(uri); return true; };
        }
        docs.CloseButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle(window);
        var closed = docs.Viewer.Document; vm.LanguageIndex = 1 - vm.LanguageIndex; vm.LanguageIndex = language; await Idle(window);
        if (Application.Current.Windows.OfType<DocsWindow>().Any() || docs.Viewer.Document != closed) throw new InvalidOperationException("The documentation window stayed open or still follows the language");
    }
    internal static IEnumerable<T> Logical<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()) { if (child is T t) yield return t; foreach (var nested in Logical<T>(child)) yield return nested; }
    }
    private static Task Idle(Window window) => window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
    private static Rect Box(FrameworkElement element, UIElement origin) => new(element.TranslatePoint(new Point(), origin), new Size(element.ActualWidth, element.ActualHeight));
    private static double CentreY(FrameworkElement element, UIElement origin) => element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), origin).Y; // the middle point: an open arrow is rotated
    /// <summary>The text of a control; icon-font symbols are one character long and are skipped.</summary>
    private static TextBlock Label(DependencyObject control) => Descendants<TextBlock>(control).First(t => t.IsVisible && t.Text.Trim().Length > 1);
    /// <summary>The width the text wants; more than ActualWidth means it is cut off.</summary>
    private static double NaturalWidth(TextBlock text)
    {
        var copy = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
        TextOptions.SetTextFormattingMode(copy, TextOptions.GetTextFormattingMode(text));
        copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return copy.DesiredSize.Width;
    }
    private static void CheckHeader(MainWindow window, MainViewModel vm)
    {
        string name = vm.LanguageIndex == 0 ? "Đồng bộ thư viện SharePoint" : "SharePoint Library Sync";
        if (window.AppTitle.Text != name || window.Title != name || vm.L["AppName"] != name) throw new InvalidOperationException("Product name not localized: " + window.AppTitle.Text);
        if (NaturalWidth(window.AppTitle) > window.AppTitle.ActualWidth + 0.5) throw new InvalidOperationException("The title is clipped");
    }
    private static void CheckTiles(MainWindow window, MainViewModel vm)
    {
        var tiles = Enumerable.Range(0, window.SummaryTiles.Items.Count).Select(i => Box((FrameworkElement)window.SummaryTiles.ItemContainerGenerator.ContainerFromIndex(i), window)).ToArray();
        var list = Box(window.FilesGrid, window);
        // Each container carries the 8 px gap to the next tile.
        if (tiles.Length != 5 || tiles.Any(t => Math.Abs(t.Top - tiles[0].Top) > 0.5 || Math.Abs(t.Width - tiles[0].Width) > 1) || Math.Abs(tiles[0].Left - list.Left) > 1 || Math.Abs(tiles[^1].Right - 8 - list.Right) > 1)
            throw new InvalidOperationException("Summary tiles are not five equal columns across the window");
    }
    /// <summary>Text against its box or arrow, measured: at most 1.5 px off the common centre line.</summary>
    private static void CheckAlignment(Window window)
    {
        foreach (var box in Descendants<CheckBox>(window).Where(b => b.IsVisible))
        {
            var glyph = Descendants<Border>(box).First(b => b.ActualWidth is >= 12 and <= 24 && Math.Abs(b.ActualWidth - b.ActualHeight) < 0.5);
            if (!box.HasContent)
            {
                var cell = (FrameworkElement)VisualTreeHelper.GetParent(box); double across = glyph.TranslatePoint(new Point(glyph.ActualWidth / 2, 0), cell).X - cell.ActualWidth / 2;
                if (Math.Abs(across) > 1.5 || Math.Abs(CentreY(glyph, cell) - cell.ActualHeight / 2) > 1.5) throw new InvalidOperationException($"A file's check box is {across:0.#} px off the middle of its cell");
                continue;
            }
            var label = Label(box); double off = CentreY(label, box) - CentreY(glyph, box);
            if (Math.Abs(off) > 1.5) throw new InvalidOperationException($"Check box label is {off:0.#} px off its box: {label.Text}");
        }
        foreach (var combo in Descendants<ComboBox>(window).Where(c => c.IsVisible && c.SelectedIndex >= 0))
        {
            var text = Label(combo); double off = CentreY(text, combo) - combo.ActualHeight / 2, left = text.TranslatePoint(new Point(), combo).X;
            if (Math.Abs(off) > 1.5 || left < 6 || left > 16) throw new InvalidOperationException($"Combo box text is {off:0.#} px off the centre (left {left:0.#}): {text.Text}");
            if (NaturalWidth(text) > text.ActualWidth + 0.5) throw new InvalidOperationException("Combo box text is cut off: " + text.Text);
            var arrow = (FrameworkElement?)Descendants<System.Windows.Shapes.Path>(combo).FirstOrDefault(p => p.IsVisible) ?? Descendants<TextBlock>(combo).First(t => t.IsVisible && t.Text.Length == 1);
            if (Math.Abs(CentreY(arrow, combo) - combo.ActualHeight / 2) > 1.5) throw new InvalidOperationException("Combo box arrow is off the centre: " + text.Text);
        }
        foreach (var expander in Descendants<Expander>(window).Where(e => e.IsVisible))
        {
            var toggle = Descendants<ToggleButton>(expander).First(); var header = Label(toggle);
            var arrow = Descendants<System.Windows.Shapes.Path>(toggle).FirstOrDefault(p => p.IsVisible) ?? throw new InvalidOperationException("Expander arrow is a text character: " + header.Text);
            if (arrow.ActualWidth < 8 || Math.Abs(CentreY(arrow, toggle) - CentreY(header, toggle)) > 1.5) throw new InvalidOperationException("Expander arrow is off its header text: " + header.Text);
        }
    }
    /// <summary>List, estimate and buttons share one centre line and none of them overlaps or leaves the bar.</summary>
    private static void CheckBottomBar(MainWindow window, MainViewModel vm)
    {
        var bar = (FrameworkElement)window.EstimateLine.Parent; var mode = Box(window.ModeBox, bar); var estimate = Box(window.EstimateLine, bar); var apply = Box(window.ApplyButton, bar); var stop = Box(window.StopButton, bar);
        double centre = mode.Top + mode.Height / 2; var skip = Box(window.SkipFoldersBox, bar); var skipLabel = Label(window.SkipFoldersBox);
        if (skipLabel.Text != vm.SkipFoldersLabel || NaturalWidth(skipLabel) > skipLabel.ActualWidth + 0.5 || skip.Left < mode.Right || skip.Right > estimate.Left || Math.Abs(skip.Top + skip.Height / 2 - centre) > 1.5)
            throw new InvalidOperationException($"The skip box does not line up: list {mode}, box {skip}, estimate {estimate}, label {skipLabel.Text}");
        if (window.EstimateLine.Text != vm.Estimate || vm.Estimate.Length == 0 || estimate.Left < mode.Right || estimate.Right > apply.Left || apply.Right > stop.Left || stop.Right > bar.ActualWidth + 0.5 || estimate.Width < 150 ||
            Math.Abs(apply.Top + apply.Height / 2 - centre) > 1.5 || estimate.Height < 20 && Math.Abs(estimate.Top + estimate.Height / 2 - centre) > 1.5)
            throw new InvalidOperationException($"The bottom bar does not line up: list {mode}, estimate {estimate}, download {apply}, stop {stop}");
    }
    /// <summary>Opens the Settings menu and its last submenu long enough to draw them and to measure that the entries of each start on one line.</summary>
    private static async Task CheckMenuAsync(MainWindow window, string file)
    {
        foreach (var menu in new[] { window.SettingsMenu, window.AdvancedItem })
        {
            menu.IsSubmenuOpen = true; await Task.Delay(400); await Idle(window); // the menu slides in
            // A session without a desktop may not open popups; then there is nothing to draw or measure.
            if (menu.Template.FindName("PART_Popup", menu) is not Popup { IsOpen: true, Child: FrameworkElement { ActualWidth: > 0 } child }) continue;
            var starts = menu.Items.OfType<MenuItem>().Select(item => (item.Name, Text: Descendants<TextBlock>(item).First(t => t.Text == (string)item.Header))).Select(p => (p.Name, X: p.Text.TranslatePoint(new Point(), child).X)).ToArray();
            if (starts.Any(s => Math.Abs(s.X - starts[0].X) > 1.5)) throw new InvalidOperationException("Menu entries do not start on one line: " + string.Join(", ", starts));
            var bounds = new Rect(0, 0, child.ActualWidth, child.ActualHeight);
            WritePng(new VisualBrush(child) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds }, null, bounds, 1, file + (menu == window.SettingsMenu ? ".png" : "-advanced.png"));
        }
        window.AdvancedItem.IsSubmenuOpen = false; window.SettingsMenu.IsSubmenuOpen = false; await Idle(window);
    }
    internal static void Save(Window window, string path, double scale = 1)
    {
        window.UpdateLayout();
        // Render the window coordinate space: rendering only the content's ActualWidth cuts off its margins.
        var visual = (FrameworkElement)window;
        var bounds = new Rect(0, 0, visual.ActualWidth, visual.ActualHeight);
        WritePng(new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill }, window.Background, bounds, scale, path);
    }
    private static void WritePng(Brush picture, Brush? background, Rect bounds, double scale, string path)
    {
        var bitmap = new RenderTargetBitmap((int)(bounds.Width * scale), (int)(bounds.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) { if (background != null) context.DrawRectangle(background, null, bounds); context.DrawRectangle(picture, null, bounds); }
        bitmap.Render(drawing);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); png.Save(file);
    }
    /// <summary>WCAG 2 contrast ratio of two opaque colours.</summary>
    private static double Contrast(Color a, Color b)
    {
        static double L(Color c) { static double C(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); } return 0.2126 * C(c.R) + 0.7152 * C(c.G) + 0.0722 * C(c.B); }
        double x = L(a), y = L(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
    internal static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); if (child is T t) yield return t;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
/// <summary>Stands in for SharePoint in the smoke runs, without a network: a library has no columns and everything else is "not found". A Compare then ends with an issue and every download fails.</summary>
internal sealed class SmokeSharePoint : HttpMessageHandler, ITokenProvider
{
    public static SharePointReader Reader() { var server = new SmokeSharePoint(); return new(server, new HttpClient(server), new HttpClient(server)); }
    public Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false) => Task.FromResult("smoke");
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/fields", StringComparison.Ordinal)
        ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"value\":[]}", System.Text.Encoding.UTF8, "application/json") } : new(HttpStatusCode.NotFound));
}
