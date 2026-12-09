using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class OsAppsTests
{
    [Theory]
    [InlineData("calculator")]
    [InlineData("notepad")]
    [InlineData("clock")]
    [InlineData("converter")]
    public void First_party_app_imports_cleanly(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? path = null;
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "examples", name + ".asaapp");
            if (File.Exists(candidate)) { path = candidate; break; }
        }
        Assert.True(path is not null, $"examples/{name}.asaapp not found");
        var (manifest, importedName, tier) = AppPackageService.Import(File.ReadAllText(path!));
        Assert.Equal(name, importedName);
        Assert.Equal(name, manifest.AppId);
        Assert.Equal("free", tier);
        Assert.Contains("id='app-root'", manifest.Ui.Html);
        Assert.NotEmpty(manifest.Ui.Js);
    }
}
