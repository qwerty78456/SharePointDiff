using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

[Collection(nameof(ProcessEnvironmentCollection))]
public sealed class ConnectionCatalogTests : IDisposable
{
    private readonly string? previous = Environment.GetEnvironmentVariable("SPDIFF_SETTINGS_PATH");
    private readonly string dir = Path.Combine(Path.GetTempPath(), "spdiff-catalog-" + Guid.NewGuid().ToString("N"));
    private static readonly ConnectionProfile Draft = new("Hồ sơ 東京", "contoso.onmicrosoft.com", "11111111-1111-1111-1111-111111111111");
    public ConnectionCatalogTests()
    {
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", Path.Combine(dir, "preferences.json"));
    }
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SPDIFF_SETTINGS_PATH", previous);
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CatalogsLoadIndependentlyOfLegacyAndSession(bool profiles, bool history)
    {
        await JsonFiles.WriteAsync(Path.Combine(dir, "settings.json"), new UserSettings { Profiles = [Draft], SiteUrl = Fixture.Site, LocalRoot = dir });
        Directory.CreateDirectory(SettingsStore.TokenCacheDirectory);
        Guid id = Guid.NewGuid();
        if (profiles) await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => id = p.Save(Draft).Id);
        if (history) await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, h => h.Visit(Fixture.Site, dir, id, [], ["one"]));
        Assert.Equal(profiles, CatalogStore.Profiles().Profiles.Count == 1);
        Assert.Equal(history, CatalogStore.History().Entries.Count == 1);
        Assert.Equal(profiles, File.Exists(CatalogStore.ProfilesPath));
        Assert.Equal(history, File.Exists(CatalogStore.HistoryPath));
        Assert.Null(SettingsStore.LoadExisting());
    }

    [Fact]
    public async Task ExplicitImportMergesTwiceAndPreservesOriginal()
    {
        string path = Path.Combine(dir, "settings.json");
        await JsonFiles.WriteAsync(path, new UserSettings { Profiles = [Draft], SiteUrl = Fixture.Site, LocalRoot = Path.Combine(dir, "mirror") });
        Directory.CreateDirectory(Path.Combine(dir, "mirror"));
        var workspace = new Workspace(Fixture.Site, Path.Combine(dir, "mirror"));
        await LibrarySelectionStore.WriteAsync(workspace, new(["one", "two"], ["two"], DateTimeOffset.Now), default);
        var bytes = await File.ReadAllBytesAsync(path);
        var preview = LegacyImport.Preview(path);
        Assert.Empty(CatalogStore.Profiles().Profiles);
        await preview.ImportAsync();
        var id = Assert.Single(CatalogStore.Profiles().Profiles).Id;
        await preview.ImportAsync();
        var entry = Assert.Single(CatalogStore.History().Entries);
        Assert.Equal(id, entry.ProfileId);
        Assert.Equal(["two"], entry.Included!);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task DamagedUnsupportedOrReadOnlyFileSurvivesFailedSave()
    {
        string path = CatalogStore.ProfilesPath;
        foreach (string original in new[] { "{ broken", "{}", """{"Version":72,"Profiles":[]}""", """{"Version":1,"Profiles":[null]}""" })
        {
            await File.WriteAllTextAsync(path, original);
            var error = await Assert.ThrowsAsync<OperationException>(() => CatalogStore.EditAsync<ProfileCatalog>(path, p => p.Save(Draft)));
            Assert.Equal(path, error.ItemPath);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
            string? backup = await CatalogStore.RecoverAsync<ProfileCatalog>(path);
            Assert.Equal(original, await File.ReadAllTextAsync(backup!));
            Assert.Empty(CatalogStore.Profiles().Profiles);
            Assert.Null(await CatalogStore.RecoverAsync<ProfileCatalog>(path));
        }
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            Assert.Equal("SettingsWrite", (await Assert.ThrowsAsync<OperationException>(() =>
                CatalogStore.EditAsync<ProfileCatalog>(path, p => p.Save(Draft)))).Code);
            Assert.Empty(CatalogStore.Profiles().Profiles);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        using var lockFile = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(path, Assert.Throws<OperationException>(() => CatalogStore.Profiles()).ItemPath);
        Assert.Empty(CatalogStore.History().Entries);
    }

    [Fact]
    public async Task ConcurrentWritersMergeAndRenamingPreservesPin()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath,
            p => p.Save(Draft with { Name = "Profile " + i }))));
        var profiles = CatalogStore.Profiles().Profiles;
        Assert.Equal(8, profiles.Count);
        var first = profiles[0];
        var history = new ConnectionHistory();
        var entry = history.Visit(Fixture.Site, dir, first.Id, [new("a", "A"), new("b", "B")], ["a", "b"]);
        var pin = new BackgroundTarget(entry.Id, ["a"]);
        history.Visit(Fixture.Site, dir, first.Id, [new("a", "Renamed A")]);
        history.Visit(Fixture.Site, dir, profiles[1].Id, []);
        history.Visit(Fixture.Site + "2", dir, first.Id, []);
        history.Visit(Fixture.Site, Path.Combine(dir, "other"), first.Id, []);
        await JsonFiles.WriteAsync(CatalogStore.HistoryPath, history);
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => p.Save(first with { Name = "Renamed" }, first));
        var (saved, profile) = CatalogStore.Resolve(pin);
        Assert.Equal("Renamed", profile.Name);
        Assert.Equal(4, history.Entries.Count);
        Assert.Equal(["a", "b"], saved.Included!);
        Assert.Equal(["a"], saved.Selection("a")!);
        Assert.Equal(["a", "b"], saved.Selection(null)!);
        Assert.Equal(["Renamed A"], saved.Missing([], "a"));
        Assert.Equal(["B"], saved.Missing([Fixture.Library with { Id = "a" }], null));
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => p.Save(profile with { TenantId = "other.example" }, profile));
        Assert.Equal("PinnedProfileMissing", Assert.Throws<OperationException>(() => CatalogStore.Resolve(pin)).Code);
        await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, h => h.Entries.RemoveAll(e => e.Id == saved.Id));
        Assert.Equal("PinnedHistoryMissing", Assert.Throws<OperationException>(() => CatalogStore.Resolve(pin)).Code);
    }

    /// <summary>With the option off there is no pin: the tray must say so, not claim the folder was never compared.</summary>
    [Fact]
    public void ResolveWithoutPinIsBackgroundCheckOff() =>
        Assert.Equal("BackgroundCheckOff", Assert.Throws<OperationException>(() => CatalogStore.Resolve(null)).Code);

    /// <summary>Sync uses the check's target only while the pin is unchanged; GUID case and order do not count as a change.</summary>
    [Fact]
    public async Task EnsureSamePinRejectsChangedTarget()
    {
        Guid profileId = Guid.Empty;
        await CatalogStore.EditAsync<ProfileCatalog>(CatalogStore.ProfilesPath, p => profileId = p.Save(Draft).Id);
        const string a = "AAAAAAAA-1111-1111-1111-111111111111", b = "bbbbbbbb-2222-2222-2222-222222222222";
        HistoryEntry entry = null!, other = null!;
        await CatalogStore.EditAsync<ConnectionHistory>(CatalogStore.HistoryPath, h =>
        {
            entry = h.Visit(Fixture.Site, dir, profileId, [new(a, "A"), new(b, "B")], [a, b]);
            other = h.Visit(Fixture.Site + "2", dir, profileId, [new(a, "A")], [a]);
        });
        var pin = new BackgroundTarget(entry.Id, [LibrarySelectionStore.Id(a), LibrarySelectionStore.Id(b)]);
        Assert.Equal(entry.Id, CatalogStore.EnsureSamePin(pin, entry.Id, [b.ToUpperInvariant(), a.ToLowerInvariant()]).Id);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, other.Id, [a, b])).Code);
        Assert.Equal("PinnedTargetChanged", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(pin, entry.Id, [a])).Code);
        Assert.Equal("BackgroundCheckOff", Assert.Throws<OperationException>(() => CatalogStore.EnsureSamePin(null, entry.Id, [a, b])).Code);
    }

    [Fact]
    public async Task PinnedLibrariesOverrideWorkspaceTicksAndMissingStopsBeforeInventory()
    {
        using var mirror = new Fixture();
        var remote = new FakeRemote();
        remote.Libraries.Add(Fixture.Library with { Id = "other", DriveId = "drive2", LocalFolder = "Other" });
        var workspace = new Workspace(Fixture.Site, mirror.Root);
        await LibrarySelectionStore.WriteAsync(workspace, new(["list", "other"], ["other"], DateTimeOffset.Now), default);
        var service = new DiffService(remote);
        var outcome = await service.CheckAsync(Fixture.Site, mirror.Root, null, default, ["list"]);
        Assert.Equal("list", Assert.Single(outcome.Libraries).Id);
        int before = remote.InventoryCalls;
        var error = await Assert.ThrowsAsync<OperationException>(() => service.CheckAsync(Fixture.Site, mirror.Root, null, default, ["list", "gone"]));
        Assert.Equal("PinnedLibraryMissing", error.Code);
        Assert.Equal(before, remote.InventoryCalls);
    }
}
