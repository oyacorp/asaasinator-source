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

using System.Text;
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Thin client for the Shinena/VerbaMaster PHP backend. Every call degrades gracefully
/// when the backend is offline, so the desktop shell remains usable standalone.
/// </summary>
public sealed class BackendClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _http;
    private readonly SettingsService _settings;
    private readonly CredentialStore _credentials;

    public BackendClient(HttpClient http, SettingsService settings, CredentialStore credentials)
    {
        _http = http;
        _settings = settings;
        _credentials = credentials;
    }

    private string BaseUrl => _settings.BackendUrl.TrimEnd('/');
    private string? Token => _credentials.Get("backend.jwt");

    public async Task<string> HealthAsync(CancellationToken ct = default) =>
        await GetStringAsync("/api/health", ct).ConfigureAwait(false) ?? "backend unreachable";

    public async Task<StorefrontPayload> GetStorefrontAsync(CancellationToken ct = default)
    {
        var store = new StorefrontPayload
        {
            Backend = BaseUrl,
            Sources = SeedCatalog.Sources(),
            Templates = SeedCatalog.Templates(),
            Apps = SeedCatalog.Apps(),
            Models = new LlmCatalog().All.ToList()
        };

        try
        {
            using var response = await _http.GetAsync(BaseUrl + "/api/apps/catalog", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return store;
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var payload = JsonSerializer.Deserialize<StorefrontPayload>(body, Json);
            if (payload is null) return store;

            if (payload.Sources?.Count > 0) store.Sources.AddRange(payload.Sources);
            if (payload.Templates?.Count > 0) store.Templates.AddRange(payload.Templates);
            if (payload.Apps?.Count > 0) store.Apps.AddRange(payload.Apps);
            if (payload.Models?.Count > 0) store.Models = payload.Models;
            return store;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] catalog unavailable: {ex.Message}");
            return store;
        }
    }

    public async Task<List<Entitlement>> GetEntitlementsAsync(CancellationToken ct = default)
    {
        try
        {
            using var request = Authorized(HttpMethod.Get, "/api/entitlements");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new();
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            var result = new List<Entitlement>();
            if (document.RootElement.TryGetProperty("entitlements", out var items))
            {
                foreach (var item in items.EnumerateArray())
                    result.Add(JsonSerializer.Deserialize<Entitlement>(item.GetRawText(), Json) ?? new());
            }
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] entitlements unavailable: {ex.Message}");
            return new();
        }
    }

    public async Task<bool> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { email, password }, Json);
            using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/auth/login")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.TryGetProperty("token", out var token))
            {
                _credentials.Store("backend.jwt", token.GetString() ?? string.Empty);
                return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] login failed: {ex.Message}");
            return false;
        }
    }

    public async Task<CheckoutResult> CheckoutAsync(string appId, string provider, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { appId, provider }, Json);
            using var request = Authorized(HttpMethod.Post, "/api/payments/checkout");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<CheckoutResult>(text, Json) ?? new CheckoutResult
            {
                Message = "Empty response from payment endpoint."
            };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Provider = provider, Message = "Payment endpoint unavailable: " + ex.Message };
        }
    }

    public async Task<CheckoutResult> PublishAsync(string name, string manifestJson, string publisherKey, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { name, manifestJson, publisherKey }, Json);
            using var request = Authorized(HttpMethod.Post, "/api/apps/publish");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            bool ok = response.IsSuccessStatusCode;
            string message = document.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : text;
            return new CheckoutResult { Ok = ok, Message = message, Provider = "backend" };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Message = "Publish endpoint unavailable: " + ex.Message };
        }
    }

    // Roadmap 21: signed-assembly plugin feed. Degrades to an empty list offline.
    public async Task<List<PluginFeedItem>> GetPluginsAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(BaseUrl + "/api/plugins", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new();
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            JsonElement items = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement
                : document.RootElement.TryGetProperty("plugins", out var list) ? list : default;
            if (items.ValueKind != JsonValueKind.Array) return new();
            var result = new List<PluginFeedItem>();
            foreach (var item in items.EnumerateArray())
                result.Add(JsonSerializer.Deserialize<PluginFeedItem>(item.GetRawText(), Json) ?? new());
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] plugin feed unavailable: {ex.Message}");
            return new();
        }
    }

    // Roadmap 21: publish requires the assembly's sha256; the allow-list stays local.
    public async Task<CheckoutResult> PublishPluginAsync(string name, string version, string description, string sha256, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { name, version, description, sha256 }, Json);
            using var request = Authorized(HttpMethod.Post, "/api/plugins");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            string message = document.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : text;
            return new CheckoutResult { Ok = response.IsSuccessStatusCode, Message = message, Provider = "backend" };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Message = "Plugin publish unavailable: " + ex.Message, Provider = "backend" };
        }
    }

    // Roadmap 22: app ratings. Reads work signed-out; rating requires the JWT.
    public async Task<AppRatingSummary?> GetRatingAsync(string app, CancellationToken ct = default)
    {
        try
        {
            using var request = Authorized(HttpMethod.Get, "/api/ratings?app=" + Uri.EscapeDataString(app));
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var summary = JsonSerializer.Deserialize<AppRatingSummary>(body, Json);
            if (summary is not null && summary.App.Length == 0) summary.App = app;
            return summary;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] rating unavailable: {ex.Message}");
            return null;
        }
    }

    public async Task<CheckoutResult> RateAppAsync(string app, int stars, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { app, stars }, Json);
            using var request = Authorized(HttpMethod.Post, "/api/ratings");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            string message = document.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : text;
            return new CheckoutResult { Ok = response.IsSuccessStatusCode, Message = message, Provider = "backend" };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Message = "Rating unavailable: " + ex.Message, Provider = "backend" };
        }
    }

    // Roadmap 22: named app collections, stored against the logged-in account.
    public async Task<List<AppCollection>> GetCollectionsAsync(CancellationToken ct = default)
    {
        try
        {
            using var request = Authorized(HttpMethod.Get, "/api/collections");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new();
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            JsonElement items = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement
                : document.RootElement.TryGetProperty("collections", out var list) ? list : default;
            if (items.ValueKind != JsonValueKind.Array) return new();
            var result = new List<AppCollection>();
            foreach (var item in items.EnumerateArray())
                result.Add(JsonSerializer.Deserialize<AppCollection>(item.GetRawText(), Json) ?? new());
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[backend] collections unavailable: {ex.Message}");
            return new();
        }
    }

    public async Task<CheckoutResult> SaveCollectionAsync(string name, List<string> apps, CancellationToken ct = default)
    {
        try
        {
            string body = JsonSerializer.Serialize(new { name, apps }, Json);
            using var request = Authorized(HttpMethod.Post, "/api/collections");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text);
            string message = document.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : text;
            return new CheckoutResult { Ok = response.IsSuccessStatusCode, Message = message, Provider = "backend" };
        }
        catch (Exception ex)
        {
            return new CheckoutResult { Ok = false, Message = "Collections unavailable: " + ex.Message, Provider = "backend" };
        }
    }

    private HttpRequestMessage Authorized(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path);
        if (!string.IsNullOrEmpty(Token)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
        return request;
    }

    private async Task<string?> GetStringAsync(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(BaseUrl + path, ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
    }
}
