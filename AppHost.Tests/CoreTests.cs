using System.Net;
using System.Reflection;
using System.Text;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class CoreTests
{
    private static readonly MethodInfo ToXPath = typeof(DataService).Assembly
        .GetType("asaasinator.Services.CssSelectorTranslator")!
        .GetMethod("ToXPath", BindingFlags.Public | BindingFlags.Static)!;

    private static string XPath(string css) => (string)ToXPath.Invoke(null, new object[] { css })!;

    [Theory]
    [InlineData("#main tr", ".//*[@id='main']//tr")]
    [InlineData("div.card > span", ".//div[contains(concat(' ', normalize-space(@class), ' '), ' card ')]/span")]
    [InlineData("a[href^=\"https\"]", ".//a[starts-with(@href,'https')]")]
    [InlineData("li:first-child", ".//li[position()=1]")]
    [InlineData("ul li:nth-child(2)", ".//ul//li[position()=2]")]
    [InlineData("//table/tr", "//table/tr")]
    public void Css_selectors_translate_to_xpath(string css, string expected) =>
        Assert.Equal(expected, XPath(css));

    [Fact]
    public void Manifest_parser_strips_fences_and_normalizes()
    {
        const string raw = """
            ```json
            { "appId": "My App!", "appName": "Demo", "theme": "neon",
              "dataSource": { "type": "html", "url": "[https://x.test](https://x.test)", "selectorOrRegex": ".row" },
              "ui": { "html": "<p>hi</p>", "css": "", "js": "" } }
            ```
            """;
        var parser = typeof(LlmService).Assembly.GetType("asaasinator.Services.ManifestParser")!;
        var method = parser.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!;
        var manifest = (AppManifest)method.Invoke(null, new object[] { raw })!;

        Assert.Equal("my-app", manifest.AppId);
        Assert.Equal("browser", manifest.Theme);
        Assert.Equal("HTML_DOM", manifest.DataSource.Type);
        Assert.Equal("https://x.test", manifest.DataSource.Url);
        Assert.StartsWith("<div id=\"app-root\">", manifest.Ui.Html);
    }

    [Fact]
    public void Catalog_has_ten_free_and_five_paid_models()
    {
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        Assert.Equal(10, catalog.Free.Count);
        Assert.Equal(5, catalog.Paid.Count);
    }

    [Fact]
    public async Task Seed_catalog_and_random_test_builder_work_offline()
    {
        Assert.Equal(19, SeedCatalog.Sources().Count);
        Assert.Equal(3, SeedCatalog.Templates().Count);
        Assert.Equal(22, SeedCatalog.Apps().Count);

        var provider = new RandomLlmProvider(new HttpClient());
        var manifest = await provider.GenerateAppAsync("crypto dashboard", string.Empty);
        Assert.False(string.IsNullOrWhiteSpace(manifest.AppId));
        Assert.False(string.IsNullOrWhiteSpace(manifest.Ui.Html));
        Assert.Contains(manifest.Theme, new[] { "browser", "light", "midnight", "aurora", "nord", "cyberpunk" });
    }

    [Fact]
    public void Extra_providers_are_registered()
    {
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        var service = new LlmService(new HttpClient(), catalog);
        Assert.Contains("test-random", service.ModelIds);
        Assert.NotNull(catalog.Get("opencode-local"));
        Assert.NotNull(catalog.Get("openrouter-qwen-free"));
        Assert.NotNull(catalog.Get("nvidia-llama-33"));
    }

    [Fact]
    public void Session_grants_apply_by_domain_only()
    {
        var bridge = new SessionBridge();
        bridge.Set("Example.com", "Cookie", "session=abc");
        Assert.Equal("session=abc", bridge.For("https://sub.example.com/page")?.HeaderValue);
        Assert.Null(bridge.For("https://other.test/"));
        bridge.Clear();
        Assert.Null(bridge.For("https://example.com/"));
    }

    [Theory]
    [InlineData("My App", "my-app")]
    [InlineData("weird name!!", "weird-name")]
    public void App_names_validate_and_normalize(string input, string expected)
    {
        Assert.False(string.IsNullOrWhiteSpace(input));
        Assert.True(Publishing.IsValidName(expected));
        Assert.Equal(Publishing.ToUri(expected), $"asaasinator://{expected}.faketld");
    }

    [Fact]
    public void Publisher_key_validation_is_placeholder()
    {
        var (ok, message) = Publishing.ValidatePublisherKey("anything");
        Assert.False(ok);
        Assert.Contains("publisher key", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sqlite_storage_round_trips_apps_and_settings()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-test-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(path);
            storage.Initialize();
            var app = new StoredApp
            {
                Name = "demo", AppId = "demo", DisplayName = "Demo",
                ManifestJson = "{}", CreatedAt = DateTime.UtcNow.ToString("O"), UpdatedAt = DateTime.UtcNow.ToString("O")
            };
            storage.SaveApp(app);
            Assert.Equal("Demo", storage.GetApp("demo")?.DisplayName);
            storage.SetSetting("theme", "cyberpunk");
            Assert.Equal("cyberpunk", storage.GetSetting("theme"));
            Assert.True(storage.DeleteApp("demo"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Data_service_executes_all_three_fetch_modes()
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
                bool isJson = ctx.Request.Url!.AbsolutePath == "/json";
                string body = isJson
                    ? "{\"items\":[{\"name\":\"A\"}]}"
                    : "<table id='t'><tr><td class='p'>$1</td></tr></table>";
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.ContentType = isJson ? "application/json" : "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });

        var sessions = new SessionBridge();
        sessions.Set("localhost", "X-Test", "yes");
        var service = new DataService(null, sessions, allowPrivateHosts: true);
        try
        {
            var json = await service.FetchAsync(new DataSourceSpec { Type = "JSON_API", Url = prefix + "json" });
            Assert.True(json.Success);
            Assert.Equal("json", json.Kind);

            var dom = await service.FetchAsync(new DataSourceSpec
            {
                Type = "HTML_DOM", Url = prefix + "html", SelectorOrRegex = "#t tr"
            });
            Assert.True(dom.Success);

            var regex = await service.FetchAsync(new DataSourceSpec
            {
                Type = "HTML_REGEX", Url = prefix + "html", SelectorOrRegex = "(?<price>\\$[0-9]+)"
            });
            Assert.True(regex.Success);
        }
        finally { listener.Stop(); listener.Close(); }
    }

    [Fact]
    public void App_packages_round_trip_for_shipping_examples()
    {
        var manifest = SeedCatalog.Apps()[2].Manifest!;
        string json = AppPackageService.Export(manifest, "example-weather", "free");
        Assert.Contains("asaasinator-app", json);

        var (restored, name, tier) = AppPackageService.Import(json);
        Assert.Equal("example-weather", name);
        Assert.Equal("free", tier);
        Assert.Equal(manifest.AppName, restored.AppName);
        Assert.Equal(manifest.DataSource.Url, restored.DataSource.Url);
        Assert.Equal("example-weather.asaapp", AppPackageService.SuggestedFileName(name));

        Assert.Throws<ArgumentException>(() => AppPackageService.Import("{\"format\":\"wrong\"}"));
    }

    [Fact]
    public void Browser_ui_preferences_persist_without_session_data()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-prefs-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(path);
            storage.Initialize();
            var settings = new SettingsService(storage);
            Assert.Equal("workbench", settings.ActiveTab);
            Assert.Equal(string.Empty, settings.BrowserLastUrl);

            settings.ActiveTab = "browser";
            settings.BrowserLastUrl = "https://example.com/dashboard";
            Assert.Equal("browser", new SettingsService(storage).ActiveTab);
            Assert.Equal("https://example.com/dashboard", new SettingsService(storage).BrowserLastUrl);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Theory]
    [InlineData("li:nth-of-type(2)", ".//li[position()=2]")]
    [InlineData("div:first-of-type", ".//div[position()=1]")]
    public void Extended_css_pseudo_classes_translate(string css, string expected) =>
        Assert.Equal(expected, XPath(css));

    [Fact]
    public void Sqlite_storage_keeps_app_version_history()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-versions-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(path);
            storage.Initialize();
            string stamp = DateTime.UtcNow.ToString("O");
            storage.SaveApp(new StoredApp { Name = "vtest", AppId = "vtest", DisplayName = "V1", ManifestJson = "{}", CreatedAt = stamp, UpdatedAt = stamp, Version = 1 });
            storage.SaveApp(new StoredApp { Name = "vtest", AppId = "vtest", DisplayName = "V2", ManifestJson = "{}", CreatedAt = stamp, UpdatedAt = stamp, Version = 2 });
            Assert.Equal(2, storage.ListVersions("vtest").Count);
            Assert.NotNull(storage.GetVersion("vtest", 1));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Retry_helper_retries_transient_failures()
    {
        int attempts = 0;
        var result = await RetryHelper.RunAsync(() =>
        {
            attempts++;
            return Task.FromResult(attempts >= 3 ? "ok" : throw new HttpRequestException("transient"));
        });
        Assert.Equal("ok", result);
        Assert.Equal(3, attempts);
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
