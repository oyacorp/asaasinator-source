// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public sealed class FakeCredentialStore : ICredentialStore
{
    public Dictionary<string, string> Secrets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Warning => "";
    public void Store(string key, string secret)
    {
        if (string.IsNullOrEmpty(secret)) Delete(key); else Secrets[key] = secret;
    }
    public string? Get(string key) => Secrets.TryGetValue(key, out var v) ? v : null;
    public void Delete(string key) => Secrets.Remove(key);
}

public sealed class StubHttpHandler : HttpMessageHandler
{
    public sealed record Captured(string Method, string Url, string Body, string? Authorization);
    public List<Captured> Requests { get; } = new();
    public Queue<(int Status, string Body)> Responses { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new Captured(request.Method.Method, request.RequestUri!.ToString(), body,
            request.Headers.Authorization?.ToString()));
        var (status, responseBody) = Responses.Count > 0 ? Responses.Dequeue() : ((int)HttpStatusCode.OK, "{}");
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
        };
    }
}

public class OAuthServiceTests
{
    private static OAuthService MakeService(StubHttpHandler handler, FakeCredentialStore creds, out OAuthStore store, Func<DateTimeOffset>? clock = null)
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-oauth-" + Guid.NewGuid().ToString("N") + ".db");
        store = new OAuthStore(db);
        return new OAuthService(store, creds, new HttpClient(handler), clock);
    }

    private static string DbPath() => Path.Combine(Path.GetTempPath(), "asa-oauth-" + Guid.NewGuid().ToString("N") + ".db");

    [Fact]
    public void Pkce_challenge_matches_rfc7636()
    {
        string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"; // RFC 7636 appendix B
        string expected = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
        Assert.Equal(expected, OAuthService.ChallengeFor(verifier));
        Assert.Equal(43, OAuthService.CreateVerifier().Length);
    }

    [Fact]
    public async Task Sandbox_connect_completes_without_browser()
    {
        string code = "test-sandbox-" + Guid.NewGuid().ToString("N")[..6];
        OAuthProviders.Register(new OAuthProviderConfig(
            code, "Test Sandbox", "sandbox", "", "", null, "", true, "", ""));
        var creds = new FakeCredentialStore();
        var svc = MakeService(new StubHttpHandler(), creds, out _);
        var begin = svc.BeginConnect(code, "Demo");
        Assert.True(begin.Ok, begin.Error);
        Assert.Null(begin.AuthorizeUrl);
        string? token = await svc.EnsureTokenAsync(begin.ConnectionId);
        Assert.StartsWith("sandbox-access-", token);
        Assert.Equal("active", svc.ListConnections().Single().Status);
        await svc.DisconnectAsync(begin.ConnectionId);
        Assert.Null(creds.Get($"oauth.{begin.ConnectionId}.access_token"));
        Assert.Empty(svc.ListConnections());
    }

    [Fact]
    public async Task Callback_exchanges_code_pkce_single_use_and_refresh()
    {
        string code = "test-idp-" + Guid.NewGuid().ToString("N")[..6];
        OAuthProviders.Register(new OAuthProviderConfig(
            code, "Test IdP", "oauth2",
            "https://idp.example/authorize", "https://idp.example/token", "https://idp.example/revoke",
            "openid profile", true, "test-client", ""));
        var handler = new StubHttpHandler();
        handler.Responses.Enqueue((200, "{\"access_token\":\"acc-1\",\"refresh_token\":\"ref-1\",\"expires_in\":3600,\"token_type\":\"Bearer\"}"));
        var creds = new FakeCredentialStore();
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var svc = MakeService(handler, creds, out _, () => now);

        var begin = svc.BeginConnect(code, "Mine");
        Assert.True(begin.Ok, begin.Error);
        Assert.Contains("code_challenge_method=S256", begin.AuthorizeUrl);
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(begin.AuthorizeUrl!).Query);
        string state = query["state"]!;
        string? verifier = creds.Get($"oauth.{begin.ConnectionId}.pkce_verifier");
        Assert.False(string.IsNullOrEmpty(verifier));
        Assert.Equal(query["code_challenge"], OAuthService.ChallengeFor(verifier!));

        var (ok, connId, error) = await svc.HandleCallbackAsync(state, "the-code");
        Assert.True(ok, error);
        Assert.Equal(begin.ConnectionId, connId);
        Assert.Equal("acc-1", creds.Get($"oauth.{begin.ConnectionId}.access_token"));
        Assert.Equal("ref-1", creds.Get($"oauth.{begin.ConnectionId}.refresh_token"));
        Assert.Null(creds.Get($"oauth.{begin.ConnectionId}.pkce_verifier"));
        string tokenBody = handler.Requests.Single().Body;
        Assert.Contains("code_verifier=" + Uri.EscapeDataString(verifier!), tokenBody);
        Assert.Contains("grant_type=authorization_code", tokenBody);

        // Single use: replaying the same state must fail.
        var (okReplay, _, _) = await svc.HandleCallbackAsync(state, "the-code");
        Assert.False(okReplay);

        // Refresh near expiry rotates access token, keeps old refresh when none issued.
        handler.Responses.Enqueue((200, "{\"access_token\":\"acc-2\",\"expires_in\":3600,\"token_type\":\"Bearer\"}"));
        now = now.AddMinutes(59).AddSeconds(30);
        string? access2 = await svc.EnsureTokenAsync(begin.ConnectionId);
        Assert.Equal("acc-2", access2);
        Assert.Equal("ref-1", creds.Get($"oauth.{begin.ConnectionId}.refresh_token"));
        Assert.Contains("grant_type=refresh_token", handler.Requests.Last().Body);

        // Disconnect deletes every secret and hits revoke endpoint.
        handler.Responses.Enqueue((200, "{}"));
        await svc.DisconnectAsync(begin.ConnectionId);
        Assert.Null(creds.Get($"oauth.{begin.ConnectionId}.access_token"));
        Assert.Null(creds.Get($"oauth.{begin.ConnectionId}.refresh_token"));
        Assert.Empty(svc.ListConnections());
        Assert.Contains(handler.Requests, r => r.Url.Contains("/revoke"));
    }

    [Fact]
    public async Task Callback_rejects_expired_state()
    {
        string code = "test-idp-exp-" + Guid.NewGuid().ToString("N")[..6];
        OAuthProviders.Register(new OAuthProviderConfig(
            code, "Test IdP Exp", "oauth2",
            "https://idp.example/authorize", "https://idp.example/token", null,
            "openid", true, "test-client", ""));
        var handler = new StubHttpHandler();
        var creds = new FakeCredentialStore();
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var svc = MakeService(handler, creds, out _, () => now);
        var begin = svc.BeginConnect(code, "Mine");
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(begin.AuthorizeUrl!).Query);
        now = now.AddMinutes(16);
        var (ok, _, error) = await svc.HandleCallbackAsync(query["state"], "the-code");
        Assert.False(ok);
        Assert.Contains("expired", error);
        Assert.Empty(handler.Requests);
    }
}

public class OAuthBridgeTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public async Task Bridge_dtos_never_contain_secrets()
    {
        string code = "test-bridge-" + Guid.NewGuid().ToString("N")[..6];
        OAuthProviders.Register(new OAuthProviderConfig(code, "Bridge Test", "sandbox", "", "", null, "", true, "", "topsecret-value"));
        var creds = new FakeCredentialStore();
        string db = Path.Combine(Path.GetTempPath(), "asa-oauth-" + Guid.NewGuid().ToString("N") + ".db");
        using var svc = new OAuthService(new OAuthStore(db), creds, new HttpClient(new StubHttpHandler()));
        var begin = svc.BeginConnect(code, "Demo");
        Assert.True(begin.Ok, begin.Error);

        // Same projections Program.cs sends.
        var providersDto = OAuthProviders.All().Select(p => new { code = p.Code, name = p.DisplayName, kind = p.Kind }).ToList();
        var connectionsDto = svc.ListConnections()
            .Select(c => new { c.ConnectionId, c.ProviderCode, c.DisplayName, c.Status, c.TokenExpiresAt }).ToList();
        string json = JsonSerializer.Serialize(new { providersDto, connectionsDto }, Json);
        string? access = creds.Get($"oauth.{begin.ConnectionId}.access_token");
        Assert.False(string.IsNullOrEmpty(access));
        Assert.DoesNotContain(access!, json);
        Assert.DoesNotContain("sandbox-refresh", json);
        Assert.DoesNotContain("topsecret-value", json);
        Assert.DoesNotContain("access_token", json);
        Assert.DoesNotContain("refresh_token", json);
        Assert.DoesNotContain("pkce", json, StringComparison.OrdinalIgnoreCase);
        await svc.DisconnectAsync(begin.ConnectionId);
    }
}

public class OAuthNoBankInCoreTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Services", "OAuth"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void OAuth_core_contains_no_bank_concepts()
    {
        string dir = Path.Combine(RepoRoot(), "Services", "OAuth");
        var banned = new Regex(
            @"Hapoalim|Leumi|Isracard|Mizrahi|OneZero|Pepper|example-bank|XS2A|Berlin|\bIBAN\b|Consent|/v1/accounts|/v1/consents|/v1/transactions",
            RegexOptions.IgnoreCase);
        foreach (string file in Directory.GetFiles(dir, "*.cs"))
        {
            string text = File.ReadAllText(file);
            var match = banned.Match(text);
            Assert.False(match.Success, $"{Path.GetFileName(file)} contains banned bank concept '{match.Value}'");
        }
    }
}

public class FintechNormalizerTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void Accounts_normalized()
    {
        var raw = Parse("{\"accounts\":[{\"resourceId\":\"acc-9\",\"iban\":\"IL620108000000099999999\",\"name\":\"Main\",\"accountType\":\"CACC\",\"currency\":\"ils\"},{\"iban\":\"IL2\"},{\"resourceId\":\"\"}]}");
        var accounts = FintechNormalizers.NormalizeAccounts("sandbox", raw);
        Assert.Equal(2, accounts.Count);
        Assert.Equal("acc-9", accounts[0].ExternalId);
        Assert.Equal("ILS", accounts[0].Currency);
        Assert.Equal("IL2", accounts[1].ExternalId);
    }

    [Fact]
    public void Balances_normalized_nested_and_scalar()
    {
        var raw = Parse("{\"data\":{\"balances\":[{\"balanceType\":\"closing\",\"amount\":{\"amount\":\"4210.50\",\"currency\":\"ILS\"},\"lastChangeDateTime\":\"2026-12-01T00:00:00Z\"},{\"amount\":7.5}]}}");
        var balances = FintechNormalizers.NormalizeBalances(raw, "acc-9");
        Assert.Equal(2, balances.Count);
        Assert.Equal(4210.50, balances[0].Amount);
        Assert.Equal("closing", balances[1].Type);
        Assert.Equal(7.5, balances[1].Amount);
    }

    [Fact]
    public void Transactions_direction_and_prefix_match_reference()
    {
        var raw = Parse("""
            {"transactions":{"booked":[
                {"transactionId":"t1","bookingDate":"2026-12-01","transactionAmount":{"amount":"148.50","currency":"ILS"},"creditorName":"Electricity Co.","remittanceInformationUnstructured":"Sandbox electricity bill","creditDebitIndicator":"DBIT"},
                {"transactionId":"t2","bookingDate":"2026-12-02","transactionAmount":{"amount":"-89.90","currency":"ILS"},"debtorName":"Mobile provider","remittanceInformationUnstructured":"Sandbox mobile refund"}
            ],"pending":[
                {"transactionId":"t3","bookingDate":"2026-12-03","transactionAmount":{"amount":"10.00","currency":"ILS"},"creditDebitIndicator":"DBIT","debtorName":"Pending Co"}
            ]}}
            """);
        var txs = FintechNormalizers.NormalizeTransactions("sandbox", raw, "acc-9");
        Assert.Equal(3, txs.Count);
        Assert.Equal("sandbox:t1", txs[0].ExternalId);
        Assert.Equal("debit", txs[0].Direction); // booked + DBIT
        Assert.Equal(148.50, txs[0].Amount);
        Assert.Equal("Electricity Co.", txs[0].Counterparty);
        Assert.Equal("debit", txs[1].Direction); // negative amount
        Assert.Equal(89.90, txs[1].Amount);
        Assert.Equal("credit", txs[2].Direction); // pending + DBIT: reference quirk (booked-only rule)
    }
}

public class FintechConsentTests
{
    [Fact]
    public async Task Xs2a_adapter_sends_bearer_and_creates_consent()
    {
        var handler = new StubHttpHandler();
        handler.Responses.Enqueue((200, "{\"consentId\":\"c-123\",\"consentStatus\":\"received\"}"));
        handler.Responses.Enqueue((200, "{\"consentStatus\":\"valid\"}"));
        handler.Responses.Enqueue((204, ""));
        string db = Path.Combine(Path.GetTempPath(), "asa-oauth-" + Guid.NewGuid().ToString("N") + ".db");
        var audit = new OAuthStore(db);
        var transport = new FintechTransport(audit, new HttpClient(handler));
        var adapter = new Xs2aAdapter(transport);
        var ctx = new FintechContext("bank_test", "conn-1", "https://api.example", "cid", "sandbox",
            "general-1.6", "tok-xyz", "", "", "", "", "", "");
        var created = await adapter.ConsentCreateAsync(ctx, "IL620108000000099999999");
        Assert.NotNull(created);
        Assert.Equal("c-123", created!.ConsentId);
        Assert.Contains(handler.Requests, r => r.Url.Contains("/v1/consents") && r.Authorization == "Bearer tok-xyz");
        string body = handler.Requests[0].Body;
        Assert.Contains("\"frequencyPerDay\":4", body);
        Assert.Contains("\"recurringIndicator\":true", body);
        Assert.Equal("valid", await adapter.ConsentStatusAsync(ctx, "c-123"));
        Assert.True(await adapter.ConsentRevokeAsync(ctx, "c-123"));
    }

    [Fact]
    public async Task Sandbox_revoke_also_disconnects_oauth_and_deletes_secrets()
    {
        FintechProviders.RegisterOAuthProviders();
        string db = Path.Combine(Path.GetTempPath(), "asa-fin-" + Guid.NewGuid().ToString("N") + ".db");
        var creds = new FakeCredentialStore();
        var audit = new OAuthStore(db);
        using var oauth = new OAuthService(audit, creds, new HttpClient(new StubHttpHandler()));
        var store = new FintechStore(db);
        var transport = new FintechTransport(audit, new HttpClient(new StubHttpHandler()));
        var fintech = new FintechService(oauth, audit, store, transport);

        var begin = await fintech.ConnectAsync("sandbox", "Demo");
        Assert.True(begin.Ok, begin.Error);
        // OnConnected hook runs consent+sync asynchronously; wait for it.
        string connectionId = begin.ConnectionId;
        for (int i = 0; i < 50 && store.ListTransactions(connectionId, 10).Count == 0; i++)
            await Task.Delay(100);
        Assert.Equal(2, store.ListTransactions(connectionId, 10).Count);
        Assert.False(string.IsNullOrEmpty(creds.Get($"oauth.{connectionId}.access_token")));

        Assert.True(await fintech.RevokeAsync(connectionId));
        Assert.Null(creds.Get($"oauth.{connectionId}.access_token"));
        Assert.Null(creds.Get($"oauth.{connectionId}.refresh_token"));
        Assert.Null(oauth.GetConnection(connectionId));
    }
}

public class FintechSyncTests
{
    [Fact]
    public async Task Double_sync_is_idempotent()
    {
        FintechProviders.RegisterOAuthProviders();
        string db = Path.Combine(Path.GetTempPath(), "asa-fin-" + Guid.NewGuid().ToString("N") + ".db");
        var creds = new FakeCredentialStore();
        var audit = new OAuthStore(db);
        using var oauth = new OAuthService(audit, creds, new HttpClient(new StubHttpHandler()));
        var store = new FintechStore(db);
        var fintech = new FintechService(oauth, audit, store,
            new FintechTransport(audit, new HttpClient(new StubHttpHandler())));

        var begin = await fintech.ConnectAsync("sandbox", "Demo");
        Assert.True(begin.Ok, begin.Error);
        string connectionId = begin.ConnectionId;
        for (int i = 0; i < 50 && store.ListTransactions(connectionId, 10).Count == 0; i++)
            await Task.Delay(100);

        var first = await fintech.SyncAsync(connectionId, null, null);
        Assert.True(first.Ok, first.Error);
        Assert.Equal(1, first.Accounts);
        // Sandbox fixture ids derive from the sync window; a second sync in the
        // same window must not duplicate rows.
        var second = await fintech.SyncAsync(connectionId, null, null);
        Assert.True(second.Ok, second.Error);
        Assert.Equal(0, second.Transactions);
        Assert.Equal(2, store.ListTransactions(connectionId, 10).Count);
    }
}

public class FintechBridgeTests
{
    [Fact]
    public async Task Fintech_dtos_never_contain_secrets()
    {
        FintechProviders.RegisterOAuthProviders();
        string db = Path.Combine(Path.GetTempPath(), "asa-fin-" + Guid.NewGuid().ToString("N") + ".db");
        var creds = new FakeCredentialStore();
        var audit = new OAuthStore(db);
        using var oauth = new OAuthService(audit, creds, new HttpClient(new StubHttpHandler()));
        var store = new FintechStore(db);
        var fintech = new FintechService(oauth, audit, store,
            new FintechTransport(audit, new HttpClient(new StubHttpHandler())));
        var begin = await fintech.ConnectAsync("sandbox", "Demo");
        Assert.True(begin.Ok, begin.Error);
        string connectionId = begin.ConnectionId;
        for (int i = 0; i < 50 && store.ListTransactions(connectionId, 10).Count == 0; i++)
            await Task.Delay(100);

        var connections = await fintech.ListConnectionsAsync();
        var txs = fintech.Transactions(connectionId, 10);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        string json = JsonSerializer.Serialize(new { connections, txs }, options);
        string? access = creds.Get($"oauth.{connectionId}.access_token");
        Assert.False(string.IsNullOrEmpty(access));
        Assert.DoesNotContain(access!, json);
        Assert.DoesNotContain("sandbox-refresh", json);
        Assert.DoesNotContain("access_token", json);
        Assert.DoesNotContain("refresh_token", json);
        Assert.DoesNotContain("pkce", json, StringComparison.OrdinalIgnoreCase);
        await fintech.RevokeAsync(connectionId);
    }
}

public class FintechNoProviderInCoreTests
{
    [Fact]
    public void Fintech_core_contains_no_provider_names()
    {
        string root = OAuthTestRepo.Root();
        string dir = Path.Combine(root, "Services", "Fintech");
        var banned = new Regex(
            @"Hapoalim|Leumi|Isracard|Mizrahi|OneZero|Pepper|example-bank|Bank Discount|Bank Yahav|Jerusalem|Mercantile|FIBI|\bCAL\b|\bBit\b",
            RegexOptions.IgnoreCase);
        foreach (string file in Directory.GetFiles(dir, "*.cs"))
        {
            if (Path.GetFileName(file) == "FintechProviders.cs") continue;
            string text = File.ReadAllText(file);
            var match = banned.Match(text);
            Assert.False(match.Success, $"{Path.GetFileName(file)} contains provider value '{match.Value}'");
        }
    }
}

internal static class OAuthTestRepo
{
    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Services", "OAuth"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
