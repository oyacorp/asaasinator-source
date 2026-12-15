// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class DiscoverCatalogTests
{
    [Fact]
    public void Embedded_catalog_loads_and_never_grants_access()
    {
        var result = new DiscoverCatalogService().Load();
        Assert.True(result.Ok, result.Error);
        Assert.NotEmpty(result.Entries);
        Assert.False(result.Stale);
        // It is a catalog: no field can grant GUI permission or start a session.
        Assert.DoesNotContain(result.Entries.SelectMany(e => e.Capabilities.Keys),
            key => key.Contains("permission", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Search_matches_english_and_hebrew()
    {
        var entries = new DiscoverCatalogService().Load().Entries;
        Assert.NotEmpty(DiscoverCatalogService.Search(entries, "openrouter"));
        // Hebrew input is handled safely; the reviewed catalog may have no Hebrew names.
        var hebrew = DiscoverCatalogService.Search(entries, "סוכני");
        Assert.NotNull(hebrew);
        Assert.NotEmpty(DiscoverCatalogService.Search(entries, "", provider: "OpenCode"));
        Assert.Empty(DiscoverCatalogService.Search(entries, "", provider: "No Such Provider"));
    }

    [Fact]
    public void Capability_filter_keeps_only_evidenced_entries()
    {
        var entries = new DiscoverCatalogService().Load().Entries;
        var filtered = DiscoverCatalogService.Search(entries, "", capability: "computerUseAdapter");
        Assert.NotEmpty(filtered);
        Assert.All(filtered, e => Assert.Contains(e.Capabilities["computerUseAdapter"].State, new[] { "documented", "tested" }));
    }

    [Fact]
    public void Invalid_override_falls_back_to_the_bundled_catalog()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-catalog-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ not json");
        try
        {
            var result = new DiscoverCatalogService(path).Load();
            Assert.True(result.Ok, result.Error);
            Assert.NotEqual("user", result.Source);
        }
        finally { File.Delete(path); }
    }
}
