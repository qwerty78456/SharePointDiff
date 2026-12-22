using System.Text.Json;
using SharePointDiff.Core;

namespace SharePointDiff.App;

/// <summary>Skipped folders in the main window. Rows keeps every entry of the scan; <see cref="ActiveRows"/> is what the tiles, the estimate and the plan use.</summary>
public sealed partial class MainViewModel
{
    private SkipFolderSettings skipSettings = SkipFolderSettings.Default;
    private SkipFolderMatcher skip = SkipFolderMatcher.None;
    private bool skipTick = true; // this window only: ticked at every start, never saved, ignored by the tray
    private int skippedCount;

    /// <summary>The rows the user can see and act on.</summary>
    private IEnumerable<FileRow> ActiveRows => skip.Enabled ? Rows.Where(r => !skip.IsSkipped(r.Entry)) : Rows;
    internal int SkippedCount => skippedCount;
    public bool SkipFolders { get => skipTick && skipSettings.Enabled; set { if (!CanSkipFolders || skipTick == value) { Raise(); return; } skipTick = value; RefreshSkip(); } }
    public bool CanSkipFolders => !Busy && skipSettings.Enabled;
    public string SkipFoldersLabel => SkipFolders && skippedCount > 0 ? L.Format("SkipFoldersCount", skippedCount) : L["SkipFolders"];
    public string SkipFoldersHint => skipSettings.Enabled ? L["SkipFoldersHint"] : L["SkipFoldersOffHint"];

    /// <summary>Builds the matcher for the site and libraries in the list. Call it before the rows are filled: the view filters each added row with it.</summary>
    private void UseSkipRules() => skip = Matcher(SkipFolders ? skipSettings : null);
    private SkipFolderMatcher Matcher(SkipFolderSettings? rules) =>
        SkipSite is { } site ? SkipFolderMatcher.Create(rules, site, scan?.Libraries ?? Libraries.Select(l => l.Value).ToArray()) : SkipFolderMatcher.None;
    private int CountSkipped(SkipFolderMatcher matcher) => matcher.Enabled ? Rows.Count(r => matcher.IsSkipped(r.Entry)) : 0;
    private void RefreshSkip()
    {
        UseSkipRules();
        if (SelectedRow is { } row && skip.IsSkipped(row.Entry)) SelectedRow = null; // closes the details pane
        FilesView.Refresh(); RaiseSkip(); RefreshPlan();
    }
    private void RaiseSkip() { Raise(nameof(SkipFolders)); Raise(nameof(CanSkipFolders)); Raise(nameof(SkipFoldersHint)); }

    // ---- The rules window ----
    internal SkipFolderSettings SkipSettings => skipSettings;
    /// <summary>The damaged or unreadable skip-folders.json, if any. Until it is repaired the default rule applies here, and the tray does not check at all.</summary>
    internal OperationException? SkipFoldersIssue => catalogIssues.Find(e => e.ItemPath == CatalogStore.SkipFoldersPath);
    /// <summary>The site of the list, normalized; null when no valid site is entered.</summary>
    internal string? SkipSite
    {
        get
        {
            try { return scan?.SiteUrl ?? DiffService.NormalizeSite(SiteUrl); }
            catch (OperationException) { return null; }
        }
    }
    /// <summary>The connected libraries, else those remembered for the opened connection (no network request).</summary>
    internal IReadOnlyList<HistoryLibrary> SkipLibraries => Libraries.Count > 0 ? Libraries.Select(l => new HistoryLibrary(LibrarySelectionStore.Id(l.Value.Id), l.Title)).ToArray() : openedEntry?.Libraries ?? [];
    /// <summary>How many files of the open list these rules leave out; null when there is no list.</summary>
    internal int? CountSkipped(SkipFolderSettings draft) => Rows.Count == 0 ? null : CountSkipped(Matcher(draft));
    private void LoadSkipFolders()
    {
        if (Demo) return;
        bool wasUnreadable = SkipFoldersIssue != null;
        catalogIssues.RemoveAll(e => e.ItemPath == CatalogStore.SkipFoldersPath);
        try { skipSettings = CatalogStore.SkipFolders(); }
        catch (OperationException ex) { skipSettings = SkipFolderSettings.Default; RememberIssue(ex); }
        if (wasUnreadable || SkipFoldersIssue != null) { Raise(nameof(Error)); Raise(nameof(ErrorDetail)); CopyErrorCommand?.Update(); }
    }
    /// <summary>The rules for a new list. Another program (virus scanner, backup) may hold the file for a moment: that must not cost the user the rules.</summary>
    private async Task ReadSkipFoldersAsync()
    {
        LoadSkipFolders();
        for (int i = 0; i < 5 && SkipFoldersIssue?.InnerException is IOException; i++) { await Task.Delay(200); LoadSkipFolders(); }
        RaiseSkip();
    }
    internal void ReloadSkipFolders() { LoadSkipFolders(); RefreshSkip(); }
    /// <returns>Null when saved, else the reason. The rules window shows it; nothing in this window has changed then.</returns>
    internal async Task<string?> SaveSkipFoldersAsync(SkipFolderSettings value)
    {
        // Demo stays in memory: it never writes settings.
        try { if (!Demo) await CatalogStore.EditAsync<SkipFolderSettings>(CatalogStore.SkipFoldersPath, s => { s.Enabled = value.Enabled; s.Rules = value.Rules; }); }
        catch (OperationException ex) { SaveLog(L, ex, L["SkipRulesTitle"], ex.ItemPath); return L["Error" + ex.Code] + Environment.NewLine + ex.ItemPath; }
        skipSettings = value; skipTick = true; RefreshSkip();
        WorkspaceChanged?.Invoke(); // the tray drops a prompt that was counted with the old rules
        return null;
    }
    /// <summary>summary.txt of an apply run (window and tray). It says when folder rules left files out, so that remaining differences are explained.</summary>
    internal static string FormatSummary(LocalizationService l, ApplyResult result, int done, int failed, int skipped) =>
        l.Format("ReportSummary", done, failed, result.Results.Sum(x => x.BytesDownloaded), result.RunDirectory) + (skipped > 0 ? Environment.NewLine + l.Format("ReportSkipped", skipped) : "");
}

/// <summary>One line in the list of rules.</summary>
public sealed record SkipRuleRow(SkipFolderRule Rule, string Library, string Kind, string RemoveName);

/// <summary>A draft of skip-folders.json; nothing changes before <see cref="SaveAsync"/>. Rules for single libraries are made for the site that was open when the window
/// opened; the only rule for every library it can make is the built-in "Recordings".</summary>
public sealed class SkipRulesViewModel : Observable
{
    private readonly MainViewModel main;
    private readonly string? site;
    private readonly List<SkipFolderRule> rules; // every rule except the built-in one, other sites included, in file order
    private bool enabled, recordings, isRegex, matchCase, matchDiacritics;
    private int libraryIndex;
    private string pattern = "", error = "";
    public LocalizationService L => main.L;
    public SkipRulesViewModel(MainViewModel main)
    {
        this.main = main; site = main.SkipSite;
        var saved = main.SkipSettings;
        enabled = saved.Enabled; recordings = saved.Rules.Any(r => r.IsBuiltIn); rules = saved.Rules.Where(r => !r.IsBuiltIn).ToList();
        Libraries = site == null ? [] : main.SkipLibraries;
        if (main.SkipFoldersIssue is { } issue) error = main.IssueText(issue);
    }
    public bool Enabled { get => enabled; set { if (Set(ref enabled, value)) Changed(); } }
    public bool Recordings { get => recordings; set { if (Set(ref recordings, value)) Changed(); } }
    // ---- A new rule ----
    public IReadOnlyList<HistoryLibrary> Libraries { get; }
    public bool CanAdd => Libraries.Count > 0;
    public string Site => site == null ? "" : site[(site.IndexOf("//", StringComparison.Ordinal) + 2)..];
    public int LibraryIndex { get => libraryIndex; set { if (Set(ref libraryIndex, value)) Changed(); } }
    public string Pattern { get => pattern; set { if (Set(ref pattern, value)) { Error = ""; Changed(); } } }
    public string PatternLabel => IsRegex ? L["SkipRuleExpression"] : L["SkipRuleName"];
    public bool IsRegex
    {
        get => isRegex;
        set { if (!Set(ref isRegex, value)) return; Error = ""; Raise(nameof(IsText)); Raise(nameof(PatternLabel)); Raise(nameof(MatchDiacritics)); Changed(); }
    }
    public bool IsText { get => !IsRegex; set => IsRegex = !value; }
    public bool MatchCase { get => matchCase; set { if (Set(ref matchCase, value)) Changed(); } }
    /// <summary>An expression always sees the name as written, so the box is shown ticked and cannot be changed then.</summary>
    public bool MatchDiacritics { get => IsRegex || matchDiacritics; set { if (!IsRegex && Set(ref matchDiacritics, value)) Changed(); } }
    public string Error { get => error; private set => Set(ref error, value); }
    /// <summary>The rules of this site, and rules for every library that someone wrote into the file.</summary>
    public IReadOnlyList<SkipRuleRow> Rules => rules.Where(IsShown).Select(r => new SkipRuleRow(r,
        r.IsGlobal ? L["SkipRuleAllLibraries"] : Libraries.FirstOrDefault(l => l.Id == r.LibraryId)?.Title ?? r.LibraryTitle ?? r.LibraryId!, Describe(r), L["SkipRuleRemove"] + ": " + r.Pattern)).ToArray();
    public string OtherSites => rules.Count(r => !IsShown(r)) is > 0 and var count ? L.Format("SkipRulesOtherSites", count) : "";
    /// <summary>Includes the rule that is being typed, because Save adds it.</summary>
    public string Preview => main.CountSkipped(Build(Typed() is { } rule && SkipFolderSettings.Check(rule) == null ? rule : null)) is { } count ? L.Format("SkipRulesPreview", count) : "";

    private bool IsShown(SkipFolderRule rule) => rule.IsGlobal || StringComparer.OrdinalIgnoreCase.Equals(rule.Site, site);
    private string Describe(SkipFolderRule rule)
    {
        var parts = new List<string> { rule.Kind == SkipFolderKind.Regex ? L["SkipRuleKindRegex"] : L["SkipRuleKindText"] };
        if (rule.MatchCase) parts.Add(L["SkipRuleMatchCase"]);
        if (rule.MatchDiacritics && rule.Kind == SkipFolderKind.Text) parts.Add(L["SkipRuleMatchDiacritics"]);
        return string.Join(" · ", parts);
    }
    private void Changed() => Raise(nameof(Preview));
    private SkipFolderRule? Typed() => !Enabled || !CanAdd || LibraryIndex < 0 || string.IsNullOrWhiteSpace(Pattern) ? null : New();
    private SkipFolderRule New() => new()
    {
        Pattern = Pattern, Kind = IsRegex ? SkipFolderKind.Regex : SkipFolderKind.Text, MatchCase = MatchCase, MatchDiacritics = !IsRegex && MatchDiacritics,
        Site = site, LibraryId = Libraries[LibraryIndex].Id, LibraryTitle = Libraries[LibraryIndex].Title
    };
    private SkipFolderSettings Build(SkipFolderRule? extra = null) => new() { Enabled = Enabled, Rules = [.. Recordings ? [SkipFolderRule.Recordings] : Array.Empty<SkipFolderRule>(), .. rules, .. extra == null ? Array.Empty<SkipFolderRule>() : [extra]] };
    private string Explain(SkipRuleProblem problem) => problem switch
    {
        SkipRuleProblem.Pattern => L["SkipRuleEmpty"],
        SkipRuleProblem.FolderName => L["SkipRulePath"],
        SkipRuleProblem.Regex => L["SkipRuleInvalidRegex"],
        SkipRuleProblem.MatchesEverything => L["SkipRuleMatchesAll"],
        SkipRuleProblem.Rules => L["SkipRuleTooMany"],
        _ => L["SkipRuleNeedsConnection"]
    };
    /// <returns>False when the typed rule cannot be used; <see cref="Error"/> says why.</returns>
    internal bool Add()
    {
        if (!CanAdd || LibraryIndex < 0) { Error = L["SkipRuleNeedsConnection"]; return false; }
        var rule = New();
        if (SkipFolderSettings.Check(rule) is { } problem) { Error = Explain(problem); return false; } // also trims the name and normalizes site and library
        // The same rule twice changes nothing, so it is not an error.
        if (!rules.Any(r => (r.Pattern, r.Kind, r.MatchCase, r.MatchDiacritics, r.LibraryId) == (rule.Pattern, rule.Kind, rule.MatchCase, rule.MatchDiacritics, rule.LibraryId) && IsShown(r)))
        {
            if (Build(rule).FirstProblem() is { } full) { Error = Explain(full.Problem); return false; }
            rules.Add(rule);
        }
        Pattern = ""; Error = ""; Raise(nameof(Rules));
        return true;
    }
    internal void Remove(SkipFolderRule rule) { rules.Remove(rule); Raise(nameof(Rules)); Changed(); }
    /// <returns>True when the window can close.</returns>
    internal async Task<bool> SaveAsync()
    {
        // The list shown is the fallback, not the user's rules. Even if the file can be read again by now, saving would replace them with it.
        if (main.SkipFoldersIssue is { } issue) { Error = L["SkipRulesNotSaved"] + Environment.NewLine + main.IssueText(issue); return false; }
        if (Typed() != null && !Add()) return false; // typed, but "Add rule" was not clicked
        var draft = Build();
        if (draft.FirstProblem() is { } bad) { Error = Explain(bad.Problem); return false; }
        // Looking is not saving: without a change the file is not written, and not created.
        if (JsonSerializer.Serialize(draft, JsonFiles.Options) == JsonSerializer.Serialize(main.SkipSettings, JsonFiles.Options)) return true;
        if (await main.SaveSkipFoldersAsync(draft) is not { } problem) return true;
        Error = problem; return false;
    }
}
