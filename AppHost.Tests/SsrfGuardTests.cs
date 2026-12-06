// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SsrfGuardTests
{
    // D1 regression: a generated manifest pointing at a local service must not be fetchable.
    [Theory]
    [InlineData("http://127.0.0.1:8080/api")]
    [InlineData("http://localhost:11434/api/tags")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.5/data")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://[::1]/")]
    public async Task FetchAsync_refuses_private_and_loopback_targets(string url)
    {
        var service = new DataService(new HttpClient());
        var result = await service.FetchAsync(new DataSourceSpec { Type = "JSON_API", Url = url });
        Assert.False(result.Success);
        Assert.Contains("private/loopback", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    // The explicit test opt-in still works (used by the HttpListener tests).
    [Fact]
    public async Task AllowPrivateHosts_opt_in_bypasses_the_guard()
    {
        var service = new DataService(new HttpClient(), allowPrivateHosts: true);
        await service.EnsurePublicHostAsync("http://127.0.0.1:1/", default);
    }
}
