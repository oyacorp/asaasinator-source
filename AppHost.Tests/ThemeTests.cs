using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class ThemeTests
{
    private static ThemeService NewService(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), "asa-theme-test-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(path);
        storage.Initialize();
        return new ThemeService(storage);
    }

    private static void Cleanup(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(path)) File.Delete(path);
    }

    [Fact]
    public void Defaults_are_present_and_immutable()
    {
        var service = NewService(out string path);
        try
        {
            var all = service.All();
            Assert.Contains(all, t => t.Id == "browser" && t.Builtin);
            Assert.Contains(all, t => t.Id == "midnight" && t.Builtin);
            Assert.Contains(all, t => t.Id == "dark" && t.Builtin);

            var night = all.First(t => t.Id == "midnight");
            Assert.False(service.Save(night).Success);
            Assert.False(service.Delete("midnight").Success);
            Assert.Equal("#5b8cff", service.All().First(t => t.Id == "midnight").Tokens.Accent);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Duplicate_creates_an_editable_copy_and_original_stays_read_only()
    {
        var service = NewService(out string path);
        try
        {
            var result = service.Duplicate("midnight");
            Assert.True(result.Success, result.Error);
            Assert.False(result.Theme!.Builtin);
            Assert.StartsWith("custom-", result.Theme.Id);
            Assert.Equal("Midnight copy", result.Theme.Name);
            Assert.Equal("#5b8cff", result.Theme.Tokens.Accent);

            var edited = result.Theme;
            edited.Name = "My night";
            edited.Tokens.Accent = "#123456";
            Assert.True(service.Save(edited).Success);

            var saved = service.All().First(t => t.Id == edited.Id);
            Assert.Equal("My night", saved.Name);
            Assert.Equal("#123456", saved.Tokens.Accent);
            Assert.Equal("#5b8cff", service.All().First(t => t.Id == "midnight").Tokens.Accent);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Custom_themes_round_trip_and_can_be_deleted()
    {
        var service = NewService(out string path);
        try
        {
            var created = service.Save(new ThemeDefinition
            {
                Name = "Studio Green",
                Tokens = new ThemeTokens { Accent = "#00ff88", BgGrad = "aurora", Radius = "20px" }
            });
            Assert.True(created.Success, created.Error);
            Assert.Equal("custom-studio-green", created.Theme!.Id);
            Assert.Contains(service.All(), t => t.Id == created.Theme.Id && !t.Builtin);

            Assert.True(service.Delete(created.Theme.Id).Success);
            Assert.DoesNotContain(service.All(), t => t.Id == created.Theme.Id);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Unsafe_token_values_are_rejected()
    {
        var service = NewService(out string path);
        try
        {
            var theme = new ThemeDefinition { Name = "Injection", Tokens = new ThemeTokens() };
            theme.Tokens.Accent = "red;background:url(javascript:alert(1))";
            var result = service.Save(theme);
            Assert.False(result.Success);
            Assert.Contains("hex", result.Error, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(service.All(), t => t.Name == "Injection");

            theme.Tokens.Accent = "#fff";
            theme.Tokens.BgGrad = "url(javascript:alert(1))";
            Assert.False(service.Save(theme).Success);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Duplicate_names_do_not_collide()
    {
        var service = NewService(out string path);
        try
        {
            var first = service.Duplicate("browser");
            var second = service.Duplicate("browser");
            Assert.True(first.Success && second.Success);
            Assert.NotEqual(first.Theme!.Id, second.Theme!.Id);
            Assert.NotEqual(first.Theme.Name, second.Theme.Name);
        }
        finally { Cleanup(path); }
    }
}
