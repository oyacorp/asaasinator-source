using System.Net;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class UpdateServiceTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? Url { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "asa-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task Ship_json_repo_is_used_for_the_release_request()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "ship.json"), "{\"repo\":\"newowner/newrepo\"}");
            var handler = new CaptureHandler();
            var service = new UpdateService(new HttpClient(handler), dir);

            Assert.Equal("newowner/newrepo", service.Repo);
            await service.CheckAsync();
            Assert.Equal("https://api.github.com/repos/newowner/newrepo/releases/latest", handler.Url);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Config_repo_is_used_when_ship_json_has_none()
    {
        string dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "config"));
            File.WriteAllText(Path.Combine(dir, "config", "site.json"), "{\"updateRepo\":\"configowner/configrepo\"}");
            var service = new UpdateService(null, dir);
            Assert.Equal("configowner/configrepo", service.Repo);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Fallback_repo_is_used_when_nothing_is_configured()
    {
        string dir = TempDir();
        try
        {
            var service = new UpdateService(null, dir);
            Assert.Equal(UpdateService.FallbackRepo, service.Repo);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
