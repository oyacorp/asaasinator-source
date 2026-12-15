// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Text;
using asaasinator.Models;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

/// <summary>
/// Roadmap 21/22 wiring: the client talks to the backend over localhost and
/// degrades gracefully when it is down. The stub implements the documented
/// plugin-feed, ratings and collections endpoints.
/// </summary>
public class BackendClientTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Task _loop;
    private readonly string _baseUrl;
    private readonly List<(string Method, string Path, string Body, string? Auth)> _requests = new();

    public BackendClientTests()
    {
        // Grab a free loopback port.
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _baseUrl = "http://127.0.0.1:" + port;
        _listener.Prefixes.Add(_baseUrl + "/");
        _listener.Start();
        _loop = Task.Run(ServeAsync);
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        string body = "";
        if (ctx.Request.HasEntityBody)
            using (var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding))
                body = reader.ReadToEnd();
        lock (_requests)
            _requests.Add((ctx.Request.HttpMethod, ctx.Request.Url!.AbsolutePath, body,
                ctx.Request.Headers["Authorization"]));

        string path = ctx.Request.Url!.AbsolutePath;
        string json = (ctx.Request.HttpMethod, path) switch
        {
            ("GET", "/api/plugins") => """{"plugins":[{"name":"echo-provider","version":"1.2.0","description":"Echo LLM","author":"tester","sha256":"abc123","publishedAt":"2026-12-07"}]}""",
            ("POST", "/api/plugins") => """{"success":true,"message":"plugin published"}""",
            ("GET", "/api/ratings") => """{"app":"weather-pro","average":4.5,"count":2,"userRating":5}""",
            ("POST", "/api/ratings") => """{"success":true,"message":"rating saved"}""",
            ("GET", "/api/collections") => """{"collections":[{"id":"c1","name":"Work","apps":["asaasinator://a.faketld"],"updatedAt":"2026-12-07"}]}""",
            ("POST", "/api/collections") => """{"success":true,"message":"collection saved"}""",
            _ => """{"success":false,"message":"not found"}"""
        };
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes);
        ctx.Response.Close();
    }

    private BackendClient NewClient(string db)
    {
        var storage = new SqliteStorage(db);
        storage.Initialize();
        var settings = new SettingsService(storage) { BackendUrl = _baseUrl };
        return new BackendClient(new HttpClient(), settings, new CredentialStore(Path.GetTempPath()));
    }

    [Fact]
    public async Task Plugin_feed_parses_items()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-be-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var plugins = await NewClient(db).GetPluginsAsync();
            Assert.Single(plugins);
            Assert.Equal("echo-provider", plugins[0].Name);
            Assert.Equal("abc123", plugins[0].Sha256);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public async Task Plugin_publish_posts_sha256()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-be-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var result = await NewClient(db).PublishPluginAsync("echo-provider", "1.2.0", "Echo LLM", "deadbeef");
            Assert.True(result.Ok);
            (string Method, string Path, string Body, string? Auth) sent;
            lock (_requests) sent = _requests.Single(r => r.Path == "/api/plugins");
            Assert.Equal("POST", sent.Method);
            Assert.Contains("deadbeef", sent.Body);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public async Task Rating_roundtrip_uses_query_and_body()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-be-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var client = NewClient(db);
            var summary = await client.GetRatingAsync("weather-pro");
            Assert.NotNull(summary);
            Assert.Equal(4.5, summary!.Average, 3);
            Assert.Equal(5, summary.UserRating);

            var rated = await client.RateAppAsync("weather-pro", 4);
            Assert.True(rated.Ok);
            lock (_requests)
                Assert.Contains(_requests, r => r.Path == "/api/ratings" && r.Method == "POST" && r.Body.Contains("weather-pro"));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public async Task Collections_roundtrip()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-be-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var client = NewClient(db);
            var collections = await client.GetCollectionsAsync();
            Assert.Single(collections);
            Assert.Equal("Work", collections[0].Name);

            var saved = await client.SaveCollectionAsync("Evening", new List<string> { "asaasinator://b.faketld" });
            Assert.True(saved.Ok);
            lock (_requests)
                Assert.Contains(_requests, r => r.Path == "/api/collections" && r.Method == "POST" && r.Body.Contains("Evening"));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    [Fact]
    public async Task Offline_backend_degrades_gracefully()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-be-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            // Nothing listens on this port.
            var settings = new SettingsService(storage) { BackendUrl = "http://127.0.0.1:1" };
            var client = new BackendClient(new HttpClient { Timeout = TimeSpan.FromSeconds(5) }, settings,
                new CredentialStore(Path.GetTempPath()));
            Assert.Empty(await client.GetPluginsAsync());
            Assert.Null(await client.GetRatingAsync("x"));
            Assert.Empty(await client.GetCollectionsAsync());
            Assert.False((await client.RateAppAsync("x", 3)).Ok);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(db); }
    }

    public void Dispose()
    {
        try { _listener.Stop(); } catch { }
        _listener.Close();
    }
}
