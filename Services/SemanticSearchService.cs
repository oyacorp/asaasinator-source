// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text;
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>Embedding source for semantic app search (Ollama locally, fakes in tests).</summary>
public interface IEmbeddingProvider
{
    Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>
/// Local Ollama embeddings (/api/embeddings). Returns null when Ollama or the
/// model is unavailable so callers can fall back to keyword search.
/// </summary>
public sealed class OllamaEmbeddingProvider : IEmbeddingProvider
{
    private readonly HttpClient _http;
    private readonly string _model;

    public OllamaEmbeddingProvider(HttpClient? http = null, string? model = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _model = string.IsNullOrWhiteSpace(model)
            ? Environment.GetEnvironmentVariable("AIOS_EMBED_MODEL") ?? "nomic-embed-text"
            : model;
    }

    public async Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            string body = JsonSerializer.Serialize(new { model = _model, prompt = text });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(OllamaService.BaseUrl + "/api/embeddings", content, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (!document.RootElement.TryGetProperty("embedding", out var node) || node.ValueKind != JsonValueKind.Array)
                return null;
            return node.EnumerateArray().Select(v => (float)v.GetDouble()).ToArray();
        }
        catch (Exception)
        {
            return null; // offline / no model: caller falls back to keyword search
        }
    }
}

/// <summary>
/// #20: semantic search over saved apps. App embeddings are cached in the per-app
/// KV store; a missing embedding provider degrades to keyword search.
/// </summary>
public sealed class SemanticSearchService
{
    public const string EmbeddingKey = "__embedding__";

    private readonly IStorageEngine _storage;
    private readonly AppKvStore _kv;
    private readonly IEmbeddingProvider _embed;

    public SemanticSearchService(IStorageEngine storage, AppKvStore kv, IEmbeddingProvider embed)
    {
        _storage = storage;
        _kv = kv;
        _embed = embed;
    }

    public sealed record SearchResult(bool Ok, string Mode, List<string> Names, string Error);

    public async Task<SearchResult> SearchAsync(string query, int limit = 10, CancellationToken cancellationToken = default)
    {
        string text = (query ?? string.Empty).Trim();
        var apps = _storage.ListApps();
        if (text.Length == 0) return new SearchResult(true, "keyword", apps.Select(a => a.Name).Take(limit).ToList(), string.Empty);

        var queryVector = await _embed.EmbedAsync(text, cancellationToken).ConfigureAwait(false);
        if (queryVector is null) return Keyword(text, apps, limit);

        var scored = new List<(string Name, double Score)>();
        foreach (var app in apps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            float[]? vector = LoadCached(app.Name);
            if (vector is null)
            {
                vector = await _embed.EmbedAsync(Describe(app), cancellationToken).ConfigureAwait(false);
                if (vector is not null) _kv.TrySet(app.Name, EmbeddingKey, JsonSerializer.Serialize(vector), out _);
            }
            if (vector is not null && vector.Length == queryVector.Length)
                scored.Add((app.Name, Cosine(queryVector, vector)));
        }

        if (scored.Count == 0) return Keyword(text, apps, limit);
        return new SearchResult(true, "vector",
            scored.OrderByDescending(s => s.Score).Take(limit).Select(s => s.Name).ToList(), string.Empty);
    }

    private SearchResult Keyword(string query, List<StoredApp> apps, int limit)
    {
        string q = query.ToLowerInvariant();
        var names = apps.Where(a => (a.Name + " " + a.DisplayName + " " + a.Tier).ToLowerInvariant().Contains(q))
            .Select(a => a.Name).Take(limit).ToList();
        if (names.Count == 0)
            names = apps.Where(a => (a.Name + " " + a.DisplayName + " " + a.Tier).ToLowerInvariant()
                    .Split(' ', '-').Any(t => q.Split(' ').Any(w => t.StartsWith(w))))
                .Select(a => a.Name).Take(limit).ToList();
        return new SearchResult(true, "keyword", names, string.Empty);
    }

    private static string Describe(StoredApp app)
    {
        string text = app.DisplayName + ". " + app.Name + ". tier " + app.Tier + ". " + app.Source;
        try
        {
            var manifest = JsonSerializer.Deserialize<AppManifest>(app.ManifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (manifest is not null)
                text += ". " + manifest.AppName + ". data " + manifest.DataSource.Type + " " + manifest.DataSource.Url;
        }
        catch (JsonException) { /* manifest text is enough */ }
        return text;
    }

    private float[]? LoadCached(string appName)
    {
        if (!_kv.TryGet(appName, EmbeddingKey, out string? json, out _) || string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<float[]>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Cosine similarity; zero-length vectors score 0 instead of NaN.</summary>
    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i];
        }
        double denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom == 0 ? 0 : dot / denom;
    }
}
