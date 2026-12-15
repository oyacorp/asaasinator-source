using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivacyWipeTests
{
    [Fact]
    public void Wipe_removes_per_app_key_value_storage()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-wipe-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var backend = new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore());
            var registry = new AppRegistry(storage, backend);
            var manifest = new AppManifest
            {
                AppId = "wipe-app-id", AppName = "Wipe", DataSource = new DataSourceSpec { Type = "NONE" },
                Ui = new UiSpec { Html = "<div id='app-root'>x</div>" }
            };
            registry.Save(manifest, "wipe-me");

            var kv = new AppKvStore(db);
            Assert.True(kv.TrySet("wipe-app-id", "secret", "value", out _));

            _ = new FeedService(db); // ensure feed tables exist
            var privacy = new PrivacyService(new LlmCatalog(), db);
            var wipe = privacy.Wipe("wipe-me", true);
            Assert.True(wipe.Ok, wipe.Message);

            Assert.True(kv.TryGet("wipe-app-id", "secret", out string? value, out _));
            Assert.Null(value);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
