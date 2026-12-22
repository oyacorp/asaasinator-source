// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Text.Json;
using System.Text.RegularExpressions;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Live catalog for the keyless (no registration, no API key) providers:
/// Pollinations, Kilo gateway, LLM7 and OVHcloud AI Endpoints. Each provider's
/// OpenAI-shaped /models endpoint is fetched at runtime; the merged result is
/// cached as last-known-good and the bundled seed is the offline fallback.
/// Model lists are never hardcoded beyond that fallback.
/// </summary>
public sealed class KeylessCatalog
{
    public const string CacheFileName = "keyless-llm-catalog.v1.json";
    private const string EmbeddedSeed = "asaasinator.config.keyless-llm-catalog.json";

    public sealed record KeylessProvider(
        string Id, string Label, string BaseUrl, string DefaultModel, string Note, string ChatPath);

    public static readonly IReadOnlyList<KeylessProvider> Providers = new[]
    {
        new KeylessProvider(
            "pollinations", "Pollinations", "https://text.pollinations.ai", "openai-fast",
            "Anonymous tier. Always called with an explicit model id (the plain GET default is broken). "
            + "Pollinations is moving toward paid tiers, so the anonymous model list is volatile. CORS: *.",
            "/openai"),
        new KeylessProvider(
            "kilo", "Kilo gateway", "https://api.kilo.ai/api/gateway", "kilo-auto/free",
            "No key, no account; 200 requests/hour per IP. Free models carry 'free' in the model id. "
            + "Caveat: Kilo warns the free pool may route to providers that log prompts, and the NVIDIA free "
            + "endpoints say trial use only - do not submit personal or confidential data. CORS: *.",
            ""),
        new KeylessProvider(
            "llm7", "LLM7", "https://api.llm7.io/v1", "turbo",
            "Only the turbo-class models answer without a key; the rest of /models is priced for keyed use. "
            + "This free access is undocumented and can end without notice. CORS: *.",
            ""),
        new KeylessProvider(
            "ovh", "OVHcloud AI Endpoints", "https://oai.endpoints.kepler.ai.cloud.ovh.net/v1", "gpt-oss-20b",
            "Anonymous tier: 2 requests/minute per IP per model, EU-hosted. Non-chat models listed by /models "
            + "(TTS, translation, embeddings, image) are filtered out. CORS: *.",
            "")
    };

    public static readonly IReadOnlySet<string> ProviderIds =
        new HashSet<string>(Providers.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly Regex OvhNonChat = new(
        @"tts|whisper|embedding|bge-|olala-|translate|summarise|diffusion|image|rerank|audio",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly string? _seedPath;

    public KeylessCatalog(HttpClient? http = null, string? cachePath = null, string? seedPath = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _cachePath = cachePath ?? Path.Combine(AppPaths.DataDir, CacheFileName);
        _seedPath = seedPath;
    }

    public string CachePath => _cachePath;

    public static KeylessProvider? ProviderFor(string providerId) =>
        Providers.FirstOrDefault(p => string.Equals(p.Id, providerId, StringComparison.OrdinalIgnoreCase));

    public sealed record KeylessRefreshResult(
        IReadOnlyList<LlmModelInfo> Models,
        IReadOnlyList<string> LiveProviders,
        IReadOnlyList<string> CachedProviders,
        IReadOnlyList<string> SeedProviders);

    /// <summary>Last-known-good cache when valid, otherwise the bundled seed. Never empty while the seed loads.</summary>
    public IReadOnlyList<LlmModelInfo> LoadOffline()
    {
        var cached = LoadCache();
        return cached.Count > 0 ? cached : LoadSeed();
    }

    public IReadOnlyList<LlmModelInfo> LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return Array.Empty<LlmModelInfo>();
            var list = JsonSerializer.Deserialize<List<LlmModelInfo>>(File.ReadAllText(_cachePath), ReadOptions);
            if (!IsValid(list)) return Array.Empty<LlmModelInfo>();
            return Normalize(list!);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[keyless] ignoring cache '{_cachePath}': {ex.Message}");
            return Array.Empty<LlmModelInfo>();
        }
    }

    public IReadOnlyList<LlmModelInfo> LoadSeed()
    {
        try
        {
            string? file = _seedPath;
            if (file is null)
            {
                string config = Path.Combine(AppPaths.ConfigDir, "keyless-llm-catalog.json");
                string bundled = Path.Combine(AppContext.BaseDirectory, "config", "keyless-llm-catalog.json");
                if (File.Exists(config)) file = config;
                else if (File.Exists(bundled)) file = bundled;
            }

            string? json = null;
            if (file is not null && File.Exists(file))
                json = File.ReadAllText(file);
            else
            {
                using var stream = typeof(KeylessCatalog).Assembly.GetManifestResourceStream(EmbeddedSeed);
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream);
                    json = reader.ReadToEnd();
                }
            }

            if (json is null) return Array.Empty<LlmModelInfo>();
            var list = JsonSerializer.Deserialize<List<LlmModelInfo>>(json, ReadOptions);
            return IsValid(list) ? Normalize(list!) : Array.Empty<LlmModelInfo>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[keyless] could not load the seed catalog: {ex.Message}");
            return Array.Empty<LlmModelInfo>();
        }
    }

    /// <summary>
    /// Fetches each provider's /models endpoint. A provider that fails or
    /// disappears degrades to its cached entries, then to its bundled seed
    /// entries, so the picker never goes empty. A non-empty merged list is
    /// saved as last-known-good.
    /// </summary>
    public async Task<KeylessRefreshResult> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var seed = LoadSeed();
        var cached = LoadCache();
        var live = await Task.WhenAll(Providers.Select(p => FetchProviderAsync(p, cancellationToken))).ConfigureAwait(false);

        var models = new List<LlmModelInfo>();
        var usedLive = new List<string>();
        var usedCache = new List<string>();
        var usedSeed = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < Providers.Count; i++)
        {
            var provider = Providers[i];
            IReadOnlyList<LlmModelInfo> chosen;
            if (live[i].Count > 0)
            {
                chosen = live[i];
                usedLive.Add(provider.Id);
            }
            else
            {
                var providerCache = cached.Where(m => string.Equals(m.Provider, provider.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (providerCache.Count > 0)
                {
                    chosen = providerCache;
                    usedCache.Add(provider.Id);
                }
                else
                {
                    chosen = seed.Where(m => string.Equals(m.Provider, provider.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (chosen.Count > 0) usedSeed.Add(provider.Id);
                }
            }

            foreach (var model in chosen)
                if (ids.Add(model.Id)) models.Add(model);
        }

        if (models.Count > 0) SaveCache(models);
        return new KeylessRefreshResult(models, usedLive, usedCache, usedSeed);
    }

    private async Task<IReadOnlyList<LlmModelInfo>> FetchProviderAsync(KeylessProvider provider, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            string url = provider.BaseUrl.TrimEnd('/') + "/models";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"[keyless:{provider.Id}] /models returned HTTP {(int)response.StatusCode}");
                return Array.Empty<LlmModelInfo>();
            }
            string body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return BuildEntries(provider, ParseModelIds(provider.Id, body));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[keyless:{provider.Id}] /models unavailable: {ex.Message}");
            return Array.Empty<LlmModelInfo>();
        }
    }

    /// <summary>Parses an OpenAI-shaped /models response into the provider's free/usable chat model ids.</summary>
    public static IReadOnlyList<string> ParseModelIds(string providerId, string json)
    {
        var provider = ProviderFor(providerId);
        if (provider is null) return Array.Empty<string>();

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        List<JsonElement> items;
        if (root.ValueKind == JsonValueKind.Array) items = root.EnumerateArray().ToList();
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            items = data.EnumerateArray().ToList();
        else return Array.Empty<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            string? id;
            bool hasTier;
            string tier = string.Empty;
            string modelType = string.Empty;
            bool textOutput = true;

            if (item.ValueKind == JsonValueKind.String)
            {
                id = item.GetString();
                hasTier = false;
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                id = FirstString(item, "id", "name", "model");
                hasTier = TryGetString(item, "tier", out tier) && !string.IsNullOrWhiteSpace(tier);
                TryGetString(item, "model_type", out modelType);
                if (item.TryGetProperty("output_modalities", out var outputs) && outputs.ValueKind == JsonValueKind.Array)
                {
                    textOutput = false;
                    foreach (var o in outputs.EnumerateArray())
                        if (o.ValueKind == JsonValueKind.String && string.Equals(o.GetString(), "text", StringComparison.OrdinalIgnoreCase))
                            textOutput = true;
                }
            }
            else continue;

            id = id?.Trim();
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
            if (!IsUsable(provider.Id, id, hasTier, tier, modelType, textOutput)) continue;
            result.Add(id);
        }
        return result;
    }

    private static bool IsUsable(string providerId, string id, bool hasTier, string tier, string modelType, bool textOutput)
    {
        switch (providerId.ToLowerInvariant())
        {
            case "pollinations":
                if (!textOutput) return false;
                // /models returns the anonymous tier; if a tier label is present, keep only free/anonymous.
                if (hasTier && !tier.Equals("anonymous", StringComparison.OrdinalIgnoreCase)
                             && !tier.Equals("free", StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            case "kilo":
                // Free entries carry "free" in the model id.
                return id.Contains("free", StringComparison.OrdinalIgnoreCase);
            case "llm7":
                if (!string.IsNullOrWhiteSpace(modelType) && !modelType.Equals("chat", StringComparison.OrdinalIgnoreCase)) return false;
                // Only the turbo-class models answer without a key; /models marks them tier == "turbo".
                return hasTier ? tier.Equals("turbo", StringComparison.OrdinalIgnoreCase)
                               : id.Contains("turbo", StringComparison.OrdinalIgnoreCase);
            case "ovh":
                // TTS, translation, embeddings and image models 404 on chat completions.
                return !OvhNonChat.IsMatch(id);
            default:
                return false;
        }
    }

    public static IReadOnlyList<LlmModelInfo> BuildEntries(KeylessProvider provider, IEnumerable<string> modelIds)
    {
        var entries = new List<LlmModelInfo>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in modelIds)
        {
            string modelId = raw.Trim();
            if (modelId.Length == 0) continue;
            string id = $"{provider.Id}-{Slug(modelId)}";
            string unique = id;
            for (int n = 2; !usedIds.Add(unique); n++) unique = $"{id}-{n}";
            entries.Add(Entry(provider, unique, modelId));
        }
        return entries;
    }

    private static LlmModelInfo Entry(KeylessProvider provider, string id, string modelId) => new()
    {
        Id = id,
        Label = $"{provider.Label} · {modelId}",
        Provider = provider.Id,
        Tier = "free",
        Protocol = "openai-chat",
        BaseUrl = provider.BaseUrl,
        ChatPath = provider.ChatPath,
        Model = modelId,
        KeyRequired = false,
        ContextK = 0,
        SupportsResponseFormat = false,
        SupportsStreaming = false,
        Note = provider.Note
    };

    private static List<LlmModelInfo> Normalize(IEnumerable<LlmModelInfo> entries)
    {
        var result = new List<LlmModelInfo>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var provider = ProviderFor(entry.Provider);
            if (provider is null || string.IsNullOrWhiteSpace(entry.Model)) continue;
            entry.Provider = provider.Id;
            entry.Tier = "free";
            entry.KeyRequired = false;
            entry.Protocol = "openai-chat";
            if (string.IsNullOrWhiteSpace(entry.BaseUrl)) entry.BaseUrl = provider.BaseUrl;
            entry.ChatPath = provider.ChatPath;
            if (string.IsNullOrWhiteSpace(entry.Id)) entry.Id = $"{provider.Id}-{Slug(entry.Model)}";
            if (string.IsNullOrWhiteSpace(entry.Label)) entry.Label = $"{provider.Label} · {entry.Model}";
            entry.SupportsResponseFormat = false;
            entry.SupportsStreaming = false;
            if (string.IsNullOrWhiteSpace(entry.Note)) entry.Note = provider.Note;
            if (!usedIds.Add(entry.Id)) continue;
            result.Add(entry);
        }
        return result;
    }

    private static bool IsValid(List<LlmModelInfo>? list) =>
        list is not null && list.Count > 0 &&
        list.All(m => !string.IsNullOrWhiteSpace(m.Id) && !string.IsNullOrWhiteSpace(m.Model) &&
                      !string.IsNullOrWhiteSpace(m.Provider) && ProviderIds.Contains(m.Provider));

    private void SaveCache(IReadOnlyList<LlmModelInfo> models)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = _cachePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(models, WriteOptions));
            File.Move(temp, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[keyless] could not write cache '{_cachePath}': {ex.Message}");
        }
    }

    private static string? FirstString(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
            if (TryGetString(obj, name, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        return null;
    }

    private static bool TryGetString(JsonElement obj, string name, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return false;
        value = prop.GetString() ?? string.Empty;
        return true;
    }

    public static string Slug(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        bool dash = false;
        foreach (char c in value.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(c);
                dash = false;
            }
            else if (!dash && sb.Length > 0)
            {
                sb.Append('-');
                dash = true;
            }
        }
        while (sb.Length > 0 && sb[^1] == '-') sb.Length--;
        return sb.Length == 0 ? "model" : sb.ToString();
    }
}
