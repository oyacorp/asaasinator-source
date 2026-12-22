// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// The adapter contract — the only interface core code talks to. OAuth2
/// authorize/exchange/refresh live in the generic OAuth service, not here.
/// </summary>
public interface IFintechAdapter
{
    FintechMeta Meta();
    Task<ConsentResult?> ConsentCreateAsync(FintechContext ctx, string iban);
    Task<string?> ConsentStatusAsync(FintechContext ctx, string consentId);
    Task<bool> ConsentRevokeAsync(FintechContext ctx, string consentId);
    Task<IReadOnlyList<NormalizedAccount>?> AccountsAsync(FintechContext ctx);
    Task<IReadOnlyList<NormalizedBalance>?> BalancesAsync(FintechContext ctx, string accountId);
    Task<IReadOnlyList<NormalizedTransaction>?> TransactionsAsync(FintechContext ctx, string accountId,
        string? dateFrom, string? dateTo, string bookingStatus);
}
