using System.Net;
using System.Text;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class OllamaTests
{
    [Fact]
    public async Task Detects_only_installed_models_without_downloading()
    {
        var handler = new FakeHandler(req =>
            req.RequestUri!.AbsolutePath.EndsWith("/api/tags")
                ? """{"models":[{"name":"llama3.2:latest","size":2019393189,"details":{"family":"llama","parameter_size":"3B"}}]}"""
                : "{}");
        var service = new OllamaService(new HttpClient(handler));

        var models = await service.ListModelsAsync();
        Assert.Single(models);
        Assert.Equal("llama3.2:latest", models[0].Name);
        Assert.Equal("3B", models[0].ParameterSize);
        Assert.DoesNotContain(handler.Requests, u => u.Contains("/api/pull"));
    }

    [Fact]
    public async Task Generates_from_local_daemon_response()
    {
        var manifest = SeedCatalog.HelloWorld();
        string response = System.Text.Json.JsonSerializer.Serialize(new
        {
            model = "llama3.2",
            response = System.Text.Json.JsonSerializer.Serialize(manifest)
        });
        var handler = new FakeHandler(_ => response);
        var info = new LlmModelInfo { Id = "ollama-local", Protocol = "ollama-generate", BaseUrl = "http://localhost:11434", Model = "llama3.2" };

        var result = await new OllamaProvider(new HttpClient(handler), info)
            .GenerateAppAsync("hello world", string.Empty);

        Assert.Equal("Hello World", result.AppName);
        Assert.Contains(handler.Requests, u => u.EndsWith("/api/generate"));
    }

    [Fact]
    public async Task Fixture_supports_generate_save_reopen_without_network()
    {
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        var llm = new LlmService(new HttpClient(), catalog);
        var manifest = await llm.GenerateByModelAsync("ollama-fixture", "hello world", string.Empty);
        Assert.Equal("hello-world", manifest.AppId);

        string db = Path.Combine(Path.GetTempPath(), "asa-ollama-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var registry = new AppRegistry(storage, new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore()));
            var saved = registry.Save(manifest, "hello-world", "free", "ollama-fixture");
            Assert.Equal("asaasinator://hello-world.faketld", Publishing.ToUri(saved.Name));
            var reopened = registry.ResolveUri(Publishing.ToUri(saved.Name));
            Assert.NotNull(reopened);
            Assert.Equal(manifest.AppName, reopened!.AppName);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string> _response;
        public List<string> Requests { get; } = new();
        public FakeHandler(Func<HttpRequestMessage, string> response) => _response = response;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_response(request), Encoding.UTF8, "application/json")
            });
        }
    }
}
