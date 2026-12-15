// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Thin per-provider adapter: all protocol work lives in the shared XS2A
/// adapter; endpoints and credentials come from provider configuration.
/// </summary>
public sealed class ProviderAdapter : IFintechAdapter
{
    private readonly FintechMeta _meta;
    private readonly IFintechAdapter _inner;

    public ProviderAdapter(FintechMeta meta, IFintechAdapter inner)
    {
        _meta = meta;
        _inner = inner;
    }

    public FintechMeta Meta() => _meta;
    public Task<ConsentResult?> ConsentCreateAsync(FintechContext ctx, string iban) => _inner.ConsentCreateAsync(ctx, iban);
    public Task<string?> ConsentStatusAsync(FintechContext ctx, string consentId) => _inner.ConsentStatusAsync(ctx, consentId);
    public Task<bool> ConsentRevokeAsync(FintechContext ctx, string consentId) => _inner.ConsentRevokeAsync(ctx, consentId);
    public Task<IReadOnlyList<NormalizedAccount>?> AccountsAsync(FintechContext ctx) => _inner.AccountsAsync(ctx);
    public Task<IReadOnlyList<NormalizedBalance>?> BalancesAsync(FintechContext ctx, string accountId) => _inner.BalancesAsync(ctx, accountId);
    public Task<IReadOnlyList<NormalizedTransaction>?> TransactionsAsync(FintechContext ctx, string accountId,
        string? dateFrom, string? dateTo, string bookingStatus) => _inner.TransactionsAsync(ctx, accountId, dateFrom, dateTo, bookingStatus);
}

/// <summary>Builds the adapter map: sandbox offline, every other provider via shared XS2A.</summary>
public static class FintechAdapters
{
    public static IReadOnlyDictionary<string, IFintechAdapter> CreateAll(FintechTransport transport)
    {
        var xs2a = new Xs2aAdapter(transport);
        var map = new Dictionary<string, IFintechAdapter>(StringComparer.Ordinal);
        foreach (var meta in FintechProviders.All)
        {
            map[meta.Code] = meta.Code == "sandbox"
                ? new SandboxAdapter()
                : new ProviderAdapter(meta, xs2a);
        }
        return map;
    }
}
