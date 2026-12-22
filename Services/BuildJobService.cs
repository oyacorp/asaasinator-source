// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>Immutable view of one build job, as sent to the shell.</summary>
public sealed record BuildJobSnapshot(
    string Id,
    string State,
    string Phase,
    long ElapsedMs,
    string Output,
    string? ErrorKind,
    string? Error,
    string? AppName,
    AppManifest? Manifest,
    long TimeoutMs = 0,
    long RemainingMs = 0);

/// <summary>
/// Owns user-started app builds as host-side jobs, independent of any shell
/// view. A single worker drains a bounded queue; model calls are async I/O
/// and manifest validation runs after the await, so navigation, other apps
/// and settings stay responsive behind a slow local model. No lock is ever
/// held across a model call — locks only guard brief field updates.
/// A manifest is staged on the job privately and only becomes the job's
/// result after validation passes; failed or cancelled jobs publish nothing,
/// so a working app can never be overwritten by them. Cancellation is
/// per-job: it cancels that job's provider request only, never the shared
/// model service or another job. Disposing the service (host quit) cancels
/// running and queued jobs cleanly; builds do not survive host shutdown.
/// </summary>
public sealed class BuildJobService : IDisposable
{
    /// <summary>Maximum jobs waiting for the worker (one more may be running).</summary>
    public const int DefaultCapacity = 8;

    private const int MaxOutputChars = 65536;
    private const int RetainedFinished = 20;

    private sealed class Job
    {
        public required string Id;
        public required string ModelId;
        public required string Prompt;
        public required string ApiKey;
        public string? ModelOverride;
        public bool Streaming;
        public string State = "queued";
        public string Phase = "queued";
        public readonly Stopwatch Watch = Stopwatch.StartNew();
        public readonly StringBuilder Output = new();
        public string? ErrorKind;
        public string? Error;
        public string? AppName;
        public AppManifest? Manifest;
        public long TimeoutMs;
        public long StartedMs;
        public bool Started;
        public bool FinishEmitted;
        public readonly CancellationTokenSource Cts = new();
        public readonly TaskCompletionSource<BuildJobSnapshot> Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly LlmService _llm;
    private readonly Action<BuildJobSnapshot, string?>? _onProgress;
    private readonly Action<BuildJobSnapshot>? _onFinished;
    private readonly Channel<Job> _queue;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly Queue<Job> _finishedOrder = new();
    private readonly object _gate = new();
    private string? _lastEnqueuedId;
    private bool _disposed;

    public BuildJobService(LlmService llm,
        Action<BuildJobSnapshot, string?>? onProgress = null,
        Action<BuildJobSnapshot>? onFinished = null,
        int capacity = DefaultCapacity)
    {
        _llm = llm;
        _onProgress = onProgress;
        _onFinished = onFinished;
        _queue = Channel.CreateBounded<Job>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        _ = Task.Run(RunWorkerAsync);
    }

    /// <summary>Queues a build. Returns false (with a reason) when the bounded queue is full.</summary>
    public bool TryEnqueue(string jobId, string modelId, string prompt, string apiKey,
        string? modelOverride, bool streaming, out string? error) =>
        TryEnqueue(jobId, modelId, prompt, apiKey, modelOverride, streaming, 0, out error);

    /// <summary>
    /// Queues a build with a time budget in milliseconds (0 = no countdown).
    /// The budget is display-only here: the provider enforces it on the call.
    /// </summary>
    public bool TryEnqueue(string jobId, string modelId, string prompt, string apiKey,
        string? modelOverride, bool streaming, long timeoutMs, out string? error)
    {
        var job = new Job
        {
            Id = jobId,
            ModelId = modelId,
            Prompt = prompt,
            ApiKey = apiKey,
            ModelOverride = modelOverride,
            Streaming = streaming,
            TimeoutMs = timeoutMs
        };
        lock (_gate)
        {
            if (_disposed) { error = "The host is shutting down."; return false; }
            if (_jobs.ContainsKey(jobId)) { error = "A build with this id already exists."; return false; }
            _jobs[jobId] = job;
            _lastEnqueuedId = jobId;
            PruneFinishedLocked();
        }
        if (!_queue.Writer.TryWrite(job))
        {
            lock (_gate) { _jobs.Remove(jobId); }
            error = "Build queue is full. Cancel or wait for a running build to finish.";
            return false;
        }
        error = null;
        return true;
    }

    public BuildJobSnapshot? Get(string jobId)
    {
        lock (_gate)
        {
            return _jobs.TryGetValue(jobId, out var job) ? SnapshotOf(job) : null;
        }
    }

    public IReadOnlyList<BuildJobSnapshot> ListJobs()
    {
        lock (_gate)
        {
            return _jobs.Values.Select(SnapshotOf).ToArray();
        }
    }

    /// <summary>
    /// Cancels one job (or the most recently enqueued active job when
    /// <paramref name="jobId"/> is null). Queued jobs are cancelled without
    /// ever reaching the provider; running jobs abort their provider call.
    /// </summary>
    public bool Cancel(string? jobId)
    {
        Job? job;
        lock (_gate)
        {
            if (jobId is not null)
            {
                if (!_jobs.TryGetValue(jobId, out job)) return false;
            }
            else
            {
                job = _lastEnqueuedId is not null && _jobs.TryGetValue(_lastEnqueuedId, out var found) &&
                      found.State is "queued" or "running"
                    ? found
                    : _jobs.Values.LastOrDefault(j => j.State is "queued" or "running");
                if (job is null) return false;
            }
        }

        bool cancelNow;
        lock (_gate) { cancelNow = !job.Started && job.State == "queued"; }
        try { job.Cts.Cancel(); } catch (ObjectDisposedException) { /* already finished */ }
        if (cancelNow)
        {
            lock (_gate)
            {
                if (!job.Started && job.State == "queued")
                {
                    job.State = "cancelled";
                    job.ErrorKind = "cancelled";
                    job.Error = "Cancelled.";
                    AppendOutputLocked(job, "\n[host] Build cancelled while queued.\n");
                }
            }
            Finish(job);
        }
        return true;
    }

    /// <summary>Completes with the job's final snapshot (for tests and embedding hosts).</summary>
    public Task<BuildJobSnapshot?> WaitAsync(string jobId)
    {
        lock (_gate)
        {
            return _jobs.TryGetValue(jobId, out var job)
                ? job.Completion.Task
                : Task.FromResult<BuildJobSnapshot?>(null);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _shutdown.Cancel();
        _queue.Writer.TryComplete();

        // Mark queued jobs cancelled first (under the same lock the worker
        // checks before starting a job), so a queued job can never slip into
        // the provider while shutdown is in progress.
        Job[] jobs;
        var queuedToFinish = new List<Job>();
        lock (_gate)
        {
            jobs = _jobs.Values.ToArray();
            foreach (var job in jobs)
            {
                if (!job.Started && job.State == "queued")
                {
                    job.State = "cancelled";
                    job.ErrorKind = "cancelled";
                    job.Error = "Cancelled.";
                    queuedToFinish.Add(job);
                }
            }
        }
        foreach (var job in jobs)
        {
            try { job.Cts.Cancel(); } catch (ObjectDisposedException) { }
        }
        foreach (var job in queuedToFinish) Finish(job);
    }

    private async Task RunWorkerAsync()
    {
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
            {
                await ExecuteAsync(job).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* host shutting down */ }
        catch (ChannelClosedException) { /* writer completed on dispose */ }
        catch (Exception ex) { Console.Error.WriteLine($"[builds] worker exited: {ex.Message}"); }
    }

    private async Task ExecuteAsync(Job job)
    {
        lock (_gate)
        {
            if (job.State == "cancelled") return; // cancelled while queued; never reach the provider
            job.State = "running";
            job.Started = true;
            job.StartedMs = job.Watch.ElapsedMilliseconds;
        }
        EmitProgress(job, null);
        if (job.Cts.IsCancellationRequested)
        {
            FinishCancelled(job);
            return;
        }

        void OnDelta(string delta)
        {
            lock (_gate) { AppendOutputLocked(job, delta); }
            EmitProgress(job, job.Streaming ? delta : null);
        }
        void OnPhase(string phase)
        {
            lock (_gate) { job.Phase = phase; }
            EmitProgress(job, null);
        }

        try
        {
            // Async I/O only: no lock is held across this call. Parsing and
            // validation inside GenerateByModelAsync run after awaits on
            // thread-pool continuations, keeping the UI thread free.
            var manifest = await _llm.GenerateByModelAsync(job.ModelId, job.Prompt, job.ApiKey,
                OnDelta, job.Cts.Token, job.ModelOverride, OnPhase).ConfigureAwait(false);

            // Publish point: the manifest reached here only after validation.
            lock (_gate)
            {
                job.Manifest = manifest;
                job.AppName = manifest.AppName;
                job.State = "succeeded";
            }
            Finish(job);
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            FinishCancelled(job);
        }
        catch (LlmTimeoutException ex)
        {
            FinishFailed(job, "timeout", ex.Message);
        }
        catch (LlmException ex)
        {
            string kind = ex.Message.Contains("incomplete", StringComparison.OrdinalIgnoreCase) ||
                          ex.Message.Contains("Could not parse", StringComparison.OrdinalIgnoreCase) ||
                          ex.Message.Contains("No JSON object", StringComparison.OrdinalIgnoreCase) ||
                          ex.Message.Contains("empty response", StringComparison.OrdinalIgnoreCase)
                ? "invalid" : "provider";
            FinishFailed(job, kind, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            FinishFailed(job, "provider", ex.Message);
        }
        catch (Exception ex)
        {
            FinishFailed(job, "error", ex.Message);
        }
    }

    private void FinishCancelled(Job job)
    {
        lock (_gate)
        {
            if (job.State is "succeeded" or "failed" or "cancelled") return;
            job.State = "cancelled";
            job.ErrorKind = "cancelled";
            job.Error = "Cancelled.";
            AppendOutputLocked(job, "\n[host] Build cancelled.\n");
        }
        Finish(job);
    }

    private void FinishFailed(Job job, string kind, string message)
    {
        lock (_gate)
        {
            if (job.State is "succeeded" or "failed" or "cancelled") return;
            job.State = "failed";
            job.ErrorKind = kind;
            job.Error = message;
            AppendOutputLocked(job, "\n[host] " + message + "\n");
        }
        Console.Error.WriteLine($"[builds] job {job.Id} failed ({kind}): {message}");
        Finish(job);
    }

    private void Finish(Job job)
    {
        BuildJobSnapshot snapshot;
        lock (_gate)
        {
            if (job.FinishEmitted) return;
            job.FinishEmitted = true;
            job.Watch.Stop();
            if (job.State is "succeeded" or "failed" or "cancelled")
                _finishedOrder.Enqueue(job);
            snapshot = SnapshotOf(job);
        }
        job.Completion.TrySetResult(snapshot);
        try { _onFinished?.Invoke(snapshot); }
        catch (Exception ex) { Console.Error.WriteLine($"[builds] finish callback: {ex.Message}"); }
    }

    private void EmitProgress(Job job, string? delta)
    {
        if (_onProgress is null) return;
        try { _onProgress(SnapshotOf(job), delta); }
        catch (Exception ex) { Console.Error.WriteLine($"[builds] progress callback: {ex.Message}"); }
    }

    private BuildJobSnapshot SnapshotOf(Job job)
    {
        long remaining = 0;
        if (job.TimeoutMs > 0)
        {
            long used = job.Started ? job.Watch.ElapsedMilliseconds - job.StartedMs : 0;
            remaining = Math.Max(0, job.TimeoutMs - used);
        }
        return new(
            job.Id, job.State, job.Phase, job.Watch.ElapsedMilliseconds,
            job.Output.ToString(), job.ErrorKind, job.Error, job.AppName, job.Manifest,
            job.TimeoutMs, remaining);
    }

    private static void AppendOutputLocked(Job job, string text)
    {
        job.Output.Append(text);
        if (job.Output.Length > MaxOutputChars)
            job.Output.Remove(0, job.Output.Length - MaxOutputChars / 2);
    }

    private void PruneFinishedLocked()
    {
        while (_finishedOrder.Count > RetainedFinished)
        {
            var old = _finishedOrder.Dequeue();
            if (_jobs.TryGetValue(old.Id, out var current) && ReferenceEquals(current, old) &&
                old.State is "succeeded" or "failed" or "cancelled")
                _jobs.Remove(old.Id);
        }
    }
}
