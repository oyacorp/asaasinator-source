// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace asaasinator.Services;

/// <summary>
/// Generic OAuth2 authorization-code client (PKCE S256 mandatory). Ported from
/// the generic OAuth parts of the reference implementation, split out from any
/// provider-domain logic: this service knows endpoints only from provider
/// configuration, stores secrets only in CredentialStore, and never exposes
/// token material to callers beyond the in-process EnsureToken result.
/// </summary>
public sealed class OAuthService : IDisposable
{
    public static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

    private readonly OAuthStore _store;
    private readonly ICredentialStore _credentials;
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _redirectPort;
    private HttpListener? _listener;
    private readonly object _listenerGate = new();

    /// <summary>Invoked (off the caller thread) when a connection becomes active.</summary>
    public Action<string>? OnConnected { get; set; }

    public OAuthService(OAuthStore store, ICredentialStore credentials, HttpClient http,
        Func<DateTimeOffset>? clock = null, int redirectPort = 17654)
    {
        _store = store;
        _credentials = credentials;
        _http = http;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _redirectPort = redirectPort;
    }

    public string RedirectUri => $"http://127.0.0.1:{_redirectPort}/oauth-callback";

    private DateTimeOffset Now() => _clock();
    private static string AccessKey(string id) => $"oauth.{id}.access_token";
    private static string RefreshKey(string id) => $"oauth.{id}.refresh_token";
    private static string VerifierKey(string id) => $"oauth.{id}.pkce_verifier";

    // ---------- PKCE (RFC 7636) ----------

    public static string CreateVerifier() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string ChallengeFor(string verifier) =>
        Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    internal static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    internal static string NewState() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    internal static string NewConnectionId() => "conn_" + Guid.NewGuid().ToString("N")[..12];

    // ---------- connect flow ----------

    public OAuthBeginResult BeginConnect(string providerCode, string displayName)
    {
        var provider = OAuthProviders.Get(providerCode);
        if (provider is null) return new OAuthBeginResult(false, "", null, "Unknown OAuth provider.");
        string connectionId = NewConnectionId();
        string label = string.IsNullOrWhiteSpace(displayName) ? provider.DisplayName : displayName;
        _store.CreateConnection(connectionId, provider.Code, label, Now());

        if (provider.Kind == "sandbox")
        {
            // Demo providers complete immediately: no browser, no network.
            MintSandboxTokens(connectionId);
            _store.SetStatus(connectionId, "active", Now());
            _store.Audit("oauth_connect_sandbox", "sandbox connection completed", connectionId, Now());
            NotifyConnected(connectionId);
            return new OAuthBeginResult(true, connectionId, null, "");
        }

        if (string.IsNullOrWhiteSpace(provider.AuthorizeUrl) || string.IsNullOrWhiteSpace(provider.ClientId))
        {
            _store.DeleteConnection(connectionId);
            return new OAuthBeginResult(false, "", null, "Provider is not configured (authorize URL / client id missing).");
        }

        string state = NewState();
        string verifier = CreateVerifier();
        _credentials.Store(VerifierKey(connectionId), verifier);
        _store.InsertState(connectionId, Sha256Hex(state), Now() + StateLifetime);
        EnsureLoopbackListener();

        var query = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"),
            new("client_id", provider.ClientId),
            new("redirect_uri", RedirectUri),
            new("state", state)
        };
        if (!string.IsNullOrWhiteSpace(provider.DefaultScopes))
            query.Add(new("scope", provider.DefaultScopes));
        if (provider.PkceRequired)
        {
            query.Add(new("code_challenge", ChallengeFor(verifier)));
            query.Add(new("code_challenge_method", "S256"));
        }
        if (provider.AdditionalAuthParams is not null)
            foreach (var pair in provider.AdditionalAuthParams) query.Add(pair);
        string url = provider.AuthorizeUrl + (provider.AuthorizeUrl.Contains('?') ? "&" : "?") +
            string.Join("&", query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return new OAuthBeginResult(true, connectionId, url, "");
    }

    /// <summary>Validates state (single-use, 15-minute expiry) and exchanges the code.</summary>
    public async Task<(bool Ok, string? ConnectionId, string Error)> HandleCallbackAsync(string? state, string? code)
    {
        if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(code))
            return (false, null, "Missing authorization code or state.");
        string? connectionId = _store.ConsumeState(Sha256Hex(state), Now());
        if (connectionId is null) return (false, null, "State is invalid, expired, or already used.");
        var row = _store.GetConnection(connectionId);
        if (row is null) return (false, null, "Connection no longer exists.");
        var provider = OAuthProviders.Get(row.ProviderCode);
        if (provider is null) return (false, connectionId, "Unknown OAuth provider.");
        string? verifier = _credentials.Get(VerifierKey(connectionId));
        _credentials.Delete(VerifierKey(connectionId));
        if (string.IsNullOrEmpty(verifier)) return (false, connectionId, "PKCE verifier is missing (connect again).");

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = provider.ClientId,
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = verifier
        };
        var (tokens, error) = await PostTokenFormAsync(provider, form, connectionId);
        if (tokens is null) return (false, connectionId, error);
        StoreTokens(connectionId, tokens);
        _store.SetStatus(connectionId, "active", Now());
        _store.Audit("oauth_callback", "tokens stored", connectionId, Now());
        NotifyConnected(connectionId);
        return (true, connectionId, "");
    }

    private void NotifyConnected(string connectionId)
    {
        var hook = OnConnected;
        if (hook is null) return;
        Task.Run(() =>
        {
            try { hook(connectionId); }
            catch (Exception ex) { Console.Error.WriteLine($"[oauth] OnConnected hook failed: {ex.Message}"); }
        });
    }

    private void MintSandboxTokens(string connectionId)
    {
        var tokens = new OAuthTokenSet(
            $"sandbox-access-{connectionId}", $"sandbox-refresh-{connectionId}",
            "Bearer", "AIS accounts balances transactions", Now().AddHours(1));
        StoreTokens(connectionId, tokens, keepExistingRefresh: false);
    }

    private void StoreTokens(string connectionId, OAuthTokenSet tokens, bool keepExistingRefresh = true)
    {
        _credentials.Store(AccessKey(connectionId), tokens.AccessToken);
        if (!string.IsNullOrEmpty(tokens.RefreshToken))
            _credentials.Store(RefreshKey(connectionId), tokens.RefreshToken);
        else if (!keepExistingRefresh)
            _credentials.Delete(RefreshKey(connectionId));
        _store.SetTokenExpiry(connectionId, tokens.ExpiresAt, Now());
    }

    // ---------- token lifecycle ----------

    /// <summary>Returns a valid access token, refreshing when within 60s of expiry.</summary>
    public async Task<string?> EnsureTokenAsync(string connectionId)
    {
        var row = _store.GetConnection(connectionId);
        if (row is null) return null;
        var provider = OAuthProviders.Get(row.ProviderCode);
        string? access = _credentials.Get(AccessKey(connectionId));
        bool fresh = !string.IsNullOrEmpty(access) && row.TokenExpiresAt is { } exp && exp > Now() + RefreshMargin;
        if (fresh) return access;
        if (provider?.Kind == "sandbox")
        {
            // Offline demo tokens never touch the network.
            if (!string.IsNullOrEmpty(access)) return access;
            MintSandboxTokens(connectionId);
            return _credentials.Get(AccessKey(connectionId));
        }
        string? refresh = _credentials.Get(RefreshKey(connectionId));
        if (provider is null || string.IsNullOrEmpty(refresh)) return null;
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = provider.ClientId,
            ["refresh_token"] = refresh
        };
        var (tokens, error) = await PostTokenFormAsync(provider, form, connectionId);
        if (tokens is null)
        {
            Console.Error.WriteLine($"[oauth] refresh failed for {connectionId}: {error}");
            return null;
        }
        StoreTokens(connectionId, tokens);
        _store.Audit("oauth_refresh", "tokens refreshed", connectionId, Now());
        return tokens.AccessToken;
    }

    /// <summary>Revokes at the provider when supported, then deletes every secret.</summary>
    public async Task DisconnectAsync(string connectionId)
    {
        var row = _store.GetConnection(connectionId);
        var provider = row is null ? null : OAuthProviders.Get(row.ProviderCode);
        string? access = _credentials.Get(AccessKey(connectionId));
        if (provider?.RevokeUrl is { Length: > 0 } revokeUrl && !string.IsNullOrEmpty(access))
        {
            try
            {
                var form = new Dictionary<string, string> { ["token"] = access, ["client_id"] = provider.ClientId };
                using var content = new FormUrlEncodedContent(form);
                using var response = await _http.PostAsync(revokeUrl, content);
                _store.Audit(connectionId, "out", RevokePath(revokeUrl), "POST",
                    (int)response.StatusCode, response.IsSuccessStatusCode, 0,
                    response.IsSuccessStatusCode ? "" : "revoke failed", Now());
            }
            catch (Exception ex)
            {
                _store.Audit(connectionId, "out", RevokePath(revokeUrl), "POST", 0, false, 0, ex.Message, Now());
            }
        }
        _credentials.Delete(AccessKey(connectionId));
        _credentials.Delete(RefreshKey(connectionId));
        _credentials.Delete($"oauth.{connectionId}.client_secret");
        _credentials.Delete(VerifierKey(connectionId));
        _store.DeleteConnection(connectionId);
        _store.Audit("oauth_disconnect", "connection removed", connectionId, Now());
    }

    private static string RevokePath(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;

    public IReadOnlyList<OAuthConnectionInfo> ListConnections() => _store.ListConnections();

    public OAuthConnectionInfo? GetConnection(string connectionId) =>
        _store.GetConnection(connectionId) is { } row ? OAuthStore.ToInfo(row) : null;

    private async Task<(OAuthTokenSet? Tokens, string Error)> PostTokenFormAsync(
        OAuthProviderConfig provider, Dictionary<string, string> form, string connectionId)
    {
        if (string.IsNullOrWhiteSpace(provider.TokenUrl))
            return (null, "Provider token URL is not configured.");
        if (!string.IsNullOrEmpty(provider.ClientSecret))
            form["client_secret"] = provider.ClientSecret;
        string path = RevokePath(provider.TokenUrl);
        var started = DateTimeOffset.UtcNow;
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var request = new HttpRequestMessage(HttpMethod.Post, provider.TokenUrl) { Content = content };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _http.SendAsync(request);
            string raw = await response.Content.ReadAsStringAsync();
            int ms = (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
            _store.Audit(connectionId, "out", path, "POST", (int)response.StatusCode,
                response.IsSuccessStatusCode, ms, response.IsSuccessStatusCode ? "" : Truncate(raw, 200), Now());
            if (!response.IsSuccessStatusCode)
                return (null, $"Token endpoint returned {(int)response.StatusCode}.");
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            string? accessToken = root.TryGetProperty("access_token", out var at) ? at.GetString() : null;
            if (string.IsNullOrEmpty(accessToken)) return (null, "Token response has no access_token.");
            string? refreshToken = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
            string tokenType = root.TryGetProperty("token_type", out var tt) ? tt.GetString() ?? "Bearer" : "Bearer";
            string scope = root.TryGetProperty("scope", out var sc) ? sc.GetString() ?? "" : "";
            int expiresIn = root.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out int secs) ? secs : 3600;
            return (new OAuthTokenSet(accessToken, refreshToken, tokenType, scope,
                Now().AddSeconds(Math.Max(60, expiresIn))), "");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _store.Audit(connectionId, "out", path, "POST", 0, false,
                (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds, ex.Message, Now());
            return (null, "Token request failed: " + ex.Message);
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    // ---------- loopback redirect listener (desktop) ----------

    private void EnsureLoopbackListener()
    {
        lock (_listenerGate)
        {
            if (_listener is not null) return;
            try
            {
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{_redirectPort}/");
                listener.Start();
                _listener = listener;
                _ = Task.Run(AcceptLoopAsync);
            }
            catch (Exception ex)
            {
                // Port busy or URL ACL denied (Windows): manual code paste still works.
                Console.Error.WriteLine($"[oauth] loopback listener unavailable on port {_redirectPort}: {ex.Message}");
                _listener = null;
            }
        }
    }

    private async Task AcceptLoopAsync()
    {
        var listener = _listener;
        if (listener is null) return;
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (ObjectDisposedException) { break; }
            catch (HttpListenerException) { break; }
            string? code = context.Request.QueryString["code"];
            string? state = context.Request.QueryString["state"];
            string message;
            int status;
            if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(state))
            {
                var (ok, _, error) = await HandleCallbackAsync(state, code);
                status = ok ? 200 : 400;
                message = ok
                    ? "aSaaSinator is connected. You can close this window and return to the app."
                    : "Connection failed: " + error + " You can close this window.";
            }
            else
            {
                status = 400;
                message = "Missing authorization code. You can close this window.";
            }
            try
            {
                context.Response.StatusCode = status;
                context.Response.ContentType = "text/html; charset=utf-8";
                byte[] body = Encoding.UTF8.GetBytes(
                    "<html><body style='font-family:sans-serif;text-align:center;margin-top:15vh'><h2>aSaaSinator</h2><p>" +
                    message.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") + "</p></body></html>");
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
            catch { /* browser gone */ }
        }
    }

    public void Dispose()
    {
        lock (_listenerGate)
        {
            try { _listener?.Stop(); _listener?.Close(); } catch { /* already stopped */ }
            _listener = null;
        }
    }
}
