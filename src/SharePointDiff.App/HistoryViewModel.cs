using SharePointDiff.Core;

namespace SharePointDiff.App;

public sealed partial class MainViewModel
{
    private ConnectionHistory history = new();
    private HistoryEntry? openedEntry;
    private string? singleLibrary;
    private string scopeWarning = "";
    private bool scopeNeedsReview, agentScope;
    private readonly List<OperationException> catalogIssues = [];

    internal IReadOnlyList<OperationException> CatalogIssues => catalogIssues;
    internal IEnumerable<HistoryEntry> Recent => history.Entries.OrderByDescending(e => e.Visited);
    public bool HistoryAvailable => !Demo;
    public string RootHint => LocalRoot.Length > 0 && !Directory.Exists(LocalRoot) ? L["MissingFolderHint"] : "";
    public string ScopeHint => scopeWarning.Length == 0 ? "" : L.Format("MissingScope", scopeWarning);

    private void RememberIssue(OperationException error)
    {
        catalogIssues.RemoveAll(e => e.ItemPath == error.ItemPath);
        catalogIssues.Add(error);
    }

    private void ShowCatalogIssues()
    {
        // The unreadable rules file is not among them: Error names it for as long as it is unreadable.
        var issues = catalogIssues.Where(e => e != SkipFoldersIssue).ToArray();
        if (issues.Length == 0) return;
        SetLocalizedError(() => string.Join(Environment.NewLine, issues.Select(IssueText)));
        ErrorDetail = string.Join(Environment.NewLine, issues.Select(e => e.ToString()));
    }
    /// <summary>A settings file that could not be read, in words; the exception itself is in <see cref="ErrorDetail"/>.</summary>
    internal string IssueText(OperationException e) => L["Error" + e.Code] + " " + e.ItemPath + (e == SkipFoldersIssue ? Environment.NewLine + L["SkipRulesFallback"] : "");

    private void LoadCatalogs()
    {
        try { settings = SettingsStore.LoadExisting() ?? new(); }
        catch (OperationException ex) { RememberIssue(ex); }
        LoadSkipFolders();
        try
        {
            var catalog = CatalogStore.Profiles();
            foreach (var p in catalog.Profiles) Profiles.Add(p);
            profileIndex = catalog.Profiles.FindIndex(p => p.Id == catalog.DefaultId);
        }
        catch (OperationException ex) { RememberIssue(ex); }
        try
        {
            history = CatalogStore.History();
            openedEntry = Recent.FirstOrDefault();
            if (openedEntry == null) return;
            siteUrl = openedEntry.Site;
            localRoot = openedEntry.Root;
            profileIndex = Profiles.ToList().FindIndex(p => p.Id == openedEntry.ProfileId);
        }
        catch (OperationException ex) { RememberIssue(ex); }
    }

    internal void ReloadCatalogs()
    {
        InvalidateConnection();
        catalogIssues.Clear();
        ResetScope();
        Profiles.Clear();
        settings = new();
        history = new();
        siteUrl = localRoot = "";
        profileIndex = -1;
        LoadCatalogs();
        RefreshSkip();
        Raise(nameof(ProfileIndex)); Raise(nameof(SiteUrl)); Raise(nameof(LocalRoot)); Raise(nameof(RootHint)); Raise(nameof(ConnectionSummary)); RefreshProfileNotice(); ReadLastChecked();
        Error = ""; ErrorDetail = "";
        ShowCatalogIssues();
        RefreshStartup();
    }

    private void ResetScope()
    {
        openedEntry = null; singleLibrary = null; agentScope = false;
        scopeWarning = ""; scopeNeedsReview = false; Raise(nameof(ScopeHint));
    }

    internal void OpenHistory(HistoryEntry item, string? library)
    {
        InvalidateConnection();
        ResetScope();
        SiteUrl = item.Site;
        LocalRoot = item.Root;
        ProfileIndex = Profiles.ToList().FindIndex(p => p.Id == item.ProfileId);
        openedEntry = item;
        singleLibrary = library;
        ConnectionExpanded = true; ReadLastChecked();
        Error = ""; ErrorDetail = "";
        if (ProfileIndex < 0) SetLocalizedError(ChooseProfile);
        ShowCatalogIssues();
    }

    internal async Task RemoveHistoryAsync(HistoryEntry item)
    {
        await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, catalog =>
        {
            catalog.Entries.RemoveAll(e => e.Id == item.Id);
            history = catalog;
        });
        if (openedEntry?.Id == item.Id)
        {
            SiteUrl = ""; LocalRoot = ""; ResetScope(); InvalidateConnection();
        }
        RefreshStartup();
    }
}
