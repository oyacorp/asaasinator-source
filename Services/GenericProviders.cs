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

using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// OpenAI-compatible adapter. Covers OpenAI, Groq, Mistral, Cerebras, OpenRouter,
/// GitHub Models, Cloudflare, xAI and Hugging Face router from one implementation.
/// </summary>
public sealed class OpenAiCompatibleProvider : ProviderBase
{
    private readonly LlmModelInfo _info;

    public OpenAiCompatibleProvider(HttpClient http, LlmModelInfo info) : base(http) => _info = info;

    public override string DefaultModel => _info.Model;
    public bool SupportsStreaming => _info.SupportsStreaming;

    public override Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken) =>
        GenerateStreamingAsync(userPrompt, apiKey, model, null, cancellationToken);

    public async Task<AppManifest> GenerateStreamingAsync(
        string userPrompt,
        string apiKey,
        string? model,
        Action<string>? onDelta,
        CancellationToken cancellationToken)
    {
        bool stream = onDelta is not null && _info.SupportsStreaming;
        var payload = new Dictionary<string, object?>
        {
            ["model"] = ResolveModel(model),
            ["messages"] = new object[]
            {
                new { role = "system", content = LlmService.SystemPrompt },
                new { role = "user", content = userPrompt }
            },
            ["temperature"] = 0.25,
            ["stream"] = stream
        };
        if (_info.SupportsResponseFormat) payload["response_format"] = new { type = "json_object" };

        string body = JsonSerializer.Serialize(payload, SerializerOptions);
        // Keyless providers send no Authorization header at all; Pollinations
        // uses {baseUrl}/openai (ChatPath) instead of /chat/completions and
        // requires the explicit model id carried in the payload.
        string path = string.IsNullOrWhiteSpace(_info.ChatPath) ? "/chat/completions" : _info.ChatPath;
        string url = _info.BaseUrl.TrimEnd('/') + (path.StartsWith('/') ? path : "/" + path);

        if (!stream)
        {
            string response = await RetryHelper.RunAsync(
                () => PostRawAsync(url, body, apiKey, cancellationToken, HttpCompletionOption.ResponseContentRead),
                shouldRetry: RetryHelper.IsTransientHttp,
                onRetry: (ex, attempt) => Console.Error.WriteLine($"[llm:{_info.Id}] retry {attempt}: {ex.Message}"),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            using var document = JsonDocument.Parse(response);
            string content = RequirePath(RequireIndex(RequirePath(document.RootElement, "choices"), 0), "message", "content")
                .GetString() ?? string.Empty;
            return ManifestParser.Parse(content);
        }

        string streamed = await PostRawAsync(url, body, apiKey, cancellationToken, HttpCompletionOption.ResponseHeadersRead)
            .ConfigureAwait(false);
        return ManifestParser.Parse(streamed);

        async Task<string> PostRawAsync(string target, string json, string key, CancellationToken ct, HttpCompletionOption completion)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, target);
            if (!string.IsNullOrWhiteSpace(key))
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(request, completion, ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw new LlmException($"HTTP {(int)response.StatusCode} from {_info.Provider}: {ManifestParser.Truncate(errorBody, 500)}");
            }

            if (!stream) return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            // G3: consume the SSE stream line by line instead of buffering the whole body.
            var collected = new StringBuilder();
            await using var streamBody = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(streamBody);
            string? line;
            while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("data:", StringComparison.Ordinal)) continue;
                string data = trimmed[5..].Trim();
                if (data == "[DONE]") break;
                try
                {
                    using var chunk = JsonDocument.Parse(data);
                    var delta = chunk.RootElement.GetProperty("choices")[0].GetProperty("delta");
                    if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    {
                        string? text = content.GetString();
                        if (!string.IsNullOrEmpty(text)) { collected.Append(text); onDelta?.Invoke(text); }
                    }
                }
                catch (JsonException) { /* keep-alive or partial chunk */ }
            }
            return collected.ToString();
        }
    }
}

/// <summary>Catalog-driven Anthropic adapter (keeps the fixed model id from the catalog).</summary>
public sealed class CatalogAnthropicProvider : ProviderBase
{
    private readonly LlmModelInfo _info;
    public CatalogAnthropicProvider(HttpClient http, LlmModelInfo info) : base(http) => _info = info;
    public override string DefaultModel => _info.Model;

    public override async Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = ResolveModel(model),
            max_tokens = 8192,
            system = LlmService.SystemPrompt,
            messages = new object[] { new { role = "user", content = userPrompt } }
        };
        string body = JsonSerializer.Serialize(payload, SerializerOptions);
        string json = await RetryHelper.RunAsync(
            async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _info.BaseUrl.TrimEnd('/') + "/messages");
                request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var result = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                string text = await result.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (!result.IsSuccessStatusCode)
                    throw new LlmException($"HTTP {(int)result.StatusCode} from Anthropic: {ManifestParser.Truncate(text, 500)}");
                return text;
            },
            shouldRetry: RetryHelper.IsTransientHttp,
            onRetry: (ex, attempt) => Console.Error.WriteLine($"[llm:anthropic] retry {attempt}: {ex.Message}"),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        string? textContent = null;
        foreach (var block in RequirePath(document.RootElement, "content").EnumerateArray())
            if (block.TryGetProperty("type", out var type) && type.GetString() == "text" &&
                block.TryGetProperty("text", out var text))
            { textContent = text.GetString(); break; }

        return ManifestParser.Parse(textContent);
    }
}

/// <summary>Google Gemini generateContent adapter (different request/response shape).</summary>
public sealed class GeminiProvider : ProviderBase
{
    private readonly LlmModelInfo _info;

    public GeminiProvider(HttpClient http, LlmModelInfo info) : base(http) => _info = info;

    public override string DefaultModel => _info.Model;

    public override async Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
    {
        // C2: never put the key in the URL (proxy logs, exception messages).
        string target = $"{_info.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(ResolveModel(model))}:generateContent";

        var generationConfig = new Dictionary<string, object?> { ["temperature"] = 0.25 };
        if (_info.SupportsResponseFormat) generationConfig["responseMimeType"] = "application/json";

        var payload = new
        {
            system_instruction = new { parts = new[] { new { text = LlmService.SystemPrompt } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } },
            generationConfig
        };

        string body = JsonSerializer.Serialize(payload, SerializerOptions);
        string response = await RetryHelper.RunAsync(
            async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, target);
                request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var result = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                string text = await result.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (!result.IsSuccessStatusCode)
                    throw new LlmException($"HTTP {(int)result.StatusCode} from Gemini: {ManifestParser.Truncate(text, 500)}");
                return text;
            },
            shouldRetry: RetryHelper.IsTransientHttp,
            onRetry: (ex, attempt) => Console.Error.WriteLine($"[llm:gemini] retry {attempt}: {ex.Message}"),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        using var document = JsonDocument.Parse(response);
        var first = RequirePath(RequireIndex(RequirePath(document.RootElement, "candidates"), 0), "content", "parts");
        var sb = new StringBuilder();
        foreach (var part in first.EnumerateArray())
            if (part.TryGetProperty("text", out var text)) sb.Append(text.GetString());

        return ManifestParser.Parse(sb.ToString());
    }
}
