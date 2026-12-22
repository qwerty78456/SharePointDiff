using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace SharePointDiff.Core;

public interface ITokenProvider
{
    Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false);
    string? CacheIdentity => null;
}

/// <summary>Delegated sign-in through the system browser. With a cache directory the MSAL token cache is persisted,
/// DPAPI-encrypted for the current Windows user, unless a token turns out to carry write scopes.</summary>
public sealed class BrowserAuthentication : ITokenProvider
{
    private const string Graph = "https://graph.microsoft.com";
    private static readonly ConcurrentDictionary<string, BrowserAuthentication> Sessions = new();
    private readonly IPublicClientApplication app;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly bool selectAccount;
    private readonly string? cacheDirectory;
    private readonly string profileBinding;
    private MsalCacheHelper? cache;
    private bool cacheReady;
    private IAccount? account;
    // Resources whose current token was seen with read-only scopes in this process.
    private readonly HashSet<string> verified = new(StringComparer.OrdinalIgnoreCase);
    // A browser sign-in took place in this process: tokens cached before it say nothing about the new session.
    private bool newSession;
    // For the state on disk: resources whose token Microsoft issued for the session that is on disk now (freshFor), never one from the cache.
    private readonly HashSet<string> fresh = new(StringComparer.OrdinalIgnoreCase);
    private string? freshFor;
    // While a sign-in page of this instance is open: its id, and whether its session has been announced on disk.
    private string? pageId;
    private bool pageNoted, sawState;
    /// <summary>What one sign-in attempt did. Per call: the window and the tray share an instance.</summary>
    private sealed class Attempt { public bool AccountsRead, Page; public int Accounts; }
    /// <summary>Tests answer the browser page here.</summary>
    internal Func<AcquireTokenInteractiveParameterBuilder, AcquireTokenInteractiveParameterBuilder>? Browser { get; init; }
    private readonly ConcurrentDictionary<string, TokenPermissionReport> permissions = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Permission names only. Never contains access/refresh tokens, account identifiers or credentials.</summary>
    public IReadOnlyList<TokenPermissionReport> PermissionReports => permissions.Values.OrderBy(p => p.Resource, StringComparer.OrdinalIgnoreCase).ToArray();
    private static string ResourceKey(string resource) => resource.TrimEnd('/');
    public string? AccountName => account?.Username;
    public string? AccountIdentity => account?.HomeAccountId?.Identifier is not { } id ? null :
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(profileBinding + "|" + id)));
    public string? CacheIdentity => account?.HomeAccountId?.Identifier is not { } id ? null :
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(profileBinding + "|" + id + "|" +
            string.Join('|', PermissionReports.Select(p => p.Resource + ":" + string.Join(',', p.GrantedScopes))))));
    /// <summary>The encrypted cache file, or null when nothing is persisted.</summary>
    public string? CacheFilePath { get; }
    /// <summary>What is known about the session in the cache file, for every process of this version that uses it. A failed sign-in keeps the cache file
    /// only when this says "verified". It names the account by a hash and holds no token. It stays when the cache file is deleted.</summary>
    private string? StatePath => CacheFilePath == null ? null : CacheFilePath + ".session";
    /// <param name="Kind">verified: Microsoft issued read-only tokens for Graph and SharePoint for this session. unchecked: a sign-in page brought a
    /// session, or the cache file was deleted, and nobody has seen both since.</param>
    /// <param name="Id">New with every page and every deletion, so that what was seen for one session never counts for another.</param>
    internal sealed record SessionState(string Kind, string Id, string? Account = null);
    /// <summary>A token that is not provably read-only was seen: the cache file was removed and tokens stay in memory for this process.</summary>
    public bool PersistenceBlocked { get; private set; }
    /// <summary>Never opens a browser; a missing or expired sign-in becomes SignInRequired.</summary>
    public ITokenProvider Background { get; }
    /// <summary>May open the system browser; use only for requests that start from a user's click.</summary>
    public ITokenProvider Interactive => this;
    public BrowserAuthentication(ConnectionProfile profile, bool selectAccount = true, string? cacheDirectory = null, IMsalHttpClientFactory? http = null)
    {
        this.selectAccount = selectAccount;
        profileBinding = profile.TenantId + "|" + profile.ClientId;
        if (!Guid.TryParse(profile.ClientId, out _) || string.IsNullOrWhiteSpace(profile.TenantId) ||
            profile.TenantId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')))
            throw new OperationException("InvalidProfile");
        var builder = PublicClientApplicationBuilder.Create(profile.ClientId)
            .WithAuthority($"https://login.microsoftonline.com/{profile.TenantId}")
            .WithRedirectUri("http://localhost");
        if (http != null) builder = builder.WithHttpClientFactory(http);
        app = builder.Build();
        this.cacheDirectory = cacheDirectory;
        if (cacheDirectory != null) CacheFilePath = Path.Combine(cacheDirectory, CacheFileName(profile));
        Background = new NonInteractive(this);
    }
    public static string CacheFileName(ConnectionProfile profile) => "msal-" + JsonFiles.StableId((profile.TenantId + "|" + profile.ClientId).ToLowerInvariant()) + ".cache";
    /// <summary>One MSAL client per profile and cache folder per process, so the main window and the agent share accounts and tokens.</summary>
    public static BrowserAuthentication Shared(ConnectionProfile profile, string? cacheDirectory) =>
        Sessions.GetOrAdd($"{profile.TenantId}|{profile.ClientId}|{cacheDirectory}".ToLowerInvariant(), _ => new(profile, true, cacheDirectory));
    public Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false) => GetCoreAsync(resource, ct, refresh, true);
    /// <summary>User-initiated sign-in for each resource the reader will need. Fails closed: unless every resource's token was seen
    /// read-only, nothing from this sign-in stays on disk (the refresh token redeems tokens for every resource of the app).
    /// A session that was already on disk and seen read-only stays when the attempt fails without bringing a new one (no network, cancelled).</summary>
    public async Task SignInAsync(IReadOnlyList<string> resources, CancellationToken ct, bool interactive = true)
    {
        var attempt = new Attempt();
        bool accountChanged = false;
        string? identity = null;
        async Task GetAsync(string resource, bool refresh, bool allowBrowser)
        {
            await GetCoreAsync(resource, ct, refresh, allowBrowser, attempt);
            identity ??= AccountIdentity;
            if (identity == AccountIdentity) return;
            accountChanged = true;
            throw new OperationException("SignInAccountChanged", resource);
        }
        try
        {
            foreach (string resource in resources) await GetAsync(resource, false, interactive);
            // Two reasons to ask Microsoft again, never with a second browser page: a page that opened for one resource started a new session,
            // which was not seen for the others; and a session that is not known as verified (saved by an earlier version, or by a page
            // during a Compare) becomes so at the first success.
            foreach (string resource in resources)
            {
                if (cache == null || PersistenceBlocked) break;
                if (!await NeedsCheckAsync(ResourceKey(resource), ct)) continue;
                try { await GetAsync(resource, true, false); }
                // The sign-in itself worked and serves this process.
                catch (OperationException ex) when (ex.Code is "SignInRequired" or "AuthNetworkFailed" or "AuthenticationFailed") { break; }
            }
        }
        catch (Exception ex)
        {
            // The caller needs the reason for the failure. A file that cannot be deleted now is no longer known as verified and goes at the next attempt.
            // An attempt that got nowhere (cancelled while it waited for another one) has nothing to clean up and must not wait again.
            try { if (attempt.AccountsRead || attempt.Page || accountChanged) await DropUncheckedAsync(resources, attempt, accountChanged); }
            catch (OperationException cleanup) { ex.Data["SessionCleanup"] = cleanup.Code + ": " + cleanup.ItemPath; }
            throw;
        }
        if (resources.Any(r => !verified.Contains(ResourceKey(r)))) await DropUncheckedAsync(resources, attempt, false);
    }
    private async Task<bool> NeedsCheckAsync(string resource, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { return !verified.Contains(resource) || SessionOnDisk() is { } session && !(freshFor == session && fresh.Contains(resource)); }
        finally { gate.Release(); }
    }
    /// <summary>After a sign-in that failed or could not be checked: only a session known to be read-only stays on disk.</summary>
    private async Task DropUncheckedAsync(IReadOnlyList<string> resources, Attempt attempt, bool accountChanged)
    {
        await gate.WaitAsync(CancellationToken.None);
        try
        {
            if (cache == null) return;
            if (!accountChanged && !PersistenceBlocked)
            {
                // An attempt that failed before it read the saved accounts has not touched the session at all.
                if (!attempt.AccountsRead && !attempt.Page) return;
                if (TryReadState(out var state))
                {
                    // Without any account the cache file could not be read, or is empty: nothing was learned about the session.
                    if (state is { Kind: "verified" } && (account == null ? attempt.Accounts == 0 : state.Account == AccountMark)) return;
                    // The session of an earlier version, which wrote no state: as before, what this process has seen decides.
                    if (state == null && !attempt.Page && account != null && resources.All(r => verified.Contains(ResourceKey(r)))) return;
                }
                // The state cannot be read now, and this attempt has not changed the session: the next attempt decides.
                else if (!attempt.Page) return;
            }
            DeleteCacheFile();
        }
        finally { gate.Release(); }
    }
    /// <summary>Removes every account from memory and from the persisted cache.</summary>
    public async Task ForgetAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            await EnsureCacheAsync();
            foreach (var a in await app.GetAccountsAsync()) await app.RemoveAsync(a);
            account = null; verified.Clear(); permissions.Clear();
            fresh.Clear(); Retire();
            if ((await app.GetAccountsAsync()).Any()) throw new OperationException("TokenCacheUnavailable", CacheFilePath);
            // While persistence is blocked the helper is unregistered, so remove a file a failed delete may have left.
            if (PersistenceBlocked) DeleteCacheFile();
        }
        catch (MsalException ex) { throw new OperationException("TokenCacheUnavailable", CacheFilePath, ex); }
        finally { gate.Release(); }
    }
    private async Task<string> GetCoreAsync(string resource, CancellationToken ct, bool refresh, bool interactive, Attempt? attempt = null)
    {
        attempt ??= new();
        await gate.WaitAsync(ct);
        try
        {
            await EnsureCacheAsync();
            string[] scopes = [resource.TrimEnd('/') + "/.default"];
            if (account == null)
            {
                var saved = (await app.GetAccountsAsync()).ToArray();
                attempt.Accounts = saved.Length;
                if (saved is [var only]) Use(only);
            }
            attempt.AccountsRead = true;
            if (account != null)
            {
                string? session = SessionOnDisk();
                try { return Accept(resource, await app.AcquireTokenSilent(scopes, account).WithForceRefresh(refresh).ExecuteAsync(ct), session); }
                catch (MsalUiRequiredException)
                {
                    // Another provider in this process may have replaced the account: re-read once.
                    var current = await SingleAccountAsync();
                    if (current != null && current.HomeAccountId?.Identifier != account.HomeAccountId?.Identifier)
                    {
                        Use(current);
                        session = SessionOnDisk();
                        try { return Accept(resource, await app.AcquireTokenSilent(scopes, account).WithForceRefresh(refresh).ExecuteAsync(ct), session); }
                        catch (MsalUiRequiredException) { }
                    }
                }
            }
            if (!interactive) throw new OperationException("SignInRequired", resource);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var request = app.AcquireTokenInteractive(scopes).WithUseEmbeddedWebView(false);
            if (account != null) request = request.WithAccount(account);
            else if (selectAccount) request = request.WithPrompt(Prompt.SelectAccount);
            if (Browser != null) request = Browser(request);
            // MSAL writes the new session to disk before its scopes can be read. BeforePageWrites says so on disk first; a page that is
            // closed or fails writes nothing and changes nothing.
            string page = pageId = NewId(); pageNoted = false;
            AuthenticationResult result;
            try { result = await request.ExecuteAsync(timeout.Token); }
            // The browser was left unanswered: a sign-in failure, never a cancellation or a request timeout.
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("AuthenticationFailed", resource, ex); }
            finally { attempt.Page |= pageNoted; pageId = null; }
            attempt.Page = true;
            verified.Clear(); fresh.Clear(); newSession = true;
            Use(result.Account);
            foreach (var other in (await app.GetAccountsAsync()).Where(a => a.HomeAccountId?.Identifier != result.Account.HomeAccountId?.Identifier)) await app.RemoveAsync(other);
            return Accept(resource, result, page);
        }
        catch (MsalException ex) { throw new OperationException(IsNetworkFailure(ex) ? "AuthNetworkFailed" : "AuthenticationFailed", resource, ex); }
        // MSAL lets transport failures of a silent refresh escape unwrapped; name them so callers stop instead of retrying per library.
        catch (HttpRequestException ex) { throw new OperationException("AuthNetworkFailed", resource, ex); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new OperationException("AuthNetworkFailed", resource, ex); }
        finally { gate.Release(); }
    }
    /// <summary>What was seen for another account says nothing about this one.</summary>
    private void Use(IAccount current)
    {
        if (account != null && account.HomeAccountId?.Identifier != current.HomeAccountId?.Identifier) { verified.Clear(); permissions.Clear(); fresh.Clear(); }
        account = current;
    }
    private async Task<IAccount?> SingleAccountAsync() => (await app.GetAccountsAsync()).ToArray() is [var only] ? only : null;
    private static bool IsNetworkFailure(MsalException ex) =>
        ex.IsRetryable || ex.InnerException is HttpRequestException or OperationCanceledException || ex.ErrorCode is MsalError.RequestTimeout or MsalError.ServiceNotAvailable;
    private async Task EnsureCacheAsync()
    {
        if (cacheReady || CacheFilePath == null || PersistenceBlocked) return;
        try
        {
            Directory.CreateDirectory(cacheDirectory!);
            // On Windows the builder's default storage is a DPAPI (CurrentUser) encrypted file.
            var helper = await MsalCacheHelper.CreateAsync(new StorageCreationPropertiesBuilder(Path.GetFileName(CacheFilePath), cacheDirectory).Build());
            // The self-test uses one fixed file name, so two processes that start together can disturb each other's. That fails at once and is
            // tried again; when another program holds the file, MSAL itself has already waited several seconds.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try { helper.VerifyPersistence(); break; }
                catch (MsalCachePersistenceException) when (watch.Elapsed < TimeSpan.FromSeconds(3)) { await Task.Delay(Random.Shared.Next(20, 200)); }
            }
            helper.RegisterCache(app.UserTokenCache);
            // The helper uses the access callbacks; this one is free. MSAL calls it inside the helper's lock, which all processes respect.
            app.UserTokenCache.SetBeforeWrite(BeforePageWrites);
            cache = helper; cacheReady = true;
        }
        catch (Exception ex) when (ex is MsalCachePersistenceException or IOException or UnauthorizedAccessException)
        { throw new OperationException("TokenCacheUnavailable", CacheFilePath, ex); }
    }
    /// <summary>Only provably read-only tokens may stay on disk. Anything else stops persisting for this process and deletes the file
    /// (retried on every later token while it is still there).</summary>
    /// <param name="session">What <see cref="SessionOnDisk"/> said before the request.</param>
    private string Accept(string resource, AuthenticationResult result, string? session)
    {
        var report = TokenScopes.Inspect(ResourceKey(resource), result.AccessToken);
        permissions[ResourceKey(resource)] = report;
        if (cache != null && !PersistenceBlocked)
        {
            if (report.IsReadOnly)
            {
                bool issued = result.AuthenticationResultMetadata.TokenSource != TokenSource.Cache;
                if (issued || !newSession) verified.Add(ResourceKey(resource));
                if (issued) NoteIssued(ResourceKey(resource), session);
            }
            else { PersistenceBlocked = true; cache.UnregisterCache(app.UserTokenCache); }
        }
        if (PersistenceBlocked) DeleteCacheFile();
        return result.AccessToken;
    }
    private void DeleteCacheFile()
    {
        fresh.Clear();
        bool retired = Retire();
        DeleteFile(CacheFilePath);
        if (!retired) throw new OperationException("TokenCacheUnavailable", StatePath);
    }
    private static void DeleteFile(string? path)
    {
        if (path == null) return;
        for (int attempt = 1; ; attempt++)
        {
            try { if (File.Exists(path)) File.Delete(path); return; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 3) { Thread.Sleep(50); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new OperationException("TokenCacheUnavailable", path, ex); }
        }
    }

    // ---- The state file (all under the gate). The window with the tray and the command line are separate processes. ----
    private static string NewId() => Guid.NewGuid().ToString("N");
    /// <summary>The same for every spelling of the profile, like the name of the cache file; null without an account.</summary>
    private string? AccountMark => account?.HomeAccountId?.Identifier is not { } id ? null :
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes((profileBinding + "|" + id).ToLowerInvariant())));
    /// <summary>The file as it is; null when there is none. A damaged file is a session nobody has checked, and so is any file beside a
    /// ".retired" note, which is written when the state file itself could not be changed.</summary>
    internal static SessionState? ReadState(string path)
    {
        if (File.Exists(path + ".retired"))
        {
            try { return new("unchecked", "retired:" + File.ReadAllText(path + ".retired")); }
            catch (FileNotFoundException) { } // removed this instant by a process that wrote the state
        }
        string text;
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        try { if (JsonSerializer.Deserialize<SessionState>(text) is { Kind: not null, Id: not null } state) return state; } catch (JsonException) { }
        return new("unchecked", "damaged");
    }
    private bool TryReadState(out SessionState? state)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { state = ReadState(StatePath!); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (attempt == 3) { state = null; return false; } Thread.Sleep(50); }
        }
    }
    /// <summary>Replaces the file as a whole: another process reads the old state or the new one.</summary>
    private bool TryWriteState(SessionState state)
    {
        string temporary = StatePath + "." + NewId() + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(state));
            for (int attempt = 1; ; attempt++)
            {
                try { File.Move(temporary, StatePath!, true); break; }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 3) { Thread.Sleep(50); }
            }
            // Only "unchecked" may be left behind by a note that cannot be removed; it then stays in force.
            try { File.Delete(StatePath + ".retired"); } catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && state.Kind != "verified") { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
    /// <summary>Whatever the cache file holds from now on, or gets back from the memory of another process, is not known as verified. The state file
    /// is never deleted for that reason. False only when nothing at all could be written.</summary>
    private bool Retire()
    {
        try { if (!File.Exists(CacheFilePath) && !File.Exists(StatePath) && !File.Exists(StatePath + ".retired")) return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (TryWriteState(new("unchecked", NewId()))) return true;
        // Another program has the state file open. A new file beside it can still be written.
        try { File.WriteAllText(StatePath + ".retired", NewId()); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return TryReadState(out var left) && left is not { Kind: "verified" };
    }
    /// <summary>Which session a token that Microsoft issues now would speak for ("" for a session of an earlier version, without a state file).
    /// Null: there is nothing to find out, because the session is known as verified, nothing is kept on disk, or the file cannot be read.</summary>
    private string? SessionOnDisk()
    {
        if (cache == null || PersistenceBlocked || AccountMark is not { } mark || !TryReadState(out var state)) return null;
        if (state == null)
        {
            // The file is gone (deleted by hand): what was seen under "" earlier was seen for another session.
            if (sawState) { sawState = false; fresh.Clear(); }
            return "";
        }
        sawState = true;
        return state.Kind == "verified" && state.Account == mark ? null : state.Id;
    }
    /// <summary>Microsoft issued a read-only token. It counts for the session on disk only if that session stayed the same during the request.
    /// Graph and a SharePoint host are the two APIs that every sign-in of this app covers.</summary>
    private void NoteIssued(string resource, string? session)
    {
        if (session == null || SessionOnDisk() != session) return;
        if (freshFor != session) { fresh.Clear(); freshFor = session; }
        fresh.Add(resource);
        if (!fresh.Contains(Graph) || !fresh.Any(r => r.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase))) return;
        // The lock of MSAL's cache helper, which every process holds while it stores a session: no sign-in page can announce a new one
        // between the last look and the write. Without the lock nothing is written, and only the next failure costs more: the user signs in again.
        CrossPlatLock shared;
        try { shared = new CrossPlatLock(CacheFilePath + ".lockfile", 50, 40); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) { return; }
        using (shared)
            if (SessionOnDisk() == session) TryWriteState(new("verified", NewId(), AccountMark));
    }
    /// <summary>MSAL is about to store what the sign-in page of this instance brought. Every process must know first that the session is a new one;
    /// if that cannot be written, the session is not stored.</summary>
    private void BeforePageWrites(TokenCacheNotificationArgs args)
    {
        if (pageId is not { } page || pageNoted || cache == null || PersistenceBlocked) return;
        if (!TryWriteState(new("unchecked", page))) throw new OperationException("TokenCacheUnavailable", StatePath);
        pageNoted = true;
    }
    private sealed class NonInteractive(BrowserAuthentication owner) : ITokenProvider
    {
        public string? CacheIdentity => owner.CacheIdentity;
        public Task<string> GetAsync(string resource, CancellationToken ct, bool refresh = false) => owner.GetCoreAsync(resource, ct, refresh, false);
    }
}

public sealed record TokenPermissionReport(string Resource, bool ScopesReadable, IReadOnlyList<string> GrantedScopes, IReadOnlyList<string> RejectedScopes)
{
    public bool IsReadOnly => ScopesReadable && GrantedScopes.Count > 0 && RejectedScopes.Count == 0;
}

public static class TokenScopes
{
    /// <summary>Delegated scopes that cannot change anything. Everything else counts as possibly writing, including per-site grants such as
    /// Sites.Selected, whose level the token does not show.</summary>
    private static readonly HashSet<string> ReadOnly = new(StringComparer.OrdinalIgnoreCase)
    { "Sites.Read.All", "AllSites.Read", "Files.Read", "Files.Read.All", "MyFiles.Read", "TermStore.Read.All", "Sites.Search.All", "User.Read", "User.ReadBasic.All", "openid", "profile", "email", "offline_access" };
    public static IReadOnlyList<string> AllowedScopes { get; } = Array.AsReadOnly(ReadOnly.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray());
    public static TokenPermissionReport Inspect(string resource, string accessToken)
    {
        var scopes = Scopes(accessToken);
        var granted = (scopes ?? []).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(resource, scopes is { Count: > 0 }, Array.AsReadOnly(granted), Array.AsReadOnly(granted.Where(s => !ReadOnly.Contains(s)).ToArray()));
    }
    /// <summary>The delegated <c>scp</c> claim, read without validating the token; null when the token is not a readable JWT with scopes.</summary>
    public static IReadOnlyList<string>? Scopes(string accessToken)
    {
        string[] parts = accessToken.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (!json.RootElement.TryGetProperty("scp", out var scp) || scp.ValueKind != JsonValueKind.String) return null;
            return scp.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return null; }
    }
    /// <summary>True only for a readable token whose every scope is known to be read-only (fails closed).</summary>
    public static bool IsReadOnly(string accessToken) => Scopes(accessToken) is { Count: > 0 } scopes && scopes.All(ReadOnly.Contains);
}
