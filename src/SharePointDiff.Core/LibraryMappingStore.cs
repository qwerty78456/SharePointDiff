using System.Text.Json;

namespace SharePointDiff.Core;

internal sealed class LibraryMappingStore
{
    private readonly string path;
    private readonly Dictionary<string, string> mappings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> owners = new(StringComparer.Ordinal);
    private bool changed;

    public IReadOnlyDictionary<string, string> Mappings => mappings;

    public LibraryMappingStore(Workspace workspace)
    {
        path = Path.Combine(workspace.DataRoot, "library-mappings.json");
        try
        {
            using var file = File.OpenRead(path);
            using var document = JsonDocument.Parse(file);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a library mapping object.");
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                string id = NormalizeId(entry.Name);
                string folder = entry.Value.GetString() ?? throw new JsonException("Expected a library folder name.");
                if (mappings.TryGetValue(id, out var prior))
                {
                    if (prior != folder) throw new JsonException($"Library {id} has conflicting folders ({prior}, {folder}).");
                    changed = true;
                    continue;
                }
                Reserve(owners, id, folder);
                mappings.Add(id, folder);
                changed |= id != entry.Name;
            }
        }
        catch (FileNotFoundException) { }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or OperationException { Code: "InvalidPath" })
        { throw new OperationException("LibraryMappingsInvalid", path, ex); }
    }

    public IReadOnlyList<LibraryInfo> Merge(IReadOnlyList<LibraryInfo> listed)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<LibraryInfo>(listed.Count);
        foreach (var library in listed)
        {
            if (string.IsNullOrWhiteSpace(library.Id)) throw new OperationException("IncompleteInventory", library.Title);
            string id = LibrarySelectionStore.Id(library.Id);
            if (!active.Add(id)) throw new OperationException("IncompleteInventory", id);
            if (!mappings.TryGetValue(id, out string? folder))
            {
                folder = library.LocalFolder;
                Reserve(owners, id, folder);
                mappings.Add(id, folder);
                changed = true;
            }
            result.Add(library with { LocalFolder = folder });
        }
        return result;
    }

    public Task SaveAsync(CancellationToken ct) => changed ? JsonFiles.WriteAsync(path, mappings, ct) : Task.CompletedTask;

    private static string NormalizeId(string id) => string.IsNullOrWhiteSpace(id)
        ? throw new JsonException("Missing library ID.") : LibrarySelectionStore.Id(id);

    internal static string FolderKey(string folder)
    {
        if (folder.Length > 255 || SafePaths.Parts(folder).Length != 1)
            throw new OperationException("InvalidPath", folder);
        string stem = folder.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            "123456789¹²³".Contains(stem[3]))
            throw new OperationException("InvalidPath", folder);
        return SafePaths.Key(folder);
    }

    internal static void Reserve(Dictionary<string, string> owners, string id, string folder)
    {
        string key = FolderKey(folder);
        if (owners.TryGetValue(key, out string? other) && other != id)
            throw new OperationException("LibraryFolderCollision", $"{folder} ({other}, {id})");
        owners[key] = id;
    }
}
