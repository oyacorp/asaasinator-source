using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivacyTests
{
    [Fact]
    public void Wiping_one_app_leaves_others_untouched()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-privacy-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            _ = new FeedService(db); // ensures feed tables exist
            string stamp = DateTime.UtcNow.ToString("O");
            storage.SaveApp(new StoredApp { Name = "alpha", AppId = "alpha", DisplayName = "Alpha", ManifestJson = "{}", CreatedAt = stamp, UpdatedAt = stamp });
            storage.SaveApp(new StoredApp { Name = "beta", AppId = "beta", DisplayName = "Beta", ManifestJson = "{}", CreatedAt = stamp, UpdatedAt = stamp });
            storage.RecordFetch(new FetchEvent { SourceType = "JSON_API", Host = "example.test", AppId = "alpha", Timestamp = stamp });

            var privacy = new PrivacyService(new LlmCatalog(), db);
            var snapshot = privacy.Snapshot();
            Assert.Equal(2, snapshot.Count);

            var result = privacy.Wipe("alpha", true);
            Assert.True(result.Ok);

            var after = privacy.Snapshot();
            Assert.Single(after);
            Assert.Equal("beta", after[0].Name);
            Assert.NotNull(storage.GetApp("beta"));
            Assert.Null(storage.GetApp("alpha"));
            Assert.False(privacy.Wipe("beta", false).Ok);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Export_redacts_credential_like_query_parameters()
    {
        var manifest = new AppManifest
        {
            AppId = "export-test", AppName = "Export Test",
            DataSource = new DataSourceSpec
            {
                Type = "JSON_API",
                Url = "https://api.example.test/data?api_key=SUPERSECRET&page=1"
            },
            Ui = new UiSpec { Html = "<div id='app-root'>ok</div>" }
        };
        string json = AppPackageService.Export(manifest, "export-test");
        Assert.DoesNotContain("SUPERSECRET", json);
        Assert.Contains("REDACTED", json);
        Assert.Contains("page=1", json);
    }
}
