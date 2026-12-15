// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

public class ShellWindowFeaturesTests
{
    private static string Shell()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("wwwroot/index.html");
    }

    // Track B regression: taskbar, app switcher, live peek and floating windows
    // are the OS shell's window management. They must stay in the shipped shell.
    [Fact]
    public void Os_shell_keeps_taskbar_switcher_peek_and_floating_windows()
    {
        string html = Shell();
        Assert.Contains("id=\"taskbarLayer\"", html);
        Assert.Contains("id=\"switcherLayer\"", html);
        Assert.Contains("id=\"peekLayer\"", html);
        Assert.Contains("asa-floating", html);
        Assert.Contains("function showPeek(", html);
    }

    // Track B regression: windowing is always on in the OS shell (mode-phone), not
    // gated behind the developer experiments switch.
    [Fact]
    public void Os_shell_windowing_is_always_enabled()
    {
        string html = Shell();
        int occurrences = 0;
        int at = 0;
        const string needle = "function enabled(){return document.body.classList.contains('mode-phone')||";
        while ((at = html.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { occurrences++; at += needle.Length; }
        Assert.True(occurrences >= 2, $"expected taskbar + switcher to enable in the OS shell, found {occurrences}");
    }

    // Track B regression: the OS settings expose the tabs/floating choice directly.
    [Fact]
    public void Os_settings_expose_the_layout_choice()
    {
        string html = Shell();
        Assert.Contains("id=\"phoneLayoutMode\"", html);
        Assert.Contains("$('phoneLayoutMode').addEventListener('change'", html);
    }
}
