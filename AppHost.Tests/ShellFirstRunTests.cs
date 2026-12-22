// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

public class ShellFirstRunTests
{
    private static string Shell()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            // Checkouts may be CRLF or LF; normalize so the structure checks are stable.
            if (File.Exists(candidate)) return File.ReadAllText(candidate).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("wwwroot/index.html");
    }

    // Regression for the S8 comment that contained a literal </script> and closed
    // the shell script early: the main IIFE must reach its final notify('ready').
    [Fact]
    public void Main_shell_script_is_not_terminated_early()
    {
        string html = Shell();
        int start = html.IndexOf("<script>\n(function () {", StringComparison.Ordinal);
        Assert.True(start >= 0, "main shell script not found");
        int end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        Assert.True(end > start, "main shell script has no closing tag");
        string body = html.Substring(start, end - start);
        Assert.Contains("notify('ready'", body);
    }

    // First-run: the Hit List explains itself and exposes the App Store.
    [Fact]
    public void Hit_list_has_onboarding_and_store_tile()
    {
        string html = Shell();
        Assert.Contains("id=\"hlWelcome\"", html);
        Assert.Contains("id=\"hlStore\"", html);
        Assert.Contains("Discovery", html);
    }

    // First-run: a generation can be cancelled instead of hanging forever.
    // Cancellation is real now: it asks the host to abort the provider call
    // for the active build instead of only flipping a UI flag.
    [Fact]
    public void Generation_can_be_cancelled()
    {
        string html = Shell();
        Assert.Contains("id=\"stageCancel\"", html);
        Assert.Contains("notify('generateCancel'", html);
        Assert.DoesNotContain("__asaCancelGen", html);
    }

    // Offline: the catalog shows an error with a retry instead of an endless spinner.
    [Fact]
    public void Catalog_failure_is_visible()
    {
        string html = Shell();
        Assert.Contains("function loadStorefront()", html);
        Assert.Contains("Could not load the catalog:", html);
    }
}
