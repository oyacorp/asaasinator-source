using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SystemAppsTests
{
    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "system-apps"))) return dir.FullName;
        throw new DirectoryNotFoundException("system-apps not found");
    }

    [Theory]
    [InlineData("file-manager", 1)]
    [InlineData("terminal", 2)]
    [InlineData("task-manager", 2)]
    [InlineData("browser", 1)]
    [InlineData("image-viewer", 1)]
    [InlineData("media-player", 1)]
    [InlineData("pdf-viewer", 1)]
    [InlineData("system-settings", 2)]
    [InlineData("screenshot", 2)]
    [InlineData("app-manager", 2)]
    [InlineData("disk-backup", 2)]
    [InlineData("lock-screen", 2)]
    [InlineData("archive", 1)]
    [InlineData("clipboard", 1)]
    [InlineData("on-screen-keyboard", 1)]
    [InlineData("game-plan", 1)]
    public void System_app_package_declares_privilege_and_is_valid(string name, int privilege)
    {
        string path = Path.Combine(FindRepo(), "system-apps", name, name + ".asaapp");
        var app = AppPackageService.ImportPackage(File.ReadAllText(path));
        Assert.Equal(name, app.Name);
        Assert.Equal(privilege, app.Privilege);
        Assert.True(app.System);
        Assert.Empty(app.Manifest.Validate());
    }

    [Fact]
    public void System_service_enforces_privilege_and_workspace_scope()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-sys-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var service = new SystemAppService(storage);
            object? data = service.Execute("unknown", "fileList", JsonDocument.Parse("{}").RootElement, out string error);
            Assert.Null(data);
            Assert.Equal("Unknown app.", error);

            var manifest = new AppManifest { AppId = "files", AppName = "Files",
                DataSource = new DataSourceSpec { Type = "NONE" },
                Ui = new UiSpec { Html = "<div id='app-root'></div>" } };
            var registry = new AppRegistry(storage, new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore()));
            registry.Save(manifest, "files", "free", "os-bundle", 1, true);

            data = service.Execute("files", "fileList", JsonDocument.Parse("{\"path\":\"../../\"}").RootElement, out error);
            Assert.Null(data);
            Assert.Contains("outside", error, StringComparison.OrdinalIgnoreCase);

            data = service.Execute("files", "termExec", JsonDocument.Parse("{\"command\":\"echo ok\"}").RootElement, out error);
            Assert.Null(data);
            Assert.Contains("privilege", error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
