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
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>Loads the model catalog from config/llm-catalog.json (copied next to the exe).</summary>
public sealed class LlmCatalog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<LlmModelInfo> _models;
    private readonly object _sync = new();

    public LlmCatalog(string? path = null)
    {
        _models = new();
        string file = path ?? Path.Combine(AppPaths.ConfigDir, "llm-catalog.json");
        try
        {
            if (!File.Exists(file)) file = Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json");
            if (File.Exists(file))
                _models = JsonSerializer.Deserialize<List<LlmModelInfo>>(File.ReadAllText(file), Options) ?? new();
            else
            {
                using var stream = typeof(LlmCatalog).Assembly.GetManifestResourceStream("asaasinator.config.llm-catalog.json");
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream);
                    _models = JsonSerializer.Deserialize<List<LlmModelInfo>>(reader.ReadToEnd(), Options) ?? new();
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[catalog] Could not load '{file}': {ex.Message}");
            _models = new();
        }

        if (_models.Count == 0) _models.AddRange(Fallback());
    }

    public IReadOnlyList<LlmModelInfo> All
    {
        get { lock (_sync) return _models.ToList(); }
    }

    public IReadOnlyList<LlmModelInfo> Free => All.Where(m => m.Tier == "free").ToList();
    public IReadOnlyList<LlmModelInfo> Paid => All.Where(m => m.Tier == "paid").ToList();

    /// <summary>
    /// Replaces the keyless-provider entries (Pollinations, Kilo, LLM7, OVH) with
    /// the latest live/cached/seed list while keeping the static catalog intact.
    /// </summary>
    public void MergeKeyless(IEnumerable<LlmModelInfo> keyless)
    {
        lock (_sync)
        {
            _models.RemoveAll(m => KeylessCatalog.ProviderIds.Contains(m.Provider));
            var ids = new HashSet<string>(_models.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var model in keyless)
                if (ids.Add(model.Id)) _models.Add(model);
        }
    }

    public LlmModelInfo? Get(string id)
    {
        lock (_sync) return _models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>First model in the catalog for this provider, never another provider's model.</summary>
    public LlmModelInfo DefaultFor(string providerKey)
    {
        lock (_sync)
            return _models.FirstOrDefault(m => string.Equals(m.Provider, providerKey, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"No model in catalog for provider '{providerKey}'.", nameof(providerKey));
    }

    private static IEnumerable<LlmModelInfo> Fallback() => new[]
    {
        new LlmModelInfo
        {
            Id = "openai-gpt-4o", Label = "OpenAI GPT-4o", Provider = "openai", Tier = "paid",
            Protocol = "openai-chat", BaseUrl = "https://api.openai.com/v1", Model = "gpt-4o"
        },
        new LlmModelInfo
        {
            Id = "groq-llama-33", Label = "Groq Llama 3.3", Provider = "groq", Tier = "free",
            Protocol = "openai-chat", BaseUrl = "https://api.groq.com/openai/v1",
            Model = "llama-3.3-70b-versatile", SupportsResponseFormat = false
        }
    };
}
