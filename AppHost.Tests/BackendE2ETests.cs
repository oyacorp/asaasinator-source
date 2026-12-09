// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text;
using System.Text.Json;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

/// <summary>
/// Real e2e: the production BackendClient against a running aSaaSinator backend.
/// Opt-in (set ASA_E2E_BACKEND_URL, e.g. http://127.0.0.1:8080) so the normal
/// suite stays green without a server. Start it with:
///   php -S 127.0.0.1:8080 -t backend/www backend/www/router.php
/// </summary>
public class BackendE2ETests
{
    [Fact]
    public async Task Client_roundtrip_against_the_real_backend()
    {
        string baseUrl = (Environment.GetEnvironmentVariable("ASA_E2E_BACKEND_URL") ?? "").TrimEnd('/');
        if (baseUrl.Length == 0) return; // opt-in only

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        try
        {
            using var health = await http.GetAsync(baseUrl + "/api/health");
            if (!health.IsSuccessStatusCode) return; // backend not running
        }
        catch (HttpRequestException) { return; }

        long stamp = DateTime.UtcNow.Ticks % 1_000_000_000;
        string email = $"e2e{stamp}@example.com";
        string username = $"e2e{stamp}";
        using (var register = await http.PostAsync(baseUrl + "/api/auth/register",
            new StringContent(JsonSerializer.Serialize(new { username, email, password = "password123" }),
                Encoding.UTF8, "application/json")))
            Assert.True(register.IsSuccessStatusCode, await register.Content.ReadAsStringAsync());

        string db = Path.Combine(Path.GetTempPath(), "asa-e2e-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var settings = new SettingsService(storage) { BackendUrl = baseUrl };
            var client = new BackendClient(http, settings, new CredentialStore(Path.GetTempPath()));

            // Sign in through the real client.
            Assert.True(await client.LoginAsync(email, "password123"));
            Assert.False(await client.LoginAsync(email, "wrong-password"));

            // Catalog: real endpoint the shell uses (/api/apps/catalog).
            var store = await client.GetStorefrontAsync();
            Assert.Equal(baseUrl, store.Backend);
            Assert.NotEmpty(store.Sources); // local seeds are always merged in

            // Entitlements: authenticated call succeeds and parses.
            Assert.Empty(await client.GetEntitlementsAsync());

            // Ratings round trip (app comes from the body).
            string app = "e2eapp" + stamp;
            Assert.True((await client.RateAppAsync(app, 5)).Ok);
            var summary = await client.GetRatingAsync(app);
            Assert.NotNull(summary);
            Assert.Equal(5, summary!.Average, 3);
            Assert.Equal(1, summary.Count);
            Assert.False((await client.RateAppAsync(app, 4)).Ok); // one rating per user

            // Collections round trip.
            string collection = "E2E " + app;
            Assert.True((await client.SaveCollectionAsync(collection, new List<string> { "asaasinator://a.faketld" })).Ok);
            var collections = await client.GetCollectionsAsync();
            Assert.Contains(collections, c => c.Name == collection);

            // Plugin feed round trip.
            string plugin = "e2e-plugin-" + stamp;
            string sha = new string('a', 64);
            Assert.True((await client.PublishPluginAsync(plugin, "1.0.0", "e2e plugin", sha)).Ok);
            Assert.Contains(await client.GetPluginsAsync(), p => p.Name == plugin && p.Sha256 == sha);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
