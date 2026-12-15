using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class AppSaveTests
{
    private static AppRegistry Registry(out string db)
    {
        db = Path.Combine(Path.GetTempPath(), "asa-appsave-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(db);
        storage.Initialize();
        var backend = new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore());
        return new AppRegistry(storage, backend);
    }

    [Fact]
    public void Invalid_manifest_is_rejected_and_does_not_create_an_app()
    {
        var registry = Registry(out string db);
        try
        {
            var broken = new AppManifest
            {
                AppId = string.Empty,
                AppName = "A",
                DataSource = new DataSourceSpec { Type = "NONE" },
                Ui = new UiSpec { Html = string.Empty }
            };

            var first = registry.SaveValidated(broken, null);
            Assert.False(first.Ok);
            Assert.Contains("appId is empty.", first.Error, StringComparison.Ordinal);
            Assert.Contains("ui.html is empty.", first.Error, StringComparison.Ordinal);
            Assert.NotEmpty(first.Problems);

            // A second invalid app with the same empty appId must not overwrite/create.
            broken.AppName = "B";
            var second = registry.SaveValidated(broken, null);
            Assert.False(second.Ok);
            Assert.Empty(registry.List());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Valid_manifest_saves_and_slugs_its_app_id()
    {
        var registry = Registry(out string db);
        try
        {
            var valid = new AppManifest
            {
                AppId = "My Cool App",
                AppName = "Cool",
                DataSource = new DataSourceSpec { Type = "NONE" },
                Ui = new UiSpec { Html = "<div id='app-root'>ok</div>" }
            };

            var result = registry.SaveValidated(valid, null);
            Assert.True(result.Ok);
            Assert.NotNull(result.App);
            Assert.Equal("my-cool-app", result.App!.Name);
            Assert.Equal("my-cool-app", valid.AppId);
            Assert.Single(registry.List());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
