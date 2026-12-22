// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Text;
using System.Text.Json;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

/// <summary>
/// Host-owned build jobs against a deliberately slow local-model stub:
/// status/cancel stay responsive while a model call is blocked, queued jobs
/// can be cancelled before they ever run, nothing publishes before
/// validation, the queue is bounded, and dispose (host quit) cancels cleanly.
/// </summary>
public class BuildJobTests
{
    private static readonly LlmModelInfo OllamaInfo = new()
    {
        Id = "ollama-local", Protocol = "ollama-generate", BaseUrl = "http://localhost:11434", Model = "llama3.2"
    };

    private static BuildJobService SvcWith(IConfigurableLLMProvider provider, int capacity = 8,
        Action<BuildJobSnapshot, string?>? onProgress = null, Action<BuildJobSnapshot>? onFinished = null)
    {
        var catalog = new LlmCatalog(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));
        var llm = new LlmService(new HttpClient(), catalog);
        llm.RegisterModelProvider("ollama-local", provider);
        return new BuildJobService(llm, onProgress, onFinished, capacity);
    }

    private static async Task<BuildJobSnapshot> WaitState(BuildJobService svc, string id, string state)
    {
        for (int i = 0; i < 250; i++)
        {
            var snap = svc.Get(id);
            if (snap is not null && snap.State == state) return snap;
            await Task.Delay(20);
        }
        throw new TimeoutException($"job {id} never reached {state}");
    }

    private static async Task<BuildJobSnapshot> Finish(BuildJobService svc, string id) =>
        (await svc.WaitAsync(id).WaitAsync(TimeSpan.FromSeconds(15)))!;

    [Fact]
    public async Task Running_job_does_not_block_status_queries_or_cancel()
    {
        var gate = new GatedProvider();
        using var svc = SvcWith(gate);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "make hello", "", null, false, out var err), err);
        var running = await WaitState(svc, "job-1", "running");
        Assert.True(sw.ElapsedMilliseconds < 5000, $"enqueue+running took {sw.ElapsedMilliseconds}ms");

        // While the provider call is blocked, snapshots and cancel stay fast:
        // no lock is held across the model call.
        sw.Restart();
        Assert.Equal("running", svc.Get("job-1")!.State);
        Assert.Contains(svc.ListJobs(), j => j.Id == "job-1");
        Assert.True(svc.Cancel("job-1"));
        Assert.True(sw.ElapsedMilliseconds < 2000, $"status+cancel took {sw.ElapsedMilliseconds}ms");

        var done = await Finish(svc, "job-1");
        Assert.Equal("cancelled", done.State);
        Assert.Equal("cancelled", done.ErrorKind);
        Assert.Null(done.Manifest);
        Assert.True(gate.CancelObserved);
    }

    [Fact]
    public async Task Cancel_queued_job_never_reaches_provider()
    {
        var gate = new GatedProvider();
        using var svc = SvcWith(gate);

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "first", "", null, false, out _));
        await WaitState(svc, "job-1", "running");
        Assert.True(svc.TryEnqueue("job-2", "ollama-local", "second", "", null, false, out _));
        Assert.Equal("queued", svc.Get("job-2")!.State);

        Assert.True(svc.Cancel("job-2"));
        var done2 = await Finish(svc, "job-2");
        Assert.Equal("cancelled", done2.State);
        Assert.Equal(1, gate.Calls); // job-2 never invoked the provider

        gate.Release();
        var done1 = await Finish(svc, "job-1");
        Assert.Equal("succeeded", done1.State);
        Assert.Equal("Hello World", done1.Manifest!.AppName);
        Assert.Equal(1, gate.Calls);
        Assert.Equal(1, gate.MaxConcurrent);
    }

    [Fact]
    public async Task Background_finish_publishes_only_after_validation()
    {
        string json = JsonSerializer.Serialize(SeedCatalog.HelloWorld());
        var handler = new SlowOllamaHandler(OllamaChunks(json, 300, 200, 50));
        var phases = new List<string>();
        var finished = new List<BuildJobSnapshot>();
        var ollama = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromSeconds(10));
        using var svc = SvcWith(ollama,
            onProgress: (snap, _) => { lock (phases) phases.Add(snap.Phase); },
            onFinished: snap => { lock (finished) finished.Add(snap); });

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "make hello", "", null, true, out var err), err);

        // Mid-run: output is streaming into the job, but nothing is published yet.
        BuildJobSnapshot? mid = null;
        for (int i = 0; i < 250 && (mid is null || mid.Output.Length == 0); i++)
        {
            mid = svc.Get("job-1");
            if (mid?.Output.Length > 0) break;
            await Task.Delay(20);
        }
        Assert.NotNull(mid);
        Assert.Equal("running", mid!.State);
        Assert.Null(mid.Manifest);

        var done = await Finish(svc, "job-1");
        Assert.Equal("succeeded", done.State);
        Assert.Equal("Hello World", done.Manifest!.AppName);
        Assert.Contains("receiving", phases);
        Assert.Contains(finished, f => f.State == "succeeded");
    }

    [Fact]
    public async Task Invalid_build_publishes_nothing()
    {
        const string invalid = """{"appId":"x","appName":"X","theme":"browser","dataSource":{"type":"BOGUS","url":""},"ui":{"html":"","css":"","js":""}}""";
        var handler = new SlowOllamaHandler(OllamaChunks(invalid, 30, 30, 30));
        var ollama = new OllamaProvider(new HttpClient(handler), OllamaInfo, generationTimeout: TimeSpan.FromSeconds(10));
        using var svc = SvcWith(ollama);

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "make hello", "", null, false, out _));
        var done = await Finish(svc, "job-1");
        Assert.Equal("failed", done.State);
        Assert.Equal("invalid", done.ErrorKind);
        Assert.Null(done.Manifest);
    }

    [Fact]
    public async Task Queue_is_bounded()
    {
        var gate = new GatedProvider();
        using var svc = SvcWith(gate, capacity: 2);

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "one", "", null, false, out _));
        await WaitState(svc, "job-1", "running");
        Assert.True(svc.TryEnqueue("job-2", "ollama-local", "two", "", null, false, out _));
        Assert.True(svc.TryEnqueue("job-3", "ollama-local", "three", "", null, false, out _));

        Assert.False(svc.TryEnqueue("job-4", "ollama-local", "four", "", null, false, out var err));
        Assert.Contains("queue is full", err);
        Assert.Null(svc.Get("job-4"));

        gate.Release();
        Assert.Equal("succeeded", (await Finish(svc, "job-1")).State);
        Assert.Equal("succeeded", (await Finish(svc, "job-3")).State);
    }

    [Fact]
    public async Task Dispose_cancels_running_and_queued_without_publishing()
    {
        var gate = new GatedProvider();
        var svc = SvcWith(gate);

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "one", "", null, false, out _));
        await WaitState(svc, "job-1", "running");
        Assert.True(svc.TryEnqueue("job-2", "ollama-local", "two", "", null, false, out _));

        svc.Dispose();

        Assert.Equal("cancelled", (await Finish(svc, "job-1")).State);
        Assert.Equal("cancelled", (await Finish(svc, "job-2")).State);
        Assert.Null(svc.Get("job-1")!.Manifest);
        Assert.Null(svc.Get("job-2")!.Manifest);
        Assert.Equal(1, gate.Calls); // queued job never started; no partial publish
        Assert.True(gate.CancelObserved);
    }

    [Fact]
    public async Task Cancelled_job_snapshot_is_not_overwritten_by_newer_build()
    {
        var gate = new GatedProvider();
        using var svc = SvcWith(gate);

        Assert.True(svc.TryEnqueue("job-1", "ollama-local", "one", "", null, false, out _));
        await WaitState(svc, "job-1", "running");
        Assert.True(svc.Cancel("job-1"));
        Assert.Equal("cancelled", (await Finish(svc, "job-1")).State);

        gate.Release();
        Assert.True(svc.TryEnqueue("job-2", "ollama-local", "two", "", null, false, out _));
        Assert.Equal("succeeded", (await Finish(svc, "job-2")).State);

        var again = svc.Get("job-1");
        Assert.Equal("cancelled", again!.State);
        Assert.Null(again.Manifest);
    }

    [Fact]
    public void Shell_background_chip_leave_prompt_and_attach_are_wired()
    {
        string html = ReadRepoFile(Path.Combine("wwwroot", "index.html"));
        Assert.Contains("id=\"genBgChip\"", html);
        Assert.Contains("Continue in background", html);
        Assert.Contains("id=\"genLeaveCancel\"", html);
        Assert.Contains("function backgroundizeGeneration", html);
        Assert.Contains("function reattachBackground", html);
        Assert.Contains("notify('generateJobs'", html);
        Assert.Contains("request('generateAttach'", html);
        Assert.Contains("msg.requestId===bgGen.id", html); // late events route by job id

        string program = ReadRepoFile("Program.cs");
        Assert.Contains("case \"generateAttach\"", program);
        Assert.Contains("case \"generateJobs\"", program);
        Assert.Contains("_buildJobs.Dispose()", program);
    }

    private static string ReadRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException(relative);
    }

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

    /// <summary>Provider that blocks on a gate until released or cancelled, tracking concurrency.</summary>
    private sealed class GatedProvider : IConfigurableLLMProvider
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _current;

        public int Calls;
        public int MaxConcurrent;
        public bool CancelObserved;

        public string DefaultModel => "fake-gated";

        public void Release() => _gate.TrySetResult();

        public Task<AppManifest> GenerateAppAsync(string userPrompt, string apiKey) =>
            GenerateAppAsync(userPrompt, apiKey, null, CancellationToken.None);

        public async Task<AppManifest> GenerateAppAsync(string userPrompt, string apiKey, string? model, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            int now = Interlocked.Increment(ref _current);
            lock (this) MaxConcurrent = Math.Max(MaxConcurrent, now);
            try
            {
                await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                CancelObserved = true;
                throw;
            }
            finally
            {
                Interlocked.Decrement(ref _current);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return SeedCatalog.HelloWorld();
        }
    }

    private sealed class SlowStream : Stream
    {
        private readonly Queue<(int DelayMs, byte[] Bytes)> _chunks;
        private readonly CancellationToken _ct;
        private byte[] _current = Array.Empty<byte>();
        private int _pos;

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
                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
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

        public SlowOllamaHandler(List<(int DelayMs, byte[] Bytes)> chunks) => _chunks = chunks;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StreamContent(new SlowStream(_chunks, cancellationToken));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-ndjson");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
