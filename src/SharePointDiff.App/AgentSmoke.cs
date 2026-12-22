using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>--demo --agent --ui-smoke: exercises the tray agent and its card on synthetic data. No network, registry writes or settings.</summary>
internal static class AgentSmoke
{
    private static async Task IdleAsync(Application app) => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Require(bool condition, string what) { if (!condition) throw new InvalidOperationException(what); }
    public static async Task<bool> RunAsync(Application app, TrayAgent agent, string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        try
        {
            Require(agent.Demo, "agent smoke requires --demo");
            string? runBefore = StartupRegistration.Read().Value; // read only
            bool rulesBefore = File.Exists(CatalogStore.SkipFoldersPath), settingsBefore = File.Exists(SettingsStore.PathName), cacheBefore = Directory.Exists(SettingsStore.TokenCacheDirectory);
            agent.StartAtLogon(); await IdleAsync(app);
            checks["TrayIconHasHandle"] = agent.Icon.Icon != null && agent.Icon.Icon.Handle != IntPtr.Zero; Require((bool)checks["TrayIconHasHandle"], "tray icon has no handle");
            checks["IconSize"] = agent.Icon.Icon!.Width; Require(agent.Icon.Icon.Width == TrayIcons.Size, "icon size differs from SM_CXSMICON");
            var outcome = agent.Pending ?? throw new InvalidOperationException("demo prompt missing"); var s = outcome.Summary;
            checks["Summary"] = new { s.NewFiles, s.Updates, s.LocallyChanged, s.Review };
            Require(s.NewFiles == 1000 && s.Updates == 1000 && s.LocallyChanged == 500 && s.Review == 1000, "demo summary counts");
            var plan = TrayAgent.PlanSync(outcome, SkipFolderSettings.Default).Plan;
            checks["SyncAllItems"] = plan.Items.Count;
            Require(plan.Items.Count == 2000 && plan.Items.All(x => x.Replace ? x.Entry.IsDifference : x.Entry.Status == DiffStatus.MissingLocal), "SyncAll scope");
            var card = agent.Card ?? throw new InvalidOperationException("card not shown");
            Require(card.WarningLine != null, "locally-changed warning must show when K > 0"); Require(card.ReviewLine != null, "review line must show when Review > 0");
            Require(card.SkippedLine == null, "the card mentions skipped files although there are none");
            Require(card.SyncButton is { IsEnabled: false }, "Sync must be disabled in demo"); Require(!agent.CheckItem.Enabled, "Check now must be disabled in demo");
            foreach (var (culture, file) in new[] { ("vi-VN", "card-vi.png"), ("en-US", "card-en.png") })
            {
                agent.L.Switch(culture); await IdleAsync(app);
                var area = SystemParameters.WorkArea;
                Require(card.Left >= area.Left && card.Top >= area.Top && card.Left + card.ActualWidth <= area.Right + 1 && card.Top + card.ActualHeight <= area.Bottom + 1, "card outside work area (" + culture + ")");
                Require(card.Title == agent.L["AppName"], "card title not localized (" + culture + ")");
                UiSmoke.Save(card, Path.Combine(directory, file));
            }
            UiSmoke.Save(card, Path.Combine(directory, "card-en-150.png"), 1.5);
            var mappingWarning = new LibraryMappingWarning("library-a", "Engineering", "Engineering", ["Previous folder"]);
            var warned = outcome with { MappingWarnings = [mappingWarning] };
            agent.RenderForSmoke(new(AgentState.Pending, warned, null, null, TimeSpan.Zero, 1, TimeSpan.Zero));
            foreach (string culture in new[] { "vi-VN", "en-US" })
            {
                agent.L.Switch(culture);
                await IdleAsync(app);
                Require(MainViewModel.FormatMappingWarning(agent.L, mappingWarning).Contains("Previous folder"), "mapping warning missing historical folder");
                var area = SystemParameters.WorkArea;
                Require(card.Top >= area.Top && card.Top + card.ActualHeight <= area.Bottom + 1, "mapping warning exceeds the work area");
            }
            agent.RenderForSmoke(new(AgentState.Failed, null, "LibraryFolderCollision", "Engineering (library-a, library-b)", TimeSpan.Zero, 1, TimeSpan.Zero));
            Require(agent.Pending == null && agent.ProblemText("LibraryFolderCollision").Contains("library-b"), "mapping conflict retained a stale plan or omitted its IDs");
            agent.RenderForSmoke(new(AgentState.Incomplete, null, "InvalidPath", "Docs/bad[U+D800].txt", TimeSpan.Zero, 1, TimeSpan.Zero)); await IdleAsync(app);
            Require(agent.ProblemText("InvalidPath").Contains("bad[U+D800].txt"), "the card does not name the file to rename");
            checks["MappingConflictClearsPendingAndNamesIds"] = true;
            checks["CardFitsWorkArea"] = true;
            checks["AllKeysResolved"] = MissingKeys().ToArray(); Require(MissingKeys().Count == 0, "unresolved resource keys");
            checks["TooltipsFit"] = TooltipsFit(agent); checks["BalloonsFit"] = BalloonsFit(agent.L);
            card.ShowProgress();
            card.UpdateProgress(new("Applying", 3, 10, "Engineering/" + string.Concat(Enumerable.Repeat("Thư mục dài tiếng Việt/", 10)) + "Báo cáo kiểm định.pdf"), agent.L);
            await IdleAsync(app);
            Require(card.Buttons.All(b => b.TranslatePoint(new Point(b.ActualWidth, 0), card).X <= ((FrameworkElement)card.Content).ActualWidth + 1), "progress buttons clipped by a long path");
            UiSmoke.Save(card, Path.Combine(directory, "card-progress-en.png"));
            agent.RenderForSmoke(new(AgentState.SignInRequired, null, "SignInRequired", null, TimeSpan.Zero, 1, TimeSpan.Zero)); await IdleAsync(app);
            Require(agent.Attention && agent.SignInItem.Available, "sign-in state must change the icon and show the menu item");
            UiSmoke.Save(agent.Card!, Path.Combine(directory, "card-signin-en.png"));
            agent.RenderForSmoke(new(AgentState.Failed, null, "RequestTimeout", null, TimeSpan.Zero, 1, TimeSpan.Zero)); await IdleAsync(app);
            UiSmoke.Save(agent.Card!, Path.Combine(directory, "card-problem-en.png"));
            var permissions = new[] { new TokenPermissionReport("https://graph.microsoft.com", true, ["AllSites.FullControl", "Sites.Read.All", "openid", "profile", "email"], ["AllSites.FullControl"]),
                new TokenPermissionReport("https://contoso.sharepoint.com", true, ["AllSites.FullControl", "Sites.Read.All"], ["AllSites.FullControl"]) };
            agent.RenderForSmoke(new(AgentState.NotConfigured, null, "WriteScopedApp", null, TimeSpan.Zero, 1, TimeSpan.Zero), permissions);
            foreach (string culture in new[] { "vi-VN", "en-US" })
            {
                agent.L.Switch(culture); await IdleAsync(app);
                string explanation = agent.ProblemText("WriteScopedApp");
                Require(explanation.Contains("AllSites.FullControl") && explanation.Contains("AllSites.Read") && explanation.Contains(agent.L["PermissionsRemove"]), "permission names or rejection reason missing");
                var permissionCard = agent.Card!; var area = SystemParameters.WorkArea;
                Require(permissionCard.Top >= area.Top && permissionCard.Top + permissionCard.ActualHeight <= area.Bottom + 1, "permission card exceeds the work area");
                UiSmoke.Save(permissionCard, Path.Combine(directory, "card-permissions-" + culture + ".png"));
            }
            checks["PermissionCardNamesScopesAndFits"] = true;
            // A check with a mapping warning shows a notification that opens its result. When the notification has gone, nothing may keep that result, or MemoryRelief frees nothing.
            void Raise(string name) => (typeof(System.Windows.Forms.NotifyIcon).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, []) ?? throw new InvalidOperationException($"NotifyIcon.{name} not found")).Invoke(agent.Icon, null);
            var shown = RenderWarned(agent, mappingWarning); await IdleAsync(app); Raise("OnBalloonTipClosed");
            for (int i = 0; shown.IsAlive && i < 100; i++) { await Task.Delay(50); await IdleAsync(app); }
            checks["ClosedNotificationReleasesResult"] = !shown.IsAlive; Require(!shown.IsAlive, "a closed notification still holds the result of the check");
            // "Click to open the report" must still do so from the notification center, after its popup has closed.
            bool opened = false; agent.Balloon(agent.L["BalloonDoneTitle"], agent.L.Format("BalloonDone", 1, 0), System.Windows.Forms.ToolTipIcon.Info, () => opened = true); await IdleAsync(app);
            Raise("OnBalloonTipClosed"); await IdleAsync(app); Raise("OnBalloonTipClicked"); await IdleAsync(app);
            checks["LateNotificationClickOpensReport"] = opened; Require(opened, "a click on a closed notification no longer opens the report");
            // The agent lives on after its window: the closed window, its rows and its scan must be collectable, or MemoryRelief frees nothing.
            agent.OpenMain(warned); await IdleAsync(app);
            var closed = CloseMain(app);
            for (int i = 0; closed.IsAlive && i < 100; i++) { await Task.Delay(50); await IdleAsync(app); }
            checks["ClosedWindowIsReleased"] = !closed.IsAlive; Require(!closed.IsAlive, "a closed main window is still referenced");
            var window = agent.OpenMain(warned) ?? throw new InvalidOperationException("Details did not open a window"); await IdleAsync(app);
            var vm = (MainViewModel)window.DataContext;
            Require(vm.MappingWarningText.Contains("Previous folder"), "Details omitted the mapping warning");
            // The only smoke window with a scan: the card shows when it was made, in one short line, and nothing that explains itself.
            foreach (int language in new[] { 0, 1 })
            {
                vm.LanguageIndex = language; await IdleAsync(app);
                string when = warned.Scan.ScannedAt.ToLocalTime().ToString("g", vm.L.Culture);
                Require(window.LastCheckedLine.IsVisible && window.LastCheckedLine.Text == vm.L.Format("LastChecked", when) && when.Length > 0, "the last check time is missing");
                var longText = UiSmoke.Descendants<TextBlock>(window.ConnectionCard).FirstOrDefault(t => t.IsVisible && t.Text.Length > 60 && t.Text != vm.MappingWarningText && t != window.ConnectionSummaryLine);
                Require(longText == null, "an explanatory sentence is shown on the connection card: " + longText?.Text);
            }
            checks["LastCheckLineShown"] = true;
            checks["DetailsRows"] = vm.Rows.Count; checks["DetailsMode"] = vm.ModeIndex; checks["DetailsPlan"] = vm.CurrentPlan.Items.Count;
            Require(vm.Rows.Count == 10000 && vm.ModeIndex == 0 && vm.CurrentPlan.Items.Count == 1000, "Details must open in Keep-local mode");
            // Only the agent's scan carries the locally-changed set (plain demo data has none): proves Details loaded it.
            vm.StatusFilterIndex = 6; int changed = vm.FilesView.Cast<object>().Count(); vm.StatusFilterIndex = 0;
            checks["DetailsLocallyChanged"] = changed; Require(changed == 500, "Details must show the agent's scan (locally changed rows)");
            // "Compare this file again" finds that a locally changed file now matches SharePoint: it must leave the filter (review item 6.3).
            vm.StatusFilterIndex = 6; var edited = vm.FilesView.Cast<FileRow>().First();
            var matched = new DiffEntry { RelativePath = edited.Path, Status = DiffStatus.Match, Local = edited.Entry.Local, Remote = edited.Entry.Remote };
            vm.ApplyRecheck(edited, new(DemoData.Site, DemoData.Root, [matched], [], [], DateTimeOffset.Now, IsPartial: true));
            int afterRecheck = vm.FilesView.Cast<object>().Count(); vm.StatusFilterIndex = 0;
            checks["RecheckLeavesLocallyChanged"] = afterRecheck;
            Require(afterRecheck == 499 && vm.ModeIndex == 0, "Compare this file again left a stale Locally changed row");
            vm.ModeIndex = 2; Require(vm.CurrentPlan.Items.Count == 1999, "Replace-all plan in Details"); await IdleAsync(app);
            UiSmoke.Save(window, Path.Combine(directory, "details-en.png"));
            await CheckSkipFoldersAsync(app, agent, outcome, window, directory); checks["SkippedFoldersNotOfferedOrSynced"] = true; window.Close();
            Require(StartupRegistration.Read().Value == runBefore, "demo touched the Run key");
            Require(File.Exists(SettingsStore.PathName) == settingsBefore && Directory.Exists(SettingsStore.TokenCacheDirectory) == cacheBefore && File.Exists(CatalogStore.SkipFoldersPath) == rulesBefore, "demo created settings or a token cache");
            checks["DemoDoesNotTouchRunKeyOrSettings"] = true;
            var icon = agent.Icon; agent.Dispose();
            Require(!icon.Visible, "tray icon still visible after dispose"); checks["IconDisposedOnExit"] = true;
            if (App.HasFatalError) throw new InvalidOperationException("Fatal UI error; agent smoke must fail");
            checks["Passed"] = true;
        }
        catch (Exception ex) { checks["Passed"] = false; checks["Error"] = ex.ToString(); }
        await JsonFiles.WriteAsync(Path.Combine(directory, "agent-checks.json"), checks);
        return checks["Passed"] is true;
    }
    /// <summary>Files in skipped folders: named on the card in one line, never in the Sync plan, hidden in Details, and a card counted with old rules disappears.</summary>
    private static async Task CheckSkipFoldersAsync(Application app, TrayAgent agent, CheckOutcome outcome, MainWindow window, string directory)
    {
        var remote = outcome.Scan.Entries.First(e => e.Status == DiffStatus.MissingLocal).Remote!; var changedFile = outcome.Scan.Entries.First(e => e.IsDifference);
        DiffEntry Missing(string path) => new() { RelativePath = path, Status = DiffStatus.MissingLocal, Remote = remote with { RelativePath = path, Name = Path.GetFileName(path), ItemId = path, ListItemId = path } };
        const string recording = "Engineering/Recordings/Họp tuần.mp4", replaced = "Engineering/Kênh A/recordings/b.mp4", draft = "Engineering/Nháp/a.docx";
        var scan = outcome.Scan with { Entries = [.. outcome.Scan.Entries, Missing(recording), new() { RelativePath = replaced, Status = DiffStatus.DifferentHash, Remote = changedFile.Remote! with { RelativePath = replaced }, Local = changedFile.Local! with { RelativePath = replaced } }, Missing(draft)] };
        var active = SkipFolderMatcher.Create(SkipFolderSettings.Default, scan.SiteUrl, outcome.Libraries).Active(scan.Entries); // as DiffService.CheckAsync does
        var skipping = outcome with { Scan = scan, Active = active, Summary = DiffService.Summarize(active, scan.Installed!, 0, 0, false) };
        agent.RenderForSmoke(new(AgentState.Pending, skipping, null, null, TimeSpan.Zero, 1, TimeSpan.Zero));
        foreach (string culture in new[] { "vi-VN", "en-US" })
        {
            agent.L.Switch(culture); await IdleAsync(app);
            Require(agent.Card is { SkippedLine.IsVisible: true } card && card.SkippedLine.Text == agent.L.Format("CardSkipped", 2), "the card does not say how many files are skipped");
            UiSmoke.Save(agent.Card!, Path.Combine(directory, "card-skipped-" + culture + ".png"));
            // Written by the window and by Sync, so that a reader of the run folder sees why differences remain.
            var result = new ApplyResult("run", [], false);
            Require(MainViewModel.FormatSummary(agent.L, result, 1, 0, 2).EndsWith(Environment.NewLine + agent.L.Format("ReportSkipped", 2)) && MainViewModel.FormatSummary(agent.L, result, 1, 0, 0) == agent.L.Format("ReportSummary", 1, 0, 0L, "run"), "summary.txt does not name the skipped files");
        }
        // SyncAsync plans through this method with the rules read at the click.
        var nhap = new SkipFolderSettings { Rules = [SkipFolderRule.Recordings, new() { Pattern = "nhap", Site = scan.SiteUrl, LibraryId = DemoData.Library.Id }] };
        foreach (var (rules, items, skipped) in new[] { (SkipFolderSettings.Default, 2001, 2), (new() { Enabled = false }, 2001, 2), (new() { Rules = [] }, 2001, 2), (nhap, 2000, 3) })
        {
            var sync = TrayAgent.PlanSync(skipping, rules); var paths = sync.Plan.Items.Select(i => i.Entry.RelativePath).ToHashSet();
            Require(paths.Count == items && sync.Skipped == skipped && !paths.Contains(recording) && !paths.Contains(replaced) && paths.Contains(draft) == (skipped == 2), "Sync would touch a skipped file, or more than the card counted");
        }
        // Details shows what the card counted, also when the box was cleared before; clearing it shows the rest.
        var vm = (MainViewModel)window.DataContext; vm.SkipFolders = false; vm.SetLocalizedError(() => "an older error"); await IdleAsync(app);
        Require(window.SkipFoldersBox.IsChecked == false, "the skip box does not follow");
        agent.OpenMain(skipping); await IdleAsync(app);
        Require(window.SkipFoldersBox.IsChecked == true && window.SkipFoldersBox.Content as string == vm.L.Format("SkipFoldersCount", 2), "Details skips files, but the box is not ticked"); Require(vm.Error.Length == 0, "Details kept the error of the list before");
        Require(vm.SkipFolders && vm.Rows.Count == 10003 && vm.SummaryStats[0].Value == 10001 && vm.CurrentPlan.Missing == skipping.Summary.NewFiles && vm.SkippedCount == 2, "Details differs from the card");
        vm.ModeIndex = 2; Require(vm.CurrentPlan.Items.Count == 2001 && vm.CurrentPlan.Replacements == skipping.Summary.Updates, "Replace all differs from the card"); vm.SkipFolders = false;
        Require(vm.CurrentPlan.Items.Count == 2003 && vm.FilesView.Cast<FileRow>().Count(r => r.Path is recording or replaced) == 2, "clearing the box did not bring the files back");
        // Saving rules makes the open prompt out of date.
        Require(agent.Pending != null && agent.Card != null, "the prompt closed too early");
        Require(await vm.SaveSkipFoldersAsync(nhap) == null, "rules not saved"); await IdleAsync(app);
        Require(agent.Pending == null && agent.Card == null && !agent.Attention && vm.SkipFolders && vm.SkippedCount == 3 && vm.CurrentPlan.Items.All(i => i.Entry.RelativePath != draft), "a prompt counted with the old rules stayed, or the new rules do not apply");
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RenderWarned(TrayAgent agent, LibraryMappingWarning warning)
    {
        var outcome = DemoData.Outcome() with { MappingWarnings = [warning] };
        agent.RenderForSmoke(new(AgentState.UpToDate, outcome, null, null, TimeSpan.Zero, 1, TimeSpan.Zero)); return new(outcome.Scan);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CloseMain(Application app)
    {
        var window = app.Windows.OfType<MainWindow>().Single();
        Require(((MainViewModel)window.DataContext).Rows.Count > 0, "Details did not show the scan");
        var model = new WeakReference(window.DataContext); window.Close(); return model;
    }
    private static List<string> MissingKeys()
    {
        var resources = new ResourceManager("SharePointDiff.App.Resources.Strings", typeof(LocalizationService).Assembly);
        var keys = resources.GetResourceSet(CultureInfo.InvariantCulture, true, true)!.Cast<DictionaryEntry>().Select(e => (string)e.Key).ToArray();
        return [.. from culture in new[] { "vi-VN", "en-US" } from key in keys
                   let value = resources.GetString(key, CultureInfo.GetCultureInfo(culture)) where string.IsNullOrWhiteSpace(value) select culture + ":" + key];
    }
    /// <summary>The full tooltip (product name, line break, text) must fit without truncation, in both languages, and the icon must accept the longest one.</summary>
    private static bool TooltipsFit(TrayAgent agent)
    {
        var l = agent.L; string longest = "", shown = agent.Icon.Text;
        string original = l.CultureName; var big = 99_999; var time = new DateTime(2026, 12, 31, 23, 59, 0);
        try
        {
            foreach (string culture in new[] { "vi-VN", "en-US" })
            {
                l.Switch(culture);
                string[] texts = [l["TrayWaiting"], l["TrayCheckingStart"], l.Format("TrayChecking", big, big), l.Format("TrayUpToDate", time), l.Format("TrayReviewOnly", big),
                    l.Format("TrayPending", big, big), l["TraySyncing"], l.Format("TraySyncProgress", big, big), l["TrayOffline"], l["TraySignInNeeded"], l["TrayProblem"], l["TrayIdle"], l["TraySyncIncomplete"]];
                foreach (string text in texts.Select(t => TrayAgent.TooltipFor(l, t)))
                {
                    Require(text.Length <= TrayAgent.TooltipLimit, "tooltip too long: " + text);
                    if (text.Length > longest.Length) longest = text;
                }
            }
            agent.Icon.Text = longest; Require(agent.Icon.Text == longest, "the tray icon shortened its tooltip"); agent.Icon.Text = shown;
            return true;
        }
        finally { l.Switch(original); }
    }
    private static bool BalloonsFit(LocalizationService l)
    {
        string original = l.CultureName;
        try
        {
            foreach (string culture in new[] { "vi-VN", "en-US" })
            {
                l.Switch(culture);
                foreach (string title in new[] { l["BalloonSignInTitle"], l["BalloonDoneTitle"] }) Require(title.Length <= 63, "balloon title too long: " + title);
                foreach (string text in new[] { l["BalloonSignInText"], l.Format("BalloonDone", 99_999, 99_999), l["BalloonCancelled"], l["BalloonStoppedForSignIn"] })
                    Require(text.Length <= 255, "balloon text too long: " + text);
            }
            return true;
        }
        finally { l.Switch(original); }
    }
}
