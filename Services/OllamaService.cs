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

using System.Text;
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

public sealed record OllamaModel(string Name, long SizeBytes, string Family, string ParameterSize);

/// <summary>
/// Talks to an existing local Ollama daemon. It only reads /api/tags and posts to
/// /api/generate — it never pulls models, installs software or changes providers.
/// </summary>
public sealed class OllamaService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;

    public OllamaService(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    }

    public static string BaseUrl =>
        (Environment.GetEnvironmentVariable("OLLAMA_HOST") ?? "http://localhost:11434").TrimEnd('/');

    public async Task<List<OllamaModel>> ListModelsAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(BaseUrl + "/api/tags", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var result = new List<OllamaModel>();
            if (!document.RootElement.TryGetProperty("models", out var models)) return result;

            foreach (var item in models.EnumerateArray())
            {
                string name = item.GetProperty("name").GetString() ?? string.Empty;
                long size = item.TryGetProperty("size", out var s) && s.TryGetInt64(out long v) ? v : 0;
                string family = string.Empty, parameters = string.Empty;
                if (item.TryGetProperty("details", out var details))
                {
                    if (details.TryGetProperty("family", out var f)) family = f.GetString() ?? string.Empty;
                    if (details.TryGetProperty("parameter_size", out var p)) parameters = p.GetString() ?? string.Empty;
                }
                if (name.Length > 0) result.Add(new OllamaModel(name, size, family, parameters));
            }
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ollama] model detection unavailable: {ex.Message}");
            return new();
        }
    }

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) =>
        ListModelsAsync(ct).ContinueWith(t => t.Result.Count > 0, TaskScheduler.Default);
}

/// <summary>Local Ollama generation adapter — no API key, no network fallback.</summary>
public sealed class OllamaProvider : ProviderBase
{
    private readonly LlmModelInfo _info;
    private readonly OllamaService? _service;

    public OllamaProvider(HttpClient http, LlmModelInfo info, OllamaService? service = null) : base(http)
    {
        _info = info;
        _service = service;
    }

    public override string DefaultModel => _info.Model;

    public override async Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
    {
        string target = OllamaService.BaseUrl + "/api/generate";
        var payload = new
        {
            model = string.IsNullOrWhiteSpace(model) ? ResolveModel(null) : model.Trim(),
            system = LlmService.SystemPrompt,
            prompt = userPrompt,
            stream = false,
            format = "json"
        };
        string body = JsonSerializer.Serialize(payload, SerializerOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, target)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new LlmException($"Ollama HTTP {(int)response.StatusCode}: {ManifestParser.Truncate(text, 400)}. " +
                                   "Install Ollama and pull a model yourself — this app never downloads models.");

        using var json = JsonDocument.Parse(text);
        string content = ProviderBase.RequirePath(json.RootElement, "response").GetString() ?? string.Empty;
        return ManifestParser.Parse(content);
    }
}

/// <summary>No-network fixture that mimics a local generation for demos and tests.</summary>
public sealed class OllamaFixtureProvider : ProviderBase
{
    public OllamaFixtureProvider(HttpClient http) : base(http) { }
    public override string DefaultModel => "ollama-fixture";

    public override Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken) =>
        Task.FromResult(SeedCatalog.HelloWorld());
}
