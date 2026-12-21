using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text;

namespace SharePointDiff.Core;

public sealed partial class SharePointReader : IRemoteReader, IDisposable
{
    private const string Graph = "https://graph.microsoft.com";
    private readonly ITokenProvider tokens;
    private readonly HttpClient api;
    private readonly HttpClient content;
    private readonly HttpClient contentRequest;
    private readonly ServiceCooldown cooldown = new();
    public TimeSpan RetryWaitBudget { get; set; } = TimeSpan.FromMinutes(15);
    // Shared by both transfer workers; one fetch per library even when they refresh concurrently on a cold reader.
    private readonly ConcurrentDictionary<string, Lazy<Task<JsonElement>>> columns = new();
    /// <summary>Clock for every timeout, stall timer and retry wait (tests use a fake one).</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>Limit for each attempt's response headers and for reading an API body (sign-in and Retry-After waits excluded);
    /// a timeout becomes RequestTimeout, never a cancellation.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(2);
    /// <summary>A download that receives no byte for this long is a stall: the connection is dropped and the download resumes.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Content attempts per DownloadAsync call (each resumes from the bytes already on disk).</summary>
    public int ResumeAttempts { get; init; } = 8;
    /// <summary>First wait between content attempts; doubles each time, capped at 60 s.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);
    public SharePointReader(ITokenProvider tokens) : this(tokens,
        HttpTransport.Client(true), HttpTransport.Client(false), HttpTransport.Client(false))
    { }
    public SharePointReader(ITokenProvider tokens, HttpClient api, HttpClient content, HttpClient? contentRequest = null)
    {
        this.tokens = tokens; this.api = api; this.content = content;
        this.contentRequest = contentRequest ?? api;
        this.contentRequest.Timeout = Timeout.InfiniteTimeSpan;
        api.Timeout = Timeout.InfiniteTimeSpan; content.Timeout = Timeout.InfiniteTimeSpan;
    }
    /// <summary>The caller's token plus a deadline on <see cref="Time"/>.</summary>
    private sealed class Deadline : IDisposable
    {
        private readonly CancellationTokenSource timer, linked;
        public Deadline(CancellationToken ct, TimeSpan after, TimeProvider time) { timer = new(after, time); linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token); }
        public CancellationToken Token => linked.Token;
        public void Dispose() { linked.Dispose(); timer.Dispose(); }
    }
    private async Task<HttpResponseMessage> SendAsync(string url, string resource, CancellationToken ct, bool bytes = false)
    {
        bool refreshed = false, refreshNext = false; int busy = 0, transport = 0;
        while (true)
        {
            await cooldown.WaitAsync(new Uri(url), Time, RetryWaitBudget, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
            // Sign-in (possibly an interactive browser) runs on the caller's token: it has its own limits and is never a "request timeout".
            req.Headers.Authorization = new("Bearer", await tokens.GetAsync(resource, ct, refreshNext)); refreshNext = false;
            req.Headers.Accept.ParseAdd(resource == Graph ? "application/json" : "application/json;odata=nometadata");
            HttpResponseMessage response;
            using (var deadline = new Deadline(ct, RequestTimeout, Time))
            {
                try
                {
                    IoMetrics.Add(resource == Graph ? "Network.GraphRequests" : "Network.RestRequests");

                    if (bytes) req.Headers.AcceptEncoding.ParseAdd("identity");
                    response = await (bytes ? contentRequest : api).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("RequestTimeout", url, ex); }
                // A dropped connection (common on a throttled line) is retried a few times before it surfaces.
                catch (HttpRequestException) when (transport < 3 && !ct.IsCancellationRequested) { await Task.Delay(TimeSpan.FromSeconds(2 << transport++), Time, ct); continue; }
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed) { response.Dispose(); refreshed = refreshNext = true; continue; }
            int status = (int)response.StatusCode;
            if ((status == 429 || status >= 500) && busy < 5)
            {
                TimeSpan delay = response.Headers.RetryAfter?.Delta ??
                    (response.Headers.RetryAfter?.Date is { } date ? date - Time.GetUtcNow() : TimeSpan.FromSeconds(Math.Pow(2, busy + 1)));
                response.Dispose(); busy++;
                cooldown.Set(new Uri(url), Time.GetUtcNow() + (delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(100)));
                continue;
            }
            if (!response.IsSuccessStatusCode && status is not (301 or 302 or 303 or 307 or 308))
            {
                string body;
                using (var bodyDeadline = new Deadline(ct, RequestTimeout, Time))
                {
                    try
                    {
                        await using var bodyStream = new CountingReadStream(await response.Content.ReadAsStreamAsync(bodyDeadline.Token), "Network.ErrorDecodedBytes");
                        using var bodyReader = new StreamReader(bodyStream, Encoding.UTF8);
                        char[] prefix = new char[8000]; int length = await bodyReader.ReadBlockAsync(prefix.AsMemory(), bodyDeadline.Token);
                        body = new string(prefix, 0, length);
                    }
                    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { response.Dispose(); throw new OperationException("RequestTimeout", new Uri(url).GetLeftPart(UriPartial.Path), ex); }
                }
                string requestId = response.Headers.TryGetValues("request-id", out var ids) ? string.Join(',', ids) : "—";
                response.Dispose();
                throw new OperationException(status == 403 ? "AccessDenied" : status == 404 ? "RemoteMissing" : status == 410 && new Uri(url).AbsolutePath.Contains("/delta", StringComparison.Ordinal) ? "DeltaExpired" : status is 429 or >= 500 ? "ServiceUnavailable" : "HttpError", new Uri(url).GetLeftPart(UriPartial.Path),
                    new HttpRequestException($"HTTP {status}; request-id: {requestId}; response: {body[..Math.Min(body.Length, 8000)]}"));
            }
            return response;
        }
    }
    private async Task<JsonElement> GetAsync(string url, CancellationToken ct)
    {
        var uri = new Uri(url);
        string resource = uri.Host.Equals("graph.microsoft.com", StringComparison.OrdinalIgnoreCase) ? Graph : uri.GetLeftPart(UriPartial.Authority);
        if (resource != Graph && !uri.Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase)) throw new OperationException("InvalidSite");
        using var response = await SendAsync(url, resource, ct);
        using var deadline = new Deadline(ct, RequestTimeout, Time);
        try
        {
            await using var stream = new CountingReadStream(await response.Content.ReadAsStreamAsync(deadline.Token), "Network.JsonDecodedBytes");
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: deadline.Token);
            return json.RootElement.Clone();
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("RequestTimeout", url, ex); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { throw new OperationException("InvalidResponse", uri.GetLeftPart(UriPartial.Path), ex); }
    }
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind != JsonValueKind.Null ? p.ToString() : null;
    private static bool Has(JsonElement e, string name) => e.TryGetProperty(name, out _);
    private async Task<List<JsonElement>> PagesAsync(string url, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        var expected = new Uri(url);
        var endpoint = expected.GetLeftPart(UriPartial.Path);
        bool sharePointRest = expected.Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? next = url;
        while (next != null)
        {
            OperationException InvalidPage(string reason) => new OperationException("InvalidPagingLink", endpoint,
                new InvalidDataException($"Page {seen.Count + 1}: {reason} Expected endpoint: {endpoint}"));
            if (string.IsNullOrWhiteSpace(next) || !Uri.TryCreate(expected, next, out var uri))
                throw InvalidPage("The next-page link is not a valid URL.");
            if (uri.Scheme != "https" || uri.Authority != expected.Authority)
                throw InvalidPage("The next-page link does not use the same HTTPS origin.");
            if (uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
                throw InvalidPage("The next-page link includes user information or a fragment.");
            if (!SamePagePath(expected, uri, sharePointRest))
                throw InvalidPage($"The next-page link uses a different API path ({uri.AbsolutePath}).");
            if (seen.Count >= 100000 || !seen.Add(uri.Query))
                throw InvalidPage("The next-page link repeated or exceeded the page limit.");
            // Validate the endpoint, then send the server's cursor without rebuilding its query.
            var page = await GetAsync(uri.AbsoluteUri, ct);
            if (page.ValueKind != JsonValueKind.Object || !page.TryGetProperty("value", out var values) || values.ValueKind != JsonValueKind.Array)
                throw new OperationException("IncompleteInventory", endpoint);
            items.AddRange(values.EnumerateArray().Select(x => x.Clone()));
            next = Text(page, "@odata.nextLink") ?? Text(page, "odata.nextLink");
        }
        return items;
    }

    private static bool SamePagePath(Uri expected, Uri actual, bool sharePointRest)
    {
        if (expected.AbsolutePath.Equals(actual.AbsolutePath, StringComparison.OrdinalIgnoreCase)) return true;
        if (!sharePointRest) return false;

        // SharePoint can percent-encode the quotes in a list selector on the next page.
        // Decode each segment once for comparison so an escaped slash cannot change the route.
        var left = expected.AbsolutePath.Split('/');
        var right = actual.AbsolutePath.Split('/');
        return left.Length == right.Length && left.Zip(right).All(pair => string.Equals(
            Uri.UnescapeDataString(pair.First), Uri.UnescapeDataString(pair.Second), StringComparison.OrdinalIgnoreCase));
    }
    public async Task<IReadOnlyList<LibraryInfo>> GetLibrariesAsync(string siteUrl, IReadOnlyDictionary<string, string> mappings, CancellationToken ct)
    {
        var uri = SafePaths.SiteUri(siteUrl);
        var site = await GetAsync($"{Graph}/v1.0/sites/{uri.Host}:{uri.AbsolutePath}", ct);
        string siteId = Text(site, "id") ?? throw new OperationException("InvalidSite");
        siteIds[siteUrl] = siteId;
        var lists = await PagesAsync($"{uri}/_api/web/lists?$select=Id,Title,Hidden,BaseTemplate,ItemCount,RootFolder/ServerRelativeUrl&$expand=RootFolder", ct);
        // Test/custom token providers without a stable account identity remain on the uncached conservative path.
        var drives = tokens.CacheIdentity == null ? [] : await PagesAsync($"{Graph}/v1.0/sites/{siteId}/drives?$select=id,sharepointIds", ct);
        var driveIds = drives.Where(d => d.TryGetProperty("sharepointIds", out var ids) && Text(ids, "listId") != null)
            .GroupBy(d => LibrarySelectionStore.Id(Text(d.GetProperty("sharepointIds"), "listId")!))
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => Text(g.First(), "id")!);
        var result = new List<LibraryInfo>();
        var used = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in lists.Where(x => !x.GetProperty("Hidden").GetBoolean() && x.GetProperty("BaseTemplate").GetInt32() == 101))
        {
            string title = Text(list, "Title") ?? throw new OperationException("IncompleteInventory", siteUrl);
            string id = Text(list, "Id") is { Length: > 0 } value ? value : throw new OperationException("IncompleteInventory", title);
            string normalizedId = LibrarySelectionStore.Id(id);
            if (!seen.Add(normalizedId)) throw new OperationException("IncompleteInventory", id);
            string driveId = driveIds.TryGetValue(normalizedId, out var mapped) ? mapped :
                Text(await GetAsync($"{Graph}/v1.0/sites/{siteId}/lists/{id}/drive?$select=id", ct), "id")!;
            string rootUrl = list.GetProperty("RootFolder").GetProperty("ServerRelativeUrl").GetString()!;
            string leaf = Uri.UnescapeDataString(rootUrl.TrimEnd('/').Split('/').Last());
            // Built-in display names vary with the account's language; keep the mirror mapping stable.
            string defaultFolder = leaf switch { "Shared Documents" => "Documents", "SiteAssets" => "Site Assets", "FormServerTemplates" => "Form Templates", "Style Library" => "Style Library", _ => title };
            string folder = mappings.TryGetValue(normalizedId, out var saved) || mappings.TryGetValue(id, out saved) ? saved : defaultFolder;
            LibraryMappingStore.Reserve(used, normalizedId, folder);
            result.Add(new(id, driveId, title, rootUrl, folder, list.GetProperty("ItemCount").GetInt32()));
        }
        return result;
    }
    private async Task<JsonElement> ColumnsAsync(string site, string library, CancellationToken ct)
    {
        string k = site + library;
        var entry = columns.GetOrAdd(k, _ => new(() => FetchColumnsAsync(site, library, ct)));
        var task = entry.Value;
        // A failed or cancelled fetch is forgotten so the next caller retries it.
        try { return await task; }
        finally { if (task.IsFaulted || task.IsCanceled) columns.TryRemove(new KeyValuePair<string, Lazy<Task<JsonElement>>>(k, entry)); }
    }
    private async Task<JsonElement> FetchColumnsAsync(string site, string library, CancellationToken ct) =>
        JsonSerializer.SerializeToElement((await PagesAsync($"{site}/_api/web/lists(guid'{library}')/fields?$select=Id,InternalName,Title,TypeAsString,Hidden,ReadOnlyField,FromBaseType,EntityPropertyName", ct))
            .OrderBy(c => Text(c, "Id") ?? Text(c, "InternalName"), StringComparer.Ordinal));
    private static string MetadataSelect(JsonElement schema)
    {
        var properties = schema.EnumerateArray().Where(c => !c.GetProperty("Hidden").GetBoolean() && !c.GetProperty("ReadOnlyField").GetBoolean() && !c.GetProperty("FromBaseType").GetBoolean())
            .Where(c => !(Text(c, "TypeAsString") ?? "").StartsWith("User") && !(Text(c, "TypeAsString") ?? "").StartsWith("Lookup"))
            .Select(c => Text(c, "EntityPropertyName") ?? Text(c, "InternalName")!).Distinct();
        return "*,FieldValuesAsText," + string.Join(',', properties);
    }
    private static MetadataSnapshot MakeMetadata(JsonElement item, JsonElement schema)
    {
        var fields = new Dictionary<string, JsonElement>();
        foreach (var p in item.EnumerateObject()) if (p.Name != "FieldValuesAsText" && !p.Name.StartsWith("odata.") && !p.Name.StartsWith('@')) fields[p.Name] = p.Value.Clone();
        // A real copy: Clone() of an element of a parsed page returns the same element, so every file would keep its whole REST page alive.
        JsonElement display = item.TryGetProperty("FieldValuesAsText", out var text) ? JsonSerializer.SerializeToElement(text) : JsonFiles.Empty;
        var rawFields = JsonSerializer.SerializeToElement(fields);
        var missing = new List<string>();
        foreach (var column in schema.EnumerateArray())
        {
            string n = Text(column, "InternalName")!;
            if (column.GetProperty("Hidden").GetBoolean() || column.GetProperty("ReadOnlyField").GetBoolean() || column.GetProperty("FromBaseType").GetBoolean()) continue;
            if (!MetadataFields.TryGet(rawFields, column, out _) && !MetadataFields.TryGet(display, column, out _)) missing.Add(n);
        }
        return new(rawFields, display, schema, missing.Count == 0, missing.Count == 0 ? null : string.Join(", ", missing));
    }
    private static RemoteFile ToFile(string site, string lib, string drive, string path, JsonElement item, MetadataSnapshot meta)
    {
        string? hash = null;
        if (item.TryGetProperty("file", out var f) && f.TryGetProperty("hashes", out var h)) hash = Text(h, "quickXorHash");
        string listItem = item.TryGetProperty("sharepointIds", out var ids) ? Text(ids, "listItemId") ?? "" : "";
        return new(site, lib, drive, Text(item, "id")!, listItem, path, Text(item, "name")!, item.GetProperty("size").GetInt64(), hash,
            Text(item, "eTag") ?? "", DateTimeOffset.Parse(Text(item, "createdDateTime")!), DateTimeOffset.Parse(Text(item, "lastModifiedDateTime")!),
            // A real copy: elements of a parsed page are not copied by Clone(), so every file would keep its whole Graph page alive.
            Text(item, "webUrl") ?? "", JsonSerializer.SerializeToElement(item), meta);
    }
    private const string Selection = "id,name,size,file,folder,parentReference,webUrl,lastModifiedDateTime,createdDateTime,deleted,root,eTag,sharepointIds,createdBy,lastModifiedBy";
    public async Task<RemoteInventory> GetInventoryAsync(string siteUrl, IReadOnlyList<LibraryInfo> libraries, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        columns.Clear();
        var files = new List<RemoteFile>(); var folders = new List<string>(); var issues = new List<OperationIssue>();
        int completed = 0;
        foreach (var lib in libraries)
        {
            ct.ThrowIfCancellationRequested(); progress?.Report(new("ReadLibrary", completed, libraries.Count, lib.Title));
            try
            {
                var schema = await ColumnsAsync(siteUrl, lib.Id, ct);
                var metadataRows = await PagesAsync($"{siteUrl}/_api/web/lists(guid'{lib.Id}')/items?$select={MetadataSelect(schema)}&$expand=FieldValuesAsText&$top=500", ct);
                var metadata = metadataRows.ToDictionary(x => Text(x, "Id") ?? Text(x, "ID")!, x => MakeMetadata(x, schema));
                var items = new Dictionary<string, JsonElement>();
                string? next = $"{Graph}/v1.0/drives/{lib.DriveId}/root/delta?$select={Selection}";
                bool complete = false;
                while (next != null)
                {
                    var page = await GetAsync(next, ct);
                    foreach (var item in page.GetProperty("value").EnumerateArray())
                    {
                        string id = Text(item, "id")!;
                        if (Has(item, "deleted")) items.Remove(id); else items[id] = item.Clone();
                    }
                    next = Text(page, "@odata.nextLink"); complete = Has(page, "@odata.deltaLink");
                }
                if (!complete) throw new OperationException("IncompleteInventory", lib.Title);
                var paths = new Dictionary<string, string>();
                string ItemPath(string id, HashSet<string>? seen = null)
                {
                    if (paths.TryGetValue(id, out var known)) return known;
                    seen ??= []; if (!seen.Add(id) || !items.TryGetValue(id, out var row)) throw new OperationException("IncompleteInventory", lib.Title);
                    if (Has(row, "root")) return paths[id] = "";
                    string parent = row.GetProperty("parentReference").GetProperty("id").GetString()!;
                    string prefix = ItemPath(parent, seen), name = Text(row, "name")!;
                    return paths[id] = prefix.Length == 0 ? name : prefix + "/" + name;
                }
                var libFiles = new List<RemoteFile>(); var libFolders = new List<string> { lib.LocalFolder };
                foreach (var pair in items)
                {
                    var item = pair.Value; if (Has(item, "root")) continue;
                    string path = lib.LocalFolder + "/" + ItemPath(pair.Key);
                    try { SafePaths.Parts(path); }
                    catch (OperationException ex) { issues.Add(new(ex.Code, path)); continue; }
                    if (Has(item, "folder")) { libFolders.Add(path); continue; }
                    if (!Has(item, "file")) { issues.Add(new("UnsupportedItem", path)); continue; }
                    string li = item.TryGetProperty("sharepointIds", out var sp) ? Text(sp, "listItemId") ?? "" : "";
                    var meta = metadata.TryGetValue(li, out var m) ? m : new MetadataSnapshot(JsonFiles.Empty, JsonFiles.Empty, schema, false, "Item metadata missing");
                    libFiles.Add(ToFile(siteUrl, lib.Id, lib.DriveId, path, item, meta));
                }
                if (libFiles.Count + libFolders.Count - 1 != lib.ItemCount) issues.Add(new("CountChanged", lib.Title));
                files.AddRange(libFiles); folders.AddRange(libFolders);
            }
            catch (OperationCanceledException) { throw; }
            // Sign-in failures abort the whole inventory so nothing is hashed for nothing; other failures stay library-level issues.
            catch (Exception ex) when (ex is OperationException or HttpRequestException or IOException or UnauthorizedAccessException &&
                ex is not OperationException { Code: "SignInRequired" or "TokenCacheUnavailable" or "AuthenticationFailed" or "AuthNetworkFailed" })
            { issues.Add(new(ex is OperationException op ? op.Code : "ReadLibraryFailed", lib.Title, ex.ToString())); }
            completed++;
        }
        return new(files, folders, issues);
    }
    public async Task PrepareApplyAsync(IReadOnlyList<RemoteFile> files, CancellationToken ct)
    {
        columns.Clear();
        foreach (var library in files.DistinctBy(f => (f.SiteUrl, f.LibraryId))) await ColumnsAsync(library.SiteUrl, library.LibraryId, ct);
    }
    public async Task<RemoteFile?> ReadFileAsync(string site, LibraryInfo library, string relativePath, CancellationToken ct)
    {
        var parts = SafePaths.Parts(relativePath);
        if (parts.Length < 2 || SafePaths.Key(parts[0]) != SafePaths.Key(library.LocalFolder))
            throw new OperationException("InvalidPath", relativePath);
        string drivePath = string.Join("/", parts.Skip(1).Select(Uri.EscapeDataString));
        JsonElement row;
        try { row = await GetAsync($"{Graph}/v1.0/drives/{Uri.EscapeDataString(library.DriveId)}/root:/{drivePath}?$select={Selection}", ct); }
        catch (OperationException ex) when (ex.Code == "RemoteMissing") { return null; }

        if (!Has(row, "file") || Text(row, "id") is not { Length: > 0 } ||
            SafePaths.Key(Text(row, "name") ?? "") != SafePaths.Key(parts[^1]))
            throw new OperationException("FileRecheckUnavailable", relativePath);

        parts[0] = library.LocalFolder;
        parts[^1] = Text(row, "name")!;
        var before = ReadFileState(site, library.Id, library.DriveId, string.Join("/", parts), row, new(default, default, default, false));
        return await ReadVerifiedMetadataAsync(before, ct);
    }

    private static RemoteFile ReadFileState(string site, string library, string drive, string path, JsonElement row, MetadataSnapshot metadata)
    {
        if (!row.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt64(out long bytes) || bytes < 0 ||
            !DateTimeOffset.TryParse(Text(row, "createdDateTime"), out _) ||
            !DateTimeOffset.TryParse(Text(row, "lastModifiedDateTime"), out _))
            throw new OperationException("InvalidResponse", path)
            {
                Diagnostic = new("ReadSource")
            };
        return ToFile(site, library, drive, path, row, metadata);
    }

    private static OperationException PathChanged(RemoteFile file, string? observed) => new("RemoteChanged", file.RelativePath)
    {
        Diagnostic = new("ReadSource", Changes: [new("Path", file.RelativePath, observed)])
    };

    public async Task<RemoteFile> ReadContentStateAsync(RemoteFile file, CancellationToken ct)
    {
        var row = await GetAsync($"{Graph}/v1.0/drives/{Uri.EscapeDataString(file.DriveId)}/items/{Uri.EscapeDataString(file.ItemId)}?$select={Selection}", ct);
        if (!Has(row, "file") || Has(row, "deleted"))
            throw new OperationException("RemoteChanged", file.RelativePath)
            {
                Diagnostic = new("ReadSource", Changes: [new("Availability", "Present", "RemoteMissing")])
            };
        if (!string.Equals(SafePaths.Key(Text(row, "name") ?? ""), SafePaths.Key(file.Name), StringComparison.Ordinal))
            throw PathChanged(file, Text(row, "name") is { } name ? file.RelativePath[..(file.RelativePath.LastIndexOf('/') + 1)] + name : null);
        if (row.TryGetProperty("parentReference", out var parent) && parent.TryGetProperty("path", out var pp) && pp.GetString() is { } raw)
        {
            int i = raw.IndexOf("root:", StringComparison.Ordinal);
            if (i >= 0)
            {
                string expected = file.RelativePath[(file.RelativePath.IndexOf('/') + 1)..];
                string actual = Uri.UnescapeDataString(raw[(i + 5)..]).Trim('/') + "/" + Text(row, "name");
                if (SafePaths.Key(actual.TrimStart('/')) != SafePaths.Key(expected)) throw PathChanged(file, file.RelativePath[..(file.RelativePath.IndexOf('/') + 1)] + actual.TrimStart('/'));
            }
        }
        else
        {
            var names = new List<string> { Text(row, "name")! }; var seen = new HashSet<string>();
            string? parentId = row.TryGetProperty("parentReference", out var reference) ? Text(reference, "id") : null;
            bool rootSeen = false;
            while (parentId != null && seen.Add(parentId) && seen.Count <= 256)
            {
                var ancestor = await GetAsync($"{Graph}/v1.0/drives/{Uri.EscapeDataString(file.DriveId)}/items/{Uri.EscapeDataString(parentId)}?$select=id,name,parentReference,root", ct);
                if (Has(ancestor, "root")) { rootSeen = true; break; }
                names.Add(Text(ancestor, "name") ?? throw PathChanged(file, null));
                parentId = ancestor.TryGetProperty("parentReference", out var nextParent) ? Text(nextParent, "id") : null;
            }
            names.Reverse();
            if (!rootSeen || SafePaths.Key(string.Join('/', names)) != SafePaths.Key(file.RelativePath[(file.RelativePath.IndexOf('/') + 1)..]))
                throw PathChanged(file, rootSeen ? file.RelativePath[..(file.RelativePath.IndexOf('/') + 1)] + string.Join('/', names) : null);
        }
        return ReadFileState(file.SiteUrl, file.LibraryId, file.DriveId, file.RelativePath, row, file.Metadata);
    }
    public async Task<RemoteFile> RefreshAsync(RemoteFile file, CancellationToken ct) =>
        await ReadVerifiedMetadataAsync(await ReadContentStateAsync(file, ct), ct);

    private async Task<RemoteFile> ReadVerifiedMetadataAsync(RemoteFile before, CancellationToken ct)
    {
        RemoteFileVersion.EnsureSame(before, before, "ReadMetadata");
        if (!uint.TryParse(before.ListItemId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out uint listItem))
            throw new OperationException("InvalidResponse", before.RelativePath);
        var schema = await ColumnsAsync(before.SiteUrl, before.LibraryId, ct);
        var meta = await GetAsync($"{before.SiteUrl}/_api/web/lists(guid'{before.LibraryId}')/items({listItem})?$select={MetadataSelect(schema)}&$expand=FieldValuesAsText", ct);
        var after = await ReadContentStateAsync(before, ct);
        RemoteFileVersion.EnsureSame(before, after, "ReadMetadata");
        return after with { Metadata = MakeMetadata(meta, schema) with { ObservedAt = Time.GetUtcNow() } };
    }
    private static readonly string[] Resumable = ["DownloadStalled", "DownloadInterrupted", "RequestTimeout", "ServiceUnavailable", "AuthNetworkFailed"];
    /// <summary>Downloads into <paramref name="partialPath"/>, resuming with Range from the bytes already there. Stalls, dropped
    /// connections, expired download URLs, throttling and timeouts are retried within the call (each attempt asks for a fresh URL);
    /// the partial file and its state survive for a later session either way.</summary>
    public async Task<DownloadResult> DownloadAsync(RemoteFile file, string partialPath, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(partialPath)!);
        string statePath = partialPath + ".json";
        PartialState? state;
        try { state = JsonFiles.Read<PartialState>(statePath); }
        catch (JsonException) { state = null; IoMetrics.Add("Cache.InvalidPartialStates"); }
        // Same bytes: same size and, when both sides know it, the same content hash (a metadata-only edit changes the ETag, not the bytes).
        bool resume = state != null && state.Size == file.Size &&
            (state.QuickXorHash is { Length: > 0 } saved && file.QuickXorHash is { Length: > 0 } current ? saved == current : state.ETag == file.ETag);
        var received = new StrongBox<long>(); int stalls = 0;
        await using var writer = new DownloadWriter(partialPath);
        long initial = resume ? writer.Output.Length : 0;
        if (initial > file.Size) initial = 0;
        await writer.InitializeAsync(initial, ct);
        int attempt = 0;
        try
        {
            for (attempt = 1; ; attempt++)
            {
                long offset = writer.Output.Length;
                await JsonFiles.WriteAsync(statePath, new PartialState(file.ETag, file.Size, file.QuickXorHash, file.LibraryId), ct);
                try
                {
                    await DownloadOnceAsync(file, writer, offset, received, progress, ct);
                    await writer.Output.FlushAsync(ct); writer.Output.Flush(true);
                    return new(received.Value, attempt, stalls, writer.Hashes.Finish());
                }
                catch (OperationException ex) when (Resumable.Contains(ex.Code) && attempt < ResumeAttempts && !ct.IsCancellationRequested)
                {
                    if (ex.Code == "DownloadStalled") stalls++;
                    double wait = Math.Min(RetryDelay.TotalSeconds * Math.Pow(2, attempt - 1), 60);
                    await Task.Delay(TimeSpan.FromSeconds(wait), Time, ct);
                }
            }
        }
        catch (Exception ex)
        {
            if (ex is OperationException { Code: "DownloadStalled" }) stalls++;
            if (ex is OperationException op && op.Code is "DownloadSizeMismatch" or "InvalidDownload")
                File.Delete(statePath); // Keep the bytes for diagnostics, but never resume this invalid representation.
            ex.Data["NetworkBytes"] = received.Value; ex.Data["Attempts"] = attempt; ex.Data["Stalls"] = stalls;
            throw;
        }
    }
    private async Task DownloadOnceAsync(RemoteFile file, DownloadWriter writer, long offset, StrongBox<long> received, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        // Asked again on every attempt: pre-authenticated download URLs expire.
        using var redirect = await SendAsync($"{Graph}/v1.0/drives/{Uri.EscapeDataString(file.DriveId)}/items/{Uri.EscapeDataString(file.ItemId)}/content", Graph, ct, bytes: true);
        if (redirect.Headers.Location is { } location)
        {
            if (!location.IsAbsoluteUri || location.Scheme != "https") throw new OperationException("InvalidDownload", file.RelativePath);
            using var response = await SendContentAsync(location, offset, file, ct);
            await ReadDownloadResponseAsync(response, writer, offset, file, received, progress, ct);
        }
        else
        {
            // Direct responses to Graph's request cannot resume, since the Graph request did not carry Range.
            await ReadDownloadResponseAsync(redirect, writer, 0, file, received, progress, ct);
        }
    }

    private async Task ReadDownloadResponseAsync(HttpResponseMessage response, DownloadWriter writer, long offset,
        RemoteFile file, StrongBox<long> received, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        int status = (int)response.StatusCode;
        var headers = response.Content.Headers;
        var range = headers.ContentRange;
        var length = headers.ContentLength;
        var diagnostic = new TransferDiagnostic("DownloadHeaders", file.Size, HttpStatus: status,
            ResponseLength: length, RangeFrom: range?.From, RangeTo: range?.To, RangeTotal: range?.Length, Offset: offset, BytesRead: 0);
        OperationException Invalid() => new("InvalidDownload", file.RelativePath) { Diagnostic = diagnostic };
        OperationException SizeMismatch(long observed) => new("DownloadSizeMismatch", file.RelativePath)
        {
            Diagnostic = diagnostic with { ObservedBytes = observed }
        };

        if (status is 404 or 410) throw new OperationException("RemoteMissing", file.RelativePath);
        if (status is 401 or 403) throw new OperationException("DownloadInterrupted", file.RelativePath);
        if (status == 429 || status >= 500) throw new OperationException("ServiceUnavailable", file.RelativePath);
        if (status is 206 or 416 && range is { Unit: var unit, Length: long total } &&
            unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) && total != file.Size)
            throw SizeMismatch(total);
        if (status == 416 && offset > 0 && offset == file.Size &&
            (range is { From: null, To: null, Length: not null } && range.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)
             || range == null && !string.IsNullOrEmpty(file.QuickXorHash)))
            return; // The full prefix still has to pass size/hash verification.
        if (status is not (200 or 206) || headers.ContentEncoding.Any(x => !x.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            throw Invalid();

        long? responseBytes = null;
        if (status == 206)
        {
            if (range == null || !range.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) ||
                range.From != offset || range.To is not long end || end < offset || end >= file.Size)
                throw Invalid();
            responseBytes = end - offset + 1;
            if (length.HasValue && length != responseBytes) throw Invalid();
        }
        else
        {
            if (range != null) throw Invalid();
            if (length is long fullLength && fullLength != file.Size) throw SizeMismatch(fullLength);
            offset = 0;
            await writer.InitializeAsync(0, ct);
        }
        await CopyContentAsync(response, writer, offset, file, received, progress,
            diagnostic with { Stage = "DownloadBody", Offset = offset }, responseBytes, ct);
    }

    private async Task<HttpResponseMessage> SendContentAsync(Uri location, long offset, RemoteFile file, CancellationToken ct)
    {
        int redirects = 0;
        for (int attempt = 0; ; attempt++)
        {
            await cooldown.WaitAsync(location, Time, RetryWaitBudget, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, location) { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
            req.Headers.AcceptEncoding.ParseAdd("identity");
            if (offset > 0) req.Headers.Range = new RangeHeaderValue(offset, null);
            HttpResponseMessage response;
            using (var deadline = new Deadline(ct, RequestTimeout, Time))
            {
                try { IoMetrics.Add("Network.ContentRequests"); response = await content.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token); }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("RequestTimeout", file.RelativePath, ex); }
                catch (HttpRequestException ex) when (!ct.IsCancellationRequested) { throw new OperationException("DownloadInterrupted", file.RelativePath, ex); }
            }
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (++redirects > 5 || response.Headers.Location is not { } next) { response.Dispose(); throw new OperationException("InvalidDownload", file.RelativePath); }
                var redirected = new Uri(location, next);
                response.Dispose();
                if (redirected.Scheme != "https" || redirected.UserInfo.Length != 0 || redirected.Port != 443) throw new OperationException("InvalidDownload", file.RelativePath);
                location = redirected; continue;
            }
            if (((int)response.StatusCode == 429 || (int)response.StatusCode >= 500) && attempt < 5)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date is { } date ? date - Time.GetUtcNow() : TimeSpan.FromSeconds(Math.Pow(2, attempt + 1)));
                response.Dispose(); cooldown.Set(location, Time.GetUtcNow() + (wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(100))); continue;
            }
            return response;
        }
    }
    private async Task CopyContentAsync(HttpResponseMessage response, DownloadWriter writer, long offset, RemoteFile file,
        StrongBox<long> received, IProgress<OperationProgress>? progress, TransferDiagnostic diagnostic, long? responseBytes, CancellationToken ct)
    {
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        var output = writer.Output; output.Position = offset;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024); long written = 0; long last = Environment.TickCount64;
        try
        {
            while (true)
            {
                int n;
                // Only the network read is classified; a failure writing the local file propagates unchanged and is never retried.
                using (var idle = new Deadline(ct, StallTimeout, Time))
                {
                    long remaining = (responseBytes ?? (file.Size - offset)) - written;
                    int maxRead = (int)Math.Min(buffer.Length - 1, remaining) + 1; // read at most one byte past the expected end
                    try { n = await input.ReadAsync(buffer.AsMemory(0, maxRead), idle.Token); }
                    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("DownloadStalled", file.RelativePath, ex); }
                    catch (Exception ex) when (ex is IOException or HttpRequestException && !ct.IsCancellationRequested) { throw new OperationException("DownloadInterrupted", file.RelativePath, ex); }
                }
                if (n == 0) break;
                received.Value += n; IoMetrics.Add("Network.FilePayloadBytes", n);
                if (n > file.Size - offset - written)
                    throw new OperationException("DownloadSizeMismatch", file.RelativePath)
                    {
                        Diagnostic = diagnostic with { ObservedBytes = offset + written + n, BytesRead = written + n, ObservedIsMinimum = true }
                    };
                if (responseBytes is long expected && n > expected - written)
                    throw new OperationException("InvalidDownload", file.RelativePath)
                    {
                        Diagnostic = diagnostic with { ObservedBytes = offset + written + n, BytesRead = written + n, ObservedIsMinimum = true }
                    };
                await output.WriteAsync(buffer.AsMemory(0, n), ct); writer.Hashes.Append(buffer.AsSpan(0, n)); written += n;
                IoMetrics.Add("Content.WriteBytes", n);
                if (Environment.TickCount64 - last > 150) { progress?.Report(new("Downloading", Path: file.RelativePath, Bytes: offset + written, TotalBytes: file.Size)); last = Environment.TickCount64; }
            }
            if (output.Length != file.Size)
            {
                if (diagnostic.HttpStatus == 200 && diagnostic.ResponseLength == null)
                    throw new OperationException("DownloadSizeMismatch", file.RelativePath)
                    {
                        Diagnostic = diagnostic with { ObservedBytes = output.Length, BytesRead = written }
                    };
                throw new OperationException("DownloadInterrupted", file.RelativePath);
            }
            await output.FlushAsync(ct);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
    private sealed class DownloadWriter : IAsyncDisposable
    {
        public FileStream Output { get; }
        public HashAccumulator Hashes { get; private set; } = new();
        // 64 KB stays below the large-object heap; network reads arrive in small chunks, so some buffering is still useful.
        public DownloadWriter(string path) => Output = new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        public async Task InitializeAsync(long offset, CancellationToken ct)
        {
            Hashes.Dispose(); Hashes = new(); Output.SetLength(offset); Output.Position = 0;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
            try
            {
                long left = offset;
                while (left > 0)
                {
                    int n = await Output.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), ct);
                    if (n == 0) throw new OperationException("FileChanged", Output.Name);
                    Hashes.Append(buffer.AsSpan(0, n)); left -= n; IoMetrics.Add("Content.ReadBytes", n);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        public async ValueTask DisposeAsync() { Hashes.Dispose(); await Output.DisposeAsync(); }
    }
    public void Dispose() { api.Dispose(); content.Dispose(); if (!ReferenceEquals(contentRequest, api)) contentRequest.Dispose(); }
    private sealed record PartialState(string ETag, long Size, string? QuickXorHash = null, string? LibraryId = null);
}
