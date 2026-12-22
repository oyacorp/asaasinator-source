using Xunit;

namespace AppHost.Tests;

public class StoreSurfaceTests
{
    private static string Shell()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) return File.ReadAllText(candidate).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("wwwroot/index.html");
    }

    // The wallpaper is the page background, so every catalog/Mine row and card
    // must paint its own solid surface - border-only rows let it show through.
    [Fact]
    public void Catalog_rows_and_cards_have_a_solid_background()
    {
        string html = Shell();
        Assert.Contains(".store-row{background:var(--panel);", html);
        Assert.Contains(".card{background:var(--panel);", html);
        Assert.Contains(".panel{background:var(--panel);", html);
        // The old border-only inline row style must not come back.
        Assert.DoesNotContain("style=\"border:1px solid var(--border);border-radius:8px;padding:7px 9px", html);
        // Long labels/URLs wrap instead of overflowing into the next row.
        Assert.Contains("overflow-wrap:anywhere", html);
    }
}
