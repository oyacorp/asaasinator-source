// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

/// <summary>
/// App-generation progress against a fake slow local (Ollama) stream:
/// no output for a while, first output, a pause between chunks, then a
/// complete manifest. Timeout, provider error, invalid app and real
/// cancellation are each reported distinctly.
/// </summary>
public class GenerationProgressTests
{
    private static readonly LlmModelInfo OllamaInfo = new()
    {
        Id = "ollama-local", Protocol = "ollama-generate", BaseUrl = "http://localhost:11434", Model = "llama3.2"
    };

    private static string ManifestJson() => JsonSerializer.Serialize(SeedCatalog.HelloWorld());

    private static List<(int DelayMs, byte[] Bytes)> OllamaChunks(string fullResponse, params int[] delaysMs)
    {
        int third = Math.Max(1, fullResponse.Length / 3);
        string[] parts =
        {
            fullResponse[..third],
            fullResponse[third..(third * 2)],
            fullResponse[(third * 2)..]
        };
        var list = new List<(int, byte[])>();
        for (int i = 0; i < parts.Length; i++)
        {
            string line = JsonSerializer.Serialize(new { model = "llama3.2", response = parts[i], done = false }) + "\n";
            list.Add((delaysMs[i], Encoding.UTF8.GetBytes(line)));
        }
        list.Add((delaysMs[^1], Encoding.UTF8.GetBytes("{\"model\":\"llama3.2\",\"response\":\"\",\"done\":true}\n")));
        return list;
    }

    [Fact]
    public async Task Slow_stream_delivers_first_output_before_completion()
    {
        var handler = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 400, 300, 100));
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromSeconds(10));
        var deltas = new List<string>();
        var deltaTimes = new List<long>();
        var sw = Stopwatch.StartNew();

        var result = await provider.GenerateStreamingAsync("make hello", null, d =>
        {
            deltas.Add(d);
            deltaTimes.Add(sw.ElapsedMilliseconds);
        }, CancellationToken.None);

        Assert.Equal("Hello World", result.AppName);
        Assert.Equal(ManifestJson(), string.Concat(deltas));
        Assert.Equal(3, deltas.Count);
        // First output arrived well before the stream ended (400ms initial
        // delay + 300ms pause between chunks), proving incremental delivery.
        Assert.True(deltaTimes[0] >= 350, $"first delta at {deltaTimes[0]}ms");
        Assert.True(deltaTimes[0] < sw.ElapsedMilliseconds - 200,
            $"first delta at {deltaTimes[0]}ms but total was {sw.ElapsedMilliseconds}ms");
        Assert.False(handler.Body!.CancellationObserved);
    }

    [Fact]
    public async Task Slow_stream_times_out_distinctly()
    {
        var handler = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 5000, 0, 0));
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromMilliseconds(300));
        var deltas = new List<string>();
        var sw = Stopwatch.StartNew();

        var ex = await Assert.ThrowsAsync<LlmTimeoutException>(() =>
            provider.GenerateStreamingAsync("make hello", null, deltas.Add, CancellationToken.None));

        Assert.Contains("did not finish", ex.Message);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"timeout took {sw.ElapsedMilliseconds}ms");
        Assert.Empty(deltas);
    }

    [Fact]
    public async Task Dynamic_timeout_provider_sets_the_budget()
    {
        var handler = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 5000, 0, 0));
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo,
            timeoutProvider: () => TimeSpan.FromMilliseconds(300));

        Assert.Equal(TimeSpan.FromMilliseconds(300), provider.GenerationTimeout);
        await Assert.ThrowsAsync<LlmTimeoutException>(() =>
            provider.GenerateStreamingAsync("make hello", null, _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task Sampling_options_ride_the_payload_only_when_configured()
    {
        var handler = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 10, 10, 10));
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo,
            generationTimeout: TimeSpan.FromSeconds(10),
            sampling: () => new OllamaSampling(0.4, 1.3));
        await provider.GenerateStreamingAsync("make hello", null, _ => { }, CancellationToken.None);
        Assert.Contains("\"temperature\":0.4", handler.RequestBody);
        Assert.Contains("\"repeat_penalty\":1.3", handler.RequestBody);

        var plain = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 10, 10, 10));
        var defaultProvider = new OllamaProvider(new HttpClient(plain), OllamaInfo,
            generationTimeout: TimeSpan.FromSeconds(10));
        await defaultProvider.GenerateStreamingAsync("make hello", null, _ => { }, CancellationToken.None);
        Assert.DoesNotContain("temperature", plain.RequestBody);
        Assert.DoesNotContain("repeat_penalty", plain.RequestBody);
    }

    [Fact]
    public async Task Cancellation_aborts_the_provider_call()
    {
        var handler = new SlowOllamaHandler(OllamaChunks(ManifestJson(), 5000, 0, 0));
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromSeconds(30));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.GenerateStreamingAsync("make hello", null, _ => { }, cts.Token));

        Assert.IsNotType<LlmTimeoutException>(ex);
        Assert.True(handler.Body!.CancellationObserved);
    }

    [Fact]
    public async Task Provider_http_error_surfaces_without_deltas()
    {
        var handler = new ErrorHandler(HttpStatusCode.InternalServerError, "kaput");
        var provider = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromSeconds(10));
        var deltas = new List<string>();

        var ex = await Assert.ThrowsAsync<LlmException>(() =>
            provider.GenerateStreamingAsync("make hello", null, deltas.Add, CancellationToken.None));

        Assert.Contains("500", ex.Message);
        Assert.Contains("kaput", ex.Message);
        Assert.Empty(deltas);
    }

    [Fact]
    public async Task LlmService_reports_real_phases_in_order()
    {
        string json = ManifestJson();
        var handler = new SlowOllamaHandler(OllamaChunks(json, 250, 100, 50));
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        var llm = new LlmService(new HttpClient(handler), catalog);
        var info = catalog.Get("ollama-local")!;
        llm.RegisterModelProvider("ollama-local",
            new OllamaProvider(new HttpClient(handler), info, generationTimeout: TimeSpan.FromSeconds(10)));

        var phases = new List<string>();
        var deltas = new List<string>();
        var manifest = await llm.GenerateByModelAsync("ollama-local", "make hello", string.Empty,
            deltas.Add, CancellationToken.None, null, phases.Add);

        Assert.Equal("Hello World", manifest.AppName);
        Assert.Equal(new[] { "sending", "waiting", "receiving", "validating" }, phases);
        Assert.Equal(json, string.Concat(deltas));
    }

    [Fact]
    public async Task Invalid_generated_app_is_reported_distinctly()
    {
        const string invalid = """{"appId":"x","appName":"X","theme":"browser","dataSource":{"type":"BOGUS","url":""},"ui":{"html":"","css":"","js":""}}""";
        var handler = new SlowOllamaHandler(OllamaChunks(invalid, 50, 50, 50));
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        var llm = new LlmService(new HttpClient(handler), catalog);
        var info = catalog.Get("ollama-local")!;
        llm.RegisterModelProvider("ollama-local",
            new OllamaProvider(new HttpClient(handler), info, generationTimeout: TimeSpan.FromSeconds(10)));

        var phases = new List<string>();
        var ex = await Assert.ThrowsAsync<LlmException>(() =>
            llm.GenerateByModelAsync("ollama-local", "make hello", string.Empty, _ => { },
                CancellationToken.None, null, phases.Add));

        Assert.IsNotType<LlmTimeoutException>(ex);
        Assert.Contains("incomplete", ex.Message);
        Assert.Contains("validating", phases);
    }

    [Fact]
    public void Shell_keeps_one_status_line_guards_late_events_and_hides_nothing_early()
    {
        string html = ShellHtml();

        // One live status line in the workbench and one in the phone shell.
        Assert.Contains("id=\"genStatus\"", html);
        Assert.Contains("id=\"stageGenStatus\"", html);
        Assert.Contains("gen-status", html);

        // Output starts collapsed behind an explicit toggle.
        Assert.Contains("Show build output", html);
        Assert.Contains("aria-expanded=\"false\"", html);

        // Late events from a cancelled/superseded build carry a stale
        // requestId and are dropped before they can touch the status.
        Assert.Contains("msg.requestId===genActive.id", html);
        Assert.Contains("msg.requestId===bgGen.id", html);

        // Cancel goes to the host for the active build (not UI-only), and the
        // legacy UI-only flag is gone.
        Assert.Contains("notify('generateCancel'", html);
        Assert.DoesNotContain("__asaCancelGen", html);

        // The 15s loading-overlay auto-hide must not fire during a build.
        Assert.Contains("if(!generationActive)$('stageLoading').classList.remove('show')", html);

        // Diagnostics/output render as text only.
        Assert.Contains("els.stream.textContent+=text", html);
        Assert.DoesNotContain("els.stream.innerHTML", html);

        // Regression: progress events carry the generate requestId but must
        // not resolve the pending generate request before its final result.
        Assert.Contains("if(msg.type!=='llmProgress')", html);

        // Cancelled builds close the phone stage via an event (generate()
        // runs in the outer shell scope and cannot see the phone scope's
        // stage variables; referencing them throws at runtime).
        Assert.Contains("asaGenCancelled", html);
        Assert.DoesNotContain("if(mode==='phone'){STAGE.classList.remove('open');restoreMount();}", html);
    }

    [Fact]
    public void Host_wires_cancel_and_phase_progress()
    {
        string program = ReadRepoFile("Program.cs");
        Assert.Contains("case \"generateCancel\"", program);
        Assert.Contains("type = \"llmProgress\"", program);
        Assert.Contains("_buildJobs.TryEnqueue", program);
        Assert.Contains("snap.ElapsedMs", program);
        Assert.Contains("_buildJobs.Dispose()", program);
    }

    private static string ShellHtml() => ReadRepoFile(Path.Combine("wwwroot", "index.html"));

    private static string ReadRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
            string nested = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(nested))
            {
                string rootCandidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(rootCandidate)) return File.ReadAllText(rootCandidate);
            }
        }
        throw new FileNotFoundException(relative);
    }

    /// <summary>A response body that yields NDJSON chunks with per-chunk delays, honoring cancellation.</summary>
    private sealed class SlowStream : Stream
    {
        private readonly Queue<(int DelayMs, byte[] Bytes)> _chunks;
        private readonly CancellationToken _ct;
        private byte[] _current = Array.Empty<byte>();
        private int _pos;

        public bool CancellationObserved { get; private set; }

        public SlowStream(IEnumerable<(int DelayMs, byte[] Bytes)> chunks, CancellationToken ct)
        {
            _chunks = new Queue<(int, byte[])>(chunks);
            _ct = ct;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_ct, cancellationToken);
            while (_pos >= _current.Length)
            {
                if (_chunks.Count == 0) return 0;
                var (delay, bytes) = _chunks.Dequeue();
                try { await Task.Delay(delay, linked.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { CancellationObserved = true; throw; }
                _current = bytes;
                _pos = 0;
            }
            int n = Math.Min(count, _current.Length - _pos);
            Array.Copy(_current, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SlowOllamaHandler : HttpMessageHandler
    {
        private readonly List<(int DelayMs, byte[] Bytes)> _chunks;
        public SlowStream? Body { get; private set; }
        public string? RequestBody { get; private set; }

        public SlowOllamaHandler(List<(int DelayMs, byte[] Bytes)> chunks) => _chunks = chunks;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            Body = new SlowStream(_chunks, cancellationToken);
            var content = new StreamContent(Body);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-ndjson");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }
    }

    private sealed class ErrorHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public ErrorHandler(HttpStatusCode status, string body) { _status = status; _body = body; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            });
    }
}
