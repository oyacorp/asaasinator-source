using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivateUrlWarningTests
{
    private static string Package(string url) =>
        "{\"format\":\"asaasinator-app\",\"version\":2,\"name\":\"network-app\"," +
        "\"manifest\":{\"appId\":\"network-app\",\"appName\":\"Network\",\"theme\":\"browser\"," +
        "\"dataSource\":{\"type\":\"JSON_API\",\"url\":\"" + url + "\",\"selectorOrRegex\":\"\"}," +
        "\"ui\":{\"html\":\"<div id=app-root>x</div>\"}}}";

    [Theory]
    [InlineData("http://127.0.0.1:1/data")]
    [InlineData("http://localhost/api")]
    [InlineData("http://10.0.0.5/api")]
    [InlineData("http://172.16.2.3/api")]
    [InlineData("http://192.168.1.10/api")]
    [InlineData("https://printer.local/api")]
    public void Private_data_sources_warn_before_install(string url)
    {
        var preview = AppPackageService.Inspect(Package(url));
        Assert.Contains(preview.Warnings, w => w.Contains("local/private", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Public_data_sources_do_not_warn()
    {
        var preview = AppPackageService.Inspect(Package("https://api.coingecko.com/api/v3/ping"));
        Assert.DoesNotContain(preview.Warnings, w => w.Contains("local/private", StringComparison.OrdinalIgnoreCase));
    }
}
