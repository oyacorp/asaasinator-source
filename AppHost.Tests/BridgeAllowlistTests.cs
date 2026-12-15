// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Xunit;

namespace AppHost.Tests;

public class BridgeAllowlistTests
{
    // S1 regression: the sandbox bridge must be allowlist-based. If someone reverts to
    // a denylist, apiKeySet/loginVerify/browserClearSession become reachable again.
    [Fact]
    public void Shell_uses_an_allowlist_for_sandboxed_app_ipc()
    {
        string root = AppContext.BaseDirectory;
        string? html = null;
        for (var dir = new DirectoryInfo(root); dir is not null && html is null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) html = File.ReadAllText(candidate);
        }
        Assert.NotNull(html);
        // OAuth/fintech messages are app-facing by design; their host replies are
        // token-free DTOs (covered by OAuthBridgeTests/FintechBridgeTests).
        Assert.Contains("const ALLOWED_FOR_APPS=['storageGet','storageSet','storageRemove','sysCall',", html);
        Assert.Contains("'fintechSync','fintechTransactions','fintechRevoke']", html);
        Assert.Contains("ALLOWED_FOR_APPS.indexOf(m.requestType)<0", html);
    }
}
