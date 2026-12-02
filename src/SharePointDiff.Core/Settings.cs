using System.Text.Json;

namespace SharePointDiff.Core;

public sealed class UserSettings
{
    public string Language { get; set; } = "vi-VN";
    public string SiteUrl { get; set; } = "";
    public string LocalRoot { get; set; } = "";
    public int SelectedProfile { get; set; }
    public List<ConnectionProfile> Profiles { get; set; } = [];
    /// <summary>Check this site and folder at Windows sign-in (the app manages its own HKCU Run entry).</summary>
    public bool StartWithWindows { get; set; }
    /// <summary>Seconds to wait after sign-in before the background check, 0–900.</summary>
    public int AgentDelaySeconds { get; set; } = 60;
    public bool IdleVerification { get; set; } = true;
    /// <summary>Repairs values that older or hand-edited files may hold (null lists and strings, out-of-range numbers).</summary>
    public UserSettings Normalize()
    {
        Profiles ??= []; Language ??= "vi-VN"; SiteUrl ??= ""; LocalRoot ??= "";
        // The window clamps the selection the same way, so the agent never disagrees with what the user sees.
        SelectedProfile = Profiles.Count == 0 ? 0 : Math.Clamp(SelectedProfile, 0, Profiles.Count - 1);
        AgentDelaySeconds = Math.Clamp(AgentDelaySeconds, 0, 900);
        return this;
    }
}

public static class SettingsStore
{
    private const string Variable = "SPDIFF_SETTINGS_PATH";
    /// <summary>True when SPDIFF_SETTINGS_PATH points somewhere else (tests, smoke runs); the startup entry is then never touched.</summary>
    public static bool IsRedirected => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 };
    public static string Folder => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path
        ? Path.GetDirectoryName(Path.GetFullPath(path))!
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharePointDiff");
    public static string PathName => Path.Combine(Folder, "preferences.json");
    /// <summary>DPAPI-encrypted MSAL caches live next to the settings, so SPDIFF_SETTINGS_PATH redirects them too.</summary>
    public static string TokenCacheDirectory => Path.Combine(Folder, "msal");
    public static string LogDirectory => Path.Combine(Folder, "logs");
    public static Preferences? LoadExisting() => CatalogStore.Read<Preferences>(PathName);
    public static Task UpdateAsync(Action<Preferences> edit, CancellationToken ct = default) =>
        CatalogStore.EditAsync(PathName, edit, ct);

    internal static async Task<FileStream> AcquireWriteLeaseAsync(string path, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
            {
                if (attempt == 39) throw new OperationException("SettingsBusy", path, ex);
                await Task.Delay(50, ct);
            }
        }
    }
}
