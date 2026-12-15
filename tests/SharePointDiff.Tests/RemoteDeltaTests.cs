using System.Net;
using System.Text;
using System.Text.Json;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

public sealed class RemoteDeltaTests
{
    private sealed class Tokens : ITokenProvider
    {
        public string Account { get; set; } = "account-a";
        public string CacheIdentity => Account;
        public Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false) => Task.FromResult("test-only");
    }
    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, JsonElement> Items = [];
        public readonly Dictionary<string, string> Revisions = [];
        private readonly Dictionary<string, (long Version, JsonElement Item)> driveChanges = [];
        private readonly Dictionary<string, (long Version, JsonElement Item)> listChanges = [];
        public readonly List<string> Requests = [];
        public long Version;
        public bool ExtraColumn, MissingColumn, MissingMetadata, ExpireOnce, AlwaysExpire, BadParentOnce, EmptyPageOnce, MaliciousLink, ListUnavailable, WrongCount;
        public Func<Uri, string>? MetadataNextLink;
        public const string MetadataCursor = "?%24skiptoken=Paged%3dTRUE%26p_ID%3d1";
        public Server()
        {
            Items["root"] = JsonSerializer.SerializeToElement(new { id = "root", root = new { }, folder = new { } });
            Items["file"] = File("file", "one.bin", "root", "1"); Revisions["1"] = "A";
        }
        public int MetadataCalls => Requests.Count(r => r.Contains("/_api/", StringComparison.Ordinal) && r.Contains("/items?", StringComparison.Ordinal));
        public int FullDriveCalls => Requests.Count(r => r.Contains("/drives/drive/root/delta?", StringComparison.Ordinal) && !r.Contains("cursor=", StringComparison.Ordinal) && !r.Contains("page=", StringComparison.Ordinal));
        private static JsonElement File(string id, string name, string parent, string listId) => JsonSerializer.SerializeToElement(new
        {
            id,
            name,
            size = 3,
            file = new { hashes = new { quickXorHash = Fixture.Remote("x", [1, 2, 3]).QuickXorHash } },
            parentReference = new { id = parent },
            sharepointIds = new { listItemId = listId },
            eTag = "content-etag",
            createdDateTime = "2025-01-01T00:00:00Z",
            lastModifiedDateTime = "2026-01-01T00:00:00Z",
            webUrl = Fixture.Site + "/" + name
        });
        public void MetadataOnly(string revision) { Version++; Revisions["1"] = revision; listChanges["1"] = (Version, JsonSerializer.SerializeToElement(new { id = "1", eTag = "list-" + Version })); }
        public void AddSecondFile()
        {
            Items["file2"] = File("file2", "two.bin", "root", "2");
            Revisions["2"] = "B";
        }
        public void PutFileInFolder()
        {
            Version++;
            Items["folder"] = JsonSerializer.SerializeToElement(new { id = "folder", name = "Folder", folder = new { }, parentReference = new { id = "root" } });
            Items["file"] = File("file", "one.bin", "folder", "1");
            Revisions["2"] = "folder";
            driveChanges["folder"] = (Version, Items["folder"]); driveChanges["file"] = (Version, Items["file"]);
            listChanges["2"] = (Version, JsonSerializer.SerializeToElement(new { id = "2", eTag = "folder-etag" }));
        }
        public void RenameFolder()
        {
            Version++;
            Items["folder"] = JsonSerializer.SerializeToElement(new { id = "folder", name = "Renamed", folder = new { }, parentReference = new { id = "root" } });
            driveChanges["folder"] = (Version, Items["folder"]);
        }
        public void DeleteFile()
        {
            Version++; Items.Remove("file"); Revisions.Remove("1");
            driveChanges["file"] = (Version, JsonSerializer.SerializeToElement(new { id = "file", deleted = new { } }));
            listChanges["1"] = (Version, JsonSerializer.SerializeToElement(new { id = "1", deleted = new { } }));
        }
        private object Row(string id)
        {
            var row = new Dictionary<string, object?> { ["Id"] = int.Parse(id), ["Revision"] = Revisions[id], ["FieldValuesAsText"] = new { Revision = Revisions[id] } };
            if (ExtraColumn && !MissingColumn) row["Code"] = 42;
            return row;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method); Assert.Equal("test-only", request.Headers.Authorization!.Parameter);
            var uri = request.RequestUri!; string path = uri.AbsolutePath; string query = Uri.UnescapeDataString(uri.Query);
            Requests.Add(uri.ToString());
            HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
            if (path.Contains("/sites/contoso.sharepoint.com:", StringComparison.Ordinal)) return Task.FromResult(Json(new { id = "site" }));
            if (path.EndsWith("/fields", StringComparison.Ordinal))
            {
                object Column(string name) => new { Id = name, InternalName = name, EntityPropertyName = name, Title = name, TypeAsString = "Text", Hidden = false, ReadOnlyField = false, FromBaseType = false };
                return Task.FromResult(Json(new { value = ExtraColumn ? new[] { Column("Revision"), Column("Code") } : new[] { Column("Revision") } }));
            }
            if (path.Contains("/delta", StringComparison.Ordinal))
            {
                bool drive = path.Contains("/drives/", StringComparison.Ordinal);
                if (!drive && ListUnavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("unsupported") });
                long since = query.Contains("cursor=", StringComparison.Ordinal) ? long.Parse(query[(query.IndexOf("cursor=", StringComparison.Ordinal) + 7)..].Split('&')[0]) : -1;
                if (drive && since >= 0 && (ExpireOnce || AlwaysExpire)) { ExpireOnce = false; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Gone) { Content = new StringContent("expired") }); }
                var endpoint = "https://graph.microsoft.com" + path;
                if (drive && EmptyPageOnce && !query.Contains("page=", StringComparison.Ordinal))
                { EmptyPageOnce = false; return Task.FromResult(Json(new Dictionary<string, object> { ["value"] = Array.Empty<object>(), ["@odata.nextLink"] = endpoint + "?page=1" })); }
                JsonElement[] values = since < 0
                    ? drive ? Items.Values.ToArray() : Revisions.Keys.Select(id => JsonSerializer.SerializeToElement(new { id, eTag = "list-0" })).ToArray()
                    : (drive ? driveChanges : listChanges).Values.Where(x => x.Version > since).Select(x => x.Item).ToArray();
                if (drive && BadParentOnce && since >= 0)
                {
                    BadParentOnce = false;
                    values = [File("file", "one.bin", "missing-parent", "1")];
                }
                return Task.FromResult(Json(new Dictionary<string, object> { ["value"] = values, ["@odata.deltaLink"] = MaliciousLink ? "https://evil.example/delta" : endpoint + "?cursor=" + Version }));
            }
            if (path.EndsWith("/items", StringComparison.Ordinal))
            {
                IEnumerable<string> ids = Revisions.Keys;
                if (query.Contains("$filter=", StringComparison.Ordinal))
                    ids = query[(query.IndexOf("$filter=", StringComparison.Ordinal) + 8)..].Split(" or ").Select(x => x.Replace("Id eq ", "", StringComparison.Ordinal));
                var rows = MissingMetadata ? [] : ids.Where(Revisions.ContainsKey).Order().Select(Row).ToArray();
                if (MetadataNextLink != null)
                {
                    if (query.Contains("$skiptoken=", StringComparison.Ordinal))
                    {
                        Assert.Equal(MetadataCursor, uri.Query);
                        return Task.FromResult(Json(new { value = rows.Skip(1).ToArray() }));
                    }
                    return Task.FromResult(Json(new Dictionary<string, object>
                    {
                        ["value"] = rows.Take(1).ToArray(),
                        ["odata.nextLink"] = MetadataNextLink(uri)
                    }));
                }
                return Task.FromResult(Json(new { value = rows }));
            }
            if (path.Contains("/lists(guid'", StringComparison.Ordinal) && path.EndsWith("')", StringComparison.Ordinal))
                return Task.FromResult(Json(new { ItemCount = Items.Count - 1 + (WrongCount ? 1 : 0) }));
            throw new InvalidOperationException("Unexpected test URL: " + uri);
        }
    }
    private static SharePointReader Reader(Tokens tokens, Server server) => new(tokens, new HttpClient(server, false), new HttpClient());
    private static Task<RemoteInventory> Scan(SharePointReader reader, Workspace workspace, bool all = false) =>
        reader.GetInventoryAsync(Fixture.Site, [Fixture.Library], null, default, new InventoryReadOptions(workspace.DataRoot, all));
    private sealed class InlineProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledMultiLibraryCompareRepairsAggregateAndReadsOnlyUncommittedChanges(bool cancelBetweenLibraries)
    {
        using var f = new Fixture();
        using var server = new Server();
        using var reader = Reader(new(), server);
        await f.LocalAsync("Docs/one.bin", [1, 2, 3]);
        var service = new DiffService(reader);
        var libraries = new[] { Fixture.Library, Fixture.Library with { Id = "other", DriveId = "drive-other", LocalFolder = "Other" } };
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json");
        await service.ScanAsync(Fixture.Site, f.Root, libraries, null, default, report: false);
        byte[] before = await File.ReadAllBytesAsync(path);
        server.MetadataOnly("B");
        using var source = new CancellationTokenSource();
        var progress = new InlineProgress(p =>
        {
            if (cancelBetweenLibraries && p is { Code: "ReadLibrary", Completed: 1 })
            {
                source.Cancel();
                source.Token.ThrowIfCancellationRequested();
            }
            if (!cancelBetweenLibraries && p.Code == "Hashing") source.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ScanAsync(Fixture.Site, f.Root, libraries, progress, source.Token, report: false));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));

        int metadata = server.MetadataCalls;
        await service.ScanAsync(Fixture.Site, f.Root, libraries, null, default, report: false);
        var snapshot = JsonFiles.Read<RemoteInventory>(path)!;
        Assert.Equal(2, snapshot.Files.Count);
        Assert.All(snapshot.Files, file => Assert.Equal("B", file.Metadata.Fields.GetProperty("Revision").GetString()));
        Assert.NotNull(snapshot.SnapshotFingerprint);
        Assert.Equal(metadata + (cancelBetweenLibraries ? 1 : 0), server.MetadataCalls);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("legacy")]
    [InlineData("invalid header")]
    public async Task AggregateIsRebuiltFromDeltaWhenPublishedFingerprintIsUnavailable(string condition)
    {
        using var f = new Fixture();
        using var server = new Server();
        using var reader = Reader(new(), server);
        var service = new DiffService(reader);
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json");
        Task Compare() => service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        await Compare();
        var inventory = JsonFiles.Read<RemoteInventory>(path)!;
        switch (condition)
        {
            case "missing": File.Delete(path); break;
            case "legacy": await JsonFiles.WriteAsync(path, inventory with { SnapshotFingerprint = null }); break;
            default: await File.WriteAllTextAsync(path, "{\"SnapshotFingerprint\":{}"); break;
        }
        int full = server.FullDriveCalls, metadata = server.MetadataCalls;
        await Compare();
        Assert.Equal(inventory.SnapshotFingerprint, JsonFiles.Read<RemoteInventory>(path)!.SnapshotFingerprint);
        Assert.Equal(full, server.FullDriveCalls);
        Assert.Equal(metadata, server.MetadataCalls);
    }

    [Fact]
    public async Task SuccessfulUnchangedDeltaReplacesTheIssueBearingAggregateWithoutFingerprint()
    {
        using var f = new Fixture();
        using var server = new Server();
        using var reader = Reader(new(), server);
        var service = new DiffService(reader);
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json");
        Task<ScanResult> Compare() => service.ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        await Compare();
        string? initial = JsonFiles.Read<RemoteInventory>(path)!.SnapshotFingerprint;
        server.WrongCount = true;
        Assert.Contains((await Compare()).Issues, i => i.Code == "CountChanged");
        var partial = JsonFiles.Read<RemoteInventory>(path)!;
        Assert.Null(partial.SnapshotFingerprint);
        Assert.Contains(partial.Issues, i => i.Code == "CountChanged");
        server.WrongCount = false;
        Assert.True((await Compare()).RemoteReads!.Single().Incremental);
        var repaired = JsonFiles.Read<RemoteInventory>(path)!;
        Assert.Empty(repaired.Issues);
        Assert.Equal(initial, repaired.SnapshotFingerprint);
    }

    [Fact]
    public async Task AggregateTracksSelectionAccountFullReadAndLegacyFallback()
    {
        using var f = new Fixture();
        using var server = new Server();
        var tokens = new Tokens();
        using var reader = Reader(tokens, server);
        var service = new DiffService(reader);
        var other = Fixture.Library with { Id = "other", DriveId = "drive-other", LocalFolder = "Other" };
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json");
        Task<ScanResult> Compare(LibraryInfo[] libraries, bool full = false) =>
            service.ScanAsync(Fixture.Site, f.Root, libraries, null, default, report: false, options: new(ReadAllRemote: full));
        RemoteInventory Published() => JsonFiles.Read<RemoteInventory>(path)!;
        await Compare([Fixture.Library, other]);
        Assert.Equal(2, Published().Files.Count);
        DateTime marker = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, marker);
        int metadata = server.MetadataCalls;
        var unchanged = await Compare([other, Fixture.Library]);
        Assert.Equal(marker, File.GetLastWriteTimeUtc(path));
        Assert.Equal(metadata, server.MetadataCalls);
        Assert.False(unchanged.Statistics!.Counters.ContainsKey("Remote.SnapshotWrites"));
        Assert.Equal(256, unchanged.Statistics!.Counters["Remote.SnapshotHeaderBytes"]);
        await Compare([Fixture.Library]);
        Assert.Equal("list", Assert.Single(Published().Files).LibraryId);
        var previous = Published().SnapshotFingerprint;
        tokens.Account = "account-b";
        Assert.False((await Compare([Fixture.Library])).RemoteReads!.Single().Incremental);
        Assert.NotEqual(previous, Published().SnapshotFingerprint);
        previous = Published().SnapshotFingerprint;
        Assert.False((await Compare([Fixture.Library], full: true)).RemoteReads!.Single().Incremental);
        Assert.NotEqual(previous, Published().SnapshotFingerprint);
        server.ListUnavailable = true;
        await Compare([Fixture.Library], full: true);
        Assert.Null(Published().SnapshotFingerprint);
        Assert.Empty(Published().Issues);
        server.MetadataOnly("C");
        await Compare([Fixture.Library]);
        Assert.Equal("C", Assert.Single(Published().Files).Metadata.Fields.GetProperty("Revision").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharePointRestMetadataPagingAcceptsEscapedQuotesAndKeepsCursor(bool relative)
    {
        using var f = new Fixture();
        var workspace = new Workspace(Fixture.Site, f.Root);
        using var server = new Server();
        server.AddSecondFile();
        server.MetadataNextLink = uri => (relative ? "" : uri.GetLeftPart(UriPartial.Authority)) +
            uri.AbsolutePath.Replace("'", "%27", StringComparison.Ordinal) + Server.MetadataCursor;
        using var reader = Reader(new(), server);

        var inventory = await Scan(reader, workspace);

        Assert.Empty(inventory.Issues);
        Assert.Equal(["A", "B"], inventory.Files.OrderBy(file => file.Name)
            .Select(file => file.Metadata.Fields.GetProperty("Revision").GetString()!).ToArray());
        Assert.All(inventory.Files, file => Assert.True(file.Metadata.Complete));
        Assert.Equal(2, server.MetadataCalls);
        Assert.Single(inventory.Reads!);
    }

    [Theory]
    [InlineData("https://other.sharepoint.com", "same HTTPS origin")]
    [InlineData("http://contoso.sharepoint.com", "same HTTPS origin")]
    [InlineData("https://contoso.sharepoint.com:444", "same HTTPS origin")]
    [InlineData("https://user@contoso.sharepoint.com", "user information")]
    [InlineData("/sites/other/_api/web/lists(guid%27list%27)/items", "different API path")]
    [InlineData("/sites/review/_api/web/lists(guid%27another-list%27)/items", "different API path")]
    [InlineData("/sites/review/_api/web/lists(guid%27list%27)%2Fitems", "different API path")]
    [InlineData("/sites/review/_api/web/lists(guid%2527list%2527)/items", "different API path")]
    [InlineData("repeat", "repeated")]
    public async Task InvalidMetadataContinuationStopsBeforeSendingAuthenticatedRequest(string link, string reason)
    {
        using var f = new Fixture();
        var workspace = new Workspace(Fixture.Site, f.Root);
        using var server = new Server();
        server.AddSecondFile();
        server.MetadataNextLink = uri => link switch
        {
            "repeat" => uri.AbsoluteUri,
            _ when link.EndsWith("/items", StringComparison.Ordinal) || link.EndsWith("%2Fitems", StringComparison.Ordinal)
                => link + "?$skiptoken=private-cursor",
            _ => link + uri.AbsolutePath + "?$skiptoken=private-cursor"
        };
        using var reader = Reader(new(), server);

        var inventory = await Scan(reader, workspace);

        var issue = Assert.Single(inventory.Issues);
        Assert.Equal("InvalidPagingLink", issue.Code);
        Assert.Equal(Fixture.Library.Title, issue.Path);
        Assert.Contains("lists(guid'list')/items", issue.Detail);
        Assert.Contains(reason, issue.Detail);
        Assert.DoesNotContain("private-cursor", issue.Detail);
        Assert.Equal(1, server.MetadataCalls);
        Assert.DoesNotContain(server.Requests, r => r.Contains("private-cursor", StringComparison.Ordinal));
        Assert.Empty(inventory.Files);
        Assert.Empty(inventory.Folders);
    }

    [Fact]
    public async Task UnchangedDeltaAcrossReaderInstancesDoesNotFetchMetadataOrRewriteLargeSnapshot()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); var tokens = new Tokens(); using var server = new Server();
        using (var reader = Reader(tokens, server)) Assert.Empty((await Scan(reader, workspace)).Issues);
        string snapshot = Directory.GetFiles(Path.Combine(workspace.DataRoot, "remote-state"), "*.json", SearchOption.AllDirectories).Single(p => p.Contains("snapshots"));
        byte[] bytes = await File.ReadAllBytesAsync(snapshot); var stamp = File.GetLastWriteTimeUtc(snapshot); int metadata = server.MetadataCalls;
        using (var reader = Reader(tokens, server))
        {
            var second = await Scan(reader, workspace);
            Assert.Empty(second.Issues); Assert.False(second.SnapshotChanged); Assert.True(second.Reads!.Single().Incremental);
        }
        Assert.Equal(metadata, server.MetadataCalls); Assert.Equal(stamp, File.GetLastWriteTimeUtc(snapshot)); Assert.Equal(bytes, await File.ReadAllBytesAsync(snapshot));
    }
    [Fact]
    public async Task RegularScanRepairsAggregateAfterRepeatedWriteFailuresAndRestart()
    {
        using var f = new Fixture();
        using var server = new Server();
        var tokens = new Tokens();
        string path = Path.Combine(new Workspace(Fixture.Site, f.Root).DataRoot, "remote-snapshot.json");
        async Task<ScanResult> Compare()
        {
            using var reader = Reader(tokens, server);
            return await new DiffService(reader).ScanAsync(Fixture.Site, f.Root, [Fixture.Library], null, default, report: false);
        }
        string RevisionOnDisk() => JsonFiles.Read<RemoteInventory>(path)!.Files.Single().Metadata.Fields.GetProperty("Revision").GetString()!;

        await Compare();
        Assert.Equal("A", RevisionOnDisk());
        server.MetadataOnly("B");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            for (int attempt = 0; attempt < 2; attempt++)
                Assert.True(await Record.ExceptionAsync(Compare) is IOException or UnauthorizedAccessException,
                    $"Attempt {attempt + 1} should fail to publish the locked snapshot.");
            Assert.Equal("A", RevisionOnDisk());
        }
        int metadata = server.MetadataCalls, full = server.FullDriveCalls;
        var repaired = await Compare();
        Assert.Empty(repaired.Issues);
        Assert.True(repaired.RemoteReads!.Single().Incremental);
        Assert.Equal("B", RevisionOnDisk());
        Assert.Equal(metadata, server.MetadataCalls);
        Assert.Equal(full, server.FullDriveCalls);
    }

    [Fact]
    public async Task ListDeltaFindsMetadataOnlyEditsEvenWhenDriveDoesNotChange()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server(); using var reader = Reader(new(), server);
        Assert.Equal("A", (await Scan(reader, workspace)).Files.Single().Metadata.Fields.GetProperty("Revision").GetString());
        int before = server.MetadataCalls; server.MetadataOnly("B");
        var changed = await Scan(reader, workspace);
        Assert.Empty(changed.Issues); Assert.Equal(before + 1, server.MetadataCalls);
        Assert.Equal("B", changed.Files.Single().Metadata.Fields.GetProperty("Revision").GetString());
        Assert.Contains(server.Requests, r => Uri.UnescapeDataString(r).Contains("$filter=Id eq 1", StringComparison.Ordinal));
    }
    [Fact]
    public async Task FolderRenameRebuildsDescendantPathsWithoutDescendantsInDriveDelta()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server(); using var reader = Reader(new(), server);
        server.PutFileInFolder(); Assert.Empty((await Scan(reader, workspace)).Issues);
        server.RenameFolder(); var changed = await Scan(reader, workspace);
        Assert.Empty(changed.Issues); Assert.Equal("Docs/Renamed/one.bin", changed.Files.Single().RelativePath);
        server.DeleteFile(); var deleted = await Scan(reader, workspace);
        Assert.Empty(deleted.Issues); Assert.Empty(deleted.Files); Assert.Contains("Docs/Renamed", deleted.Folders);
    }
    [Fact]
    public async Task ExpiredTokenAndMissingParentEachFallBackToOnlyOneFullRead()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server(); using var reader = Reader(new(), server);
        await Scan(reader, workspace); int full = server.FullDriveCalls;
        server.ExpireOnce = true; Assert.Empty((await Scan(reader, workspace)).Issues); Assert.Equal(full + 1, server.FullDriveCalls);
        full = server.FullDriveCalls; server.BadParentOnce = true;
        Assert.Empty((await Scan(reader, workspace)).Issues); Assert.Equal(full + 1, server.FullDriveCalls);
        full = server.FullDriveCalls; server.AlwaysExpire = true;
        Assert.NotEmpty((await Scan(reader, workspace)).Issues); Assert.Equal(full + 1, server.FullDriveCalls);
    }
    [Fact]
    public async Task SchemaChangesRefreshAllMetadataAndMissingValuesNeverPromoteState()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server(); using var reader = Reader(new(), server);
        await Scan(reader, workspace);
        string cursor = Directory.GetFiles(Path.Combine(workspace.DataRoot, "remote-state"), "cursor.json", SearchOption.AllDirectories).Single();
        byte[] before = await File.ReadAllBytesAsync(cursor);
        server.ExtraColumn = true; server.MissingColumn = true;
        var incomplete = await Scan(reader, workspace);
        Assert.Contains(incomplete.Issues, i => i.Code == "MetadataIncomplete"); Assert.Equal(before, await File.ReadAllBytesAsync(cursor));
        server.MissingColumn = false;
        var complete = await Scan(reader, workspace); Assert.Empty(complete.Issues);
        Assert.Equal(42, complete.Files.Single().Metadata.Fields.GetProperty("Code").GetInt32());
    }
    [Fact]
    public async Task ChangedAccountAndExplicitFullReadDoNotReuseCursors()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); var tokens = new Tokens(); using var server = new Server(); using var reader = Reader(tokens, server);
        await Scan(reader, workspace); int full = server.FullDriveCalls;
        tokens.Account = "account-b"; Assert.False((await Scan(reader, workspace)).Reads!.Single().Incremental); Assert.Equal(full + 1, server.FullDriveCalls);
        Assert.False((await Scan(reader, workspace, all: true)).Reads!.Single().Incremental); Assert.Equal(full + 2, server.FullDriveCalls);
    }
    [Fact]
    public async Task MissingMetadataRowsDoNotReuseOldValuesOrAdvanceCursor()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server(); using var reader = Reader(new(), server);
        await Scan(reader, workspace);
        string cursor = Directory.GetFiles(Path.Combine(workspace.DataRoot, "remote-state"), "cursor.json", SearchOption.AllDirectories).Single();
        byte[] before = await File.ReadAllBytesAsync(cursor);
        server.MetadataOnly("B"); server.MissingMetadata = true;
        var missing = await Scan(reader, workspace);
        Assert.Contains(missing.Issues, i => i.Code == "MetadataIncomplete"); Assert.False(missing.Files.Single().Metadata.Complete);
        Assert.Equal(before, await File.ReadAllBytesAsync(cursor));
        server.MissingMetadata = false;
        Assert.Equal("B", (await Scan(reader, workspace)).Files.Single().Metadata.Fields.GetProperty("Revision").GetString());
    }
    [Fact]
    public async Task UnavailableListDeltaIsNotProbedWithAnExtraFullReadOnEveryScan()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server { ListUnavailable = true }; using var reader = Reader(new(), server);
        Assert.Empty((await Scan(reader, workspace)).Issues);
        int before = server.FullDriveCalls;
        Assert.Empty((await Scan(reader, workspace)).Issues);
        Assert.Equal(before + 1, server.FullDriveCalls);
        server.ListUnavailable = false;
        Assert.Empty((await Scan(reader, workspace, all: true)).Issues);
        Assert.True((await Scan(reader, workspace)).Reads!.Single().Incremental);
    }
    [Fact]
    public async Task EmptyPageIsFollowedAndUntrustedDeltaUrlIsNeverRequested()
    {
        using var f = new Fixture(); var workspace = new Workspace(Fixture.Site, f.Root); using var server = new Server { EmptyPageOnce = true }; using var reader = Reader(new(), server);
        Assert.Empty((await Scan(reader, workspace)).Issues); Assert.Contains(server.Requests, r => r.Contains("page=1", StringComparison.Ordinal));
        server.MaliciousLink = true;
        var bad = await Scan(reader, workspace);
        Assert.Contains(bad.Issues, i => i.Code == "InvalidDeltaLink"); Assert.DoesNotContain(server.Requests, r => r.Contains("evil", StringComparison.Ordinal));
    }
}
