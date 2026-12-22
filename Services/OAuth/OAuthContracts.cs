// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Generic OAuth2 provider configuration. Values come from registration-time
/// configuration (environment), never hardcoded secrets. This layer knows
/// nothing about any specific provider's domain concepts.
/// </summary>
public sealed record OAuthProviderConfig(
    string Code,
    string DisplayName,
    string Kind,
    string AuthorizeUrl,
    string TokenUrl,
    string? RevokeUrl,
    string DefaultScopes,
    bool PkceRequired,
    string ClientId,
    string ClientSecret,
    IReadOnlyDictionary<string, string>? AdditionalAuthParams = null);

/// <summary>Tokens returned by a provider token endpoint. Stored only in CredentialStore.</summary>
public sealed record OAuthTokenSet(
    string AccessToken,
    string? RefreshToken,
    string TokenType,
    string Scope,
    DateTimeOffset ExpiresAt);

/// <summary>
/// Connection as seen by apps and the bridge: status only, never any token,
/// secret or verifier material.
/// </summary>
public sealed record OAuthConnectionInfo(
    string ConnectionId,
    string ProviderCode,
    string DisplayName,
    string Status,
    DateTimeOffset? TokenExpiresAt);

/// <summary>Result of BeginConnect: sandbox providers complete immediately (no URL).</summary>
public sealed record OAuthBeginResult(bool Ok, string ConnectionId, string? AuthorizeUrl, string Error);

/// <summary>Stored connection row (status fields only; never carries tokens).</summary>
public sealed record OAuthConnectionRow(
    string ConnectionId,
    string ProviderCode,
    string DisplayName,
    string Status,
    DateTimeOffset? TokenExpiresAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
