using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class DevFsHardeningTests
{
    private static DevFileSystemService Service()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-devfs-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(db);
        storage.Initialize();
        return new DevFileSystemService(storage);
    }

    [Fact]
    public void Browser_profile_is_not_available_even_though_data_dir_is()
    {
        var service = Service();
        Assert.False(service.Enabled); // feature off

        Assert.True(service.IsAllowed(Path.Combine(AppPaths.DataDir, "notes.txt"), out _));
        Assert.False(service.IsAllowed(Path.Combine(AppPaths.DataDir, "browser-profile"), out string error));
        Assert.Contains("browser logins", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Choosing_the_data_dir_as_root_still_hides_credentials()
    {
        string dir = Path.Combine(Path.GetTempPath(), "asa-devfs-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string db = Path.Combine(dir, "state.sqlite");
        var storage = new SqliteStorage(db);
        storage.Initialize();
        var service = new DevFileSystemService(storage);
        service.Enable();
        Assert.True(service.SetRoot(dir, out string error), error);

        Assert.False(service.IsAllowed(Path.Combine(AppPaths.DataDir, "credentials.enc"), out _));
        Assert.False(service.IsAllowed(Path.Combine(AppPaths.DataDir, "browser-profile"), out _));
        Assert.True(service.IsAllowed(Path.Combine(AppPaths.DataDir, "notes.txt"), out _));
    }

    [Fact]
    public void Enabled_state_and_valid_root_are_restored_after_restart()
    {
        string dir = Path.Combine(Path.GetTempPath(), "asa-devfs-persist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string db = Path.Combine(dir, "state.sqlite");
        var storage = new SqliteStorage(db);
        storage.Initialize();
        var first = new DevFileSystemService(storage);
        first.Enable();
        Assert.True(first.SetRoot(dir, out string error), error);

        var restarted = new DevFileSystemService(storage);
        Assert.True(restarted.Enabled);
        Assert.Equal(dir, restarted.Root);
    }

    [Fact]
    public void Encrypted_credential_file_is_not_available_to_dev_fs()
    {
        var service = Service();
        Assert.False(service.IsAllowed(Path.Combine(AppPaths.DataDir, "credentials.enc"), out string error));
        Assert.Contains("credentials", error, StringComparison.OrdinalIgnoreCase);
    }
}
