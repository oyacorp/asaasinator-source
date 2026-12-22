using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivilegedManifestTests
{
    private static AppManifest App(AppPrivilegeSpec? privilege) => new()
    {
        AppId = "priv-test",
        AppName = "Priv test",
        Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE", Url = "", SelectorOrRegex = "" },
        Ui = new UiSpec { Html = "<div id='app-root'></div>", Css = "", Js = "" },
        Privilege = privilege
    };

    [Fact]
    public void Approved_allowlist_entries_pass() =>
        Assert.Empty(App(new AppPrivilegeSpec { Tier = "sandboxed", Allowlist = { "display", "fonts" } }).Validate());

    // (4) No app manifest can request root or pkexec directly.
    [Theory]
    [InlineData("root")]
    [InlineData("system")]
    [InlineData("pkexec")]
    [InlineData("admin")]
    [InlineData("")]
    public void Root_or_unknown_tiers_are_rejected(string tier) =>
        Assert.Contains(App(new AppPrivilegeSpec { Tier = tier }).Validate(),
            p => p.Contains("privilege.tier", StringComparison.Ordinal));

    // (2) Anything outside the shell-approved list is rejected with a clear error.
    [Theory]
    [InlineData("network")]
    [InlineData("home")]
    [InlineData("../../etc/shadow")]
    [InlineData("/etc/shadow")]
    public void Unapproved_or_path_like_allowlist_entries_are_rejected(string entry) =>
        Assert.Contains(App(new AppPrivilegeSpec { Tier = "sandboxed", Allowlist = { entry } }).Validate(),
            p => p.Contains("privilege.allowlist", StringComparison.Ordinal));

    [Fact]
    public void Duplicates_and_excess_entries_are_rejected()
    {
        Assert.Contains(App(new AppPrivilegeSpec { Tier = "sandboxed", Allowlist = { "display", "display" } }).Validate(),
            p => p.Contains("duplicated", StringComparison.Ordinal));
        var many = new AppPrivilegeSpec { Tier = "sandboxed" };
        for (int i = 0; i <= PrivilegedAllowlist.MaxEntries; i++) many.Allowlist.Add("display");
        Assert.Contains(App(many).Validate(), p => p.Contains("more than", StringComparison.Ordinal));
    }

    [Fact]
    public void The_registry_rejects_a_package_outside_the_approved_list()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-priv-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var registry = new AppRegistry(storage,
                new BackendClient(new HttpClient(), new SettingsService(storage), new CredentialStore()));
            var result = registry.SaveValidated(
                App(new AppPrivilegeSpec { Tier = "sandboxed", Allowlist = { "network" } }), "priv-test");
            Assert.False(result.Ok);
            Assert.Contains("privilege.allowlist", result.Error, StringComparison.Ordinal);
            Assert.Contains("not approved", result.Error, StringComparison.Ordinal);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Allowlist_resolves_only_to_shell_owned_paths()
    {
        Assert.Contains("/etc/fonts", PrivilegedAllowlist.Resolve(new[] { "fonts" }, ""));
        Assert.Throws<ArgumentException>(() => PrivilegedAllowlist.Resolve(new[] { "network" }, ""));
    }
}
