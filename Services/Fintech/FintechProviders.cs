// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Provider configuration (NOT core code). Portal URLs are the official
/// Bank of Israel developer-portal references; base URLs, client ids, secrets
/// and certificates come from FINTECH_&lt;CODE&gt;_* environment variables only.
/// This is the one file allowed to name providers.
/// </summary>
public static class FintechProviders
{
    public static IReadOnlyList<FintechMeta> All { get; } = new[]
    {
        new FintechMeta("xs2a", "Generic XS2A 1.6", "bank", "general-1.6", ""),
        new FintechMeta("bank_hapoalim", "Bank Hapoalim", "bank", "general-1.6", "https://poalimdev.co.il"),
        new FintechMeta("bank_leumi", "Bank Leumi", "bank", "general-1.6", "http://www.leumiopenbanking.co.il"),
        new FintechMeta("bank_discount", "Bank Discount", "bank", "general-1.6", "http://www.openbanking.co.il/open-banking"),
        new FintechMeta("bank_fibi", "Bank Hapoalim International / FIBI (Bank HaBinlaumi + Masad)", "bank", "general-1.6", "https://devapi.test.fibi.co.il/fibi/sb"),
        new FintechMeta("bank_mizrahi", "Bank Mizrahi-Tefahot", "bank", "general-1.6", "https://devportal.sboapi.mizrahi-tefahot.co.il/mizrahi-tefahot-sandbox/sboapi/open_banking_lp"),
        new FintechMeta("bank_yahav", "Bank Yahav", "bank", "general-1.6", "https://apiportal.yahav.co.il"),
        new FintechMeta("bank_jerusalem", "Bank of Jerusalem", "bank", "general-1.6", "https://apiportal.bankjerusalem.co.il/"),
        new FintechMeta("bank_mercantile", "Mercantile Bank", "bank", "general-1.6", "https://www.mercantile.co.il/MB/openbanking"),
        new FintechMeta("bank_onezero", "One Zero Digital Bank", "bank", "general-1.6", "https://www.onezerobank.com/lp/one_zero_dev_portal/"),
        new FintechMeta("bank_max", "Max", "bank", "general-1.6", "https://developers.max.co.il/max/openbanking"),
        new FintechMeta("card_isracard", "Isracard", "card", "cards-1.6", "https://openbanking.isracardgroup.co.il"),
        new FintechMeta("card_cal", "CAL (Credit Card Online)", "card", "cards-1.6", "https://www.cal-online.co.il/ecredit/financial-terms/dev-portal/"),
        new FintechMeta("payment_bit", "Bit", "payment", "rtp-2.1", "https://developer.bitpay.co.il"),
        new FintechMeta("payment_pepper", "Pepper", "payment", "rtp-2.1", "https://www.pepperopenbanking.co.il"),
        new FintechMeta("sandbox", "Offline sandbox (example)", "sandbox", "general-1.6", "")
    };

    public static FintechMeta? Get(string code) =>
        All.FirstOrDefault(m => string.Equals(m.Code, code, StringComparison.Ordinal));

    internal static string EnvKey(string code) =>
        "FINTECH_" + OAuthProviders.SanitizeKey(code) + "_";

    public static string Env(string code, string suffix) =>
        Environment.GetEnvironmentVariable(EnvKey(code) + suffix) ?? "";

    /// <summary>
    /// Registers every provider as a generic OAuth provider (Layer A). Live mode
    /// stays configuration-only: no provider here carries endpoints or secrets
    /// unless FINTECH_&lt;CODE&gt;_BASE_URL / _CLIENT_ID / _CLIENT_SECRET are set.
    /// </summary>
    public static void RegisterOAuthProviders()
    {
        foreach (var meta in All)
        {
            string baseUrl = Env(meta.Code, "BASE_URL").TrimEnd('/');
            bool sandbox = meta.Kind == "sandbox";
            OAuthProviders.Register(new OAuthProviderConfig(
                Code: meta.Code,
                DisplayName: meta.Name,
                Kind: meta.Kind,
                AuthorizeUrl: sandbox || baseUrl.Length == 0 ? "" : baseUrl + "/oauth2/authorize",
                TokenUrl: sandbox || baseUrl.Length == 0 ? "" : baseUrl + "/oauth2/token",
                RevokeUrl: null,
                DefaultScopes: sandbox ? "" : "AIS accounts balances transactions",
                PkceRequired: true,
                ClientId: Env(meta.Code, "CLIENT_ID"),
                ClientSecret: Env(meta.Code, "CLIENT_SECRET")));
        }
    }
}
