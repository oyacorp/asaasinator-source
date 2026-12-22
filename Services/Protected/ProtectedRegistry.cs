// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Maintainer-reviewed classification registry. Ships with the host; apps,
/// websites and models can never downgrade a classification or grant access.
/// Rules, in order:
///  1. User-marked patterns (host-owned store) always protect.
///  2. Credentialed connectors (bank/card/payment providers and the offline
///     banking demo) are protected for every operation.
///  3. Destructive operations (disconnect/revoke) are always protected.
///  4. Known public read-only fetch hosts stay ordinary.
///  5. Everything else — unknown sources included — is protected by default.
/// Classification never fetches content; it only inspects trusted metadata
/// (provider kind/scopes, host names, operation effect).
/// </summary>
public static class ProtectedRegistry
{
    /// <summary>Known public read-only data hosts (seed-catalog data sources).</summary>
    public static readonly IReadOnlySet<string> KnownPublicHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "api.coingecko.com",
        "api.open-meteo.com",
        "geocoding-api.open-meteo.com",
        "earthquake.usgs.gov",
        "hacker-news.firebaseio.com",
        "query1.finance.yahoo.com",
        "restcountries.com",
        "store.steampowered.com",
        "news.google.com",
        "www.youtube.com"
    };

    private static bool IsCredentialedKind(string kind) =>
        kind.Equals("bank", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("card", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("payment", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("sandbox", StringComparison.OrdinalIgnoreCase);

    /// <summary>Classifies a URL fetch by host only (no content is fetched).</summary>
    public static ProtectedCapability ClassifyFetch(string? url, IReadOnlyList<string> userPatterns)
    {
        string host = "";
        try { host = new Uri(url ?? "").Host; } catch { /* invalid URL stays unknown */ }
        bool userProtected = host.Length > 0 && userPatterns.Any(p => HostMatches(host, p));
        bool knownPublic = host.Length > 0 && KnownPublicHosts.Contains(host);
        bool isProtected = host.Length == 0 || userProtected || !knownPublic;
        return new ProtectedCapability(
            SourceKey: $"fetch:{(host.Length == 0 ? "unknown" : host)}",
            SourceLabel: host.Length == 0 ? "Unknown source" : $"Data source {host}",
            Operation: "read",
            OperationLabel: "Read data from this source",
            Scopes: Array.Empty<string>(),
            IsProtected: isProtected);
    }

    /// <summary>Classifies a financial operation on a connection or provider.</summary>
    public static ProtectedCapability ClassifyFintech(string sourceKey, string sourceLabel, string operation, IReadOnlyList<string> scopes)
    {
        return new ProtectedCapability(sourceKey, sourceLabel, operation, LabelFor(operation), scopes, IsProtected: true);
    }

    /// <summary>Classifies a generic OAuth operation by provider kind + effect.</summary>
    public static ProtectedCapability ClassifyOAuth(OAuthProviderConfig? provider, string providerCode, string operation, string sourceKey, string sourceLabel, IReadOnlyList<string> scopes)
    {
        bool destructive = operation.Equals("disconnect", StringComparison.OrdinalIgnoreCase);
        bool credentialed = provider is not null && IsCredentialedKind(provider.Kind);
        bool isProtected = destructive || credentialed || provider is null;
        return new ProtectedCapability(sourceKey, sourceLabel, operation, LabelFor(operation), scopes, isProtected);
    }

    private static string LabelFor(string operation) => operation switch
    {
        "read" => "Read transactions/data for this connection",
        "sync" => "Sync accounts, balances and transactions",
        "connect" => "Connect and authorize access",
        "disconnect" => "Revoke consent and delete tokens for this connection",
        _ => operation
    };

    internal static bool HostMatches(string host, string pattern)
    {
        pattern = pattern.Trim().ToLowerInvariant();
        if (pattern.Length == 0) return false;
        return host.Equals(pattern, StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase);
    }
}
