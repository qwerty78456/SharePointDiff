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
        if (catalogIssues.Count == 0) return;
        SetLocalizedError(() => string.Join(Environment.NewLine, catalogIssues.Select(e =>
            L["Error" + e.Code] + " " + e.ItemPath + Environment.NewLine + e.GetBaseException().Message)));
        ErrorDetail = string.Join(Environment.NewLine, catalogIssues.Select(e => e.ToString()));
    }

    private void LoadCatalogs()
    {
        try { settings = SettingsStore.LoadExisting() ?? new(); }
        catch (OperationException ex) { RememberIssue(ex); }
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
        LoadProfileFields();
        Raise(nameof(ProfileIndex)); Raise(nameof(SiteUrl)); Raise(nameof(LocalRoot)); Raise(nameof(RootHint));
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
        ConnectionExpanded = true;
        Error = ""; ErrorDetail = "";
        if (ProfileIndex < 0) SetLocalizedError(() => L["ChooseMissingProfile"]);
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
