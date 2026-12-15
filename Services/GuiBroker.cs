// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

/// <summary>
/// Trusted caller identity. Constructed only by trusted host code from a verified
/// instance (never from JSON sent by an app or model).
/// </summary>
public sealed class BrokerCaller
{
    public string SessionId { get; }
    public string AppId { get; }
    public BrokerCaller(string sessionId, string appId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(appId))
            throw new ArgumentException("caller needs a session and an app id");
        SessionId = sessionId;
        AppId = appId;
    }
}

public sealed record BrokerTarget(long Handle, int ProcessId, string AppName, string Title);

public sealed record BrokerGrantInfo(string GrantId, string AppId, string TargetKey,
    IReadOnlyList<string> Operations, DateTimeOffset ExpiresAt);

public sealed record BrokerAuditEntry(DateTimeOffset At, string TargetId, string Operation,
    string Outcome, string Reason);

public sealed record BrokerResult(bool Ok, string Error, object? Data = null);

/// <summary>
/// Platform adapter. The broker is the only agent path to observation/action; an
/// adapter never sees grants or caller identities.
/// </summary>
public interface IGuiAdapter
{
    string Platform { get; }
    IReadOnlyList<BrokerTarget> ListTargets();
    bool TryGetBounds(BrokerTarget target, out int width, out int height, out string error);
    bool IsForeground(BrokerTarget target);
    bool IsProtected(BrokerTarget target);
    byte[]? CaptureStill(BrokerTarget target, out string error);
    string? AccessibilityTree(BrokerTarget target, out string error);
    bool Click(BrokerTarget target, int x, int y, out string error);
    bool Scroll(BrokerTarget target, int x, int y, int delta, out string error);
    bool Key(BrokerTarget target, string key, out string error);
}

/// <summary>
/// Track B: least-privilege GUI broker. Capability handles stay inside this class;
/// the model and app JS only ever send a grant id and an observation id through the
/// host. No network, no shell, no clipboard, no file access, no persistence.
/// </summary>
public sealed class GuiBroker : IDisposable
{
    /// <summary>The small, versioned action allowlist.</summary>
    public const string BrokerVersion = "1.0.0";
    public static readonly IReadOnlyList<string> ActionAllowlist = new[]
    {
        "capture.still", "a11y.tree", "input.click", "input.scroll", "input.key",
        "record.start", "record.stop"
    };

    public static readonly TimeSpan ObservationTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MinActionInterval = TimeSpan.FromMilliseconds(250);
    public const int MaxActionsPerGrant = 50;
    public static readonly TimeSpan MaxRecording = TimeSpan.FromMinutes(2);
    public const int MaxAuditEntries = 1000;

    private sealed class Grant
    {
        public string Id = "";
        public string SessionId = "";
        public string AppId = "";
        public string TargetKey = "";
        public HashSet<string> Operations = new();
        public DateTimeOffset ExpiresAt;
        public int Actions;
        public DateTimeOffset LastAction = DateTimeOffset.MinValue;
        public bool Revoked;
    }

    private sealed class Observation
    {
        public string Id = "";
        public string GrantId = "";
        public string TargetKey = "";
        public int Width;
        public int Height;
        public DateTimeOffset CreatedAt;
    }

    private readonly IGuiAdapter _adapter;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<string, Grant> _grants = new();
    private readonly Dictionary<string, Observation> _observations = new();
    private readonly List<BrokerAuditEntry> _audit = new();
    private bool _recording;
    private DateTimeOffset _recordingSince;
    private int _recordFrames;
    private long _recordBytes;
    private bool _disposed;

    public GuiBroker(IGuiAdapter adapter, Func<DateTimeOffset>? clock = null)
    {
        _adapter = adapter;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool RecordingActive { get { lock (_gate) return _recording; } }
    public IReadOnlyList<BrokerAuditEntry> Audit { get { lock (_gate) return _audit.ToList(); } }
    public IReadOnlyList<BrokerGrantInfo> Grants { get { lock (_gate) return _grants.Values.Where(g => !g.Revoked && g.ExpiresAt > _clock()).Select(Info).ToList(); } }

    private static BrokerGrantInfo Info(Grant g) =>
        new(g.Id, g.AppId, g.TargetKey, g.Operations.OrderBy(x => x).ToList(), g.ExpiresAt);

    private static string Key(BrokerTarget t) => t.Handle + "|" + t.ProcessId;

    /// <summary>Trusted UI only. Throws for operations outside the allowlist.</summary>
    public string IssueGrant(BrokerCaller caller, BrokerTarget target, IEnumerable<string> operations, TimeSpan ttl)
    {
        lock (_gate)
        {
            EnsureUsable();
            var ops = operations.ToHashSet(StringComparer.Ordinal);
            foreach (string op in ops)
                if (!ActionAllowlist.Contains(op))
                    throw new ArgumentException("operation is not in the broker allowlist: " + op);
            if (ttl <= TimeSpan.Zero || ttl > TimeSpan.FromMinutes(30))
                throw new ArgumentException("grant lifetime must be within 30 minutes");
            var grant = new Grant
            {
                Id = "grant_" + Guid.NewGuid().ToString("N")[..12],
                SessionId = caller.SessionId,
                AppId = caller.AppId,
                TargetKey = Key(target),
                Operations = ops,
                ExpiresAt = _clock() + ttl
            };
            _grants[grant.Id] = grant;
            AddAudit(grant.TargetKey, "grant.issue", "ok", string.Join(",", ops));
            return grant.Id;
        }
    }

    public void Revoke(string grantId)
    {
        lock (_gate)
        {
            if (_grants.TryGetValue(grantId, out var grant) && !grant.Revoked)
            {
                grant.Revoked = true;
                AddAudit(grant.TargetKey, "grant.revoke", "ok", "revoked");
                DropObservations(grantId);
                if (_recording && _grants.Values.All(g => g.Revoked)) StopRecordingLocked("grant revoked");
            }
        }
    }

    public void RevokeAllForSession(string sessionId)
    {
        lock (_gate)
            foreach (var grant in _grants.Values.Where(g => g.SessionId == sessionId && !g.Revoked))
            {
                grant.Revoked = true;
                AddAudit(grant.TargetKey, "grant.revoke", "ok", "session ended");
                DropObservations(grant.Id);
            }
        if (_recording) StopRecordingLocked("session ended");
    }

    public BrokerResult CaptureStill(BrokerCaller caller, string grantId)
    {
        lock (_gate)
        {
            if (!Check(caller, grantId, "capture.still", out var grant, out var target, out string error))
                return Denied(grant, target, "capture.still", error);
            if (_adapter.IsProtected(target))
                return Denied(grant, target, "capture.still", "target is a protected surface");
            if (!_adapter.IsForeground(target))
                return Denied(grant, target, "capture.still", "target is not focused");
            if (!_adapter.TryGetBounds(target, out int w, out int h, out string boundsError) || w <= 0 || h <= 0)
                return Denied(grant, target, "capture.still", boundsError.Length > 0 ? boundsError : "no usable geometry");
            byte[]? frame = _adapter.CaptureStill(target, out string captureError);
            if (frame is null)
                return Denied(grant, target, "capture.still", captureError.Length > 0 ? captureError : "capture denied");
            var obs = new Observation
            {
                Id = "obs_" + Guid.NewGuid().ToString("N")[..12],
                GrantId = grant.Id,
                TargetKey = grant.TargetKey,
                Width = w,
                Height = h,
                CreatedAt = _clock()
            };
            _observations[obs.Id] = obs;
            CountAction(grant);
            if (_recording) { _recordFrames++; _recordBytes += frame.Length; }
            AddAudit(grant.TargetKey, "capture.still", "ok", $"{w}x{h}");
            return new BrokerResult(true, string.Empty, new { observationId = obs.Id, width = w, height = h });
        }
    }

    public BrokerResult AccessibilityTree(BrokerCaller caller, string grantId, string observationId)
    {
        lock (_gate)
        {
            if (!CheckObservation(caller, grantId, "a11y.tree", observationId, out var grant, out var obs, out var target, out string error))
                return Denied(grant, target, "a11y.tree", error);
            string? tree = _adapter.AccessibilityTree(target, out string treeError);
            if (tree is null)
                return Denied(grant, target, "a11y.tree", treeError.Length > 0 ? treeError : "tree unavailable");
            CountAction(grant);
            AddAudit(grant.TargetKey, "a11y.tree", "ok", tree.Length + " chars");
            // Untrusted data: returned verbatim, never parsed for instructions.
            return new BrokerResult(true, string.Empty, new { text = tree });
        }
    }

    public BrokerResult Click(BrokerCaller caller, string grantId, string observationId, int x, int y)
    {
        lock (_gate)
        {
            if (!CheckObservation(caller, grantId, "input.click", observationId, out var grant, out var obs, out var target, out string error))
                return Denied(grant, target, "input.click", error);
            if (x < 0 || y < 0 || x >= obs.Width || y >= obs.Height)
                return Denied(grant, target, "input.click", "coordinates are outside the observed target");
            if (!_adapter.Click(target, x, y, out string clickError))
                return Denied(grant, target, "input.click", clickError.Length > 0 ? clickError : "adapter refused");
            CountAction(grant);
            AddAudit(grant.TargetKey, "input.click", "ok", $"{x},{y}");
            return new BrokerResult(true, string.Empty);
        }
    }

    public BrokerResult Scroll(BrokerCaller caller, string grantId, string observationId, int x, int y, int delta)
    {
        lock (_gate)
        {
            if (!CheckObservation(caller, grantId, "input.scroll", observationId, out var grant, out var obs, out var target, out string error))
                return Denied(grant, target, "input.scroll", error);
            if (x < 0 || y < 0 || x >= obs.Width || y >= obs.Height)
                return Denied(grant, target, "input.scroll", "coordinates are outside the observed target");
            if (Math.Abs(delta) > 10) return Denied(grant, target, "input.scroll", "scroll delta is bounded");
            if (!_adapter.Scroll(target, x, y, delta, out string scrollError))
                return Denied(grant, target, "input.scroll", scrollError.Length > 0 ? scrollError : "adapter refused");
            CountAction(grant);
            AddAudit(grant.TargetKey, "input.scroll", "ok", $"{x},{y} d={delta}");
            return new BrokerResult(true, string.Empty);
        }
    }

    public BrokerResult Key(BrokerCaller caller, string grantId, string observationId, string key)
    {
        lock (_gate)
        {
            if (!CheckObservation(caller, grantId, "input.key", observationId, out var grant, out var obs, out var target, out string error))
                return Denied(grant, target, "input.key", error);
            // Only approved editing keys/actions - never arbitrary chords or text entry.
            string[] allowed = { "Tab", "Escape", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Enter", "Backspace" };
            if (!allowed.Contains(key)) return Denied(grant, target, "input.key", "key is not in the approved set");
            if (!_adapter.Key(target, key, out string keyError))
                return Denied(grant, target, "input.key", keyError.Length > 0 ? keyError : "adapter refused");
            CountAction(grant);
            AddAudit(grant.TargetKey, "input.key", "ok", key);
            return new BrokerResult(true, string.Empty);
        }
    }

    public BrokerResult StartRecording(BrokerCaller caller, string grantId)
    {
        lock (_gate)
        {
            if (_recording) return new BrokerResult(false, "recording already active");
            if (!Check(caller, grantId, "record.start", out var grant, out var target, out string error))
                return Denied(grant, target, "record.start", error);
            _recording = true;
            _recordingSince = _clock();
            _recordFrames = 0;
            _recordBytes = 0;
            AddAudit(grant.TargetKey, "record.start", "ok", "metadata only, no audio");
            return new BrokerResult(true, string.Empty);
        }
    }

    public BrokerResult StopRecording(BrokerCaller caller, string grantId)
    {
        lock (_gate)
        {
            if (!_recording) return new BrokerResult(false, "recording is not active");
            if (!_grants.TryGetValue(grantId, out var grant) || grant.AppId != caller.AppId)
                return new BrokerResult(false, "unknown grant");
            var summary = StopRecordingLocked("user stopped");
            return new BrokerResult(true, string.Empty, summary);
        }
    }

    private object StopRecordingLocked(string reason)
    {
        var summary = new { frames = _recordFrames, bytes = _recordBytes, durationMs = (long)(_clock() - _recordingSince).TotalMilliseconds, saved = false };
        _recording = false;
        _recordFrames = 0;
        _recordBytes = 0;
        AddAudit("recording", "record.stop", "ok", reason);
        // Frames live only in the summary counters; nothing is written to disk or uploaded.
        return summary;
    }

    private bool Check(BrokerCaller caller, string grantId, string op, out Grant? grant, out BrokerTarget target, out string error)
    {
        grant = null;
        target = default!;
        error = string.Empty;
        if (_disposed) { error = "broker is stopped"; return false; }
        if (!_grants.TryGetValue(grantId, out grant) || grant.Revoked) { error = "grant is missing or revoked"; return false; }
        if (grant.AppId != caller.AppId || grant.SessionId != caller.SessionId) { error = "grant does not belong to this caller"; return false; }
        if (grant.ExpiresAt <= _clock()) { error = "grant expired"; return false; }
        if (!grant.Operations.Contains(op)) { error = "operation is not granted"; return false; }
        if (grant.Actions >= MaxActionsPerGrant) { error = "action budget exhausted"; return false; }
        if (_clock() - grant.LastAction < MinActionInterval) { error = "pacing limit"; return false; }
        string targetKey = grant.TargetKey; // out parameters cannot be captured by a lambda
        var match = _adapter.ListTargets().Where(t => Key(t) == targetKey).ToList();
        if (match.Count == 0) { error = "target was closed"; Revoke(grant.Id); return false; }
        target = match[0];
        return true;
    }

    private bool CheckObservation(BrokerCaller caller, string grantId, string op, string observationId,
        out Grant? grant, out Observation obs, out BrokerTarget target, out string error)
    {
        obs = default!;
        if (!Check(caller, grantId, op, out grant, out target, out error)) return false;
        if (!_observations.TryGetValue(observationId, out obs) || obs.GrantId != grantId)
        { error = "observation is unknown"; return false; }
        if (_clock() - obs.CreatedAt > ObservationTtl)
        { error = "observation is stale"; return false; }
        if (!_adapter.IsForeground(target))
        { error = "target lost focus"; return false; }
        if (!_adapter.TryGetBounds(target, out int w, out int h, out _) || w != obs.Width || h != obs.Height)
        { error = "target geometry changed; take a new observation"; return false; }
        return true;
    }

    private void CountAction(Grant grant)
    {
        grant.Actions++;
        grant.LastAction = _clock();
    }

    private void DropObservations(string grantId)
    {
        foreach (string id in _observations.Where(p => p.Value.GrantId == grantId).Select(p => p.Key).ToList())
            _observations.Remove(id);
    }

    private BrokerResult Denied(Grant? grant, BrokerTarget? target, string op, string reason)
    {
        string targetId = grant?.TargetKey ?? (target is null ? "unknown" : target.Handle + "|" + target.ProcessId);
        AddAudit(targetId, op, "denied", reason);
        return new BrokerResult(false, reason);
    }

    private void AddAudit(string targetId, string op, string outcome, string reason)
    {
        _audit.Add(new BrokerAuditEntry(_clock(), targetId, op, outcome, reason));
        if (_audit.Count > MaxAuditEntries) _audit.RemoveRange(0, _audit.Count - MaxAuditEntries);
    }

    private void EnsureUsable()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GuiBroker));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var grant in _grants.Values) grant.Revoked = true;
            _grants.Clear();
            _observations.Clear();
            _recording = false;
            _disposed = true;
        }
    }
}
