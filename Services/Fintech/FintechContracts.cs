// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Normalized financial model — the only shape core code and apps ever see.
/// Mirrors clearsite's contracts.php field for field.
/// </summary>
public sealed record NormalizedAccount(
    string Id,
    string ExternalId,
    string Iban,
    string Name,
    string Type,
    string Currency,
    string ProviderCode,
    string RawJson);

public sealed record NormalizedBalance(
    string AccountId,
    string Type,
    double Amount,
    string Currency,
    string LastChange,
    string RawJson);

public sealed record NormalizedTransaction(
    string ExternalId,
    string AccountId,
    double Amount,
    string Currency,
    string BookingDate,
    string ValueDate,
    string Description,
    string Counterparty,
    string Direction,
    string RawJson);

public sealed record FintechMeta(string Code, string Name, string Kind, string SpecVersion, string Portal);

public sealed record ConsentResult(string ConsentId, string Status, string ScaLink, string? ValidUntil, string RawJson);

/// <summary>Per-call context handed to adapters. Carries the ready access token.</summary>
public sealed record FintechContext(
    string Code,
    string ConnectionId,
    string BaseUrl,
    string ClientId,
    string Mode,
    string SpecVersion,
    string AccessToken,
    string ConsentId,
    string QwacCertPath,
    string QwacKeyPath,
    string QwacCaPath,
    string QsealCertPath,
    string QsealKeyPath);

/// <summary>Connection as shown to apps: OAuth status + consent status, never tokens.</summary>
public sealed record FintechConnectionInfo(
    string ConnectionId,
    string ProviderCode,
    string DisplayName,
    string OAuthStatus,
    string Mode,
    string ConsentStatus,
    DateTimeOffset? TokenExpiresAt);

public sealed record FintechSyncResult(bool Ok, int Accounts, int Balances, int Transactions, string Error);
