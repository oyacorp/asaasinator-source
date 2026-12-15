// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text.Json.Nodes;

namespace asaasinator.Services;

/// <summary>
/// Offline sandbox adapter. Produces payloads in the exact official BOI/XS2A
/// shape (same fixtures as the reference implementation) so the shared
/// normalizers and pipeline can be tested without live bank access.
/// </summary>
public sealed class SandboxAdapter : IFintechAdapter
{
    public FintechMeta Meta() => new("sandbox", "Offline sandbox (example)", "sandbox", "general-1.6", "");

    public Task<ConsentResult?> ConsentCreateAsync(FintechContext ctx, string iban)
    {
        var result = new ConsentResult(
            $"sbx-consent-{ctx.ConnectionId}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}",
            "valid", "", DateTimeOffset.UtcNow.AddDays(90).ToString("yyyy-MM-dd HH:mm:ss"), "{}");
        return Task.FromResult<ConsentResult?>(result);
    }

    public Task<string?> ConsentStatusAsync(FintechContext ctx, string consentId) =>
        Task.FromResult<string?>("valid");

    public Task<bool> ConsentRevokeAsync(FintechContext ctx, string consentId) =>
        Task.FromResult(true);

    public Task<IReadOnlyList<NormalizedAccount>?> AccountsAsync(FintechContext ctx)
    {
        var raw = new JsonObject
        {
            ["accounts"] = new JsonArray(new JsonObject
            {
                ["resourceId"] = $"sbx-acc-{ctx.ConnectionId}-1",
                ["iban"] = "IL620108000000099999999",
                ["currency"] = "ILS",
                ["name"] = "Sandbox checking account",
                ["accountType"] = "CACC"
            })
        };
        var parsed = System.Text.Json.JsonDocument.Parse(raw.ToJsonString()).RootElement.Clone();
        return Task.FromResult<IReadOnlyList<NormalizedAccount>?>(FintechNormalizers.NormalizeAccounts(ctx.Code, parsed));
    }

    public Task<IReadOnlyList<NormalizedBalance>?> BalancesAsync(FintechContext ctx, string accountId)
    {
        var raw = new JsonObject
        {
            ["balances"] = new JsonArray(new JsonObject
            {
                ["balanceType"] = "closing",
                ["amount"] = new JsonObject { ["amount"] = "4210.50", ["currency"] = "ILS" },
                ["lastChangeDateTime"] = DateTimeOffset.UtcNow.ToString("O")
            })
        };
        var parsed = System.Text.Json.JsonDocument.Parse(raw.ToJsonString()).RootElement.Clone();
        return Task.FromResult<IReadOnlyList<NormalizedBalance>?>(FintechNormalizers.NormalizeBalances(parsed, accountId));
    }

    public Task<IReadOnlyList<NormalizedTransaction>?> TransactionsAsync(
        FintechContext ctx, string accountId, string? dateFrom, string? dateTo, string bookingStatus)
    {
        string from = dateFrom ?? DateTimeOffset.UtcNow.AddDays(-30).ToString("yyyy-MM-dd");
        string stamp = DateTimeOffset.Parse(from).ToString("yyyyMMdd");
        var raw = new JsonObject
        {
            ["transactions"] = new JsonObject
            {
                ["booked"] = new JsonArray(
                    new JsonObject
                    {
                        ["transactionId"] = $"sbx-tx-{ctx.ConnectionId}-{stamp}-1",
                        ["bookingDate"] = from,
                        ["valueDate"] = from,
                        ["transactionAmount"] = new JsonObject { ["amount"] = "148.50", ["currency"] = "ILS" },
                        ["creditorName"] = "Electricity Co.",
                        ["remittanceInformationUnstructured"] = "Sandbox electricity bill"
                    },
                    new JsonObject
                    {
                        ["transactionId"] = $"sbx-tx-{ctx.ConnectionId}-{stamp}-2",
                        ["bookingDate"] = from,
                        ["valueDate"] = from,
                        ["transactionAmount"] = new JsonObject { ["amount"] = "-89.90", ["currency"] = "ILS" },
                        ["debtorName"] = "Mobile provider",
                        ["remittanceInformationUnstructured"] = "Sandbox mobile refund"
                    }),
                ["pending"] = new JsonArray()
            }
        };
        var parsed = System.Text.Json.JsonDocument.Parse(raw.ToJsonString()).RootElement.Clone();
        return Task.FromResult<IReadOnlyList<NormalizedTransaction>?>(
            FintechNormalizers.NormalizeTransactions(ctx.Code, parsed, accountId));
    }
}
