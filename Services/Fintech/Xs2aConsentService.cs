// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Lifecycle of the XS2A consent object only (create/status/revoke through the
/// adapter). OAuth2 itself lives in the generic OAuth service; this service
/// differs from the reference implementation exactly there.
/// </summary>
public sealed class Xs2aConsentService
{
    private readonly OAuthService _oauth;
    private readonly OAuthStore _audit;
    private readonly FintechStore _store;
    private readonly IReadOnlyDictionary<string, IFintechAdapter> _adapters;

    public Xs2aConsentService(OAuthService oauth, OAuthStore audit, FintechStore store,
        IReadOnlyDictionary<string, IFintechAdapter> adapters)
    {
        _oauth = oauth;
        _audit = audit;
        _store = store;
        _adapters = adapters;
    }

    private async Task<(FintechContext? Ctx, IFintechAdapter? Adapter, string Error)> BuildAsync(string connectionId)
    {
        var built = await FintechContextBuilder.BuildAsync(_oauth, _store, _adapters, connectionId);
        return built;
    }

    public async Task<ConsentResult?> CreateAsync(string connectionId, string iban = "")
    {
        var (ctx, adapter, _) = await BuildAsync(connectionId);
        if (ctx is null || adapter is null) return null;
        var result = await adapter.ConsentCreateAsync(ctx, iban);
        if (result is null || result.ConsentId.Length == 0) return null;
        _store.InsertConsent(connectionId, result.ConsentId, result.Status,
            "accounts balances transactions", result.ValidUntil, result.RawJson, DateTimeOffset.UtcNow);
        _store.SetConsentId(connectionId, result.ConsentId);
        _audit.Audit("consent_created", result.ConsentId, connectionId, DateTimeOffset.UtcNow);
        return result;
    }

    public async Task<string> StatusAsync(string connectionId)
    {
        var row = _store.GetConnection(connectionId);
        string consentId = row?.ConsentId ?? "";
        if (consentId.Length == 0) return "none";
        var (ctx, adapter, _) = await BuildAsync(connectionId);
        if (ctx is not null && adapter is not null)
        {
            string? status = await adapter.ConsentStatusAsync(ctx, consentId);
            if (!string.IsNullOrEmpty(status))
            {
                _store.UpdateConsentStatus(consentId, status);
                return status;
            }
        }
        return _store.GetConsentStatus(consentId) ?? "unknown";
    }

    public async Task<bool> RevokeAsync(string connectionId)
    {
        var row = _store.GetConnection(connectionId);
        string consentId = row?.ConsentId ?? "";
        if (consentId.Length == 0) return false;
        var (ctx, adapter, _) = await BuildAsync(connectionId);
        if (ctx is null || adapter is null) return false;
        bool ok = await adapter.ConsentRevokeAsync(ctx, consentId);
        if (ok)
        {
            _store.UpdateConsentStatus(consentId, "revoked");
            _store.SetConsentId(connectionId, "");
            _audit.Audit("consent_revoked", consentId, connectionId, DateTimeOffset.UtcNow);
        }
        return ok;
    }
}

/// <summary>Builds the per-connection adapter context (env config + ready access token).</summary>
internal static class FintechContextBuilder
{
    public static async Task<(FintechContext? Ctx, IFintechAdapter? Adapter, string Error)> BuildAsync(
        OAuthService oauth, FintechStore store, IReadOnlyDictionary<string, IFintechAdapter> adapters, string connectionId)
    {
        var row = store.GetConnection(connectionId);
        if (row is null) return (null, null, "unknown_connection");
        if (!adapters.TryGetValue(row.ProviderCode, out var adapter))
            return (null, null, "unknown_adapter");
        var meta = adapter.Meta();
        string code = row.ProviderCode;
        string accessToken = await oauth.EnsureTokenAsync(connectionId) ?? "";
        var ctx = new FintechContext(
            Code: code,
            ConnectionId: connectionId,
            BaseUrl: FintechProviders.Env(code, "BASE_URL"),
            ClientId: FintechProviders.Env(code, "CLIENT_ID"),
            Mode: row.Mode,
            SpecVersion: FintechProviders.Env(code, "SPEC_VERSION").Length > 0
                ? FintechProviders.Env(code, "SPEC_VERSION") : meta.SpecVersion,
            AccessToken: accessToken,
            ConsentId: row.ConsentId,
            QwacCertPath: Environment.GetEnvironmentVariable("QWAC_CERT") ?? "",
            QwacKeyPath: Environment.GetEnvironmentVariable("QWAC_KEY") ?? "",
            QwacCaPath: Environment.GetEnvironmentVariable("QWAC_CA") ?? "",
            QsealCertPath: Environment.GetEnvironmentVariable("QSEAL_CERT") ?? "",
            QsealKeyPath: Environment.GetEnvironmentVariable("QSEAL_KEY") ?? "");
        return (ctx, adapter, "");
    }
}
