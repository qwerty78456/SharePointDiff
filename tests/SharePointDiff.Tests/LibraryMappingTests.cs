using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

public sealed class LibraryMappingTests
{
    [Fact]
    public async Task ATemporarilyInvisibleLibraryReturnsToItsOriginalFolderAfterRename()
    {
        using var f = new Fixture();
        var remote = new FakeRemote();
        var service = new DiffService(remote);
        await service.ConnectAsync(Fixture.Site, f.Root, default);
        var mapping = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "library-mappings.json");
        byte[] initial = await File.ReadAllBytesAsync(mapping);

        remote.Libraries.Clear();
        Assert.Empty(await service.ConnectAsync(Fixture.Site, f.Root, default));
        Assert.Equal(initial, await File.ReadAllBytesAsync(mapping));

        remote.Libraries.Add(Fixture.Library with { Title = "Renamed", LocalFolder = "Renamed" });
        var returned = Assert.Single(await service.ConnectAsync(Fixture.Site, f.Root, default));
        Assert.Equal("Renamed", returned.Title);
        Assert.Equal("Docs", returned.LocalFolder);
    }

    [Fact]
    public async Task ConnectionsWithDifferentVisibilityRetainMappingsAndNormalizeGuidAliases()
    {
        using var f = new Fixture();
        var guid = Guid.NewGuid();
        var first = new FakeRemote();
        first.Libraries[0] = Fixture.Library with { Id = guid.ToString("B").ToUpperInvariant() };
        await new DiffService(first).ConnectAsync(Fixture.Site, f.Root, default);
        var second = new FakeRemote();
        second.Libraries[0] = Fixture.Library with { Id = "other", LocalFolder = "Other" };
        Assert.Equal("Other", Assert.Single(await new DiffService(second).ConnectAsync(Fixture.Site, f.Root, default)).LocalFolder);
        first.Libraries[0] = Fixture.Library with { Id = guid.ToString("D"), LocalFolder = "Renamed" };
        Assert.Equal("Docs", Assert.Single(await new DiffService(first).ConnectAsync(Fixture.Site, f.Root, default)).LocalFolder);
        var workspace = new Workspace(Fixture.Site, f.Root);
        var saved = JsonFiles.Read<Dictionary<string, string>>(Path.Combine(workspace.DataRoot, "library-mappings.json"))!;
        Assert.Equal("Docs", saved[guid.ToString("D")]);
        Assert.Equal("Other", saved["other"]);
    }

    [Theory]
    [InlineData("Documents", "DOCUMENTS")]
    [InlineData("Tài liệu", "Ta\u0300i liê\u0323u")]
    public async Task NewLibraryCannotClaimTheFolderOfAnUnavailableLibrary(string oldFolder, string newFolder)
    {
        using var f = new Fixture();
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "library-mappings.json");
        await JsonFiles.WriteAsync(path, new Dictionary<string, string> { ["absent"] = oldFolder });
        var remote = new FakeRemote();
        remote.Libraries[0] = Fixture.Library with { LocalFolder = newFolder };
        var ex = await Assert.ThrowsAsync<OperationException>(() => new DiffService(remote).ConnectAsync(Fixture.Site, f.Root, default));
        Assert.Equal("LibraryFolderCollision", ex.Code);
        Assert.Equal($"{newFolder} (absent, list)", ex.ItemPath);
        Assert.Equal(oldFolder, Assert.Single(JsonFiles.Read<Dictionary<string, string>>(path)!).Value);
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Root));
    }

    [Theory]
    [InlineData("{bad")]
    [InlineData("null")]
    [InlineData("{\"list\":\"nested/folder\"}")]
    [InlineData("{\"list\":\"CON\"}")]
    [InlineData("{\"list\":\"LPT².txt\"}")]
    [InlineData("{\"LIST\":\"Docs\",\"list\":\"New\"}")]
    [InlineData("{\"list\":\"Docs\",\"list\":\"New\"}")]
    public async Task InvalidMappingIsPreserved(string json)
    {
        using var f = new Fixture();
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "library-mappings.json");
        await File.WriteAllTextAsync(path, json);
        var ex = await Assert.ThrowsAsync<OperationException>(() => new DiffService(new FakeRemote()).ConnectAsync(Fixture.Site, f.Root, default));
        Assert.Equal("LibraryMappingsInvalid", ex.Code);
        Assert.Equal(json, await File.ReadAllTextAsync(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInterruptedConnectPreservesMapping(bool cancel)
    {
        using var f = new Fixture();
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "library-mappings.json");
        await File.WriteAllTextAsync(path, "{\"LIST\":\"Docs\"}");
        byte[] before = await File.ReadAllBytesAsync(path);
        using var source = new CancellationTokenSource();
        var remote = new FakeRemote();
        if (cancel) source.Cancel();
        else remote.LibrariesFault = new HttpRequestException("offline");
        var failure = await Record.ExceptionAsync(() => new DiffService(remote).ConnectAsync(Fixture.Site, f.Root, source.Token));
        Assert.True(cancel ? failure is OperationCanceledException : failure is HttpRequestException);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData("manifest")]
    [InlineData("state")]
    [InlineData("report")]
    public async Task PreviousFolderIsReportedAndCachedWhileComparisonCanContinue(string source)
    {
        using var f = new Fixture();
        var workspace = new Workspace(Fixture.Site, f.Root);
        await f.LocalAsync("Old/one.bin", [1, 2, 3]);
        string evidence;
        switch (source)
        {
            case "manifest":
                evidence = Path.Combine(workspace.DataRoot, "installed-manifest.json");
                var file = Fixture.Remote("Old/one.bin", [1, 2, 3]);
                await JsonFiles.WriteAsync(evidence, new Dictionary<string, InstalledRecord>
                { [file.RelativePath] = new(file.RelativePath, "sha", file.QuickXorHash, file.ETag, DateTimeOffset.UtcNow, file) });
                break;
            case "state":
                string generation = Guid.NewGuid().ToString("N");
                string directory = Path.Combine(workspace.DataRoot, "remote-state", "drive");
                await JsonFiles.WriteAsync(Path.Combine(directory, "cursor.json"), new { Generation = generation });
                evidence = Path.Combine(directory, "snapshots", generation + ".json");
                await JsonFiles.WriteAsync(evidence, new { Site = Fixture.Site, Library = "LIST", Folder = "Old", Generation = generation });
                break;
            default:
                evidence = Path.Combine(workspace.DataRoot, "runs", "20261215", "scan.json");
                await JsonFiles.WriteAsync(evidence, new { SiteUrl = Fixture.Site, Libraries = new[] { Fixture.Library with { LocalFolder = "Old" } } });
                break;
        }
        var remote = new FakeRemote();
        remote.Add(Fixture.Remote("Docs/one.bin", [1, 2, 3]), [1, 2, 3]);
        var service = new DiffService(remote);
        var connection = await service.ConnectWithWarningsAsync(Fixture.Site, f.Root, default);
        var warning = Assert.Single(connection.Warnings);
        Assert.Equal(("list", "Docs", "Old"), (warning.LibraryId, warning.CurrentFolder, Assert.Single(warning.PreviousFolders)));
        Assert.True(File.Exists(Path.Combine(workspace.DataRoot, "library-mapping-warnings.json")));
        File.Delete(evidence);

        var check = await service.CheckAsync(Fixture.Site, f.Root, null, default, ["list"]);
        Assert.Equal("Old", Assert.Single(Assert.Single(check.MappingWarnings).PreviousFolders));
        Assert.Single(DiffService.SyncAll(check.Scan.Entries).Items);
        Assert.Equal(0, remote.Downloads);
        Assert.True(File.Exists(Path.Combine(f.Root, "Old", "one.bin")));

        string mapping = Path.Combine(workspace.DataRoot, "library-mappings.json");
        await JsonFiles.WriteAsync(mapping, new Dictionary<string, string> { ["list"] = "Old" });
        var corrected = await service.ConnectWithWarningsAsync(Fixture.Site, f.Root, default);
        Assert.Equal("Old", Assert.Single(corrected.Libraries).LocalFolder);
        Assert.Empty(corrected.Warnings);
    }
}
