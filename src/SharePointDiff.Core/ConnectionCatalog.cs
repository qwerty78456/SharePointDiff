using System.Text.Json;

namespace SharePointDiff.Core;

public interface ICatalog
{
    void Validate();
}

public sealed class Preferences : ICatalog
{
    public int Version { get; set; } = 1;
    public string Language { get; set; } = "vi-VN";
    public int AgentDelaySeconds { get; set; } = 60;
    public bool IdleVerification { get; set; } = true;
    public BackgroundTarget? Target { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool StartWithWindows => Target != null;
    public void Validate()
    {
        if (Version != 1 || Target is { } pin && (pin.EntryId == Guid.Empty || pin.LibraryIds is not { Length: > 0 } || pin.LibraryIds.Any(string.IsNullOrWhiteSpace)))
            throw new JsonException("Invalid preferences or background target.");
        AgentDelaySeconds = Math.Clamp(AgentDelaySeconds, 0, 900);
    }
}

public sealed record BackgroundTarget(Guid EntryId, string[] LibraryIds);
public sealed record HistoryLibrary(string Id, string Title);
public sealed record HistoryEntry(Guid Id, string Site, string Root, Guid ProfileId, DateTimeOffset Visited,
    HistoryLibrary[] Libraries, string[]? Included)
{
    public bool Matches(string site, string root, Guid profile) => ProfileId == profile &&
        StringComparer.OrdinalIgnoreCase.Equals(Site, DiffService.NormalizeSite(site)) &&
        StringComparer.OrdinalIgnoreCase.Equals(Root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

    public string[]? Selection(string? single) => single == null ? Included : [single];

    public string[] Missing(IEnumerable<LibraryInfo> available, string? single)
    {
        var ids = available.Select(l => LibrarySelectionStore.Id(l.Id)).ToHashSet();
        return (Selection(single) ?? []).Where(id => !ids.Contains(id))
            .Select(id => Libraries.FirstOrDefault(l => l.Id == id)?.Title ?? id).ToArray();
    }
}

public sealed class ConnectionHistory : ICatalog
{
    public int Version { get; set; } = 1;
    public List<HistoryEntry> Entries { get; set; } = [];
    public void Validate()
    {
        if (Version != 1 || Entries == null || Entries.Any(e => e == null || e.Id == Guid.Empty || e.ProfileId == Guid.Empty ||
            !Uri.TryCreate(e.Site, UriKind.Absolute, out _) || string.IsNullOrWhiteSpace(e.Root) || !Path.IsPathFullyQualified(e.Root) ||
            e.Libraries == null || e.Libraries.Any(l => l == null || string.IsNullOrWhiteSpace(l.Id) || string.IsNullOrWhiteSpace(l.Title)) ||
            e.Included?.Any(string.IsNullOrWhiteSpace) == true) || Entries.DistinctBy(e => e.Id).Count() != Entries.Count)
            throw new JsonException("Invalid history entry or format version.");
    }

    public HistoryEntry Visit(string site, string root, Guid profile, IEnumerable<HistoryLibrary> listed, string[]? initial = null)
    {
        site = DiffService.NormalizeSite(site);
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var old = Entries.Find(e => e.Matches(site, root, profile));
        // Retain names for selections that are temporarily unavailable to this account.
        var names = listed.Concat(old?.Libraries ?? []).DistinctBy(l => l.Id).ToArray();
        var entry = new HistoryEntry(old?.Id ?? Guid.NewGuid(), site, root, profile, DateTimeOffset.UtcNow,
            names, old?.Included ?? initial);
        Entries.RemoveAll(e => e.Id == entry.Id);
        Entries.Insert(0, entry);
        return entry;
    }

    public void SaveGroup(Guid id, string[] selected)
    {
        int index = Entries.FindIndex(e => e.Id == id);
        if (index >= 0) Entries[index] = Entries[index] with { Included = selected };
    }
}

public sealed class ProfileCatalog : ICatalog
{
    public int Version { get; set; } = 1;
    public List<ConnectionProfile> Profiles { get; set; } = [];
    public Guid? DefaultId { get; set; }
    public void Validate()
    {
        if (Version != 1 || Profiles == null || Profiles.Any(p => p == null || p.Id == Guid.Empty || !Valid(p)) ||
            Profiles.DistinctBy(p => p.Id).Count() != Profiles.Count ||
            Profiles.DistinctBy(p => SafePaths.Key(p.Name)).Count() != Profiles.Count ||
            DefaultId.HasValue && !Profiles.Any(p => p.Id == DefaultId))
            throw new JsonException("Invalid sign-in profile or format version.");
    }

    public static bool Valid(ConnectionProfile p) => !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.TenantId) &&
        p.TenantId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') && Guid.TryParse(p.ClientId, out _);

    public ConnectionProfile Save(ConnectionProfile draft, ConnectionProfile? previous = null, bool makeDefault = false)
    {
        if (!Valid(draft) || Profiles.Any(p => p.Id != previous?.Id && SafePaths.Key(p.Name) == SafePaths.Key(draft.Name)))
            throw new OperationException("InvalidProfile", draft.Name);
        int index = previous == null ? -1 : Profiles.IndexOf(previous);
        if (previous != null && index < 0) throw new OperationException("SettingsWrite", CatalogStore.ProfilesPath);
        bool sameRegistration = previous != null && string.Equals(previous.TenantId, draft.TenantId, StringComparison.OrdinalIgnoreCase) &&
            Guid.Parse(previous.ClientId) == Guid.Parse(draft.ClientId);
        var saved = draft with { Id = sameRegistration ? previous!.Id : Guid.NewGuid() };
        if (index < 0) Profiles.Add(saved);
        else Profiles[index] = saved;
        if (DefaultId == null || makeDefault || previous?.Id == DefaultId) DefaultId = saved.Id;
        return saved;
    }
}

public static class CatalogStore
{
    public static string ProfilesPath => Path.Combine(SettingsStore.Folder, "profiles.json");
    public static string HistoryPath => Path.Combine(SettingsStore.Folder, "history.json");
    public static string SkipFoldersPath => Path.Combine(SettingsStore.Folder, "skip-folders.json");
    public static ProfileCatalog Profiles() => Read<ProfileCatalog>(ProfilesPath) ?? new();
    public static ConnectionHistory History() => Read<ConnectionHistory>(HistoryPath) ?? new();
    /// <summary>The saved rules, or the default in memory when nothing was saved. A damaged file is SettingsRead, never the default.</summary>
    public static SkipFolderSettings SkipFolders() => Read<SkipFolderSettings>(SkipFoldersPath) ?? new();

    public static T? Read<T>(string path) where T : class, ICatalog
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out _) ||
                typeof(T) == typeof(ProfileCatalog) && !root.TryGetProperty("Profiles", out _) ||
                typeof(T) == typeof(ConnectionHistory) && !root.TryGetProperty("Entries", out _) ||
                typeof(T) == typeof(SkipFolderSettings) && !root.TryGetProperty("Rules", out _))
                throw new JsonException("Missing configuration version or required collection.");
            var value = root.Deserialize<T>(JsonFiles.Options) ?? throw new JsonException("Empty configuration.");
            value.Validate();
            return value;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        { throw new OperationException("SettingsRead", path, ex); }
    }

    public static async Task EditAsync<T>(string path, Action<T> edit, CancellationToken ct = default) where T : class, ICatalog, new()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            using var lease = await SettingsStore.AcquireWriteLeaseAsync(path + ".lock", ct);
            var value = Read<T>(path) ?? new();
            edit(value);
            value.Validate();
            await JsonFiles.WriteAsync(path, value, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { throw new OperationException("SettingsWrite", path, ex); }
    }

    // Recheck under the writer lock. A file repaired by another process must survive.
    public static async Task<string?> RecoverAsync<T>(string path) where T : class, ICatalog, new()
    {
        using var lease = await SettingsStore.AcquireWriteLeaseAsync(path + ".lock", CancellationToken.None);
        try { Read<T>(path); return null; }
        catch (OperationException ex) when (ex.InnerException is JsonException)
        {
            string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
            File.Copy(path, backup, false);
            await JsonFiles.WriteAsync(path, new T());
            return backup;
        }
    }

    public static (HistoryEntry Entry, ConnectionProfile Profile) Resolve(BackgroundTarget? pin)
    {
        // No pinned target means the option "check at Windows sign-in" is off (a tray process may still be running).
        if (pin == null) throw new OperationException("BackgroundCheckOff", SettingsStore.PathName);
        var entry = History().Entries.Find(e => e.Id == pin.EntryId) ?? throw new OperationException("PinnedHistoryMissing", HistoryPath);
        var profile = Profiles().Profiles.Find(p => p.Id == entry.ProfileId) ?? throw new OperationException("PinnedProfileMissing", ProfilesPath);
        return (entry, profile);
    }
    /// <summary>Sync is allowed only for the target the check used: the pinned connection and library set must not have changed since.</summary>
    public static HistoryEntry EnsureSamePin(BackgroundTarget? pin, Guid? checkedEntryId, IEnumerable<string> checkedLibraryIds)
    {
        var (entry, _) = Resolve(pin);
        if (entry.Id != checkedEntryId || !pin!.LibraryIds.Select(LibrarySelectionStore.Id).ToHashSet().SetEquals(checkedLibraryIds.Select(LibrarySelectionStore.Id)))
            throw new OperationException("PinnedTargetChanged", SettingsStore.PathName);
        return entry;
    }
}
