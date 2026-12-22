// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class NativeWindowTests
{
    // 26 regression: wmctrl -lp output is parsed into native windows and our own
    // process is excluded, so the assistant never lists itself.
    [Fact]
    public void Wmctrl_output_is_parsed_and_self_is_skipped()
    {
        string output =
            "0x03c00007  0 1234  host Firefox - Wikipedia\n" +
            "0x04a00002  0 " + Environment.ProcessId + "  host aSaaSinator\n" +
            "garbage line\n" +
            "0x05000001 -1 4321  host Terminal\n";
        var windows = LinuxNativeWindowManager.ParseWmctrl(output);
        Assert.Equal(2, windows.Count);
        Assert.Contains(windows, w => w.Title.Contains("Firefox") && w.ProcessId == 1234);
        Assert.Contains(windows, w => w.Title == "Terminal" && w.ProcessId == 4321);
        Assert.DoesNotContain(windows, w => w.ProcessId == Environment.ProcessId);
        Assert.Equal(0x03c00007, windows.First(w => w.ProcessId == 1234).Id);
    }

    [Fact]
    public void Empty_or_malformed_output_yields_no_windows()
    {
        Assert.Empty(LinuxNativeWindowManager.ParseWmctrl(""));
        Assert.Empty(LinuxNativeWindowManager.ParseWmctrl("not a wmctrl line"));
    }

    // 26 regression: the manager exists on the platforms we ship and lists safely.
    [Fact]
    public void Manager_is_available_and_listing_is_safe()
    {
        var manager = NativeWindowManager.Create();
        Assert.NotNull(manager);
        var list = manager!.List();
        Assert.NotNull(list);
        Assert.DoesNotContain(list, w => w.ProcessId == Environment.ProcessId);
    }
}
