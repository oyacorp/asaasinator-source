// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Payment seam. No payment backend is implemented — these methods are placeholders
/// that return deterministic "not configured" results until real keys/webhooks exist.
/// </summary>
public interface IPaymentProvider
{
    string Id { get; }
    string Label { get; }
    Task<CheckoutResult> CreateCheckoutAsync(string appId, int priceCents, string currency, CancellationToken ct = default);
    Task<bool> VerifyWebhookAsync(string payload, string signature, CancellationToken ct = default);
    Task<Entitlement?> GetEntitlementAsync(string appId, CancellationToken ct = default);
}

/// <summary>
/// Stripe Checkout Sessions adapter. Enable with STRIPE_SECRET_KEY; without it the
/// provider returns a clear "not configured" result and never contacts the network.
/// </summary>
public sealed class StripePaymentProvider : IPaymentProvider
{
    private readonly HttpClient _http;
    public StripePaymentProvider(HttpClient? http = null) => _http = http ?? new HttpClient();
    public string Id => "stripe";
    public string Label => "Stripe";

    public async Task<CheckoutResult> CreateCheckoutAsync(string appId, int priceCents, string currency, CancellationToken ct = default)
    {
        string secret = Environment.GetEnvironmentVariable("STRIPE_SECRET_KEY") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(secret))
            return new CheckoutResult
            {
                Ok = false, Provider = Id, OrderId = "stripe_not_configured_" + appId,
                Message = "Stripe is not configured. Set STRIPE_SECRET_KEY to enable Checkout Sessions."
            };

        try
        {
            var form = new Dictionary<string, string>
            {
                ["mode"] = "payment",
                ["line_items[0][price_data][currency]"] = currency.ToLowerInvariant(),
                ["line_items[0][price_data][product_data][name]"] = "asaasinator app: " + appId,
                ["line_items[0][price_data][unit_amount]"] = Math.Max(1, priceCents).ToString(),
                ["line_items[0][quantity]"] = "1",
                ["success_url"] = "https://example.com/success?session_id={CHECKOUT_SESSION_ID}",
                ["cancel_url"] = "https://example.com/cancel"
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions")
            {
                Content = new FormUrlEncodedContent(form)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new CheckoutResult { Ok = false, Provider = Id, Message = $"Stripe HTTP {(int)response.StatusCode}: {Truncate(body)}" };

            using var json = JsonDocument.Parse(body);
            return new CheckoutResult
            {
                Ok = true, Provider = Id,
                CheckoutUrl = json.RootElement.GetProperty("url").GetString() ?? string.Empty,
                OrderId = json.RootElement.GetProperty("id").GetString() ?? string.Empty,
                Message = "Stripe Checkout session created."
            };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Provider = Id, Message = "Stripe error: " + ex.Message };
        }
    }

    // Webhook verification requires Stripe-Signature parsing and a signing secret;
    // kept as an explicit seam so nothing is silently trusted.
    public Task<bool> VerifyWebhookAsync(string payload, string signature, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task<Entitlement?> GetEntitlementAsync(string appId, CancellationToken ct = default) =>
        Task.FromResult<Entitlement?>(null);

    private static string Truncate(string value) => value.Length <= 300 ? value : value[..300] + "…";
}

/// <summary>
/// PayPal Orders adapter. Enable with PAYPAL_CLIENT_ID + PAYPAL_CLIENT_SECRET.
/// Uses the sandbox by default; set PAYPAL_ENV=live for production.
/// </summary>
public sealed class PayPalPaymentProvider : IPaymentProvider
{
    private readonly HttpClient _http;
    public PayPalPaymentProvider(HttpClient? http = null) => _http = http ?? new HttpClient();
    public string Id => "paypal";
    public string Label => "PayPal";

    public async Task<CheckoutResult> CreateCheckoutAsync(string appId, int priceCents, string currency, CancellationToken ct = default)
    {
        string clientId = Environment.GetEnvironmentVariable("PAYPAL_CLIENT_ID") ?? string.Empty;
        string clientSecret = Environment.GetEnvironmentVariable("PAYPAL_CLIENT_SECRET") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return new CheckoutResult
            {
                Ok = false, Provider = Id, OrderId = "paypal_not_configured_" + appId,
                Message = "PayPal is not configured. Set PAYPAL_CLIENT_ID and PAYPAL_CLIENT_SECRET."
            };

        try
        {
            string host = Environment.GetEnvironmentVariable("PAYPAL_ENV") == "live"
                ? "https://api-m.paypal.com" : "https://api-m.sandbox.paypal.com";

            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, host + "/v1/oauth2/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" })
            };
            tokenRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(clientId + ":" + clientSecret)));
            using var tokenResponse = await _http.SendAsync(tokenRequest, ct).ConfigureAwait(false);
            string tokenBody = await tokenResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!tokenResponse.IsSuccessStatusCode)
                return new CheckoutResult { Ok = false, Provider = Id, Message = $"PayPal auth HTTP {(int)tokenResponse.StatusCode}: {Truncate(tokenBody)}" };
            string token = JsonDocument.Parse(tokenBody).RootElement.GetProperty("access_token").GetString() ?? string.Empty;

            var order = new
            {
                intent = "CAPTURE",
                purchase_units = new[]
                {
                    new { amount = new { currency_code = currency.ToUpperInvariant(), value = (priceCents / 100.0).ToString("0.00") }, description = "asaasinator app: " + appId }
                },
                application_context = new { return_url = "https://example.com/success", cancel_url = "https://example.com/cancel" }
            };
            using var orderRequest = new HttpRequestMessage(HttpMethod.Post, host + "/v2/checkout/orders")
            {
                Content = new StringContent(JsonSerializer.Serialize(order), Encoding.UTF8, "application/json")
            };
            orderRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var orderResponse = await _http.SendAsync(orderRequest, ct).ConfigureAwait(false);
            string orderBody = await orderResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!orderResponse.IsSuccessStatusCode)
                return new CheckoutResult { Ok = false, Provider = Id, Message = $"PayPal order HTTP {(int)orderResponse.StatusCode}: {Truncate(orderBody)}" };

            using var json = JsonDocument.Parse(orderBody);
            string url = string.Empty;
            foreach (var link in json.RootElement.GetProperty("links").EnumerateArray())
                if (link.GetProperty("rel").GetString() == "approve") url = link.GetProperty("href").GetString() ?? string.Empty;

            return new CheckoutResult
            {
                Ok = true, Provider = Id, CheckoutUrl = url,
                OrderId = json.RootElement.GetProperty("id").GetString() ?? string.Empty,
                Message = "PayPal order created."
            };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Provider = Id, Message = "PayPal error: " + ex.Message };
        }
    }

    public Task<bool> VerifyWebhookAsync(string payload, string signature, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task<Entitlement?> GetEntitlementAsync(string appId, CancellationToken ct = default) =>
        Task.FromResult<Entitlement?>(null);

    private static string Truncate(string value) => value.Length <= 300 ? value : value[..300] + "…";
}

public sealed class PaymentService
{
    private readonly Dictionary<string, IPaymentProvider> _providers = new(StringComparer.OrdinalIgnoreCase);

    public PaymentService(HttpClient? http = null)
    {
        Register(new StripePaymentProvider(http));
        Register(new PayPalPaymentProvider(http));
    }

    public IEnumerable<IPaymentProvider> Providers => _providers.Values;

    public void Register(IPaymentProvider provider) => _providers[provider.Id] = provider;

    public IPaymentProvider? Get(string id) =>
        _providers.TryGetValue(id, out var provider) ? provider : null;

    public async Task<CheckoutResult> CheckoutAsync(string appId, string providerId, int priceCents, string currency) =>
        Get(providerId) is { } provider
            ? await provider.CreateCheckoutAsync(appId, priceCents, currency).ConfigureAwait(false)
            : new CheckoutResult { Message = $"Unknown payment provider '{providerId}'." };
}

/// <summary>Publishing a named app requires a publisher key. Validation is a placeholder.</summary>
public static class Publishing
{
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string value = name.Trim().ToLowerInvariant();
        if (value.EndsWith(".faketld", StringComparison.Ordinal)) value = value[..^".faketld".Length];
        return value.Length is >= 2 and <= 48 && value.All(c => char.IsLower(c) || char.IsDigit(c) || c == '-')
               && !value.StartsWith('-') && !value.EndsWith('-');
    }

    /// <summary>
    /// The one slug rule used for every stored name, URI host, package name and
    /// suggested file name. Same rule as ManifestParser.Slug: lowercase, collapse
    /// non-alphanumerics to '-', trim '-', and fall back to "app-&lt;8 hex&gt;"
    /// when nothing readable remains. This keeps asaasinator:// URIs resolvable.
    /// </summary>
    public static string Slug(string? value)
    {
        string text = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (text.EndsWith(".faketld", StringComparison.Ordinal)) text = text[..^".faketld".Length];
        string slug = Regex.Replace(text, "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "app-" + Guid.NewGuid().ToString("N")[..8] : slug;
    }

    public static string NormalizeName(string name) => Slug(name);

    public static string ToUri(string name) => $"asaasinator://{NormalizeName(name)}.faketld";

    /// <summary>
    /// Signed publisher key validation. Set ASA_PUBLISHER_SECRET to enable real checks;
    /// without it, publishing stays disabled with an explicit message.
    /// Key format: asa_&lt;base64url(payload)&gt;.&lt;base64url(hmacsha256)&gt;
    /// </summary>
    public static (bool Ok, string Message) ValidatePublisherKey(string? key)
    {
        string secret = Environment.GetEnvironmentVariable("ASA_PUBLISHER_SECRET") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(secret))
            return (false, "Shipping requires a publisher key. Set ASA_PUBLISHER_SECRET to enable validation.");
        if (string.IsNullOrWhiteSpace(key))
            return (false, "A publisher key is required.");

        string[] parts = key.Trim().Split('.');
        if (parts.Length != 2 || !parts[0].StartsWith("asa_", StringComparison.Ordinal))
            return (false, "Malformed publisher key.");

        try
        {
            byte[] payload = Base64UrlDecode(parts[0][4..]);
            byte[] expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
            byte[] supplied = Base64UrlDecode(parts[1]);
            if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
                return (false, "Publisher key signature is invalid.");

            string owner = Encoding.UTF8.GetString(payload);
            return owner.Length > 0 && owner.Length <= 128
                ? (true, "Publisher key accepted for " + owner + ".")
                : (false, "Publisher key payload is invalid.");
        }
        catch (Exception)
        {
            return (false, "Publisher key could not be decoded.");
        }
    }

    public static string IssuePublisherKey(string owner, string secret)
    {
        byte[] payload = Encoding.UTF8.GetBytes(owner);
        string body = "asa_" + Base64UrlEncode(payload);
        byte[] signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return body + "." + Base64UrlEncode(signature);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        while (padded.Length % 4 != 0) padded += "=";
        return Convert.FromBase64String(padded);
    }
}
