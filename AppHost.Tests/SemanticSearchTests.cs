// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SemanticSearchTests
{
    private sealed class FakeEmbeddings : IEmbeddingProvider
    {
        public bool Available { get; set; } = true;
        public Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default)
        {
            if (!Available) return Task.FromResult<float[]?>(null);
            // Tiny deterministic "meaning": counts of a few concept words.
            string t = text.ToLowerInvariant();
            return Task.FromResult<float[]?>(new[]
            {
                (float)(t.Contains("stock") || t.Contains("finance") || t.Contains("market") ? 1 : 0),
                (float)(t.Contains("weather") || t.Contains("forecast") ? 1 : 0),
                (float)(t.Contains("news") || t.Contains("feed") ? 1 : 0)
            });
        }
    }

    private static (SemanticSearchService Service, string Db, FakeEmbeddings Embed) NewService()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-sem-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(path);
        storage.Initialize();
        storage.SaveApp(new StoredApp { Name = "stock-watch", AppId = "stock-watch", DisplayName = "Stock Watch",
            ManifestJson = "{}", Tier = "free", CreatedAt = DateTime.UtcNow.ToString("O"), UpdatedAt = DateTime.UtcNow.ToString("O") });
        storage.SaveApp(new StoredApp { Name = "weather-now", AppId = "weather-now", DisplayName = "Weather Now",
            ManifestJson = "{}", Tier = "free", CreatedAt = DateTime.UtcNow.ToString("O"), UpdatedAt = DateTime.UtcNow.ToString("O") });
        var embed = new FakeEmbeddings();
        return (new SemanticSearchService(storage, new AppKvStore(path), embed), path, embed);
    }

    // 20 regression: a meaning query ranks the matching app first.
    [Fact]
    public async Task Semantic_query_ranks_by_meaning()
    {
        var (service, db, _) = NewService();
        try
        {
            var result = await service.SearchAsync("finance dashboard");
            Assert.Equal("vector", result.Mode);
            Assert.Equal("stock-watch", result.Names.First());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    // 20 regression: without an embedding provider it falls back to keyword search.
    [Fact]
    public async Task Offline_falls_back_to_keyword()
    {
        var (service, db, embed) = NewService();
        try
        {
            embed.Available = false;
            var result = await service.SearchAsync("weather");
            Assert.Equal("keyword", result.Mode);
            Assert.Contains("weather-now", result.Names);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public void Cosine_handles_zero_vectors()
    {
        Assert.Equal(0, SemanticSearchService.Cosine(new float[] { 0, 0 }, new float[] { 1, 1 }));
        Assert.Equal(1, SemanticSearchService.Cosine(new float[] { 1, 0 }, new float[] { 2, 0 }), 5);
    }
}
