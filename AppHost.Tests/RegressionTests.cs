// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class RegressionTests
{
    // G4 regression: oversized model output is rejected before it reaches storage.
    [Fact]
    public void G4_manifest_caps_reject_oversized_payloads()
    {
        var manifest = new AppManifest
        {
            AppId = "demo",
            AppName = "Demo",
            DataSource = new DataSourceSpec { Type = "NONE" },
            Ui = new UiSpec { Html = "<div id='app-root'></div>", Js = new string('a', 2_000_001) }
        };
        Assert.Contains(manifest.Validate(), p => p.Contains("ui.js"));

        manifest.Ui.Js = "function mount(ctx){}";
        Assert.Empty(manifest.Validate());
    }

    // H11 regression: deleting an app removes its versions and stored data.
    [Fact]
    public void H11_delete_app_removes_owned_data()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-del-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(path);
            storage.Initialize();
            storage.SaveApp(new StoredApp
            {
                Name = "demo", AppId = "demo", DisplayName = "Demo", ManifestJson = "{}",
                CreatedAt = DateTime.UtcNow.ToString("O"), UpdatedAt = DateTime.UtcNow.ToString("O")
            });
            storage.SaveVersion("demo", 1, "{}", DateTime.UtcNow.ToString("O"));
            Assert.Single(storage.ListVersions("demo"));

            Assert.True(storage.DeleteApp("demo"));
            Assert.Null(storage.GetApp("demo"));
            Assert.Empty(storage.ListVersions("demo"));

            // Deleting a missing app is not a success.
            Assert.False(storage.DeleteApp("demo"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
