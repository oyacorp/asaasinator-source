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

/// <summary>Ollama endpoint state. Remote endpoints never report local install state.</summary>
public enum OllamaState
{
    NotInstalled, Stopped, Unreachable, InvalidResponse, NoModels, Ready,
    RemoteUnreachable, RemoteReady
}

public sealed record OllamaStatus(OllamaState State, bool Remote, IReadOnlyList<OllamaModel> Models,
    string Message, string NextStep);

/// <summary>
/// Talks to an existing local Ollama daemon. It only reads /api/tags, posts to
/// /api/generate and (on explicit user request) /api/pull. It never installs
/// Ollama, starts the service, switches providers or downloads without consent.
/// </summary>
public sealed class OllamaService
{
    /// <summary>Small model that works with the existing structured JSON generation flow.</summary>
    public const string DefaultModel = "qwen2.5:0.5b";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;
    private readonly string? _baseUrlOverride;

    public OllamaService(HttpClient? http = null, string? baseUrl = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _baseUrlOverride = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.TrimEnd('/');
    }

    public static string BaseUrl =>
        (Environment.GetEnvironmentVariable("OLLAMA_HOST") ?? "http://localhost:11434").TrimEnd('/');

    /// <summary>The endpoint actually used (an explicit override wins, for tests and custom setups).</summary>
    public string Endpoint => _baseUrlOverride ?? BaseUrl;

    /// <summary>True when the endpoint is not this machine's loopback address.</summary>
    public bool IsRemote
    {
        get
        {
            if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri)) return true;
            string host = uri.Host.ToLowerInvariant();
            return !(host is "localhost" or "127.0.0.1" or "::1" or "0.0.0.0");
        }
    }

    private static List<OllamaModel> ParseModels(string body)
    {
        using var document = JsonDocument.Parse(body);
        var result = new List<OllamaModel>();
        if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            throw new JsonException("missing models array");
        foreach (var item in models.EnumerateArray())
        {
            string name = item.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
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

    public async Task<List<OllamaModel>> ListModelsAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(Endpoint + "/api/tags", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new();
            return ParseModels(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            Console.Error.WriteLine($"[ollama] model detection unavailable: {ex.Message}");
            return new();
        }
    }

    public Task<bool> IsAvailableAsync(CancellationToken ct = default) =>
        ListModelsAsync(ct).ContinueWith(t => t.Result.Count > 0, TaskScheduler.Default);

    /// <summary>
    /// Classifies the endpoint. <paramref name="isInstalled"/> lets tests decide the
    /// local binary state; it is only consulted for a local endpoint.
    /// </summary>
    public async Task<OllamaStatus> ProbeAsync(Func<bool>? isInstalled = null, CancellationToken ct = default)
    {
        bool remote = IsRemote;
        try
        {
            using var response = await _http.GetAsync(Endpoint + "/api/tags", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                int code = (int)response.StatusCode;
                return remote
                    ? new OllamaStatus(OllamaState.RemoteUnreachable, true, Array.Empty<OllamaModel>(),
                        $"The remote Ollama endpoint {Endpoint} answered HTTP {code}.",
                        "Check the endpoint URL and OLLAMA_HOST. This app will not start or install a remote service.")
                    : new OllamaStatus(OllamaState.InvalidResponse, false, Array.Empty<OllamaModel>(),
                        $"Ollama at {Endpoint} answered HTTP {code}.",
                        "Check that OLLAMA_HOST points at the Ollama API (default http://localhost:11434).");
            }

            List<OllamaModel> models;
            try
            {
                models = ParseModels(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            }
            catch (JsonException)
            {
                return new OllamaStatus(OllamaState.InvalidResponse, remote, Array.Empty<OllamaModel>(),
                    $"Ollama at {Endpoint} returned an invalid response.",
                    "Make sure the endpoint is the Ollama API, then check again.");
            }

            if (models.Count == 0)
            {
                return new OllamaStatus(remote ? OllamaState.RemoteReady : OllamaState.NoModels, remote, models,
                    remote ? $"Remote Ollama at {Endpoint} is reachable but has no models."
                           : "Ollama is running but has no models.",
                    "Set up the default model below, or run: ollama pull <model>");
            }

            return new OllamaStatus(remote ? OllamaState.RemoteReady : OllamaState.Ready, remote, models,
                $"Ollama ready ({models.Count} model(s)).",
                "Choose a local model in the model picker.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            if (remote)
                return new OllamaStatus(OllamaState.RemoteUnreachable, true, Array.Empty<OllamaModel>(),
                    $"The remote Ollama endpoint {Endpoint} is unreachable.",
                    "Check the endpoint and your network. This app will not start or install a remote service.");

            bool? installed = null;
            try { installed = (isInstalled ?? DefaultBinaryProbe)(); } catch { installed = null; }
            return installed switch
            {
                true => new OllamaStatus(OllamaState.Stopped, false, Array.Empty<OllamaModel>(),
                    $"Ollama is installed but not responding at {Endpoint}.",
                    "Start it yourself with: ollama serve  (this app never starts services)"),
                false => new OllamaStatus(OllamaState.NotInstalled, false, Array.Empty<OllamaModel>(),
                    "Ollama is not installed (or not on PATH).",
                    "Install it from https://ollama.com, then press Check again. This app will not install it."),
                _ => new OllamaStatus(OllamaState.Unreachable, false, Array.Empty<OllamaModel>(),
                    $"Nothing is answering at {Endpoint}.",
                    "Is Ollama running? Try: ollama serve")
            };
        }
    }

    private static bool DefaultBinaryProbe() =>
        FindOnPath(OperatingSystem.IsWindows() ? "ollama.exe" : "ollama");

    private static bool FindOnPath(string executable)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return false;
        foreach (string dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { if (File.Exists(Path.Combine(dir, executable))) return true; } catch { /* malformed PATH */ }
        }
        return false;
    }

    /// <summary>
    /// Verified download size for a model, read from the public Ollama registry
    /// manifest (sum of layer sizes). Null when it cannot be verified - callers
    /// must then refuse to start a download.
    /// </summary>
    public async Task<long?> GetModelSizeAsync(string model, CancellationToken ct = default)
    {
        try
        {
            string[] parts = (model ?? string.Empty).Split(':', 2);
            string name = parts[0].Trim();
            string tag = parts.Length > 1 && parts[1].Trim().Length > 0 ? parts[1].Trim() : "latest";
            if (name.Length == 0) return null;
            using var response = await _http.GetAsync(
                $"https://registry.ollama.ai/v2/library/{name}/manifests/{tag}", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (!document.RootElement.TryGetProperty("layers", out var layers) || layers.ValueKind != JsonValueKind.Array)
                return null;
            long total = 0;
            bool any = false;
            foreach (var layer in layers.EnumerateArray())
                if (layer.TryGetProperty("size", out var size) && size.TryGetInt64(out long value)) { total += value; any = true; }
            return any ? total : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends one tiny generation request to prove a named model actually answers.
    /// Used after an explicit pull and when reusing an existing install, so
    /// "ready" never means only "listed". Bounded by the caller's client timeout.
    /// </summary>
    public async Task<(bool Ok, string Error)> VerifyModelAsync(string model, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return (false, "No model specified.");
        try
        {
            string payload = JsonSerializer.Serialize(new
            {
                model,
                prompt = "Reply with OK.",
                stream = false,
                options = new { num_predict = 8 }
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint + "/api/generate")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (false, $"Ollama answered HTTP {(int)response.StatusCode} for model {model}.");
            using var document = JsonDocument.Parse(text);
            string answer = document.RootElement.TryGetProperty("response", out var node)
                ? node.GetString() ?? string.Empty
                : string.Empty;
            return string.IsNullOrWhiteSpace(answer)
                ? (false, $"Model {model} answered with no text.")
                : (true, string.Empty);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or OperationCanceledException)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Downloads a model only after the caller obtained consent. Cancellation is a
    /// normal result: the app keeps working with no model.
    /// </summary>
    public async Task<(bool Ok, string Error)> PullAsync(string model,
        IProgress<(string Status, long Completed, long Total)>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return (false, "No model specified.");
        try
        {
            string payload = JsonSerializer.Serialize(new { model, stream = true });
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint + "/api/pull")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (false, $"Ollama answered HTTP {(int)response.StatusCode}.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    if (root.TryGetProperty("error", out var error))
                        return (false, error.GetString() ?? "Ollama reported an error.");
                    string status = root.TryGetProperty("status", out var st) ? st.GetString() ?? string.Empty : string.Empty;
                    long completed = root.TryGetProperty("completed", out var cp) && cp.TryGetInt64(out long c) ? c : 0;
                    long total = root.TryGetProperty("total", out var tp) && tp.TryGetInt64(out long t) ? t : 0;
                    progress?.Report((status, completed, total));
                    if (status == "success") return (true, string.Empty);
                }
                catch (JsonException) { /* keep-alive line */ }
            }
            return (true, string.Empty);
        }
        catch (OperationCanceledException)
        {
            return (false, "cancelled");
        }
        catch (HttpRequestException ex)
        {
            return (false, ex.Message);
        }
    }
}

/// <summary>Local Ollama generation adapter - no API key, no network fallback.</summary>
public sealed class OllamaProvider : ProviderBase
{
    /// <summary>
    /// Bounded budget for one local generation, matched to the shell's
    /// generation-request wait so the host answers with a distinct timeout
    /// error instead of hanging. Applies only to loopback endpoints; cloud
    /// providers keep their own HttpClient timeouts untouched.
    /// </summary>
    public static readonly TimeSpan DefaultGenerationTimeout = TimeSpan.FromSeconds(200);

    private readonly LlmModelInfo _info;
    private readonly OllamaService? _service;
    private readonly TimeSpan _generationTimeout;
    private readonly Func<TimeSpan>? _timeoutProvider;
    private readonly Func<OllamaSampling>? _sampling;

    public OllamaProvider(HttpClient http, LlmModelInfo info, OllamaService? service = null,
        TimeSpan? generationTimeout = null, Func<TimeSpan>? timeoutProvider = null,
        Func<OllamaSampling>? sampling = null) : base(http)
    {
        _info = info;
        _service = service;
        _generationTimeout = generationTimeout ?? DefaultGenerationTimeout;
        _timeoutProvider = timeoutProvider;
        _sampling = sampling;
    }

    public override string DefaultModel => _info.Model;

    /// <summary>The bounded budget applied to loopback generation calls (live setting when wired).</summary>
    public TimeSpan GenerationTimeout => _timeoutProvider?.Invoke() ?? _generationTimeout;

    private object Payload(string userPrompt, string? model, bool stream)
    {
        var options = new Dictionary<string, object>
        {
            // Give a full manifest room: Ollama's defaults truncate long JSON.
            ["num_ctx"] = 8192,
            ["num_predict"] = 4096
        };
        var sampling = _sampling?.Invoke() ?? default;
        if (sampling.Temperature is double temperature) options["temperature"] = temperature;
        if (sampling.RepeatPenalty is double repeatPenalty) options["repeat_penalty"] = repeatPenalty;
        return new
        {
            model = string.IsNullOrWhiteSpace(model) ? ResolveModel(null) : model.Trim(),
            system = LlmService.SystemPrompt,
            prompt = userPrompt,
            stream,
            format = "json",
            options
        };
    }

    private static bool IsLoopbackEndpoint()
    {
        if (!Uri.TryCreate(OllamaService.BaseUrl, UriKind.Absolute, out var uri)) return false;
        string host = uri.Host.ToLowerInvariant();
        return host is "localhost" or "127.0.0.1" or "::1" or "0.0.0.0";
    }

    private void ThrowHttpError(int statusCode, string text) =>
        throw new LlmException($"Ollama HTTP {statusCode}: {ManifestParser.Truncate(text, 400)}. " +
                               "Install Ollama and pull a model yourself (Settings → Local model) - the app only downloads after you confirm.");

    public override async Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
    {
        string target = OllamaService.BaseUrl + "/api/generate";
        string body = JsonSerializer.Serialize(Payload(userPrompt, model, stream: false), SerializerOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, target)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) ThrowHttpError((int)response.StatusCode, text);

        using var json = JsonDocument.Parse(text);
        string content = ProviderBase.RequirePath(json.RootElement, "response").GetString() ?? string.Empty;
        return ManifestParser.Parse(content);
    }

    /// <summary>
    /// Streamed generation: forwards each non-empty "response" chunk to
    /// <paramref name="onDelta"/> as it arrives (other fields, such as any
    /// reasoning/thinking text, are never forwarded). The caller's
    /// cancellation token aborts the HTTP request immediately; a separate
    /// bounded budget for loopback endpoints turns an over-long generation
    /// into an <see cref="LlmTimeoutException"/> instead of a hang.
    /// </summary>
    public async Task<AppManifest> GenerateStreamingAsync(
        string userPrompt, string? model, Action<string>? onDelta, CancellationToken cancellationToken)
    {
        string target = OllamaService.BaseUrl + "/api/generate";
        string body = JsonSerializer.Serialize(Payload(userPrompt, model, stream: true), SerializerOptions);

        TimeSpan budget = GenerationTimeout;
        using var timeoutCts = new CancellationTokenSource();
        if (IsLoopbackEndpoint()) timeoutCts.CancelAfter(budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        CancellationToken ct = linked.Token;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, target)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                ThrowHttpError((int)response.StatusCode, text);
            }

            var collected = new StringBuilder();
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var chunk = JsonDocument.Parse(line);
                    var root = chunk.RootElement;
                    if (root.TryGetProperty("error", out var error))
                        throw new LlmException($"Ollama error: {ManifestParser.Truncate(error.GetString() ?? "unknown error", 400)}");
                    if (root.TryGetProperty("response", out var part) && part.ValueKind == JsonValueKind.String)
                    {
                        string? text = part.GetString();
                        if (!string.IsNullOrEmpty(text))
                        {
                            collected.Append(text);
                            onDelta?.Invoke(text);
                        }
                    }
                }
                catch (JsonException) { /* keep-alive or partial line */ }
            }
            return ManifestParser.Parse(collected.ToString());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Not the caller cancelling: our bounded budget (or the HttpClient
            // timeout) stopped a slow local generation. Report it distinctly.
            string bound = timeoutCts.IsCancellationRequested
                ? $"within {(int)budget.TotalSeconds}s"
                : "within the host time limit";
            throw new LlmTimeoutException(
                $"Ollama did not finish {bound} and the request was stopped. Try a smaller prompt or a faster local model.");
        }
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
