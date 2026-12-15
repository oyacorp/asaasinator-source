// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text.Json.Nodes;

namespace asaasinator.Services;

/// <summary>
/// Generic Berlin Group NextGenPSD2 XS2A (BOI profile, General 1.6) adapter.
/// Official endpoints only; no provider-specific values. OAuth2 token calls
/// live in the generic OAuth service, not here.
/// </summary>
public sealed class Xs2aAdapter : IFintechAdapter
{
    private readonly FintechTransport _transport;

    public Xs2aAdapter(FintechTransport transport) => _transport = transport;

    public FintechMeta Meta() => new("xs2a", "XS2A general 1.6 (generic)", "bank", "general-1.6", "");

    public async Task<ConsentResult?> ConsentCreateAsync(FintechContext ctx, string iban)
    {
        var ibanEntry = new JsonObject { ["iban"] = iban };
        var body = new JsonObject
        {
            ["access"] = new JsonObject
            {
                ["accounts"] = new JsonArray(DeepCopy(ibanEntry)),
                ["balances"] = new JsonArray(DeepCopy(ibanEntry)),
                ["transactions"] = new JsonArray(DeepCopy(ibanEntry))
            },
            ["combinedServiceIndicator"] = false,
            ["frequencyPerDay"] = 4,
            ["recurringIndicator"] = true,
            ["validUntil"] = DateTimeOffset.UtcNow.AddDays(90).ToString("yyyy-MM-dd")
        };
        var response = await _transport.SendAsync(ctx, "POST", "/v1/consents", body, "consent_create");
        if (response is null || !response.Value.TryGetProperty("consentId", out var idEl)) return null;
        string consentId = idEl.GetString() ?? "";
        if (consentId.Length == 0) return null;
        string status = response.Value.TryGetProperty("consentStatus", out var st) ? st.GetString() ?? "pending" : "pending";
        string sca = "";
        if (response.Value.TryGetProperty("_links", out var links) &&
            links.TryGetProperty("scaOAuth", out var scaLink) &&
            scaLink.TryGetProperty("href", out var href)) sca = href.GetString() ?? "";
        return new ConsentResult(consentId, status, sca, null, response.Value.GetRawText());
    }

    private static JsonNode DeepCopy(JsonObject obj) => JsonNode.Parse(obj.ToJsonString())!;

    public async Task<string?> ConsentStatusAsync(FintechContext ctx, string consentId)
    {
        var response = await _transport.SendAsync(ctx, "GET",
            "/v1/consents/" + Uri.EscapeDataString(consentId) + "/status", null, "consent_status");
        if (response is null) return null;
        return response.Value.TryGetProperty("consentStatus", out var st) ? st.GetString() ?? "unknown" : "unknown";
    }

    public async Task<bool> ConsentRevokeAsync(FintechContext ctx, string consentId) =>
        await _transport.SendAsync(ctx, "DELETE",
            "/v1/consents/" + Uri.EscapeDataString(consentId), null, "consent_revoke") is not null;

    public async Task<IReadOnlyList<NormalizedAccount>?> AccountsAsync(FintechContext ctx)
    {
        var response = await _transport.SendAsync(ctx, "GET", "/v1/accounts?withBalance=false", null, "accounts");
        return response is null ? null : FintechNormalizers.NormalizeAccounts(ctx.Code, response.Value);
    }

    public async Task<IReadOnlyList<NormalizedBalance>?> BalancesAsync(FintechContext ctx, string accountId)
    {
        var response = await _transport.SendAsync(ctx, "GET",
            "/v1/accounts/" + Uri.EscapeDataString(accountId) + "/balances", null, "balances");
        return response is null ? null : FintechNormalizers.NormalizeBalances(response.Value, accountId);
    }

    public async Task<IReadOnlyList<NormalizedTransaction>?> TransactionsAsync(
        FintechContext ctx, string accountId, string? dateFrom, string? dateTo, string bookingStatus)
    {
        string from = dateFrom ?? DateTimeOffset.UtcNow.AddDays(-90).ToString("yyyy-MM-dd");
        string to = dateTo ?? DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");
        string query = $"?dateFrom={Uri.EscapeDataString(from)}&dateTo={Uri.EscapeDataString(to)}" +
                       $"&bookingStatus={Uri.EscapeDataString(bookingStatus)}";
        var response = await _transport.SendAsync(ctx, "GET",
            "/v1/accounts/" + Uri.EscapeDataString(accountId) + "/transactions" + query, null, "transactions");
        return response is null ? null : FintechNormalizers.NormalizeTransactions(ctx.Code, response.Value, accountId);
    }
}
