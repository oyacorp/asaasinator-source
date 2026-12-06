using System.Net;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class RefreshTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, RefreshPolicy.MinSeconds)]
    [InlineData(60, 60)]
    [InlineData(99999, RefreshPolicy.MaxSeconds)]
    public void Intervals_are_bounded_and_off_by_default(int requested, int expected) =>
        Assert.Equal(expected, RefreshPolicy.Normalize(requested));

    [Fact]
    public void Backoff_is_bounded()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), RefreshPolicy.RetryDelay(0));
        Assert.Equal(TimeSpan.FromSeconds(2), RefreshPolicy.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(4), RefreshPolicy.RetryDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(30), RefreshPolicy.RetryDelay(20));
    }

    [Fact]
    public void Disclosure_mentions_host_and_selector()
    {
        var source = new DataSourceSpec
        {
            Type = "HTML_DOM", Url = "https://example.test/list", SelectorOrRegex = "table tr"
        };
        string text = RefreshPolicy.Describe(source);
        Assert.Contains("example.test", text);
        Assert.Contains("table tr", text);
        Assert.Equal("no network access", RefreshPolicy.Describe(new DataSourceSpec { Type = "NONE" }));
    }

    [Fact]
    public async Task Repeated_failures_stop_with_a_bounded_result()
    {
        var handler = new AlwaysFailingHandler();
        var service = new DataService(new HttpClient(handler), allowPrivateHosts: true);
        var result = await service.FetchAsync(new DataSourceSpec { Type = "JSON_API", Url = "http://localhost:1/data" });

        Assert.False(result.Success);
        Assert.Contains("HTTP", result.Error);
        Assert.True(handler.Calls <= RefreshPolicy.MaxAttempts + 1,
            $"unbounded requests: {handler.Calls}");
    }

    private sealed class AlwaysFailingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("fixture failure")
            });
        }
    }
}
