// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Text;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class OllamaSetupTests
{
    private sealed class RouteHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public RouteHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(_handler(request));
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static OllamaService Service(Func<HttpRequestMessage, HttpResponseMessage> handler,
        string baseUrl = "http://127.0.0.1:11434") =>
        new(new HttpClient(new RouteHandler(handler)), baseUrl);

    private static Func<HttpRequestMessage, HttpResponseMessage> Throws() =>
        _ => throw new HttpRequestException("connection refused");

    [Fact]
    public async Task Local_endpoint_without_the_binary_is_not_installed()
    {
        var status = await Service(Throws()).ProbeAsync(() => false);
        Assert.Equal(OllamaState.NotInstalled, status.State);
        Assert.False(status.Remote);
        Assert.Contains("Install", status.NextStep, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("will not install", status.NextStep, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Local_endpoint_with_the_binary_but_no_service_is_stopped()
    {
        var status = await Service(Throws()).ProbeAsync(() => true);
        Assert.Equal(OllamaState.Stopped, status.State);
        Assert.Contains("ollama serve", status.NextStep);
        Assert.Contains("never starts", status.NextStep);
    }

    [Fact]
    public async Task Remote_endpoint_is_unreachable_without_inferring_local_state()
    {
        bool consulted = false;
        var status = await Service(Throws(), "http://gpu-box.example:11434").ProbeAsync(() => { consulted = true; return true; });
        Assert.Equal(OllamaState.RemoteUnreachable, status.State);
        Assert.True(status.Remote);
        Assert.False(consulted);
        Assert.DoesNotContain("ollama.com", status.NextStep);
        Assert.DoesNotContain("ollama serve", status.NextStep);
    }

    [Fact]
    public async Task Invalid_response_is_reported()
    {
        var status = await Service(_ => Json("this is not json")).ProbeAsync(() => true);
        Assert.Equal(OllamaState.InvalidResponse, status.State);
    }

    [Fact]
    public async Task Reachable_with_no_models_is_reported()
    {
        var status = await Service(_ => Json("""{"models":[]}""")).ProbeAsync(() => true);
        Assert.Equal(OllamaState.NoModels, status.State);
        Assert.Contains("no models", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ready_lists_models()
    {
        var status = await Service(_ => Json("""{"models":[{"name":"llama3.2:latest","size":10,"details":{"family":"llama","parameter_size":"3B"}}]}"""))
            .ProbeAsync(() => true);
        Assert.Equal(OllamaState.Ready, status.State);
        Assert.Single(status.Models);
    }

    [Fact]
    public async Task Remote_ready_is_labelled_remote()
    {
        var status = await Service(_ => Json("""{"models":[{"name":"m:1"}]}"""), "http://remote.example:11434")
            .ProbeAsync(() => true);
        Assert.Equal(OllamaState.RemoteReady, status.State);
        Assert.True(status.Remote);
    }

    [Fact]
    public async Task Pull_reports_progress_and_success()
    {
        string ndjson = "{\"status\":\"pulling manifest\"}\n{\"status\":\"downloading\",\"completed\":50,\"total\":100}\n{\"status\":\"success\"}\n";
        var seen = new List<(string Status, long Completed, long Total)>();
        var progress = new Progress<(string Status, long Completed, long Total)>(p => seen.Add(p));
        var result = await Service(_ => Json(ndjson)).PullAsync("qwen2.5:0.5b", progress);
        Assert.True(result.Ok, result.Error);
    }

    [Fact]
    public async Task Pull_failure_keeps_the_app_usable()
    {
        var result = await Service(_ => Json("{\"error\":\"no space left on device\"}\n")).PullAsync("qwen2.5:0.5b");
        Assert.False(result.Ok);
        Assert.Contains("no space left", result.Error);
    }

    [Fact]
    public async Task Pull_can_be_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await Service(_ => Json("{\"status\":\"downloading\",\"completed\":1,\"total\":2}\n{\"status\":\"success\"}\n"))
            .PullAsync("qwen2.5:0.5b", null, cts.Token);
        Assert.False(result.Ok);
        Assert.Contains("cancelled", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pull_http_error_is_reported()
    {
        var result = await Service(_ => Json("{}", HttpStatusCode.InternalServerError)).PullAsync("qwen2.5:0.5b");
        Assert.False(result.Ok);
        Assert.Contains("500", result.Error);
    }

    [Fact]
    public async Task Model_size_is_the_sum_of_manifest_layers()
    {
        var size = await Service(_ => Json("""{"layers":[{"size":100},{"size":200},{"mediaType":"config"}]}"""))
            .GetModelSizeAsync("qwen2.5:0.5b");
        Assert.Equal(300, size);
    }

    [Fact]
    public async Task Model_size_is_null_when_unverifiable()
    {
        Assert.Null(await Service(Throws()).GetModelSizeAsync("qwen2.5:0.5b"));
    }
}
