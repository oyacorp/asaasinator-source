// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public sealed class FakeNativeManager : INativeWindowManager
{
    public List<long> Focused { get; } = new();
    public List<long> Closed { get; } = new();
    public List<NativeWindow> List() => new();
    public bool Focus(long id) { Focused.Add(id); return true; }
    public bool Minimize(long id) => true;
    public bool Close(long id) { Closed.Add(id); return true; }
}

public sealed class FakePumpAdapter : IGuiAdapter
{
    public List<BrokerTarget> Targets { get; } = new();
    public List<(int X, int Y)> Clicks { get; } = new();
    public string Platform => "fake";
    public IReadOnlyList<BrokerTarget> ListTargets() => Targets.ToList();
    public bool TryGetBounds(BrokerTarget target, out int width, out int height, out string error)
    { width = 800; height = 600; error = ""; return true; }
    public bool IsForeground(BrokerTarget target) => true;
    public bool IsProtected(BrokerTarget target) => false;
    public byte[]? CaptureStill(BrokerTarget target, out string error) { error = ""; return new byte[1234]; }
    public string? AccessibilityTree(BrokerTarget target, out string error) { error = "no tree"; return null; }
    public bool Click(BrokerTarget target, int x, int y, out string error) { error = ""; Clicks.Add((x, y)); return true; }
    public bool Scroll(BrokerTarget target, int x, int y, int delta, out string error) { error = ""; return true; }
    public bool Key(BrokerTarget target, string key, out string error) { error = ""; return true; }
}

public class GuiBrokerAdapterTests
{
    [Fact]
    public void Linux_xwininfo_parser_reads_geometry()
    {
        string sample = "xwininfo: Window id: 0xe00014 \"x\"\n" +
                        "  Absolute upper-left X:  400\n" +
                        "  Absolute upper-left Y:  200\n" +
                        "  Width: 604\n  Height: 340\n";
        Assert.True(LinuxGuiAdapter.ParseXwininfo(sample, out int x, out int y, out int w, out int h));
        Assert.Equal((400, 200, 604, 340), (x, y, w, h));
        Assert.False(LinuxGuiAdapter.ParseXwininfo("garbage", out _, out _, out _, out _));
        Assert.False(LinuxGuiAdapter.ParseXwininfo("", out _, out _, out _, out _));
    }

    [Fact]
    public void Key_maps_cover_only_the_approved_set()
    {
        foreach (string k in new[] { "Tab", "Escape", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Enter", "Backspace" })
        {
            Assert.True(LinuxGuiAdapter.TryMapKey(k, out string mapped), k);
            Assert.False(string.IsNullOrEmpty(mapped));
            Assert.True(WindowsGuiAdapter.TryMapKey(k, out byte vk), k);
            Assert.NotEqual(0, vk);
        }
        Assert.False(LinuxGuiAdapter.TryMapKey("Ctrl+Shift+T", out _));
        Assert.False(WindowsGuiAdapter.TryMapKey("a", out _));
    }

    [Fact]
    public void Protected_titles_and_self_are_denied()
    {
        var linux = new LinuxGuiAdapter();
        Assert.True(linux.IsProtected(new BrokerTarget(1, Environment.ProcessId, "asaasinator", "aSaaSinator")));
        Assert.True(linux.IsProtected(new BrokerTarget(2, 4242, "prompt", "Enter password")));
        Assert.False(linux.IsProtected(new BrokerTarget(3, 4242, "xterm", "shell")));
    }

    [Fact]
    public void Unsupported_adapter_denies_everything()
    {
        var adapter = new UnsupportedGuiAdapter();
        var target = new BrokerTarget(1, 2, "x", "y");
        Assert.Empty(adapter.ListTargets());
        Assert.False(adapter.TryGetBounds(target, out _, out _, out string error));
        Assert.Contains("no GUI adapter", error);
        Assert.False(adapter.IsForeground(target));
        Assert.True(adapter.IsProtected(target));
        Assert.Null(adapter.CaptureStill(target, out _));
        Assert.Null(adapter.AccessibilityTree(target, out _));
        Assert.False(adapter.Click(target, 1, 1, out _));
        Assert.False(adapter.Scroll(target, 1, 1, 1, out _));
        Assert.False(adapter.Key(target, "Tab", out _));
    }

    [Fact]
    public void Broker_host_is_off_by_default()
    {
        using var host = new GuiBrokerHostService(new FakePumpAdapter(), enabled: false, new FakeNativeManager());
        var (ok, error) = host.Start();
        Assert.False(ok);
        Assert.Contains("off", error);
        Assert.False(host.Running);
        var (launchOk, launchError, _, _) = host.LaunchTestTarget();
        Assert.False(launchOk);
        Assert.Contains("off", launchError);
    }

    [Fact]
    public void Launch_allowlist_is_one_harmless_app()
    {
        Assert.Single(GuiBrokerHostService.TestLaunchAllowlist);
        string exe = GuiBrokerHostService.TestLaunchAllowlist[0];
        Assert.True(exe == "xterm" || exe == "notepad.exe", exe);
    }

    [Fact]
    public void Start_grant_capture_click_stop_flow()
    {
        var adapter = new FakePumpAdapter();
        adapter.Targets.Add(new BrokerTarget(42, 7, "FixtureApp", "Fixture"));
        var native = new FakeNativeManager();
        using var host = new GuiBrokerHostService(adapter, enabled: true, native, exe =>
        {
            adapter.Targets.Add(new BrokerTarget(99, 555, exe, "Test Window"));
            return true;
        });

        Assert.True(host.Start().Ok);
        var (launched, error, target, grantId) = host.LaunchTestTarget();
        Assert.True(launched, error);
        Assert.Equal(99, target!.Handle);
        Assert.False(string.IsNullOrEmpty(grantId));
        Assert.Contains(99, native.Focused);

        var capture = host.Capture(grantId!);
        Assert.True(capture.Ok, capture.Error);
        Assert.Equal((800, 600), (capture.Width, capture.Height));
        Assert.Equal(1234, capture.Preview!.Length);

        Thread.Sleep(300); // broker pacing
        var click = host.Click(grantId!, capture.ObservationId!, 400, 300);
        Assert.True(click.Ok, click.Error);
        Assert.Contains((400, 300), adapter.Clicks);

        var (stopped, stopError) = host.StopTestTarget();
        Assert.True(stopped, stopError);
        Assert.Contains(99, native.Closed);
        Assert.DoesNotContain(host.Broker!.Grants, g => g.GrantId == grantId);

        host.Stop();
        Assert.False(host.Running);
        Assert.False(host.Capture(grantId!).Ok);
    }

    [Fact]
    public void Launch_is_idempotent_under_duplicates()
    {
        var adapter = new FakePumpAdapter();
        int launches = 0;
        using var host = new GuiBrokerHostService(adapter, enabled: true, new FakeNativeManager(), exe =>
        {
            launches++;
            adapter.Targets.Add(new BrokerTarget(77, 999, exe, "Test Window"));
            return true;
        });
        Assert.True(host.Start().Ok);
        var first = host.LaunchTestTarget();
        var second = host.LaunchTestTarget();
        var third = host.LaunchTestTarget();
        Assert.True(first.Ok && second.Ok && third.Ok);
        Assert.Equal(1, launches);
        Assert.Equal(first.Target!.Handle, second.Target!.Handle);
        Assert.Equal(first.GrantId, second.GrantId);
        Assert.Equal(first.GrantId, third.GrantId);
        Assert.Single(adapter.Targets);
    }

    [Fact]
    public void Grant_for_missing_window_fails_closed()
    {
        var adapter = new FakePumpAdapter();
        using var host = new GuiBrokerHostService(adapter, enabled: true, new FakeNativeManager());
        Assert.True(host.Start().Ok);
        var (ok, error, grantId) = host.GrantForTarget(123456);
        Assert.False(ok);
        Assert.Contains("not found", error);
        Assert.Null(grantId);
    }
}
