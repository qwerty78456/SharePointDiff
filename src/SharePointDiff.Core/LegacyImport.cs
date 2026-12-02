using System.Text.Json;

namespace SharePointDiff.Core;

public sealed record LegacyImport(UserSettings Source, LibrarySelection? Selection)
{
    public static LegacyImport Preview(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            UserSettings source;
            if (root.TryGetProperty("SiteThat", out var site))
            {
                source = new()
                {
                    SiteUrl = site.GetString() ?? "", LocalRoot = root.GetProperty("ThuMucMau").GetString() ?? "",
                    Profiles = [new("IVD", root.GetProperty("Tenant").GetString()!, root.GetProperty("ClientId").GetString()!)]
                };
            }
            else if (root.TryGetProperty("Profiles", out _))
                source = root.Deserialize<UserSettings>(JsonFiles.Options)!.Normalize();
            else throw new JsonException("Expected a 1.3.2 settings file or cauhinh.json.");
            if (source.Profiles.Any(p => p == null || !ProfileCatalog.Valid(p)) ||
                source.Profiles.DistinctBy(p => SafePaths.Key(p.Name)).Count() != source.Profiles.Count)
                throw new JsonException("Invalid or duplicate profile.");
            LibrarySelection? selection = null;
            if (source.SiteUrl.Length > 0 && source.LocalRoot.Length > 0 && source.Profiles.Count > 0)
            {
                source.SiteUrl = DiffService.NormalizeSite(source.SiteUrl);
                if (!Path.IsPathFullyQualified(source.LocalRoot)) throw new JsonException("Expected an absolute mirror path.");
                selection = LibrarySelectionStore.Read(Workspace.DataRootFor(source.SiteUrl, source.LocalRoot));
                if (selection != null && (selection.Known == null || selection.Included == null ||
                    selection.Known.Concat(selection.Included).Any(string.IsNullOrWhiteSpace)))
                    throw new JsonException("Invalid library selection.");
            }
            return new(source, selection);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        { throw new OperationException("SettingsRead", path, ex); }
    }

    public async Task ImportAsync(CancellationToken ct = default)
    {
        if (Source.Profiles.Count == 0) return;
        Guid chosen = Guid.Empty;
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, catalog =>
        {
            bool firstImport = catalog.Profiles.Count == 0;
            foreach (var p in Source.Profiles)
            {
                var existing = catalog.Profiles.Find(x => SafePaths.Key(x.Name) == SafePaths.Key(p.Name));
                if (existing != null && (!string.Equals(existing.TenantId, p.TenantId, StringComparison.OrdinalIgnoreCase) ||
                    Guid.Parse(existing.ClientId) != Guid.Parse(p.ClientId)))
                    throw new OperationException("ImportProfileConflict", p.Name);
                var saved = existing ?? catalog.Save(p);
                if (p == Source.Profiles[Source.SelectedProfile]) chosen = saved.Id;
            }
            if (firstImport) catalog.DefaultId = chosen;
        }, ct);
        if (Source.SiteUrl.Length == 0 || Source.LocalRoot.Length == 0) return;
        await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, history =>
        {
            if (history.Entries.Any(e => e.Matches(Source.SiteUrl, Source.LocalRoot, chosen))) return;
            var names = (Selection?.Known ?? []).Select(LibrarySelectionStore.Id).Select(id => new HistoryLibrary(id, id));
            history.Visit(Source.SiteUrl, Source.LocalRoot, chosen, names, Selection?.Included.Select(LibrarySelectionStore.Id).ToArray());
        }, ct);
    }
}
