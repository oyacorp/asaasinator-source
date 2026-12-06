using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SandboxTests
{
    [Fact]
    public void Default_mount_mode_is_sandboxed_iframe()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-sandbox-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            Assert.Equal("iframe", new SettingsService(storage).MountMode);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Iframe_uses_opaque_origin_sandbox()
    {
        string shell = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));
        Assert.Contains("setAttribute('sandbox','allow-scripts')", shell);
        Assert.Contains("sandbox=\"\"", shell);
        Assert.DoesNotContain("allow-same-origin", shell);
        Assert.Contains("mountMode:'iframe'", shell);
    }

    [Fact]
    public void Imported_apps_are_forced_into_sandbox_regardless_of_setting()
    {
        string shell = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"));
        Assert.Contains("forceSandbox: true", shell);
        Assert.Contains("forceSandbox || state.mountMode==='iframe'", shell);
    }
}
