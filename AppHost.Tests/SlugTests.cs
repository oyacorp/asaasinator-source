using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SlugTests
{
    private static AppManifest Manifest(string appId) => new()
    {
        AppId = appId,
        AppName = "Slug test",
        Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE" },
        Ui = new UiSpec { Html = "<div id='app-root'>ok</div>" }
    };

    private static AppRegistry Registry(out string db)
    {
        db = Path.Combine(Path.GetTempPath(), "asa-slug-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(db);
        storage.Initialize();
        var backend = new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore());
        return new AppRegistry(storage, backend);
    }

    [Fact]
    public void Weird_requested_name_is_slugged_and_round_trips_through_uri()
    {
        var registry = Registry(out string db);
        try
        {
            var saved = registry.Save(Manifest("My Cool App"), "!!");
            Assert.Equal("my-cool-app", saved.Name);
            Assert.True(Publishing.IsValidName(saved.Name));

            string uri = Publishing.ToUri(saved.Name);
            Assert.Equal("asaasinator://my-cool-app.faketld", uri);
            Assert.NotNull(registry.ResolveUri(uri));
            Assert.NotNull(registry.FindByName("My Cool App"));
            Assert.True(registry.Delete("My Cool App"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Import_slugs_both_package_name_and_manifest_app_id()
    {
        const string json = """
            {"format":"asaasinator-app","version":2,"name":"!!",
             "manifest":{"appId":"My Cool App","appName":"X",
             "dataSource":{"type":"NONE"},
             "ui":{"html":"<div id=app-root>x</div>"}}}
            """;

        var (manifest, name, _) = AppPackageService.Import(json);
        Assert.Equal("my-cool-app", name);
        Assert.Equal("my-cool-app", manifest.AppId);
    }

    [Theory]
    [InlineData("My App/v2", "my-app-v2.asaapp")]
    public void Suggested_file_name_is_a_safe_slug(string input, string expected)
    {
        Assert.Equal(expected, AppPackageService.SuggestedFileName(input));
    }

    [Fact]
    public void Suggested_file_name_never_contains_a_path_or_dot_dot()
    {
        string name = AppPackageService.SuggestedFileName("..");
        Assert.EndsWith(".asaapp", name);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain('\\', name);
        Assert.StartsWith("app-", name);
        Assert.Equal(4 + 8 + ".asaapp".Length, name.Length);
    }
}
