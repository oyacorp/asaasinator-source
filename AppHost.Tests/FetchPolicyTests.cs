// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Text;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class FetchPolicyTests
{
    private sealed class DelayHandler : HttpMessageHandler
    {
        public int SlowAttempts;
        public int FastRequests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.Contains("slow"))
            {
                Interlocked.Increment(ref SlowAttempts);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            }
            Interlocked.Increment(ref FastRequests);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":1}", Encoding.UTF8, "application/json")
            };
        }
    }

    // 5 regression: a source past the hard deadline is retried, and the fast
    // source is not held back by it.
    [Fact]
    public async Task Slow_source_is_retried_without_blocking_a_fast_one()
    {
        var handler = new DelayHandler();
        var service = new DataService(new HttpClient(handler), allowPrivateHosts: true)
        {
            FetchSoftTimeout = TimeSpan.FromMilliseconds(50),
            FetchHardTimeout = TimeSpan.FromMilliseconds(150),
            FetchMaxAttempts = 2,
            FetchMaxConcurrency = 4,
            // The abandoned slow request can finish after the test and land in
            // the on-disk cache; keep this test hermetic.
            DiskCacheEnabled = false
        };
        var source = new DataSourceSpec
        {
            Type = "JSON_MULTI",
            Url = "[\"http://127.0.0.1:9/slow\",\"http://127.0.0.1:9/fast\"]"
        };

        var result = await service.FetchAsync(source);

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, handler.SlowAttempts);
        Assert.Equal(1, handler.FastRequests);
    }
}
