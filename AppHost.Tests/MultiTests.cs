using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class MultiTests
{
    [Fact]
    public async Task Json_multi_fetches_each_endpoint_and_keeps_them_labeled()
    {
        var handler = new TwoEndpointHandler();
        var service = new DataService(new HttpClient(handler), allowPrivateHosts: true);
        var source = new DataSourceSpec
        {
            Type = "JSON_MULTI",
            Url = """["https://a.test/data","https://b.test/data"]"""
        };

        var result = await service.FetchAsync(source);
        Assert.True(result.Success, result.Error);
        Assert.Equal("json_multi", result.Kind);

        string json = JsonSerializer.Serialize(result.Data, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
        Assert.Contains("a.test/data", json);
        Assert.Contains("b.test/data", json);

        string hosts = RefreshPolicy.Describe(source);
        Assert.Contains("a.test", hosts);
        Assert.Contains("b.test", hosts);
    }

    [Fact]
    public void Multi_url_is_validated_by_manifest_rules()
    {
        var manifest = new AppManifest
        {
            AppId = "multi", AppName = "Multi",
            DataSource = new DataSourceSpec { Type = "JSON_MULTI", Url = """["https://a.test"]""" },
            Ui = new UiSpec { Html = "<div id='app-root'>x</div>" }
        };
        Assert.Empty(manifest.Validate());
    }

    private sealed class TwoEndpointHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.RequestUri!.Host.StartsWith("a.") ? "{\"a\":1}" : "{\"b\":2}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
