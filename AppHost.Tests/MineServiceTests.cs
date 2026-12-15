// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class MineServiceTests
{
    // Mine references catalog entries (no duplicated catalog data) and is idempotent.
    [Fact]
    public void Recorded_items_resolve_against_the_catalog()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-mine-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var catalog = new DiscoverCatalogService();
            var mine = new MineService(catalog, null, db);
            var first = catalog.Load().Entries[0];

            mine.Record(first.OfferId, "model", first.Name);
            mine.Record(first.OfferId, "model", first.Name); // same row, updated
            var items = mine.List();

            Assert.Single(items);
            Assert.Equal(first.OfferId, items[0].OfferId);
            Assert.Equal(first.Provider, items[0].Provider);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void External_items_are_kept_by_reference_only()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-mine-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var mine = new MineService(new DiscoverCatalogService(), null, db);
            mine.Record("external:example.com", "source", "example.com");
            var items = mine.List();
            Assert.Single(items);
            Assert.Equal("external:example.com", items[0].OfferId);
            Assert.Equal("", items[0].Provider);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
