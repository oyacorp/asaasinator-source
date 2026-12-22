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
using System.Text.Json.Serialization;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>Pluggable provider contract (exact signature from the specification).</summary>
public interface ILLMProvider
{
    Task<AppManifest> GenerateAppAsync(string userPrompt, string apiKey);
}

/// <summary>Optional extension used by the shell to pass a model override and cancellation.</summary>
public interface IConfigurableLLMProvider : ILLMProvider
{
    string DefaultModel { get; }
    Task<AppManifest> GenerateAppAsync(string userPrompt, string apiKey, string? model, CancellationToken cancellationToken);
}

/// <summary>Registry/facade over the available cloud providers.</summary>
public sealed class LlmService
{
    public const string OpenAi = "openai";
    public const string Anthropic = "anthropic";

    private readonly Dictionary<string, IConfigurableLLMProvider> _providers =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HttpClient _http;
    private readonly Dictionary<string, IConfigurableLLMProvider> _modelProviders =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _providerSync = new();

    public LlmService(HttpClient? httpClient = null, LlmCatalog? catalog = null,
        Func<TimeSpan>? ollamaTimeout = null, Func<OllamaSampling>? ollamaSampling = null)
    {
        _http = httpClient ?? CreateDefaultClient();
        _ollamaTimeout = ollamaTimeout;
        _ollamaSampling = ollamaSampling;
        Catalog = catalog ?? new LlmCatalog();
        RegisterProvider(OpenAi, new OpenAiProvider(_http));
        RegisterProvider(Anthropic, new AnthropicProvider(_http));

        foreach (var info in Catalog.All)
            _modelProviders[info.Id] = CreateProvider(info, ollamaTimeout, ollamaSampling);
    }

    private IConfigurableLLMProvider CreateProvider(LlmModelInfo info,
        Func<TimeSpan>? ollamaTimeout, Func<OllamaSampling>? ollamaSampling) => info.Protocol switch
    {
        "anthropic-messages" => new CatalogAnthropicProvider(_http, info),
        "gemini-generate" => new GeminiProvider(_http, info),
        "ollama-generate" => new OllamaProvider(_http, info,
            timeoutProvider: ollamaTimeout, sampling: ollamaSampling),
        "ollama-fixture" => new OllamaFixtureProvider(_http),
        "local-random" => new RandomLlmProvider(_http),
        _ => new OpenAiCompatibleProvider(_http, info)
    };

    private Func<TimeSpan>? _ollamaTimeout;
    private Func<OllamaSampling>? _ollamaSampling;

    /// <summary>
    /// Registers providers for catalog entries added at runtime (the live keyless
    /// catalog). Existing ids keep their registered provider.
    /// </summary>
    public void RegisterCatalogModels(IEnumerable<LlmModelInfo> models)
    {
        lock (_providerSync)
        {
            foreach (var info in models)
                if (!_modelProviders.ContainsKey(info.Id))
                    _modelProviders[info.Id] = CreateProvider(info, _ollamaTimeout, _ollamaSampling);
        }
    }

    public LlmCatalog Catalog { get; }

    public IEnumerable<string> ProviderKeys => _providers.Keys
        .Concat(Catalog.All.Select(m => m.Provider))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    public void RegisterProvider(string key, IConfigurableLLMProvider provider) => _providers[key] = provider;

    public async Task<AppManifest> GenerateAsync(
        string providerKey,
        string userPrompt,
        string apiKey,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userPrompt)) throw new ArgumentException("Describe the app you want first.");
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ArgumentException("An API key is required for the selected provider.");
        if (!_providers.TryGetValue(providerKey, out var provider))
            throw new ArgumentException($"Unknown provider '{providerKey}'.");

        var manifest = await provider.GenerateAppAsync(userPrompt, apiKey, model, cancellationToken).ConfigureAwait(false);
        var problems = manifest.Validate();
        if (problems.Count > 0)
            throw new LlmException("The generated manifest is incomplete: " + string.Join(" ", problems));

        return manifest;
    }

    /// <summary>
    /// Generate from a catalog entry, with optional streaming progress callbacks.
    /// <paramref name="onPhase"/> receives the real build phases in order:
    /// "sending" (request about to go to the provider), "waiting" (provider call
    /// in flight, no output yet), "receiving" (first output chunk arrived) and
    /// "validating" (provider replied; manifest validation is running).
    /// <paramref name="onDelta"/> receives raw output chunks when the caller
    /// wants them shown; phases fire whether or not deltas are forwarded.
    /// </summary>
    public async Task<AppManifest> GenerateByModelAsync(
        string modelId,
        string userPrompt,
        string apiKey,
        Action<string>? onDelta = null,
        CancellationToken cancellationToken = default,
        string? modelOverride = null,
        Action<string>? onPhase = null)
    {
        var info = Catalog.Get(modelId)
                   ?? throw new ArgumentException($"Unknown model id '{modelId}'.");
        IConfigurableLLMProvider? provider;
        lock (_providerSync)
            _modelProviders.TryGetValue(info.Id, out provider);
        if (provider is null)
            throw new ArgumentException($"No provider registered for '{modelId}'.");

        // Wrap deltas so the first chunk flips the phase to "receiving" exactly
        // once, even when the caller does not want the text forwarded.
        bool receivingSent = false;
        Action<string>? wrappedDelta = null;
        if (onDelta is not null || onPhase is not null)
        {
            wrappedDelta = delta =>
            {
                if (!receivingSent)
                {
                    receivingSent = true;
                    onPhase?.Invoke("receiving");
                }
                onDelta?.Invoke(delta);
            };
        }

        onPhase?.Invoke("sending");
        onPhase?.Invoke("waiting");
        AppManifest manifest = provider switch
        {
            OpenAiCompatibleProvider openAi when wrappedDelta is not null
                => await openAi.GenerateStreamingAsync(userPrompt, apiKey, modelOverride, wrappedDelta, cancellationToken).ConfigureAwait(false),
            OllamaProvider ollama when wrappedDelta is not null
                => await ollama.GenerateStreamingAsync(userPrompt, modelOverride, wrappedDelta, cancellationToken).ConfigureAwait(false),
            _ => await provider.GenerateAppAsync(userPrompt, apiKey, modelOverride, cancellationToken).ConfigureAwait(false)
        };

        onPhase?.Invoke("validating");
        var problems = manifest.Validate();
        if (problems.Count > 0)
            throw new LlmException("The generated manifest is incomplete: " + string.Join(" ", problems));
        return manifest;
    }

    /// <summary>Register a provider discovered from a plugin assembly under a catalog id.</summary>
    public void RegisterModelProvider(string modelId, IConfigurableLLMProvider provider)
    {
        lock (_providerSync) _modelProviders[modelId] = provider;
    }

    public IEnumerable<string> ModelIds
    {
        get { lock (_providerSync) return _modelProviders.Keys.ToList(); }
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    /// <summary>
    /// The contract sent as the system message to every provider. It is intentionally
    /// strict: the response must be one raw JSON object matching AppManifest.
    /// </summary>
    public const string SystemPrompt = """
        You are the manifest generator of asaasinator, a modular "AI-OS" desktop shell that
        mounts tiny generated micro-apps inside a WebView. You turn a user's natural-language
        request into exactly ONE self-contained micro-app definition.

        OUTPUT RULES (critical — violating any of these is a failure):
        - Return ONLY a single raw JSON object. No markdown, no ``` fences, no explanations,
          no surrounding prose, no trailing text.
        - The JSON must match the schema below exactly. Include every property (use "" if unused).
        - ui.html MUST be a compact HTML fragment whose single root element has id="app-root".
        - ui.css MUST be plain CSS scoped under #app-root. No @import, no url() to remote assets,
          no fonts/CDNs. Use system fonts and inline SVG/CSS shapes.
        - ui.js MUST be plain ES2019 JavaScript: no modules, no imports, no network calls.
          It is executed inside a function with a `ctx` argument. You may define:
              function mount(ctx)               // once, after HTML/CSS are injected
              function renderData(data, ctx)    // with the fetched data
              function onError(error, ctx)      // if fetch or render fails
              function onHostMessage(msg, ctx)  // for host messages
          Available context members:
              ctx.container   // the app root element (or the shadow root that contains it)
              ctx.appId       // manifest appId
              ctx.theme       // active shell theme name
              ctx.fetchData() // Promise resolving the data fetched BY C# (use this to refresh)
              ctx.log(...msg) // console output
              ctx.escape(str) // HTML-escape helper (always use it for untrusted data)
              ctx.storage     // optional persistence: get(key), set(key, value), remove(key), all return Promises (string values)
          The shell defines these CSS variables for every app: --bg, --panel, --panel-2, --border,
          --text, --muted, --accent, --accent-soft, --accent-2, --ok, --warn, --err, --radius,
          --shadow, --font, --mono. They follow the active theme. You MAY use them (for example
          color:var(--text)) so the app matches the theme, or ignore them and set your own
          colors. Use them only if it suits the app.
          NEVER call fetch(), XMLHttpRequest, WebSocket, or window.external from ui.js —
          C# performs all network I/O so the app is CORS-free.
        - dataSource.type MUST be one of: JSON_API, HTML_DOM, HTML_REGEX, NONE.
        - For JSON_API, url is a public JSON endpoint and selectorOrRegex is "".
        - For HTML_DOM, selectorOrRegex is a CSS selector such as "table tbody tr" or ".price".
        - For HTML_REGEX, selectorOrRegex is a .NET-compatible regex; prefer named groups (?<name>...).
        - dataSource.url is ONE string. For JSON_MULTI put the whole list in that string as a
          JSON array, e.g. "[\"https://a.test/x\",\"https://b.test/y\"]". A raw JSON array is
          accepted, but the string form is what the shell stores.
        - Choose real, public, CORS-irrelevant endpoints/URLs when possible. If unsure, use NONE
          and render a small deterministic demo dataset inside renderData.
        - KEEP IT SMALL BUT COMPLETE: one screen, a handful of elements, one render path.
          A tiny app that shows real data beats a large one that breaks. Never leave
          placeholder markup (empty divs, TODO text) where a view should be.
        - ui.js NEVER fetches: renderData(data, ctx) already receives the data from the host.
          Calling fetch/XHR/WebSocket, or referencing helpers that do not exist (onError
          outside the defined set), is a hard failure. Fill the existing elements from data.
        - For JSON_MULTI, data[i] is the parsed result of url i, in order. Read fields
          defensively (for example: const rows = Array.isArray(data[0]) ? data[0] : (data[0].results || data[0].items || data[0].articles || []);).
        - Every id you query in ui.js MUST exist in ui.html.
        - Make reasonable assumptions and NEVER ask the user questions.

        DATA SHAPES PASSED TO renderData(data, ctx):
        - JSON_API: the parsed JSON value as-is (object or array).
        - JSON_MULTI: an ARRAY with one entry per URL, in the same order as the URLs.
          Match your ui.js indexing to the type you chose (data[0] is only right for JSON_MULTI).
        - HTML_DOM: { selector, xpath, count, items: [ { tag, id, classes, text, html, attributes } ] }
        - HTML_REGEX: { pattern, count, matches: [ { index, value, groups } ] }
        - NONE: { message }

        SCHEMA (the value you must output):
        {
          "appId": "unique-slug-id",
          "appName": "Display Name",
          "theme": "browser | light | midnight | aurora | nord | cyberpunk",
          "dataSource": {
            "type": "JSON_API | HTML_DOM | HTML_REGEX | NONE",
            "url": "https://example.com/data",
            "selectorOrRegex": "#target-table tr | regexp-pattern"
          },
          "ui": {
            "html": "<div id='app-root'>...</div>",
            "css": "#app-root { font-family: sans-serif; }",
            "js": "function renderData(data, ctx) { /* ... */ }"
          }
        }

        GOOD JS EXAMPLE:
        function renderData(data, ctx) {
          const root = ctx.container.querySelector('#app-root');
          const items = Array.isArray(data) ? data : (data.items || []);
          root.innerHTML = items.slice(0, 20).map(item =>
            `<div class="row">${ctx.escape(item.text || item.name || JSON.stringify(item))}</div>`
          ).join('') || '<p class="empty">No results.</p>';
        }

        COMPACT COMPLETE EXAMPLE (this size is ideal - small, real, no placeholders):
        {"appId":"space-pulse","appName":"Space Pulse","theme":"midnight",
         "dataSource":{"type":"JSON_API","url":"https://api.spaceflightnewsapi.net/v4/articles/?limit=3","selectorOrRegex":""},
         "ui":{"html":"<div id='app-root'><h2>Space Pulse</h2><div id='list'></div></div>",
               "css":"#app-root{padding:16px;font-family:system-ui,sans-serif}.row{border:1px solid #333;border-radius:8px;padding:8px;margin:6px 0}",
               "js":"function renderData(data, ctx){ const root = ctx.container.querySelector('#list'); const items = Array.isArray(data) ? data : (data.results || data.items || []); root.innerHTML = items.slice(0, 3).map(a => '<div class=\"row\"><b>' + ctx.escape(a.title || 'Untitled') + '</b></div>').join('') || '<p>No data.</p>'; }"}}
        """;
}

public abstract class ProviderBase : IConfigurableLLMProvider
{
    protected static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    protected readonly HttpClient Http;

    protected ProviderBase(HttpClient http) => Http = http;

    public abstract string DefaultModel { get; }

    public Task<AppManifest> GenerateAppAsync(string userPrompt, string apiKey) =>
        GenerateAppAsync(userPrompt, apiKey, null, CancellationToken.None);

    public abstract Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken);

    protected async Task<string> PostJsonAsync(
        string url, object payload, CancellationToken cancellationToken, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);

        request.Content = new StringContent(JsonSerializer.Serialize(payload, SerializerOptions), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
            throw new LlmException($"Provider returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {ManifestParser.Truncate(body, 600)}");

        return body;
    }

    protected string ResolveModel(string? requested) =>
        string.IsNullOrWhiteSpace(requested) ? DefaultModel : requested.Trim();

    // G1: provider error bodies with HTTP 200 used to surface as KeyNotFoundException.
    protected static System.Text.Json.JsonElement RequirePath(System.Text.Json.JsonElement root, params string[] path)
    {
        var current = root;
        foreach (string key in path)
        {
            if (current.ValueKind != System.Text.Json.JsonValueKind.Object || !current.TryGetProperty(key, out current))
                throw new LlmException($"Unexpected provider response (missing '{key}').");
        }
        return current;
    }

    protected static System.Text.Json.JsonElement RequireIndex(System.Text.Json.JsonElement array, int index)
    {
        if (array.ValueKind != System.Text.Json.JsonValueKind.Array || array.GetArrayLength() <= index)
            throw new LlmException("Unexpected provider response (empty result list).");
        return array[index];
    }
}

public sealed class OpenAiProvider : ProviderBase
{
    private const string Endpoint = "https://api.openai.com/v1/chat/completions";

    public OpenAiProvider(HttpClient http) : base(http) { }

    public override string DefaultModel => "gpt-4o";

    public override async Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = ResolveModel(model),
            messages = new object[]
            {
                new { role = "system", content = LlmService.SystemPrompt },
                new { role = "user", content = userPrompt }
            },
            temperature = 0.25,
            response_format = new { type = "json_object" }
        };

        string json = await PostJsonAsync(
            Endpoint, payload, cancellationToken, ("Authorization", "Bearer " + apiKey)).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        var content = RequirePath(RequireIndex(RequirePath(document.RootElement, "choices"), 0), "message", "content")
            .GetString();
        return ManifestParser.Parse(content);
    }
}

public sealed class AnthropicProvider : ProviderBase
{
    private const string Endpoint = "https://api.anthropic.com/v1/messages";

    public AnthropicProvider(HttpClient http) : base(http) { }

    public override string DefaultModel => "claude-3-5-sonnet";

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

        string json = await PostJsonAsync(
            Endpoint,
            payload,
            cancellationToken,
            ("x-api-key", apiKey),
            ("anthropic-version", "2023-06-01")).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        var blocks = RequirePath(document.RootElement, "content");

        string? text = null;
        foreach (var block in blocks.EnumerateArray())
        {
            if (block.TryGetProperty("type", out var type) && type.GetString() == "text" &&
                block.TryGetProperty("text", out var content))
            {
                text = content.GetString();
                break;
            }
        }

        return ManifestParser.Parse(text);
    }
}

internal static class ManifestParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static AppManifest Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new LlmException("The provider returned an empty response.");

        string json = ExtractJsonObject(raw);
        AppManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<AppManifest>(json, Options)
                       ?? throw new LlmException("The provider returned 'null' instead of a manifest.");
        }
        catch (JsonException ex)
        {
            throw new LlmException(
                $"Could not parse the generated manifest: {ex.Message}. Response: {Truncate(raw, 500)}");
        }

        Normalize(manifest);
        return manifest;
    }

    private static string ExtractJsonObject(string raw)
    {
        string text = raw.Trim();

        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0) text = text[(firstNewline + 1)..];
            text = text.Trim();
            if (text.EndsWith("```", StringComparison.Ordinal)) text = text[..^3].Trim();
        }

        // The first balanced top-level object wins. Raw IndexOf/LastIndexOf breaks when
        // chatty models put braces in the prose before or after the JSON.
        var candidates = new List<string>();
        int start = -1;
        int depth = 0;
        bool inString = false;
        bool escaped = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (escaped) { escaped = false; continue; }
                if (c == '\\') { escaped = true; continue; }
                if (c == '"') inString = false;
                continue;
            }
            if (c == '"') { inString = true; continue; }
            if (c == '{')
            {
                if (depth == 0) start = i;
                depth++;
            }
            else if (c == '}' && depth > 0)
            {
                depth--;
                if (depth == 0 && start >= 0)
                {
                    candidates.Add(text[start..(i + 1)]);
                    start = -1;
                }
            }
        }

        // Prose can contain valid-looking brace pairs; keep the first one that is
        // actually a manifest-shaped JSON object.
        foreach (string candidate in candidates)
        {
            try
            {
                _ = JsonSerializer.Deserialize<AppManifest>(candidate, Options);
                return candidate;
            }
            catch (JsonException) { /* try the next object */ }
        }

        throw new LlmException("No JSON object was found in the provider response: " + Truncate(raw, 500));
    }

    private static void Normalize(AppManifest manifest)
    {
        manifest.AppId = string.IsNullOrWhiteSpace(manifest.AppId)
            ? "app-" + Guid.NewGuid().ToString("N")[..8]
            : Slug(manifest.AppId);

        manifest.AppName = (manifest.AppName ?? string.Empty).Trim();
        if (manifest.AppName.Length == 0) manifest.AppName = "Untitled App";

        manifest.Theme = (manifest.Theme ?? string.Empty).Trim().ToLowerInvariant();
        if (manifest.Theme is not ("browser" or "light" or "midnight" or "aurora" or "nord" or "cyberpunk" or "dark"))
            manifest.Theme = "browser";

        manifest.DataSource ??= new DataSourceSpec();
        var type = (manifest.DataSource.Type ?? string.Empty).Trim().ToUpperInvariant();
        manifest.DataSource.Type = type switch
        {
            "JSON" => DataSourceTypes.JsonApi,
            "MULTI" or "JSON_MULTI" => DataSourceTypes.JsonMulti,
            "HTML" or "DOM" => DataSourceTypes.HtmlDom,
            "REGEX" => DataSourceTypes.HtmlRegex,
            "" => DataSourceTypes.None,
            _ => type
        };

        manifest.DataSource.Url = Clean(manifest.DataSource.Url);
        // dataSource.url may arrive as a JSON array of URLs (see
        // DataSourceUrlConverter). JSON_MULTI consumes the whole list; every
        // other source type uses one URL, so keep the first entry.
        if (manifest.DataSource.Type != DataSourceTypes.JsonMulti &&
            manifest.DataSource.Url.StartsWith("[", StringComparison.Ordinal))
        {
            try
            {
                var urls = JsonSerializer.Deserialize<string[]>(manifest.DataSource.Url);
                if (urls is not null) manifest.DataSource.Url = urls.FirstOrDefault() ?? string.Empty;
            }
            catch (JsonException) { /* not an array of strings: leave the text alone */ }
        }
        manifest.DataSource.SelectorOrRegex = (manifest.DataSource.SelectorOrRegex ?? string.Empty).Trim();
        if (manifest.DataSource.Type == DataSourceTypes.None)
        {
            manifest.DataSource.Url = string.Empty;
            manifest.DataSource.SelectorOrRegex = string.Empty;
        }

        manifest.Ui ??= new UiSpec();
        manifest.Ui.Html = (manifest.Ui.Html ?? string.Empty).Trim();
        manifest.Ui.Css = (manifest.Ui.Css ?? string.Empty).Trim();
        manifest.Ui.Js = (manifest.Ui.Js ?? string.Empty).Trim();

        if (!manifest.Ui.Html.Contains("id=\"app-root\"", StringComparison.Ordinal) &&
            !manifest.Ui.Html.Contains("id='app-root'", StringComparison.Ordinal))
            manifest.Ui.Html = "<div id=\"app-root\">" + manifest.Ui.Html + "</div>";
    }

    private static string Slug(string value) => Publishing.Slug(value);

    private static string Clean(string? value)
    {
        string text = (value ?? string.Empty).Trim().Trim('`', '"', '\'');
        if (text.Contains("](", StringComparison.Ordinal))
        {
            int open = text.LastIndexOf("](", StringComparison.Ordinal);
            int close = text.LastIndexOf(')');
            if (close > open) text = text[(open + 2)..close];
        }
        return text;
    }

    public static string Truncate(string value, int max) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length <= max ? value : value[..max] + "…";
}

public class LlmException : Exception
{
    public LlmException(string message) : base(message) { }
    public LlmException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// A generation that exceeded its bounded time limit. Distinct from user
/// cancellation (OperationCanceledException with the caller's token) and
/// from a provider error or an invalid generated app (LlmException).
/// </summary>
public sealed class LlmTimeoutException : LlmException
{
    public LlmTimeoutException(string message) : base(message) { }
}
