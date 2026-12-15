// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

public class VersionDiffTests
{
    // 12 regression: the shell ships a real line diff for stored versions.
    [Fact]
    public void Shell_has_version_diff()
    {
        string? html = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && html is null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) html = File.ReadAllText(candidate);
        }
        Assert.NotNull(html);
        Assert.Contains("appVersionDiff", html);
        Assert.Contains("data-diff", html);
        Assert.Contains("diffView", html);
    }
}
