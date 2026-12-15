using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class DevFsTests
{
    private static (DevFileSystemService Service, string Path) NewService(bool storedOn = false, string? storedRoot = null)
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-devfs-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(path);
        storage.Initialize();
        if (storedOn) storage.SetSetting("devFsAccess", "True");
        if (storedRoot is not null) storage.SetSetting("devFsRoot", storedRoot);
        return (new DevFileSystemService(storage), path);
    }

    private static void Cleanup(string db)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(db)) File.Delete(db);
    }

    [Fact]
    public void Fresh_install_is_off_and_arbitrary_paths_are_denied()
    {
        var (service, db) = NewService();
        try
        {
            Assert.False(service.Enabled);
            Assert.False(service.IsAllowed(Path.Combine(Path.GetTempPath(), "win.ini"), out string error));
            Assert.Contains("denied", error, StringComparison.OrdinalIgnoreCase);
            var result = service.Read(Path.Combine(Path.GetTempPath(), "win.ini"));
            Assert.False(result.Success);
            Assert.False(result.Error.Contains("Filesystem error", StringComparison.OrdinalIgnoreCase));
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public void Stored_on_without_a_valid_root_is_not_trusted()
    {
        string missing = Path.Combine(Path.GetTempPath(), "asa-missing-" + Guid.NewGuid().ToString("N"));
        var (service, db) = NewService(storedOn: true, storedRoot: missing);
        try
        {
            Assert.False(service.Enabled);
            Assert.Equal(string.Empty, service.Root);
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public void Opt_in_root_allows_inside_and_denies_outside_and_dotdot()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-root-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "asa-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        var (service, db) = NewService();
        try
        {
            Assert.False(service.SetRoot(root, out _)); // off until enabled
            service.Enable();
            Assert.True(service.SetRoot(root, out string error), error);
            Assert.True(service.Enabled);

            string inside = Path.Combine(root, "note.txt");
            Assert.True(service.Write(inside, "hello").Success);
            Assert.Equal("hello", service.Read(inside).Content);

            string escape = Path.Combine(root, "..", Path.GetFileName(outside), "secret.txt");
            Assert.False(service.IsAllowed(escape, out _));
            Assert.False(service.Read(Path.Combine(outside, "secret.txt")).Success);
            Assert.False(service.Write(escape, "x").Success);
        }
        finally
        {
            Cleanup(db);
            Directory.Delete(root, true);
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public void Drive_and_home_roots_are_rejected()
    {
        var (service, db) = NewService();
        try
        {
            service.Enable();
            Assert.False(service.SetRoot(Path.GetPathRoot(Path.GetTempPath()), out _));
            Assert.False(service.SetRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), out _));
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public void Disable_clears_the_root_immediately()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (service, db) = NewService();
        try
        {
            service.Enable();
            Assert.True(service.SetRoot(root, out _));
            service.Disable();
            Assert.False(service.Enabled);
            Assert.Equal(string.Empty, service.Root);
            Assert.False(service.IsAllowed(Path.Combine(root, "note.txt"), out _));
        }
        finally { Cleanup(db); Directory.Delete(root, true); }
    }

    [Fact]
    public void Symlink_escape_is_denied()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-root-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "asa-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        string link = Path.Combine(root, "link");
        try { Directory.CreateSymbolicLink(link, outside); }
        catch (Exception) { Directory.Delete(root, true); Directory.Delete(outside, true); return; }

        var (service, db) = NewService();
        try
        {
            service.Enable();
            Assert.True(service.SetRoot(root, out _));
            string viaLink = Path.Combine(link, "secret.txt");
            Assert.False(service.IsAllowed(viaLink, out _));
            Assert.False(service.Read(viaLink).Success);
        }
        finally
        {
            Cleanup(db);
            Directory.Delete(link);
            Directory.Delete(root, true);
            Directory.Delete(outside, true);
        }
    }
}
