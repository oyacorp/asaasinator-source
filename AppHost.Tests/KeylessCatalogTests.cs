using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class KeylessCatalogTests
{
    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }

    private static string TempCache() =>
        Path.Combine(Path.GetTempPath(), "asa-keyless-" + Guid.NewGuid().ToString("N") + ".json");

    private const string PollinationsBody =
        """[{"name":"openai-fast","tier":"anonymous","output_modalities":["text"]},{"name":"paid-model","tier":"paid","output_modalities":["text"]}]""";
    private const string KiloBody =
        """{"data":[{"id":"kilo-auto/free"},{"id":"upstage/solar-mini-4-5-free"},{"id":"paid/model"}]}""";
    private const string Llm7Body =
        """{"object":"list","data":[{"id":"gemma4:31b","tier":"turbo","model_type":"chat"},{"id":"gpt-6","tier":"pro","model_type":"chat"},{"id":"z-image-turbo","tier":"pro","model_type":"image"}]}""";
    private const string OvhBody =
        """{"object":"list","data":[{"id":"gpt-oss-20b"},{"id":"Meta-Llama-3_3-70B-Instruct"},{"id":"nvr-tts-en-us"},{"id":"Olala-v1.0-translate"},{"id":"Olala-v1.0-summarise"},{"id":"Qwen3-Embedding-8B"},{"id":"bge-m3"},{"id":"whisper-large-v3"},{"id":"stable-diffusion-xl-base-v10"}]}""";

    private static string BodyFor(Uri uri) => uri.Host switch
    {
        "text.pollinations.ai" => PollinationsBody,
        "api.kilo.ai" => KiloBody,
        "api.llm7.io" => Llm7Body,
        "oai.endpoints.kepler.ai.cloud.ovh.net" => OvhBody,
        _ => "{}"
    };

    [Fact]
    public void Providers_json_lists_the_four_keyless_providers_without_opt_in()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFile("shared", "catalog", "providers.json")));
        var providers = document.RootElement.GetProperty("providers").EnumerateArray()
            .ToDictionary(p => p.GetProperty("id").GetString()!, p => p.Clone());
        foreach (string id in new[] { "pollinations", "kilo", "llm7", "ovh" })
        {
            Assert.True(providers.ContainsKey(id), $"missing provider {id}");
            var provider = providers[id];
            Assert.False(provider.GetProperty("keyRequired").GetBoolean());
            Assert.False(provider.TryGetProperty("optIn", out var optIn) && optIn.GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(provider.GetProperty("note").GetString()));
        }
        Assert.Contains("log prompts", providers["kilo"].GetProperty("note").GetString());
    }

    [Fact]
    public void Bundled_seed_has_the_verified_keyless_entries()
    {
        var seed = new KeylessCatalog().LoadSeed();
        Assert.Equal(6, seed.Count);
        Assert.All(seed, m =>
        {
            Assert.False(m.KeyRequired);
            Assert.Equal("free", m.Tier);
            Assert.Contains(m.Provider, KeylessCatalog.ProviderIds);
            Assert.False(string.IsNullOrWhiteSpace(m.Model));
        });
        Assert.Contains(seed, m => m.Provider == "pollinations" && m.Model == "openai-fast");
        Assert.Contains(seed, m => m.Provider == "kilo" && m.Model == "kilo-auto/free");
        Assert.Contains(seed, m => m.Provider == "kilo" && m.Model == "upstage/solar-mini-4-5-free");
        Assert.Contains(seed, m => m.Provider == "llm7" && m.Model == "turbo");
        Assert.Contains(seed, m => m.Provider == "ovh" && m.Model == "gpt-oss-20b");
        Assert.Contains(seed, m => m.Provider == "ovh" && m.Model == "Meta-Llama-3_3-70B-Instruct");
    }

    [Fact]
    public async Task Live_fetch_merges_keyless_entries_with_free_tier_and_no_key()
    {
        var handler = new FakeHandler(req => BodyFor(req.RequestUri!));
        var catalog = new LlmCatalog(RepoFile("config", "llm-catalog.json"));
        int before = catalog.All.Count;
        var keyless = new KeylessCatalog(new HttpClient(handler), TempCache());
        var result = await keyless.RefreshAsync();

        Assert.Equal(new[] { "pollinations", "kilo", "llm7", "ovh" }, result.LiveProviders.OrderBy(x => x == "pollinations" ? 0 : x == "kilo" ? 1 : x == "llm7" ? 2 : 3).ToArray());
        Assert.Empty(result.CachedProviders);
        Assert.Empty(result.SeedProviders);
        Assert.All(result.Models, m =>
        {
            Assert.Equal("free", m.Tier);
            Assert.False(m.KeyRequired);
            Assert.Equal("openai-chat", m.Protocol);
        });

        catalog.MergeKeyless(result.Models);
        var all = catalog.All;
        Assert.True(all.Count > before);
        var pollinations = all.Single(m => m.Provider == "pollinations");
        Assert.Equal("openai-fast", pollinations.Model);
        Assert.Equal("/openai", pollinations.ChatPath);
        Assert.False(pollinations.KeyRequired);
        Assert.Contains(all, m => m.Provider == "kilo" && m.Model == "kilo-auto/free");
        Assert.Contains(all, m => m.Provider == "llm7" && m.Model == "gemma4:31b");
        Assert.Contains(all, m => m.Provider == "ovh" && m.Model == "gpt-oss-20b");
        // Paid / non-matching entries are never offered.
        Assert.DoesNotContain(all, m => m.Model == "paid/model");
        Assert.DoesNotContain(all, m => m.Model == "gpt-6");
        Assert.DoesNotContain(all, m => m.Model == "z-image-turbo");
        Assert.DoesNotContain(all, m => m.Model == "nvr-tts-en-us");
        // The static catalog is preserved.
        Assert.Contains(all, m => m.Id == "ollama-local");
        Assert.Contains(all, m => m.Id == "test-random");

        try { File.Delete(keyless.CachePath); } catch (IOException) { }
    }

    [Fact]
    public async Task Failed_fetch_falls_back_to_cache_when_available()
    {
        string cache = TempCache();
        var live = new KeylessCatalog(new HttpClient(new FakeHandler(req => BodyFor(req.RequestUri!))), cache);
        var first = await live.RefreshAsync();
        Assert.True(File.Exists(cache));
        Assert.NotEmpty(first.Models);
        Assert.Contains(first.Models, m => m.Model == "gemma4:31b");

        var offline = new KeylessCatalog(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))), cache);
        var second = await offline.RefreshAsync();
        Assert.Empty(second.LiveProviders);
        Assert.Equal(new[] { "pollinations", "kilo", "llm7", "ovh" }.OrderBy(x => x), second.CachedProviders.OrderBy(x => x));
        Assert.Equal(first.Models.Select(m => m.Id).OrderBy(x => x), second.Models.Select(m => m.Id).OrderBy(x => x));
        Assert.All(second.Models, m => Assert.False(m.KeyRequired));
        try { File.Delete(cache); } catch (IOException) { }
    }

    [Fact]
    public async Task Failed_fetch_without_cache_falls_back_to_the_bundled_seed()
    {
        string cache = TempCache();
        var offline = new KeylessCatalog(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))), cache);
        var result = await offline.RefreshAsync();

        Assert.Empty(result.LiveProviders);
        Assert.Empty(result.CachedProviders);
        Assert.Equal(4, result.SeedProviders.Count);
        Assert.Equal(6, result.Models.Count);
        Assert.Contains(result.Models, m => m.Model == "openai-fast" && !m.KeyRequired);
        Assert.Contains(result.Models, m => m.Model == "gpt-oss-20b" && !m.KeyRequired);
        // A failed refresh still leaves a usable picker (and records the merged fallback as last-known-good).
        Assert.True(File.Exists(cache));
        try { File.Delete(cache); } catch (IOException) { }
    }

    [Fact]
    public async Task A_single_provider_outage_keeps_that_providers_cached_entries_while_others_stay_live()
    {
        string cache = TempCache();
        var good = new KeylessCatalog(new HttpClient(new FakeHandler(req => BodyFor(req.RequestUri!))), cache);
        var first = await good.RefreshAsync();

        var partial = new KeylessCatalog(new HttpClient(new FakeHandler(req =>
            req.RequestUri!.Host == "api.llm7.io" ? throw new HttpRequestException("down") : BodyFor(req.RequestUri!))), cache);
        var second = await partial.RefreshAsync();
        Assert.Contains("kilo", second.LiveProviders);
        Assert.Contains("llm7", second.CachedProviders);
        Assert.Contains(second.Models, m => m.Provider == "llm7" && m.Model == "gemma4:31b");
        Assert.Equal(first.Models.Count, second.Models.Count);
        try { File.Delete(cache); } catch (IOException) { }
    }

    [Fact]
    public void Ovh_non_chat_models_are_filtered_out()
    {
        string json = """
        {"object":"list","data":[
          {"id":"gpt-oss-20b"},{"id":"gpt-oss-120b"},{"id":"Meta-Llama-3_3-70B-Instruct"},
          {"id":"DeepSeek-V4.1-Flash-1017"},{"id":"Qwen3.5-9B"},
          {"id":"nvr-tts-de-de"},{"id":"nvr-tts-en-us"},{"id":"Olala-v1.0-translate"},
          {"id":"Olala-v1.0-summarise"},{"id":"Olala-v1.0-mini-7A1B"},
          {"id":"Qwen3-Embedding-8B"},{"id":"bge-m3"},{"id":"bge-multilingual-gemma2"},
          {"id":"whisper-large-v3"},{"id":"whisper-large-v3-turbo"},
          {"id":"stable-diffusion-xl-base-v10"}
        ]}
        """;
        var ids = KeylessCatalog.ParseModelIds("ovh", json);
        Assert.Contains("gpt-oss-20b", ids);
        Assert.Contains("gpt-oss-120b", ids);
        Assert.Contains("Meta-Llama-3_3-70B-Instruct", ids);
        Assert.Contains("DeepSeek-V4.1-Flash-1017", ids);
        Assert.Contains("Qwen3.5-9B", ids);
        Assert.DoesNotContain(ids, id => id.Contains("tts") || id.StartsWith("Olala-") || id.Contains("Embedding")
                                          || id.StartsWith("bge-") || id.Contains("whisper") || id.Contains("diffusion"));
    }

    [Fact]
    public void Llm7_keeps_only_turbo_chat_models_and_kilo_only_free_ids()
    {
        Assert.Equal(new[] { "gemma4:31b" }, KeylessCatalog.ParseModelIds("llm7", Llm7Body).ToArray());
        Assert.Equal(new[] { "kilo-auto/free", "upstage/solar-mini-4-5-free" }, KeylessCatalog.ParseModelIds("kilo", KiloBody).ToArray());
        Assert.Equal(new[] { "openai-fast" }, KeylessCatalog.ParseModelIds("pollinations", PollinationsBody).ToArray());
    }

    [Fact]
    public async Task Pollinations_gets_an_explicit_model_id_and_no_authorization_header()
    {
        var manifest = SeedCatalog.HelloWorld();
        string completion = JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { content = JsonSerializer.Serialize(manifest) } } }
        });
        var handler = new FakeHandler(_ => completion);
        var catalog = new LlmCatalog(RepoFile("config", "llm-catalog.json"));
        var seed = new KeylessCatalog().LoadSeed();
        catalog.MergeKeyless(seed);
        var llm = new LlmService(new HttpClient(handler), catalog);

        var result = await llm.GenerateByModelAsync("pollinations-openai-fast", "hello world", string.Empty);

        Assert.Equal("Hello World", result.AppName);
        Assert.Single(handler.Calls);
        var call = handler.Calls[0];
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("https://text.pollinations.ai/openai", call.Uri);
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal("openai-fast", body.RootElement.GetProperty("model").GetString());
        Assert.False(call.HasAuthorization);
    }

    [Fact]
    public void Corrupt_cache_is_ignored_and_seed_is_used()
    {
        string cache = TempCache();
        File.WriteAllText(cache, "{ not valid json");
        try
        {
            var keyless = new KeylessCatalog(new HttpClient(), cache);
            Assert.Empty(keyless.LoadCache());
            Assert.Equal(6, keyless.LoadOffline().Count);
        }
        finally { try { File.Delete(cache); } catch (IOException) { } }
    }

    private sealed record Call(HttpMethod Method, string Uri, string Body, bool HasAuthorization);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string> _respond;
        public List<Call> Calls { get; } = new();

        public FakeHandler(Func<HttpRequestMessage, string> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add(new Call(request.Method, request.RequestUri!.ToString(), body,
                request.Headers.Authorization is not null));
            string json = _respond(request);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
