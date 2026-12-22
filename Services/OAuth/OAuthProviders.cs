// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Collections.Concurrent;

namespace asaasinator.Services;

/// <summary>
/// Open registry of OAuth2 providers. Configuration only — registration sites
/// (for example the financial layer) supply endpoints and read secrets from the
/// environment. No client id, secret or certificate is hardcoded anywhere.
/// </summary>
public static class OAuthProviders
{
    private static readonly ConcurrentDictionary<string, OAuthProviderConfig> Registry = new(StringComparer.Ordinal);

    public static void Register(OAuthProviderConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Registry[config.Code] = config;
    }

    public static OAuthProviderConfig? Get(string code) =>
        Registry.TryGetValue(code ?? "", out var config) ? config : null;

    public static IReadOnlyList<OAuthProviderConfig> All() =>
        Registry.Values.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Env lookup used by registration sites: OAUTH_&lt;CODE&gt;_&lt;SUFFIX&gt;.</summary>
    public static string EnvValue(string code, string suffix)
    {
        string key = "OAUTH_" + SanitizeKey(code) + "_" + suffix;
        return Environment.GetEnvironmentVariable(key) ?? "";
    }

    public static string SanitizeKey(string code) =>
        new(code.Select(c => char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_').ToArray());
}
