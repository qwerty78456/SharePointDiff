using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensibility;
using Microsoft.Identity.Client.Extensions.Msal;
using SharePointDiff.Core;
using Xunit;

namespace SharePointDiff.Tests;

/// <summary>All offline: MSAL's HTTP goes to a recorder, and caches are seeded with synthetic, unsigned test tokens.</summary>
public sealed class AuthenticationTests
{
    private const string Graph = "https://graph.microsoft.com";
    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage>? respond = null) : HttpMessageHandler, IMsalHttpClientFactory
    {
        public List<string> Requests { get; } = [];
        public HttpClient GetHttpClient() => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(respond?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"unexpected_test_request\"}") });
        }
        public int TokenRequests { get { lock (Requests) return Requests.Count(r => r.EndsWith("/oauth2/v2.0/token")); } }
    }
    private sealed class Temp : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(Environment.GetEnvironmentVariable("SPDIFF_TEST_ROOT") ?? System.IO.Path.GetTempPath(), "auth-" + Guid.NewGuid().ToString("N"));
        public Temp() => Directory.CreateDirectory(Path);
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
    }
    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Jwt(object payload) => B64("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." + B64(JsonSerializer.Serialize(payload)) + ".";
    private static ConnectionProfile Profile() => new("test", Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
    /// <summary>A minimal MSAL v3 cache: one account per user id, its id token and refresh token, and a Graph access token.</summary>
    private static byte[] Cache(ConnectionProfile p, string scp = "Sites.Read.All", bool expired = false, int users = 1)
    {
        const string env = "login.windows.net"; /* the name MSAL itself writes: with another one its own entries come on top */ string tid = p.TenantId, client = p.ClientId;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), expires = expired ? now - 600 : now + 3600;
        var accounts = new Dictionary<string, object>(); var ids = new Dictionary<string, object>(); var ats = new Dictionary<string, object>(); var rts = new Dictionary<string, object>();
        for (int i = 0; i < users; i++)
        {
            string uid = Guid.NewGuid().ToString(), hai = uid + "." + tid, user = $"user{i}@contoso.test";
            accounts[$"{hai}-{env}-{tid}"] = new { home_account_id = hai, environment = env, realm = tid, local_account_id = uid, username = user, authority_type = "MSSTS", name = "Test", client_info = B64(JsonSerializer.Serialize(new { uid, utid = tid })) };
            ids[$"{hai}-{env}-idtoken-{client}-{tid}-"] = new { home_account_id = hai, environment = env, credential_type = "IdToken", client_id = client, realm = tid,
                secret = Jwt(new { aud = client, iss = $"https://login.microsoftonline.com/{tid}/v2.0", iat = now, nbf = now, exp = now + 3600, name = "Test", oid = uid, preferred_username = user, sub = uid, tid, ver = "2.0" }) };
            ats[$"{hai}-{env}-accesstoken-{client}-{tid}-{Graph}/.default"] = new { home_account_id = hai, environment = env, credential_type = "AccessToken", client_id = client, realm = tid,
                target = Graph + "/.default", secret = Jwt(new { aud = Graph, tid, scp }), cached_at = now.ToString(), expires_on = expires.ToString(), extended_expires_on = expires.ToString(), token_type = "Bearer" };
            rts[$"{hai}-{env}-refreshtoken-{client}--"] = new { home_account_id = hai, environment = env, credential_type = "RefreshToken", client_id = client, secret = "TEST-ONLY-REFRESH-" + i };
        }
        return JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["Account"] = accounts, ["IdToken"] = ids, ["AccessToken"] = ats, ["RefreshToken"] = rts,
            ["AppMetadata"] = new Dictionary<string, object> { [$"appmetadata-{env}-{client}"] = new { environment = env, client_id = client } }
        });
    }
    private static async Task<MsalCacheHelper> HelperAsync(string dir, ConnectionProfile p) =>
        await MsalCacheHelper.CreateAsync(new StorageCreationPropertiesBuilder(BrowserAuthentication.CacheFileName(p), dir).Build());
    private static async Task SeedAsync(string dir, ConnectionProfile p, byte[] cache) => (await HelperAsync(dir, p)).SaveUnencryptedTokenCache(cache);

    [Fact]
    public async Task NonInteractiveEmptyCacheThrowsSignInRequiredWithoutHttp()
    {
        using var temp = new Temp(); var http = new Recorder();
        var auth = new BrowserAuthentication(Profile(), cacheDirectory: temp.Path, http: http);
        var ex = await Assert.ThrowsAsync<OperationException>(() => auth.Background.GetAsync(Graph, default));
        Assert.Equal("SignInRequired", ex.Code); Assert.Empty(http.Requests);
    }
    [Fact]
    public async Task TokenCacheFileIsDpapiEncryptedAndRoundTrips()
    {
        using var temp = new Temp(); var p = Profile(); byte[] payload = Cache(p);
        await SeedAsync(temp.Path, p, payload);
        byte[] raw = await File.ReadAllBytesAsync(Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p)));
        Assert.DoesNotContain("TEST-ONLY-REFRESH", Encoding.UTF8.GetString(raw)); Assert.DoesNotContain("RefreshToken", Encoding.UTF8.GetString(raw));
        Assert.Equal(payload, ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser));
    }
    [Fact]
    public void TokenCacheIsPerProfileInsideGivenDirectory()
    {
        using var temp = new Temp(); var a = Profile(); var b = Profile();
        var auth = new BrowserAuthentication(a, cacheDirectory: temp.Path);
        Assert.Equal(Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(a)), auth.CacheFilePath);
        Assert.NotEqual(BrowserAuthentication.CacheFileName(a), BrowserAuthentication.CacheFileName(b));
        Assert.Equal(BrowserAuthentication.CacheFileName(a), BrowserAuthentication.CacheFileName(a with { TenantId = a.TenantId.ToUpperInvariant(), ClientId = a.ClientId.ToUpperInvariant() }));
        Assert.Null(new BrowserAuthentication(a).CacheFilePath);
    }
    [Fact]
    public async Task SeededValidAccessTokenIsSilentAndVisibleToSecondInstance()
    {
        using var temp = new Temp(); var p = Profile(); await SeedAsync(temp.Path, p, Cache(p));
        var http = new Recorder();
        string token = await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http).Background.GetAsync(Graph, default);
        Assert.True(TokenScopes.IsReadOnly(token)); Assert.Equal(0, http.TokenRequests);
        var second = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http);
        Assert.Equal(token, await second.Background.GetAsync(Graph, default)); Assert.Equal("user0@contoso.test", second.AccountName);
        Assert.False(second.PersistenceBlocked); Assert.True(File.Exists(second.CacheFilePath));
    }
    [Fact]
    public async Task InvalidGrantMapsToSignInRequiredAndTransportFailureToAuthNetworkFailed()
    {
        using var temp = new Temp(); var p = Profile(); await SeedAsync(temp.Path, p, Cache(p, expired: true));
        var revoked = new Recorder(req => req.RequestUri!.AbsolutePath.EndsWith("/oauth2/v2.0/token")
            ? new(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS700082: test refresh token expired\",\"error_codes\":[700082]}", Encoding.UTF8, "application/json") }
            : null!);
        var ex = await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: revoked).Background.GetAsync(Graph, default));
        Assert.Equal("SignInRequired", ex.Code); Assert.True(revoked.TokenRequests >= 1);
        // A fresh cache (MSAL drops a refresh token it was told is invalid), now with the network failing.
        var q = Profile(); await SeedAsync(temp.Path, q, Cache(q, expired: true));
        var offline = new Recorder(_ => throw new HttpRequestException("network unreachable (test)"));
        ex = await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(q, cacheDirectory: temp.Path, http: offline).Background.GetAsync(Graph, default));
        Assert.True(ex.Code == "AuthNetworkFailed", ex.Code + ": " + ex.InnerException); Assert.True(offline.TokenRequests >= 1);
    }
    [Fact]
    public async Task ForgetOnFreshInstanceRemovesPersistedRefreshTokenAndTwoAccountsNeedSignIn()
    {
        using var temp = new Temp(); var p = Profile(); await SeedAsync(temp.Path, p, Cache(p));
        var http = new Recorder();
        await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http).ForgetAsync(default);
        string remaining = Encoding.UTF8.GetString((await HelperAsync(temp.Path, p)).LoadUnencryptedTokenCache());
        Assert.DoesNotContain("TEST-ONLY-REFRESH", remaining);
        Assert.Equal("SignInRequired", (await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http).Background.GetAsync(Graph, default))).Code);
        var two = Profile(); await SeedAsync(temp.Path, two, Cache(two, users: 2));
        Assert.Equal("SignInRequired", (await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(two, cacheDirectory: temp.Path, http: http).Background.GetAsync(Graph, default))).Code);
        Assert.Equal(0, http.TokenRequests);
    }
    [Theory]
    [InlineData("AllSites.Read Sites.Read.All User.Read", true)]
    [InlineData("Sites.Read.All offline_access openid profile email", true)]
    [InlineData("AllSites.FullControl", false)]
    [InlineData("Sites.Read.All TermStore.ReadWrite.All", false)]
    [InlineData("Sites.ReadWrite.All", false)]
    [InlineData("AllSites.Write", false)]
    [InlineData("AllSites.Manage", false)]
    [InlineData("Sites.Selected", false)]
    [InlineData("Files.SelectedOperations.Selected", false)]
    public void IsReadOnlyOnlyForKnownReadOnlyScopes(string scp, bool expected) => Assert.Equal(expected, TokenScopes.IsReadOnly(Jwt(new { scp })));
    [Fact]
    public void PermissionReportNamesGrantedAndRejectedScopesWithoutKeepingTheToken()
    {
        string token = Jwt(new { scp = "profile AllSites.FullControl Sites.Read.All AllSites.FullControl" });
        var report = TokenScopes.Inspect(Graph, token);
        Assert.True(report.ScopesReadable); Assert.False(report.IsReadOnly);
        Assert.Equal(Graph, report.Resource);
        Assert.Equal(new[] { "AllSites.FullControl", "profile", "Sites.Read.All" }, report.GrantedScopes);
        Assert.Equal(new[] { "AllSites.FullControl" }, report.RejectedScopes);
        Assert.DoesNotContain(token, JsonSerializer.Serialize(report));
        Assert.DoesNotContain("AllSites.FullControl", TokenScopes.AllowedScopes);
    }
    [Fact]
    public void MissingScopeInformationIsReportedAsUnknownRatherThanAWritePermission()
    {
        foreach (string token in new[] { "opaque-token", Jwt(new { roles = "Sites.Read.All" }), Jwt(new { scp = "" }) })
        {
            var report = TokenScopes.Inspect(Graph, token);
            Assert.False(report.ScopesReadable); Assert.False(report.IsReadOnly);
            Assert.Empty(report.GrantedScopes); Assert.Empty(report.RejectedScopes);
        }
    }
    [Fact]
    public void UnreadableTokensAreNotReadOnly()
    {
        Assert.False(TokenScopes.IsReadOnly("opaque-token")); Assert.Null(TokenScopes.Scopes("opaque-token"));
        Assert.False(TokenScopes.IsReadOnly("a.%%%.c"));
        Assert.False(TokenScopes.IsReadOnly(Jwt(new { roles = "Sites.Read.All" })));
        Assert.False(TokenScopes.IsReadOnly(Jwt(new { scp = "" })));
    }
    [Theory]
    [InlineData("AllSites.FullControl TermStore.ReadWrite.All")]
    [InlineData("Sites.Selected")]
    public async Task TokenThatIsNotReadOnlyIsUsedButNeverKeptOnDisk(string scp)
    {
        using var temp = new Temp(); var p = Profile(); await SeedAsync(temp.Path, p, Cache(p, scp: scp));
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder());
        string token = await auth.Background.GetAsync(Graph, default);
        Assert.False(TokenScopes.IsReadOnly(token));
        Assert.True(auth.PersistenceBlocked); Assert.False(File.Exists(auth.CacheFilePath));
        var report = Assert.Single(auth.PermissionReports);
        Assert.Equal(Graph, report.Resource); Assert.NotEmpty(report.RejectedScopes);
        Assert.All(scp.Split(' '), scope => Assert.Contains(scope, report.GrantedScopes));
        Assert.Equal(token, await auth.Background.GetAsync(Graph, default)); // still usable from memory in this process
        Assert.False(File.Exists(auth.CacheFilePath));
        // A file that reappears while blocked (for example after a failed delete) is removed by the next token or by Forget.
        await File.WriteAllTextAsync(auth.CacheFilePath!, "left over");
        await auth.Background.GetAsync(Graph, default); Assert.False(File.Exists(auth.CacheFilePath));
        await File.WriteAllTextAsync(auth.CacheFilePath!, "left over");
        await auth.ForgetAsync(default); Assert.False(File.Exists(auth.CacheFilePath));
    }
    [Fact]
    public async Task SignInThatCannotCheckEveryResourceLeavesNothingOnDisk()
    {
        using var temp = new Temp(); var p = Profile(); await SeedAsync(temp.Path, p, Cache(p)); // Graph token only; SharePoint needs the refresh token
        var offline = new Recorder(_ => throw new HttpRequestException("network unreachable (test)"));
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: offline);
        var ex = await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, "https://contoso.sharepoint.com"], default));
        Assert.Equal("AuthNetworkFailed", ex.Code);
        Assert.False(File.Exists(auth.CacheFilePath), "a sign-in that saw only the Graph token must not keep the refresh token on disk");
        Assert.False(auth.PersistenceBlocked);
    }

    // ---- A saved sign-in and a failure that brings no new token ----------------------------------------------------------

    private const string SharePoint = "https://contoso.sharepoint.com";
    /// <summary>The token endpoint: a token with the given scopes for each request, which counts as expired at once, so the next run needs the network again.</summary>
    private static HttpResponseMessage Token(string tenant, string client, string uid, string scp, string refresh = "TEST-ONLY-REFRESH-NEW")
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                token_type = "Bearer", scope = scp, expires_in = 1, refresh_token = refresh, access_token = Jwt(new { tid = tenant, scp }),
                id_token = Jwt(new { aud = client, iss = $"https://login.microsoftonline.com/{tenant}/v2.0", iat = now, nbf = now, exp = now + 3600, name = "Test", oid = uid, preferred_username = "user0@contoso.test", sub = uid, tid = tenant, ver = "2.0" }),
                client_info = B64(JsonSerializer.Serialize(new { uid, utid = tenant }))
            }), Encoding.UTF8, "application/json")
        };
    }
    private static string Uid(byte[] cache) { using var json = JsonDocument.Parse(cache); return json.RootElement.GetProperty("Account").EnumerateObject().First().Value.GetProperty("local_account_id").GetString()!; }
    private static bool IsToken(HttpRequestMessage request) => request.RequestUri!.AbsolutePath.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal);
    /// <summary>A session that signed in for Graph and SharePoint and was seen read-only for both. Returns the account's id.</summary>
    private static async Task<string> VerifiedSessionAsync(string dir, ConnectionProfile p)
    {
        byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(dir, p, cache);
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var auth = new BrowserAuthentication(p, cacheDirectory: dir, http: http);
        await auth.SignInAsync([Graph, SharePoint], default, interactive: false);
        Assert.True(File.Exists(auth.CacheFilePath));
        return uid;
    }

    [Theory]
    [InlineData("offline", "AuthNetworkFailed")]
    [InlineData("503", "AuthNetworkFailed")]
    [InlineData("cancelled", "cancelled")]
    [InlineData("offline for SharePoint only", "AuthNetworkFailed")]
    public async Task VerifiedSessionSurvivesAFailureThatBringsNoToken(string failure, string code)
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        using var stop = new CancellationTokenSource(); int tokens = 0;
        var broken = new Recorder(r =>
        {
            if (failure == "503") return new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") };
            if (failure == "cancelled") { stop.Cancel(); throw new OperationCanceledException(stop.Token); }
            if (failure == "offline for SharePoint only" && IsToken(r) && tokens++ == 0) return Token(p.TenantId, p.ClientId, uid, "Sites.Read.All");
            throw new HttpRequestException("network unreachable (test)");
        });
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: broken);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => auth.SignInAsync([Graph, SharePoint], stop.Token, interactive: false));
        Assert.Equal(code, ex is OperationCanceledException ? "cancelled" : Assert.IsType<OperationException>(ex).Code);
        Assert.True(File.Exists(auth.CacheFilePath), "the saved sign-in was deleted");
        // The network is back: no sign-in is needed. (After a 503 MSAL itself refuses the same request for a minute in this process.)
        if (failure == "503") return;
        var works = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: works).SignInAsync([Graph, SharePoint], default, interactive: false);
    }

    /// <summary>Answers the sign-in page: the redirect with a code, or a failure (the user closed the page).</summary>
    private sealed class Page(Exception? closed = null) : ICustomWebUi
    {
        public int Opened { get; private set; }
        public Task<Uri> AcquireAuthorizationCodeAsync(Uri authorization, Uri redirect, CancellationToken ct)
        {
            Opened++; if (closed != null) throw closed;
            string state = authorization.Query.TrimStart('?').Split('&').First(x => x.StartsWith("state=", StringComparison.Ordinal));
            return Task.FromResult(new Uri(redirect + "?code=test&" + state));
        }
    }
    private static string Form(HttpRequestMessage r) => Uri.UnescapeDataString(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
    private static BrowserAuthentication With(ConnectionProfile p, string dir, Recorder http, Page page) =>
        new(p, cacheDirectory: dir, http: http) { Browser = b => b.WithCustomWebUi(page) };
    /// <summary>What the state file beside the cache file says; null without one.</summary>
    private static string? State(string? cacheFile) => BrowserAuthentication.ReadState(cacheFile + ".session")?.Kind;
    private static HttpResponseMessage InvalidGrant() => new(HttpStatusCode.BadRequest)
    { Content = new StringContent("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS50076: test\",\"suberror\":\"basic_action\",\"error_codes\":[50076]}", Encoding.UTF8, "application/json") };

    [Fact]
    public async Task ClosedSignInPageKeepsTheVerifiedSession()
    {
        using var temp = new Temp(); var p = Profile(); await VerifiedSessionAsync(temp.Path, p);
        var page = new Page(new OperationCanceledException()); // Microsoft asks for more, the user closes the page
        var auth = With(p, temp.Path, new Recorder(r => IsToken(r) ? InvalidGrant() : null!), page);
        await Assert.ThrowsAnyAsync<Exception>(() => auth.SignInAsync([Graph, SharePoint], default));
        Assert.Equal(1, page.Opened);
        Assert.True(File.Exists(auth.CacheFilePath), "the saved sign-in was deleted");
        Assert.Equal("verified", State(auth.CacheFilePath));
    }
    /// <summary>Fails closed: the page was completed, so the file holds a new session that nobody has checked for SharePoint.</summary>
    [Theory]
    [InlineData("offline")]
    [InlineData("AllSites.FullControl")]
    public async Task NewBrowserSessionThatIsNotReadOnlyForEveryResourceIsDeleted(string sharePoint)
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        bool browser = false;
        var http = new Recorder(r =>
        {
            if (!IsToken(r)) return null!;
            string form = Form(r);
            if (form.Contains("grant_type=authorization_code")) { browser = true; return Token(p.TenantId, p.ClientId, uid, "Sites.Read.All"); }
            if (!browser) return InvalidGrant();
            return sharePoint == "offline" ? throw new HttpRequestException("offline (test)") : Token(p.TenantId, p.ClientId, uid, sharePoint);
        });
        var auth = With(p, temp.Path, http, new Page());
        var ex = await Record.ExceptionAsync(() => auth.SignInAsync([Graph, SharePoint], default));
        Assert.Equal(sharePoint == "offline" ? "AuthNetworkFailed" : null, (ex as OperationException)?.Code);
        Assert.False(File.Exists(auth.CacheFilePath)); Assert.NotEqual("verified", State(auth.CacheFilePath));
    }
    /// <summary>The page opened for SharePoint only. The new session must also be asked for Graph; what the old session showed does not count.</summary>
    [Theory]
    [InlineData("Sites.Read.All", true)]
    [InlineData("Sites.ReadWrite.All", false)]
    public async Task BrowserSessionForTheSecondResourceIsCheckedForTheFirstToo(string graphAfter, bool kept)
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        bool browser = false;
        var http = new Recorder(r =>
        {
            if (!IsToken(r)) return null!;
            string form = Form(r);
            if (form.Contains("grant_type=authorization_code")) { browser = true; return Token(p.TenantId, p.ClientId, uid, "AllSites.Read"); }
            if (form.Contains(SharePoint) && !browser) return InvalidGrant();
            return Token(p.TenantId, p.ClientId, uid, browser ? graphAfter : "Sites.Read.All");
        });
        var page = new Page(); var auth = With(p, temp.Path, http, page);
        await auth.SignInAsync([Graph, SharePoint], default);
        Assert.Equal(1, page.Opened);
        Assert.Equal(kept, File.Exists(auth.CacheFilePath)); Assert.Equal(kept, State(auth.CacheFilePath) == "verified");
        Assert.Equal(!kept, auth.PersistenceBlocked);
    }
    [Fact]
    public async Task AnotherAccountOnTheSignInPageIsDeleted()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        var http = new Recorder(r => !IsToken(r) ? null! : Form(r).Contains("grant_type=authorization_code") ? Token(p.TenantId, p.ClientId, Guid.NewGuid().ToString(), "AllSites.Read") :
            Form(r).Contains(SharePoint) ? InvalidGrant() : Token(p.TenantId, p.ClientId, uid, "Sites.Read.All"));
        var auth = With(p, temp.Path, http, new Page());
        Assert.Equal("SignInAccountChanged", (await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, SharePoint], default))).Code);
        Assert.False(File.Exists(auth.CacheFilePath)); Assert.NotEqual("verified", State(auth.CacheFilePath));
    }
    /// <summary>The mark of one account does not vouch for the session of another, nor does a damaged mark.</summary>
    [Theory]
    [InlineData("another account")]
    [InlineData("damaged")]
    [InlineData("missing")]
    public async Task MarkThatDoesNotFitTheSessionDoesNotKeepIt(string mark)
    {
        using var temp = new Temp(); var p = Profile(); await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        if (mark == "another account") await SeedAsync(temp.Path, p, Cache(p, expired: true));
        else if (mark == "damaged") await File.WriteAllTextAsync(file + ".session", "yes"); else File.Delete(file + ".session");
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")));
        await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.False(File.Exists(file)); Assert.NotEqual("verified", State(file));
    }
    /// <summary>A session saved by an earlier version has no mark; the tray's own check gives it one.</summary>
    [Fact]
    public async Task BackgroundUseMarksASessionThatIsReadOnlyForBothAndForgetRemovesTheMark()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache);
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var tray = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http); string? file = tray.CacheFilePath;
        await tray.Background.GetAsync(Graph, default); Assert.NotEqual("verified", State(file));
        await tray.Background.GetAsync(SharePoint, default); Assert.Equal("verified", State(file));
        Assert.DoesNotContain(uid, await File.ReadAllTextAsync(file + ".session"));
        // The same registration, typed in another case in the command line, is the same session.
        var offline = new BrowserAuthentication(p with { TenantId = p.TenantId.ToUpperInvariant() }, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")));
        await Assert.ThrowsAsync<OperationException>(() => offline.SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.True(File.Exists(tray.CacheFilePath));
        await tray.ForgetAsync(default); Assert.NotEqual("verified", State(file));
    }
    // ---- Several processes, and one that is killed ----

    /// <summary>Valid for an hour and stored the way Microsoft answers, so that the next process finds it in the cache.</summary>
    private static HttpResponseMessage Lasting(string resource, HttpResponseMessage token)
    {
        string text = token.Content.ReadAsStringAsync().GetAwaiter().GetResult().Replace("\"expires_in\":1,", "\"expires_in\":3600,");
        text = System.Text.RegularExpressions.Regex.Replace(text, "\"scope\":\"[^\"]*\"", $"\"scope\":\"{resource}/.default\"");
        return new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
    /// <summary>A long-lived Graph token of a verified session, then a page completed for SharePoint only, as the reader opens it during a scan.</summary>
    /// <remarks>The page brings another refresh token: MSAL remembers a refusal per refresh token for two minutes, in the whole process.</remarks>
    private static async Task<(string File, string Uid)> UncheckedPageAsync(string dir, ConnectionProfile p)
    {
        byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(dir, p, cache); bool page = false;
        var http = new Recorder(r => !IsToken(r) ? null! : Form(r).Contains("grant_type=authorization_code") ? Lasting(SharePoint, Token(p.TenantId, p.ClientId, uid, "AllSites.Read", refresh: "TEST-ONLY-REFRESH-PAGE")) :
            Form(r).Contains(SharePoint) && page ? InvalidGrant() : Form(r).Contains(SharePoint) ? Token(p.TenantId, p.ClientId, uid, "AllSites.Read") :
            Lasting(Graph, Token(p.TenantId, p.ClientId, uid, "Sites.Read.All")));
        await With(p, dir, http, new Page()).SignInAsync([Graph, SharePoint], default, interactive: false);
        string file = Path.Combine(dir, BrowserAuthentication.CacheFileName(p)); Assert.Equal("verified", State(file));
        page = true;
        await With(p, dir, http, new Page()).GetAsync(SharePoint, default);
        return (file, uid);
    }
    /// <summary>The next process finds both tokens in the cache. The Graph one is older than the page and says nothing about the new session.</summary>
    [Fact]
    public async Task NextProcessDoesNotVouchForAPageThatWasNeverChecked()
    {
        using var temp = new Temp(); var p = Profile(); var (file, uid) = await UncheckedPageAsync(temp.Path, p);
        Assert.Equal("unchecked", State(file));
        var offline = new Recorder(_ => throw new HttpRequestException("offline (test)"));
        await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: offline).SignInAsync([Graph, SharePoint], default, interactive: false);
        Assert.Equal("unchecked", State(file)); // it works from the cache, and the attempt to check it had no network
        // An attempt that fails now deletes it: nobody has seen this session read-only for Graph.
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: offline);
        await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, "https://contoso-my.sharepoint.com"], default, interactive: false));
        Assert.False(File.Exists(file)); Assert.NotEqual("verified", State(file));
    }
    [Fact]
    public async Task TokensIssuedForTheNewSessionMarkItAgain()
    {
        using var temp = new Temp(); var p = Profile(); var (file, uid) = await UncheckedPageAsync(temp.Path, p);
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var next = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http);
        await next.Background.GetAsync(SharePoint, default, refresh: true); Assert.Equal("unchecked", State(file));
        await next.Background.GetAsync(Graph, default, refresh: true); Assert.Equal("verified", State(file));
        await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")))
            .SignInAsync([Graph, "https://contoso-my.sharepoint.com"], default, interactive: false));
        Assert.True(File.Exists(file));
    }
    /// <summary>Another process checks the old session while the page is open. That must not vouch for the session the page brings.</summary>
    [Fact]
    public async Task CheckByAnotherProcessWhileThePageIsOpenDoesNotCount()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p); bool browser = false, page = false;
        var other = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var http = new Recorder(r =>
        {
            if (!IsToken(r)) return null!;
            if (Form(r).Contains("grant_type=authorization_code"))
            {
                browser = page = true; // the answer of the page is on its way: a complete check by the command line falls in between
                new BrowserAuthentication(p, cacheDirectory: temp.Path, http: other).SignInAsync([Graph, "https://contoso-my.sharepoint.com"], default, interactive: false).GetAwaiter().GetResult();
                return Token(p.TenantId, p.ClientId, uid, "AllSites.Read");
            }
            if (browser) throw new HttpRequestException("offline (test)");
            return Form(r).Contains(SharePoint) ? InvalidGrant() : Token(p.TenantId, p.ClientId, uid, "Sites.Read.All");
        });
        var auth = With(p, temp.Path, http, new Page());
        await auth.SignInAsync([Graph, SharePoint], default); // works in this process
        Assert.True(page); Assert.True(other.TokenRequests >= 2);
        Assert.False(File.Exists(auth.CacheFilePath)); Assert.NotEqual("verified", State(auth.CacheFilePath));
    }
    /// <summary>The command line refreshes its tokens while the page of the window is open, and the page is then closed without signing in.</summary>
    [Fact]
    public async Task RefreshByAnotherProcessWhileThePageIsOpenKeepsTheSession()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p)); byte[] before = await File.ReadAllBytesAsync(file);
        var page = new Closing(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!))
            .Background.GetAsync("https://contoso-my.sharepoint.com", default).GetAwaiter().GetResult()); // MSAL remembers the refusal for the other two
        var window = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(r => IsToken(r) ? InvalidGrant() : null!)) { Browser = b => b.WithCustomWebUi(page) };
        await Assert.ThrowsAnyAsync<Exception>(() => window.SignInAsync([Graph, SharePoint], default));
        Assert.NotEqual(before, await File.ReadAllBytesAsync(file)); // the other process did write
        Assert.Equal("verified", State(file));
    }
    private sealed class Closing(Action whileOpen) : ICustomWebUi
    {
        public Task<Uri> AcquireAuthorizationCodeAsync(Uri authorization, Uri redirect, CancellationToken ct) { whileOpen(); throw new OperationCanceledException(); }
    }
    /// <summary>The state cannot be written, so nobody could be told that the session is a new one: it is not stored.</summary>
    [Fact]
    public async Task PageWhoseSessionCannotBeAnnouncedStoresNothing()
    {
        using var temp = new Temp(); var p = Profile(); string uid = Guid.NewGuid().ToString();
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        Directory.CreateDirectory(file + ".session"); // nothing can be written over a folder
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var ex = await Assert.ThrowsAsync<OperationException>(() => With(p, temp.Path, http, new Page()).SignInAsync([Graph, SharePoint], default));
        Assert.Equal("TokenCacheUnavailable", ex.Code);
        // MSAL may still write the cache as it was: without any session.
        string stored = File.Exists(file) ? Encoding.UTF8.GetString((await HelperAsync(temp.Path, p)).LoadUnencryptedTokenCache()) : "";
        Assert.DoesNotContain("TEST-ONLY-REFRESH", stored); Assert.DoesNotContain(uid, stored);
        // The lock that all processes share was released: the next sign-in does not wait for it.
        Directory.Delete(file + ".session");
        await With(p, temp.Path, http, new Page()).SignInAsync([Graph, SharePoint], default).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("verified", State(file));
    }
    /// <summary>Another program holds the cache file, so MSAL reads no account at all. Nothing was learned about the session.</summary>
    [Fact]
    public async Task CacheThatCannotBeReadIsNotTakenForAnUncheckedSession()
    {
        using var temp = new Temp(); var p = Profile(); await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p)), parked = file + ".parked";
        File.Move(file, parked); // what MSAL makes of a file it cannot open: no accounts
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder());
        Assert.Equal("SignInRequired", (await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, SharePoint], default, interactive: false))).Code);
        File.Move(parked, file);
        Assert.Equal("verified", State(file));
        await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")))
            .SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.True(File.Exists(file));
    }
    [Fact]
    public async Task StateThatCannotBeReadForAMomentKeepsTheSession()
    {
        using var temp = new Temp(); var p = Profile(); await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")));
        using (new FileStream(file + ".session", FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.True(File.Exists(file)); Assert.Equal("verified", State(file));
    }
    /// <summary>The window has marked the session long ago. After a page of the command line it checks the new session and says so on disk.</summary>
    [Fact]
    public async Task LongRunningWindowVerifiesTheSessionOfAnotherProcess()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache);
        var online = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var window = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: online);
        await window.SignInAsync([Graph, SharePoint], default, interactive: false);
        var page = new Recorder(r => !IsToken(r) ? null! : Form(r).Contains("grant_type=authorization_code") ? Token(p.TenantId, p.ClientId, uid, "AllSites.Read") : InvalidGrant());
        await With(p, temp.Path, page, new Page()).GetAsync("https://contoso-admin.sharepoint.com", default); Assert.Equal("unchecked", State(window.CacheFilePath));
        await window.SignInAsync([Graph, SharePoint], default, interactive: false);
        Assert.Equal("verified", State(window.CacheFilePath));
    }
    /// <summary>A second sign-in of the same instance, cancelled while it waits, must not make the first one skip its clean-up.</summary>
    [Fact]
    public async Task CancelledSecondSignInDoesNotSpareTheUncheckedSessionOfTheFirst()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p); bool browser = false;
        BrowserAuthentication? auth = null; using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var http = new Recorder(r =>
        {
            if (!IsToken(r)) return null!;
            if (Form(r).Contains("grant_type=authorization_code")) { browser = true; return Token(p.TenantId, p.ClientId, uid, "Sites.Read.All"); }
            if (!browser) return InvalidGrant();
            Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth!.SignInAsync([Graph, SharePoint], cancelled.Token)).GetAwaiter().GetResult();
            throw new HttpRequestException("offline (test)");
        });
        auth = With(p, temp.Path, http, new Page());
        await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, SharePoint], default));
        Assert.False(File.Exists(auth.CacheFilePath));
    }
    /// <summary>A deleted session can come back from the memory of a process that still has it. It must come back as unchecked.</summary>
    [Fact]
    public async Task SessionWrittenBackAfterADeletionIsNotKnownAsVerified()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache); bool offline = false;
        var window = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(r => offline ? throw new HttpRequestException("offline (test)") :
            IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!));
        await window.SignInAsync([Graph, SharePoint], default, interactive: false);
        var rejected = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "AllSites.FullControl") : null!);
        await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: rejected).Background.GetAsync(SharePoint, default);
        Assert.False(File.Exists(window.CacheFilePath));
        await window.Background.GetAsync(Graph, default); // a refresh writes the whole cache again
        Assert.NotEqual("verified", State(window.CacheFilePath));
        offline = true;
        await Assert.ThrowsAsync<OperationException>(() => window.SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.False(File.Exists(window.CacheFilePath));
    }
    /// <summary>A page that is closed puts back what was known before it, and that was "unchecked".</summary>
    [Fact]
    public async Task ClosingASecondPageDoesNotVouchForTheFirst()
    {
        using var temp = new Temp(); var p = Profile(); var (file, _) = await UncheckedPageAsync(temp.Path, p);
        var refused = new Recorder(r => IsToken(r) ? InvalidGrant() : null!);
        await Assert.ThrowsAnyAsync<Exception>(() => With(p, temp.Path, refused, new Page(new OperationCanceledException())).GetAsync("https://contoso-admin.sharepoint.com", default));
        Assert.Equal("unchecked", State(file));
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")));
        await Assert.ThrowsAsync<OperationException>(() => auth.SignInAsync([Graph, "https://contoso-my.sharepoint.com"], default, interactive: false));
        Assert.False(File.Exists(file));
    }
    /// <summary>The window has seen both services earlier; the command line has replaced the session since.</summary>
    [Fact]
    public async Task LongRunningWindowDoesNotKeepAnUncheckedSessionOfAnotherProcess()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache); bool offline = false;
        var window = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(r => offline ? throw new HttpRequestException("offline (test)") :
            IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!));
        await window.SignInAsync([Graph, SharePoint], default, interactive: false); Assert.Equal("verified", State(window.CacheFilePath));
        var page = new Recorder(r => !IsToken(r) ? null! : Form(r).Contains("grant_type=authorization_code") ? Token(p.TenantId, p.ClientId, uid, "AllSites.Read") : InvalidGrant());
        await With(p, temp.Path, page, new Page()).GetAsync("https://contoso-admin.sharepoint.com", default); Assert.Equal("unchecked", State(window.CacheFilePath));
        offline = true;
        await Assert.ThrowsAsync<OperationException>(() => window.SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.False(File.Exists(window.CacheFilePath));
    }
    /// <summary>In the same process too, a Graph token from before the page says nothing about what the new session may do.</summary>
    [Fact]
    public async Task GraphIsAskedAgainAfterAPageInTheSameProcess()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache); bool page = false, refuse = false;
        var http = new Recorder(r =>
        {
            if (!IsToken(r)) return null!;
            string form = Form(r);
            if (form.Contains("grant_type=authorization_code")) { page = true; return Lasting(SharePoint, Token(p.TenantId, p.ClientId, uid, "AllSites.Read", refresh: "TEST-ONLY-REFRESH-PAGE")); }
            if (form.Contains(SharePoint)) return refuse ? InvalidGrant() : Token(p.TenantId, p.ClientId, uid, "AllSites.Read");
            return Lasting(Graph, Token(p.TenantId, p.ClientId, uid, page ? "Sites.ReadWrite.All" : "Sites.Read.All"));
        });
        var auth = With(p, temp.Path, http, new Page());
        await auth.SignInAsync([Graph, SharePoint], default); refuse = true;
        await auth.GetAsync(SharePoint, default); Assert.True(page);
        await auth.SignInAsync([Graph, SharePoint], default);
        Assert.True(auth.PersistenceBlocked); Assert.False(File.Exists(auth.CacheFilePath)); Assert.NotEqual("verified", State(auth.CacheFilePath));
    }
    /// <summary>A session of an earlier version is marked at the first success, also when one of the two tokens still comes from the cache.</summary>
    [Fact]
    public async Task SessionOfAnEarlierVersionIsMarkedAtTheFirstSuccess()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache); // Graph still valid
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http);
        await auth.SignInAsync([Graph, SharePoint], default, interactive: false);
        Assert.Equal("verified", State(auth.CacheFilePath)); Assert.Equal(2, http.TokenRequests);
    }
    /// <summary>The rejected session cannot be deleted now, and perhaps the state cannot be changed either. It must not count as verified for the next process.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedSessionThatCannotBeDeletedIsNotVerified(bool stateHeldToo)
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.FullControl.All") : null!);
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (stateHeldToo ? File.OpenRead(file + ".session") : null)
            Assert.Equal("TokenCacheUnavailable", (await Assert.ThrowsAsync<OperationException>(() => auth.Background.GetAsync(Graph, default))).Code);
        Assert.True(File.Exists(file)); Assert.Equal("unchecked", State(file));
        // The next process, without a network, removes it.
        await Assert.ThrowsAsync<OperationException>(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: new Recorder(_ => throw new HttpRequestException("offline (test)")))
            .SignInAsync([Graph, SharePoint], default, interactive: false));
        Assert.False(File.Exists(file));
        // A new sign-in that is checked completely counts again.
        var good = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        await With(p, temp.Path, good, new Page()).SignInAsync([Graph, SharePoint], default);
        Assert.Equal("verified", State(file)); Assert.False(File.Exists(file + ".session.retired"));
    }
    /// <summary>Someone deletes the state file. What a long-running process saw before that was seen for another session.</summary>
    [Fact]
    public async Task DeletedStateFileDoesNotLetEarlierTokensCountForALaterSession()
    {
        using var temp = new Temp(); var p = Profile(); byte[] cache = Cache(p, expired: true); string uid = Uid(cache); await SeedAsync(temp.Path, p, cache);
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var window = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http); string file = window.CacheFilePath!;
        await window.SignInAsync([Graph, SharePoint], default, interactive: false); Assert.Equal("verified", State(file));
        await window.Background.GetAsync(Graph, default); // it has seen the state
        File.Delete(file + ".session");
        await window.Background.GetAsync(Graph, default, refresh: true);
        Assert.Null(State(file)); // Graph alone, seen again, is not enough
        await window.Background.GetAsync(SharePoint, default, refresh: true);
        Assert.Equal("verified", State(file));
    }
    /// <summary>MSAL tests the storage with one fixed file. A program that holds it is no reason to throw the session away.</summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "TokenCacheUnavailable")]
    public async Task StorageSelfTestInUseNeverDeletesTheSession(bool released, string? code)
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        var held = new FileStream(file + ".test", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var release = released ? Task.Run(async () => { await Task.Delay(300); held.Dispose(); }) : Task.CompletedTask;
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
        var ex = await Record.ExceptionAsync(() => new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http).SignInAsync([Graph, SharePoint], default, interactive: false));
        await release; held.Dispose();
        Assert.Equal(code, (ex as OperationException)?.Code);
        Assert.True(File.Exists(file)); Assert.Equal("verified", State(file));
    }
    [Fact]
    public async Task ProcessesThatStartTogetherKeepTheSession()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        string file = Path.Combine(temp.Path, BrowserAuthentication.CacheFileName(p));
        for (int round = 0; round < 5; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
            {
                var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.Read.All") : null!);
                try { await new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http).SignInAsync([Graph, SharePoint], default, interactive: false); }
                catch (OperationException ex) when (ex.Code == "TokenCacheUnavailable") { } // allowed to fail, never to delete
            })));
            Assert.True(File.Exists(file), "lost in round " + round); Assert.Equal("verified", State(file));
        }
    }
    [Fact]
    public async Task RejectedTokenRemovesTheMarkOfAnEarlierVerifiedSession()
    {
        using var temp = new Temp(); var p = Profile(); string uid = await VerifiedSessionAsync(temp.Path, p);
        var http = new Recorder(r => IsToken(r) ? Token(p.TenantId, p.ClientId, uid, "Sites.FullControl.All") : null!);
        var auth = new BrowserAuthentication(p, cacheDirectory: temp.Path, http: http);
        await auth.Background.GetAsync(Graph, default);
        Assert.True(auth.PersistenceBlocked); Assert.False(File.Exists(auth.CacheFilePath)); Assert.NotEqual("verified", State(auth.CacheFilePath));
    }
}
