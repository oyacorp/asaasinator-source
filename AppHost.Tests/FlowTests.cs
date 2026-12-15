using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

/// <summary>One end-to-end pass through every layer, without a real LLM key or backend.</summary>
public class FlowTests
{
    [Fact]
    public async Task Generate_save_resolve_fetch_and_storefront_flow()
    {
        int port = FreePort();
        string prefix = $"http://localhost:{port}/";
        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                var ctx = await listener.GetContextAsync();
                byte[] bytes = Encoding.UTF8.GetBytes("{\"items\":[{\"name\":\"QA-OK\"}]}");
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });

        string db = Path.Combine(Path.GetTempPath(), "asa-flow-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var settings = new SettingsService(storage);
            Assert.Equal("browser", settings.Theme);
            // Hermetic: never talk to a backend that happens to run on this machine.
            settings.BackendUrl = "http://127.0.0.1:1";

            var backend = new BackendClient(new HttpClient { Timeout = TimeSpan.FromSeconds(5) }, settings, new CredentialStore());
            var registry = new AppRegistry(storage, backend);
            var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
            var llm = new LlmService(new HttpClient(), catalog);

            // 1. Offline generation with the seeded test model.
            var generated = await llm.GenerateByModelAsync("test-random", "QA flow app", string.Empty);
            Assert.Empty(generated.Validate());

            // 2. Point it at a deterministic local data source and save it.
            generated.DataSource = new DataSourceSpec { Type = "JSON_API", Url = prefix + "json" };
            var saved = registry.Save(generated, "qa-flow", "free");
            Assert.Equal("asaasinator://qa-flow.faketld", Publishing.ToUri(saved.Name));

            // 3. Resolve through the app URI.
            var resolved = registry.ResolveUri(Publishing.ToUri(saved.Name));
            Assert.NotNull(resolved);
            Assert.Equal(generated.AppId, resolved!.AppId);

            // 4. Fetch with a consent-based session header.
            var sessions = new SessionBridge();
            sessions.Set("localhost", "X-QA", "yes");
            var result = await new DataService(null, sessions, allowPrivateHosts: true).FetchAsync(resolved.DataSource);
            Assert.True(result.Success);
            Assert.Contains("QA-OK", JsonSerializer.Serialize(result.Data));
            storage.RecordFetch(new FetchEvent
            {
                SourceType = resolved.DataSource.Type, Host = "localhost", AppId = saved.Name,
                Success = result.Success, ElapsedMs = result.ElapsedMs, Timestamp = DateTime.UtcNow.ToString("O")
            });
            Assert.Single(storage.RecentFetches(5));

            // 5. Storefront seeds are present even with no backend.
            var store = await backend.GetStorefrontAsync();
            Assert.Equal(19, store.Sources.Count);
            Assert.Equal(3, store.Templates.Count);
            Assert.Equal(21, store.Apps.Count);
            Assert.True(store.Models.Count >= 19);

            // 6. Payment placeholders never charge.
            var checkout = await new PaymentService().CheckoutAsync("qa-flow", "stripe", 499, "USD");
            Assert.False(checkout.Ok);
            Assert.Contains("not configured", checkout.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(Publishing.ValidatePublisherKey("test-key").Ok);
        }
        finally
        {
            listener.Stop();
            listener.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
