// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

public class ShadowTrustTests
{
    // S3 regression: the shell's mount decision must sandbox any app that is not
    // explicitly trusted. This asserts the rule text lives in the shipped shell so
    // it cannot silently regress to "shadow whenever the setting says shadow".
    [Fact]
    public void Shell_sandboxes_untrusted_apps_even_in_shadow_mode()
    {
        string root = AppContext.BaseDirectory;
        string? html = null;
        for (var dir = new DirectoryInfo(root); dir is not null && html is null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) html = File.ReadAllText(candidate);
        }
        Assert.NotNull(html);
        Assert.Contains("!opts.trusted", html);
        Assert.Contains("registryBacked:true", html);
    }
}
