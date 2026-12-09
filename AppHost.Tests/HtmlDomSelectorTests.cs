using System.Net;
using System.Text;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class HtmlDomSelectorTests
{
    private sealed class HtmlHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><body><div id='price' class='price'>42</div></body></html>",
                    Encoding.UTF8, "text/html")
            });
    }

    private static DataService Service() => new(new HttpClient(new HtmlHandler()), allowPrivateHosts: true);

    private static DataSourceSpec Source(string selector) => new()
    {
        Type = "HTML_DOM", Url = "https://example.com/", SelectorOrRegex = selector
    };

    [Fact]
    public async Task Valid_selector_fetches_nodes()
    {
        var result = await Service().FetchAsync(Source(".price"));
        Assert.True(result.Success, result.Error);
        Assert.Contains("\"count\":1", System.Text.Json.JsonSerializer.Serialize(result.Data));
    }

    [Fact]
    public async Task Garbage_selector_fails_with_a_clear_message()
    {
        Assert.Equal(string.Empty, CssSelectorTranslator.ToXPath("!!!bad"));
        var result = await Service().FetchAsync(Source("!!!bad"));
        Assert.False(result.Success);
        Assert.Contains("Invalid selector '!!!bad'", result.Error, StringComparison.Ordinal);
    }
}
