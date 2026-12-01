using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class VersionHistoryTests
{
    [Fact]
    public void Three_saves_record_versions_3_2_1_and_restore_each_manifest()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-version-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var backend = new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore());
            var registry = new AppRegistry(storage, backend);

            var savedAt = new Dictionary<int, string>();
            for (int i = 1; i <= 3; i++)
            {
                var manifest = new AppManifest
                {
                    AppId = "versioned",
                    AppName = "Version " + i,
                    Theme = "browser",
                    DataSource = new DataSourceSpec { Type = "NONE" },
                    Ui = new UiSpec { Html = "<div id='app-root'>v" + i + "</div>" }
                };
                var saved = registry.Save(manifest, "versioned");
                Assert.Equal(i, saved.Version);
                savedAt[i] = saved.UpdatedAt;
            }

            var versions = storage.ListVersions("versioned");
            Assert.Equal(new[] { 3, 2, 1 }, versions.Select(v => v.Version).ToArray());
            Assert.All(versions, v => Assert.Equal(savedAt[v.Version], v.CreatedAt));

            for (int i = 1; i <= 3; i++)
            {
                string? json = storage.GetVersion("versioned", i);
                Assert.NotNull(json);
                using var doc = JsonDocument.Parse(json!);
                Assert.Equal("Version " + i, doc.RootElement.GetProperty("appName").GetString());
                Assert.Contains("v" + i, doc.RootElement.GetProperty("ui").GetProperty("html").GetString());
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
