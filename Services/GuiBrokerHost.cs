// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;

namespace asaasinator.Services;

/// <summary>
/// Trusted host side of the GUI broker picker. The broker stays OFF unless the
/// user opted in (ASAASINATOR_BROKER=1). Only the shell's own picker UI talks to
/// this service through the existing host IPC; sandboxed apps cannot reach these
/// message types (see ALLOWED_FOR_APPS in the shell). Caller identities are built
/// here, never accepted from app JSON.
/// </summary>
public sealed class GuiBrokerHostService : IDisposable
{
    /// <summary>Harmless GUI apps the Start/Stop milestone may launch. Nothing else.</summary>
    public static readonly IReadOnlyList<string> TestLaunchAllowlist = OperatingSystem.IsWindows()
        ? new[] { "notepad.exe" }
        : new[] { "xterm" };

    public static readonly string[] PickerOperations =
        { "capture.still", "a11y.tree", "input.click", "input.scroll", "input.key" };

    private readonly IGuiAdapter _adapter;
    private readonly INativeWindowManager? _native;
    private readonly Func<string, bool> _launcher;
    private readonly BrokerCaller _pickerCaller = new("shell-picker", "broker-milestone");
    private readonly object _gate = new();
    private GuiBroker? _broker;
    private string? _testGrantId;
    private long _testHandle;

    public bool UserEnabled { get; }
    public bool Running => _broker is not null;
    public GuiBroker? Broker => _broker;
    public IGuiAdapter Adapter => _adapter;

    /// <param name="enabled">Opt-in flag. Production passes GuiAdapterFactory.EnabledByUser().</param>
    /// <param name="launcher">Starts an allowlisted test app by executable name. Null uses the real launcher.</param>
    public GuiBrokerHostService(IGuiAdapter adapter, bool enabled, INativeWindowManager? native = null, Func<string, bool>? launcher = null)
    {
        _adapter = adapter;
        UserEnabled = enabled;
        _native = native ?? NativeWindowManager.Create();
        _launcher = launcher ?? StartProcess;
    }

    private static bool StartProcess(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = OperatingSystem.IsWindows()
            };
            if (!OperatingSystem.IsWindows())
            {
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
            }
            using var proc = Process.Start(psi);
            return proc is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Starts the broker. Denied unless the user opted in.</summary>
    public (bool Ok, string Error) Start()
    {
        lock (_gate)
        {
            if (!UserEnabled) return (false, "broker is off (set ASAASINATOR_BROKER=1 to enable)");
            if (_broker is not null) return (true, string.Empty);
            _broker = new GuiBroker(_adapter);
            return (true, string.Empty);
        }
    }

    /// <summary>Stops the broker and revokes every grant (crash/stop cleanup).</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _broker?.Dispose();
            _broker = null;
            _testGrantId = null;
            _testHandle = 0;
        }
    }

    public IReadOnlyList<BrokerTarget> ListTargets() => _adapter.ListTargets();

    public bool TryFindTarget(long handle, out BrokerTarget target)
    {
        foreach (var t in _adapter.ListTargets())
            if (t.Handle == handle) { target = t; return true; }
        target = default!;
        return false;
    }

    /// <summary>Issues a 5-minute single-window grant for the picker-chosen window.</summary>
    public (bool Ok, string Error, string? GrantId) GrantForTarget(long handle)
    {
        if (_broker is null) return (false, "broker is not running", null);
        if (!TryFindTarget(handle, out var target)) return (false, "window not found (it may have closed)", null);
        string grantId = _broker.IssueGrant(_pickerCaller, target, PickerOperations, TimeSpan.FromMinutes(5));
        return (true, string.Empty, grantId);
    }

    /// <summary>
    /// Broker-gated capture. The broker decides; on success the adapter frame is
    /// captured a second time solely so the trusted picker can preview it. The
    /// frame never leaves the host except to the shell picker UI that asked.
    /// </summary>
    public BrokerCaptureOutcome Capture(string grantId)
    {
        if (_broker is null) return new BrokerCaptureOutcome(false, "broker is not running", null, 0, 0, null);
        var result = _broker.CaptureStill(_pickerCaller, grantId);
        if (!result.Ok) return new BrokerCaptureOutcome(false, result.Error, null, 0, 0, null);
        var data = result.Data!;
        string obsId = (string)data.GetType().GetProperty("observationId")!.GetValue(data)!;
        int w = (int)data.GetType().GetProperty("width")!.GetValue(data)!;
        int h = (int)data.GetType().GetProperty("height")!.GetValue(data)!;
        byte[]? preview = null;
        // Preview is best-effort: the broker observation already succeeded.
        var grant = _broker.Grants.FirstOrDefault(g => g.GrantId == grantId);
        if (grant is not null && TryFindTarget(ParseHandle(grant.TargetKey), out var target))
            preview = _adapter.CaptureStill(target, out _);
        return new BrokerCaptureOutcome(true, string.Empty, obsId, w, h, preview);
    }

    private static long ParseHandle(string targetKey)
    {
        int sep = targetKey.IndexOf('|');
        return long.TryParse(sep > 0 ? targetKey[..sep] : targetKey, out long h) ? h : 0;
    }

    public BrokerResult Click(string grantId, string observationId, int x, int y) =>
        _broker is null ? new BrokerResult(false, "broker is not running")
                        : _broker.Click(_pickerCaller, grantId, observationId, x, y);

    public void Revoke(string grantId)
    {
        _broker?.Revoke(grantId);
        if (_testGrantId == grantId) _testGrantId = null;
    }

    /// <summary>
    /// Start/Stop milestone: launch the allowlisted harmless app, wait for its
    /// window, focus it (as a dock click would), and grant the picker access.
    /// </summary>
    public (bool Ok, string Error, BrokerTarget? Target, string? GrantId) LaunchTestTarget()
    {
        // Serialized and idempotent: duplicate or concurrent launch requests (double
        // clicks, bridge retries) must never spawn a second test window.
        lock (_gate)
        {
            var (started, startError) = Start();
            if (!started) return (false, startError, null, null);
            if (_testHandle != 0 && TryFindTarget(_testHandle, out var existing))
            {
                _native?.Focus(existing.Handle);
                if (_testGrantId is not null && _broker!.Grants.Any(g => g.GrantId == _testGrantId))
                    return (true, string.Empty, existing, _testGrantId);
                var (okExisting, errorExisting, existingGrant) = GrantForTarget(existing.Handle);
                if (!okExisting) return (false, errorExisting, existing, null);
                _testGrantId = existingGrant;
                return (true, string.Empty, existing, existingGrant);
            }
            _testHandle = 0;
            _testGrantId = null;
            string exe = TestLaunchAllowlist[0];
            var before = _adapter.ListTargets().Select(t => t.Handle).ToHashSet();
            if (!_launcher(exe)) return (false, $"could not launch {exe}", null, null);
            for (int i = 0; i < 30; i++)
            {
                var fresh = _adapter.ListTargets().FirstOrDefault(t => !before.Contains(t.Handle));
                if (fresh is not null)
                {
                    _native?.Focus(fresh.Handle);
                    var (ok, error, grantId) = GrantForTarget(fresh.Handle);
                    if (!ok) return (false, error, fresh, null);
                    _testHandle = fresh.Handle;
                    _testGrantId = grantId;
                    return (true, string.Empty, fresh, grantId);
                }
                Thread.Sleep(200);
            }
            return (false, $"{exe} started but no window appeared", null, null);
        }
    }

    /// <summary>Revokes the test grant and closes the test window cleanly.</summary>
    public (bool Ok, string Error) StopTestTarget()
    {
        lock (_gate)
        {
            if (_broker is null) return (false, "broker is not running");
            if (_testGrantId is not null) _broker.Revoke(_testGrantId);
            bool closed = _testHandle == 0 || (_native?.Close(_testHandle) ?? false);
            _testGrantId = null;
            _testHandle = 0;
            return closed ? (true, string.Empty) : (false, "window close was not confirmed");
        }
    }

    /// <summary>Focuses a window the way a taskbar click does (used by the self-test).</summary>
    public bool FocusTarget(long handle) => _native?.Focus(handle) ?? false;

    public void Dispose() => Stop();
}

public sealed record BrokerCaptureOutcome(bool Ok, string Error, string? ObservationId, int Width, int Height, byte[]? Preview);
