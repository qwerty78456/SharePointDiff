using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            vm.SelectedRow = first;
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
                if (!window.SettingsMenu.IsVisible || window.TechnicalInfoItem.Header as string != vm.L["TechnicalInfoMenu"])
                    throw new InvalidOperationException("Settings menu missing or not localized");
                // Numbers follow the UI language everywhere: summary tiles and the size cells of rows already on screen.
                string total = vm.Rows.Count.ToString("N0", vm.L.Culture), size = FileRow.FormatBytes(42_000, vm.L.Culture), otherSize = language == 0 ? "42.0 KB" : "42,0 KB";
                bool hasTotal = Descendants<TextBlock>(window).Any(t => t.IsVisible && t.Text == total), hasSize = Descendants<TextBlock>(grid).Any(t => t.IsVisible && t.Text == size),
                    hasOther = Descendants<TextBlock>(grid).Any(t => t.IsVisible && t.Text == otherSize);
                if (!hasTotal || !hasSize || hasOther)
                    throw new InvalidOperationException($"Numbers are not formatted in the UI language ({total}: {hasTotal}, {size}: {hasSize}, {otherSize}: {hasOther}); visible: " +
                        string.Join(" | ", Descendants<TextBlock>(window).Where(t => t.IsVisible && t.Text.Length is > 0 and < 12).Select(t => t.Text).Distinct().Take(60)));
                if (!vm.Error.StartsWith(vm.L["PermissionsCurrent"]) || !vm.Error.Contains(vm.L["PermissionsRemove"]) || !vm.Error.Contains("AllSites.FullControl") || !vm.Error.Contains("AllSites.Read"))
                    throw new InvalidOperationException("Permission error did not list granted/required/rejected scopes in the current language");
            }
            checks["PermissionErrorRelocalizes"] = true;
            vm.SetLocalizedError(() => "");
            vm.RehashAllLocal = true; vm.ReadAllRemote = true; window.CheckOptionsPanel.IsExpanded = true;
            foreach (var language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language;
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Save(window, Path.Combine(directory, language == 0 ? "vi-check-options.png" : "en-check-options.png"));
                if (!vm.RehashAllLocal || !vm.ReadAllRemote || !first.Selected) throw new InvalidOperationException("Full-check options or selection lost on language switch");
                if (vm.L["SavedHash"] == "SavedHash" || vm.L["ReadAllRemote"] == "ReadAllRemote") throw new InvalidOperationException("Missing optimization labels");
            }
            window.CheckOptionsPanel.IsExpanded = false; vm.RehashAllLocal = false; vm.ReadAllRemote = false;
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
                    !Descendants<Button>(window).Any(b => b.IsVisible && (string?)b.Content == vm.L["RecheckFile"]))
                    throw new InvalidOperationException("Failed-row message, size details, or recheck action did not render");
                Save(window, Path.Combine(directory, language == 0 ? "vi-transfer-error.png" : "en-transfer-error.png"));
            }
            vm.Rows.Remove(failedRow);
            vm.SelectedRow = first;
            checks["TransferFailureDetailsRelocalize"] = true;
            var background = vm.BackgroundWorkForSmokeAsync();
            await Task.Delay(150);
            if (!vm.Busy) throw new InvalidOperationException("Background work did not begin");
            vm.LanguageIndex = 0; vm.Filter = "Review_09999"; vm.FilesView.Refresh();
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            vm.LanguageIndex = 1;
            if (!first.Selected || vm.FilesView.Cast<object>().Count() != 1) throw new InvalidOperationException("UI interaction failed during background work");
            vm.CancelCommand.Execute(null); await background.WaitAsync(TimeSpan.FromSeconds(2));
            if (vm.Busy) throw new InvalidOperationException("Stop did not release the UI");
            vm.Filter = ""; checks["LanguageFilterAndStopDuringBackgroundWork"] = true;
            checks["FooterMovedToSettings"] = true;
            // Settings stays usable while work runs, so memory can be watched during Apply.
            background = vm.BackgroundWorkForSmokeAsync();
            await Task.Delay(150);
            if (!vm.Busy || !window.SettingsMenu.IsEnabled || !window.TechnicalInfoItem.IsEnabled) throw new InvalidOperationException("Settings menu disabled during work");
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
            checks["LanguageLabelHasRoom"] = window.LanguageLabel.ActualWidth >= 76;
            if (window.LanguageLabel.ActualWidth < 76) throw new InvalidOperationException("Language label clipped");
            checks["VietnameseResources"] = new LocalizationService()["Compare"];
            window.Width = Math.Min(1000, SystemParameters.WorkArea.Width - 32); window.Height = Math.Min(740, SystemParameters.WorkArea.Height - 32);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(window, Path.Combine(directory, "en-compact.png"));
            Save(window, Path.Combine(directory, "en-compact-150.png"), 1.5);
            Save(window, Path.Combine(directory, "en-compact-200.png"), 2);
            if (window.LanguageLabel.ActualWidth < 76 || !window.SettingsMenu.IsVisible || window.SettingsMenu.ActualWidth <= 0)
                throw new InvalidOperationException("Header is clipped at the compact size");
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
            vm.ConnectionExpanded = true; await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(window, Path.Combine(directory, "en-connection.png")); vm.ConnectionExpanded = false;
            checks["Passed"] = true;
        }
        catch (Exception ex) { checks["Passed"] = false; checks["Error"] = ex.ToString(); }
        await JsonFiles.WriteAsync(Path.Combine(directory, "ui-checks.json"), checks);
        return checks["Passed"] is true;
    }
    internal static void Save(Window window, string path, double scale = 1)
    {
        window.UpdateLayout();
        // Render the window coordinate space: rendering only the content's ActualWidth cuts off its margins.
        var visual = (FrameworkElement)window;
        var bitmap = new RenderTargetBitmap((int)(visual.ActualWidth * scale), (int)(visual.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var bounds = new Rect(0, 0, visual.ActualWidth, visual.ActualHeight);
            context.DrawRectangle(window.Background, null, bounds);
            var brush = new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill };
            context.DrawRectangle(brush, null, bounds);
        }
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
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); if (child is T t) yield return t;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
