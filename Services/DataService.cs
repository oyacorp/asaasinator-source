// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.XPath;
using HtmlAgilityPack;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Native data pipeline. All network I/O happens here (in C#), so the generated
/// web UI never has to deal with browser CORS restrictions.
/// </summary>
public sealed class DataService
{
    private const int MaxResponseBytes = 8 * 1024 * 1024;

    // Multi-source fetch policy: four requests at most in flight; each attempt
    // gets a 2 s soft deadline, keeps running for 8 more seconds while the
    // others continue, then is retried. Tests shorten these.
    public TimeSpan FetchSoftTimeout { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan FetchHardTimeout { get; set; } = TimeSpan.FromSeconds(10);
    public int FetchMaxAttempts { get; set; } = 3;
    public int FetchMaxConcurrency { get; set; } = 4;
    /// <summary>called as each multi-source URL completes (done, total, host).</summary>
    public Action<int, int, string>? FetchProgress { get; set; }
    private const int MaxNodes = 300;
    private const int MaxMatches = 300;

    // HTTP cache: a large byte-bounded in-memory LRU is authoritative, with
    // conditional revalidation (ETag / Last-Modified). Responses are persisted
    // asynchronously to the OS temp dir only so a restart can reuse them; disk is
    // read only on a memory miss. Session-authenticated responses are never saved.
    private sealed record CacheEntry(string Body, int Status, string? ETag, string? LastModified,
        DateTimeOffset StoredAt, bool FromSession);

    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private long _cacheBytes;

    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>In-memory cap. Real-world catalogs and pages fit comfortably.</summary>
    public long CacheMaxBytes { get; set; } = 256L * 1024 * 1024;
    /// <summary>Diagnostics only (Mine screen): how many fetches came from cache.</summary>
    public int CacheHits { get; private set; }
    public bool DiskCacheEnabled { get; set; } = true;

    public sealed record SourceTiming(string Url, int Status, long Ms, long Bytes, int Attempts);
    /// <summary>Per-source timings of the most recent multi-fetch (dev profiler).</summary>
    public List<SourceTiming> LastTimings { get; private set; } = new();

    private static string DiskCacheDir => Path.Combine(Path.GetTempPath(), "asaasinator-http-cache");
    private static string DiskCachePath(string url) =>
        Path.Combine(DiskCacheDir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24] + ".json");

    private void PutInMemory(string url, CacheEntry entry)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(url, out var old)) _cacheBytes -= old.Body.Length;
            _cache[url] = entry;
            _cacheBytes += entry.Body.Length;
            while (_cacheBytes > CacheMaxBytes && _cache.Count > 1)
            {
                string oldest = _cache.OrderBy(p => p.Value.StoredAt).First().Key;
                _cacheBytes -= _cache[oldest].Body.Length;
                _cache.Remove(oldest);
            }
        }
    }

    /// <summary>Fire-and-forget atomic write; the fetch never waits for it.</summary>
    private void SaveToDisk(string url, CacheEntry entry)
    {
        if (!DiskCacheEnabled || entry.FromSession) return;
        string body = entry.Body, etag = entry.ETag ?? "", modified = entry.LastModified ?? "";
        int status = entry.Status;
        DateTimeOffset stored = entry.StoredAt;
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(DiskCacheDir);
                string path = DiskCachePath(url);
                string tmp = path + "." + Environment.ProcessId + ".tmp";
                string json = JsonSerializer.Serialize(new { url, body, status, etag, modified, stored = stored.ToString("O") });
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best effort */ }
        });
    }

    /// <summary>Read from disk only when memory has nothing (first launch after a restart).</summary>
    private static CacheEntry? LoadFromDisk(string url)
    {
        try
        {
            string path = DiskCachePath(url);
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            return new CacheEntry(
                root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                root.TryGetProperty("status", out var s) ? s.GetInt32() : 0,
                root.TryGetProperty("etag", out var e) ? e.GetString() : null,
                root.TryGetProperty("modified", out var m) ? m.GetString() : null,
                DateTimeOffset.TryParse(root.TryGetProperty("stored", out var t) ? t.GetString() : null, out var at) ? at : DateTimeOffset.MinValue,
                false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private readonly HttpClient _http;
    private readonly SessionBridge? _sessions;
    private readonly bool _allowPrivateHosts;

    /// <param name="allowPrivateHosts">
    /// D1: false everywhere in the product. Loopback/private/link-local targets are
    /// refused to stop SSRF from generated manifests. Tests that spin up a local
    /// HttpListener pass true explicitly.
    /// </param>
    public DataService(HttpClient? httpClient = null, SessionBridge? sessions = null, bool allowPrivateHosts = false)
    {
        _http = httpClient ?? CreateDefaultClient();
        _sessions = sessions;
        _allowPrivateHosts = allowPrivateHosts;
    }

    /// <summary>D1: refuse loopback, private, link-local, CGNAT and multicast targets.</summary>
    internal async Task EnsurePublicHostAsync(string url, CancellationToken cancellationToken)
    {
        if (_allowPrivateHosts) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new ArgumentException("Invalid URL.");
        System.Net.IPAddress[] addresses;
        if (System.Net.IPAddress.TryParse(uri.DnsSafeHost, out var literal)) addresses = new[] { literal };
        else addresses = await System.Net.Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0) throw new InvalidOperationException("Host did not resolve.");
        foreach (var ip in addresses)
            if (IsPrivateAddress(ip))
                throw new InvalidOperationException($"Refusing to fetch private/loopback address {ip} ({uri.Host}).");
    }

    internal static bool IsPrivateAddress(System.Net.IPAddress ip)
    {
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            else
            {
                if (ip.Equals(System.Net.IPAddress.IPv6Loopback) || ip.Equals(System.Net.IPAddress.IPv6Any)) return true;
                byte[] b6 = ip.GetAddressBytes();
                if ((b6[0] & 0xfe) == 0xfc) return true;             // fc00::/7 unique local
                if (b6[0] == 0xfe && (b6[1] & 0xc0) == 0x80) return true; // fe80::/10 link local
                if (b6[0] == 0xff) return true;                      // multicast
                return false;
            }
        }
        byte[] b = ip.GetAddressBytes();
        if (b[0] == 0 || b[0] == 127 || b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        if (b[0] == 192 && b[1] == 168) return true;
        if (b[0] == 169 && b[1] == 254) return true;                 // link local / metadata
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;   // CGNAT
        if (b[0] == 192 && b[1] == 0 && b[2] == 0) return true;
        if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;
        if (b[0] >= 224) return true;                                // multicast + reserved
        return false;
    }

    private static HttpClient CreateDefaultClient()
    {
        var handler = new HttpClientHandler
        {
            // D1: redirects are followed manually so every hop is re-validated.
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All
        };

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36 asaasinator/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd(
            "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8");
        return client;
    }

    /// <summary>Executes whichever data strategy the generated manifest requested.</summary>
    public async Task<FetchResult> FetchAsync(DataSourceSpec source, CancellationToken cancellationToken = default, string appId = "")
    {
        var sw = Stopwatch.StartNew();
        FetchResult result;

        try
        {
            var type = (source.Type ?? string.Empty).Trim().ToUpperInvariant();
            var url = type is DataSourceTypes.None or DataSourceTypes.JsonMulti
                ? string.Empty
                : NormalizeUrl(source.Url);

            result = type switch
            {
                DataSourceTypes.JsonApi => await FetchJsonAsync(url, appId, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.JsonMulti => await FetchJsonMultiAsync(source.Url, appId, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.HtmlDom => await ScrapeDomAsync(url, source.SelectorOrRegex, appId, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.HtmlRegex => await ScrapeRegexAsync(url, source.SelectorOrRegex, appId, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.None => FetchResult.Ok("none", new { message = "This app declares no remote data source." }, 200),
                _ => FetchResult.Fail($"Unsupported data source type '{source.Type}'.")
            };
        }
        catch (OperationCanceledException)
        {
            result = FetchResult.Fail("The data request was cancelled or timed out.");
        }
        catch (Exception ex)
        {
            result = FetchResult.Fail(Describe(ex));
        }

        sw.Stop();
        result.ElapsedMs = sw.ElapsedMilliseconds;
        return result;
    }

    private async Task<FetchResult> FetchJsonAsync(string url, string appId, CancellationToken cancellationToken)
    {
        var (text, status) = await DownloadAsync(url, appId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
            return FetchResult.Fail("The endpoint returned an empty body.", status);

        using var document = JsonDocument.Parse(text, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = 64
        });

        // Clone: the JsonDocument is disposed here, but the JsonElement must outlive it.
        return FetchResult.Ok("json", document.RootElement.Clone(), status);
    }

    /// <summary>
    /// Fetches several JSON endpoints declared as a JSON array in DataSourceSpec.Url.
    /// Bounded to six URLs and reuses the same retry/encoding path as JSON_API.
    /// </summary>
    private async Task<FetchResult> FetchJsonMultiAsync(string raw, string appId, CancellationToken cancellationToken)
    {
        string[] urls;
        try
        {
            urls = JsonSerializer.Deserialize<string[]>(raw ?? string.Empty) ?? Array.Empty<string>();
        }
        catch (JsonException ex)
        {
            return FetchResult.Fail("JSON_MULTI url must be a JSON array of URLs: " + ex.Message);
        }

        urls = urls.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Take(6).ToArray();
        if (urls.Length == 0) return FetchResult.Fail("JSON_MULTI has no URLs.");

        // Fetch concurrently, at most FetchMaxConcurrency at a time. Each source
        // has its own deadline/retry so one slow endpoint cannot hold the rest.
        using var gate = new SemaphoreSlim(Math.Max(1, FetchMaxConcurrency));
        var timings = new System.Collections.Concurrent.ConcurrentBag<SourceTiming>();
        int completed = 0, total = urls.Length;
        var tasks = urls.Select(async entry =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return await FetchOneWithPolicyAsync(entry, appId, cancellationToken, timings).ConfigureAwait(false); }
            finally
            {
                gate.Release();
                int done = Interlocked.Increment(ref completed);
                string host = string.Empty;
                try { host = new Uri(entry).Host; } catch { }
                try { FetchProgress?.Invoke(done, total, host); } catch { /* UI only */ }
            }
        }).ToArray();
        var items = (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
        LastTimings = timings.OrderByDescending(t => t.Ms).ToList();
        return FetchResult.Ok("json_multi", items, 200);
    }

    /// <summary>
    /// One URL: wait up to FetchSoftTimeout, then up to FetchHardTimeout in total
    /// while the request keeps running on its own thread; after that retry.
    /// Never abandons the other sources.
    /// </summary>
    private async Task<object> FetchOneWithPolicyAsync(string entry, string appId, CancellationToken cancellationToken,
        System.Collections.Concurrent.ConcurrentBag<SourceTiming> timings)
    {
        string normalized;
        try { normalized = NormalizeUrl(entry); }
        catch (Exception ex) { return new { url = entry, status = 0, error = Describe(ex) }; }

        var started = System.Diagnostics.Stopwatch.StartNew();
        for (int attempt = 1; attempt <= Math.Max(1, FetchMaxAttempts); attempt++)
        {
            Task<(string Text, int Status)> work = DownloadAsync(normalized, appId, cancellationToken);
            Task finished = await Task.WhenAny(work, Task.Delay(FetchSoftTimeout, cancellationToken)).ConfigureAwait(false);
            if (finished != work)
                finished = await Task.WhenAny(work, Task.Delay(FetchHardTimeout - FetchSoftTimeout, cancellationToken)).ConfigureAwait(false);

            if (finished == work)
            {
                try
                {
                    var (text, status) = await work.ConfigureAwait(false);
                    timings.Add(new SourceTiming(normalized, status, started.ElapsedMilliseconds, text.Length, attempt));
                    if (string.IsNullOrWhiteSpace(text)) return new { url = normalized, status, error = "Empty body." };
                    using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
                    return new { url = normalized, status, data = document.RootElement.Clone() };
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    timings.Add(new SourceTiming(normalized, 0, started.ElapsedMilliseconds, 0, attempt));
                    return new { url = normalized, status = 0, error = Describe(ex) };
                }
            }
            // Leave the in-flight request on its own thread and observe faults.
            _ = work.ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
        }
        timings.Add(new SourceTiming(normalized, 0, started.ElapsedMilliseconds, 0, FetchMaxAttempts));
        return new { url = normalized, status = 0, error = $"Timed out after {FetchMaxAttempts} attempt(s)." };
    }

    private async Task<FetchResult> ScrapeDomAsync(string url, string selector, string appId, CancellationToken cancellationToken)
    {
        var (html, status) = await DownloadAsync(url, appId, cancellationToken).ConfigureAwait(false);

        var document = new HtmlDocument
        {
            OptionFixNestedTags = true,
            OptionAutoCloseOnEnd = true
        };
        document.LoadHtml(html);

        string xpath = CssSelectorTranslator.ToXPath(selector);
        if (string.IsNullOrWhiteSpace(xpath))
            return FetchResult.Fail($"Invalid selector '{selector}': not a CSS selector this shell can translate.");

        IEnumerable<HtmlNode> nodes;
        try
        {
            nodes = document.DocumentNode.SelectNodes(xpath) ?? Enumerable.Empty<HtmlNode>();
        }
        catch (XPathException ex)
        {
            return FetchResult.Fail($"Invalid selector '{selector}': {ex.Message}");
        }

        var items = new List<DomNode>();
        foreach (var node in nodes.Take(MaxNodes))
        {
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var attribute in node.Attributes)
                attributes[attribute.Name] = HtmlEntity.DeEntitize(attribute.Value ?? string.Empty);

            items.Add(new DomNode
            {
                Tag = node.Name?.ToLowerInvariant() ?? string.Empty,
                Id = attributes.TryGetValue("id", out var id) ? id : string.Empty,
                Classes = attributes.TryGetValue("class", out var classes)
                    ? classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList()
                    : new List<string>(),
                Text = CollapseWhitespace(HtmlEntity.DeEntitize(node.InnerText ?? string.Empty)),
                Html = Trim(node.OuterHtml ?? string.Empty, 4000),
                Attributes = attributes
            });
        }

        return FetchResult.Ok("html_dom", new { selector, xpath, count = items.Count, items }, status);
    }

    private async Task<FetchResult> ScrapeRegexAsync(string url, string pattern, string appId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return FetchResult.Fail("A regex pattern is required for HTML_REGEX.");

        var (html, status) = await DownloadAsync(url, appId, cancellationToken).ConfigureAwait(false);

        Regex regex;
        try
        {
            regex = new Regex(pattern,
                RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(3));
        }
        catch (ArgumentException ex)
        {
            return FetchResult.Fail($"Invalid regex: {ex.Message}");
        }

        var groupNames = regex.GetGroupNames();
        var matches = new List<RegexHit>();
        foreach (Match match in regex.Matches(html))
        {
            if (matches.Count >= MaxMatches) break;

            var groups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in groupNames)
                groups[name] = match.Groups[name].Success
                    ? HtmlEntity.DeEntitize(match.Groups[name].Value)
                    : string.Empty;

            matches.Add(new RegexHit
            {
                Index = match.Index,
                Value = Trim(HtmlEntity.DeEntitize(match.Value), 2000),
                Groups = groups
            });
        }

        return FetchResult.Ok("html_regex", new { pattern, count = matches.Count, matches }, status);
    }

    /// <summary>Quick HEAD check used by the storefront to mark dead data sources.</summary>
    public async Task<(bool Ok, int Status, long ElapsedMs, string Error)> CheckSourceAsync(
        string url, CancellationToken cancellationToken = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            string normalized = NormalizeUrl(url);
            await EnsurePublicHostAsync(normalized, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Head, normalized);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            sw.Stop();
            return ((int)response.StatusCode >= 200 && (int)response.StatusCode < 400,
                (int)response.StatusCode, sw.ElapsedMilliseconds, string.Empty);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (false, 0, sw.ElapsedMilliseconds, Describe(ex));
        }
    }

    /// <summary>
    /// Read-only "Reader" mode: fetch a page in C#, strip scripts, add a base tag and
    /// return HTML suitable for an iframe srcdoc. No JavaScript, no cookies, no logins.
    /// </summary>
    public async Task<FetchResult> FetchBrowserPageAsync(string url, CancellationToken cancellationToken = default)
    {
        try
        {
            string normalized = NormalizeUrl(url);
            var (html, status) = await DownloadAsync(normalized, string.Empty, cancellationToken).ConfigureAwait(false);
            var document = new HtmlDocument { OptionFixNestedTags = true };
            document.LoadHtml(html);

            var scripts = document.DocumentNode.SelectNodes("//script");
            if (scripts is not null) foreach (var script in scripts) script.Remove();

            var baseTag = document.CreateElement("base");
            baseTag.SetAttributeValue("href", normalized);
            var head = document.DocumentNode.SelectSingleNode("//head");
            if (head is not null) head.PrependChild(baseTag);
            else document.DocumentNode.PrependChild(baseTag);

            return FetchResult.Ok("html", document.DocumentNode.OuterHtml, status);
        }
        catch (Exception ex)
        {
            return FetchResult.Fail(Describe(ex));
        }
    }

    private async Task<(string Text, int Status)> DownloadAsync(string url, string appId, CancellationToken cancellationToken)
    {
        // D1: validate every hop, including redirect targets, before any request.
        string current = url;
        for (int hop = 0; ; hop++)
        {
            await EnsurePublicHostAsync(current, cancellationToken).ConfigureAwait(false);
            if (hop >= 5) throw new HttpRequestException("Too many redirects.");
            var probe = await SendOnceAsync(current, appId, cancellationToken).ConfigureAwait(false);
            if (probe.Redirect is null) return (probe.Text, probe.Status);
            current = new Uri(new Uri(current), probe.Redirect).ToString();
        }
    }

    private async Task<(string Text, int Status, string? Redirect)> SendOnceAsync(string url, string appId, CancellationToken cancellationToken)
    {
        CacheEntry? cached;
        lock (_cache) _cache.TryGetValue(url, out cached);
        if (cached is null) cached = LoadFromDisk(url); // first launch only
        if (cached is not null && DateTimeOffset.UtcNow - cached.StoredAt < CacheTtl)
        {
            PutInMemory(url, cached);
            CacheHits++;
            Console.Error.WriteLine($"[fetch] cache hit {url}");
            return (cached.Body, cached.Status, null);
        }
        var grant = _sessions?.For(url, appId);

        return await RetryHelper.RunAsync(
            async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (grant is not null && !string.IsNullOrWhiteSpace(grant.HeaderValue))
                    request.Headers.TryAddWithoutValidation(grant.HeaderName, grant.HeaderValue);
                if (cached is not null)
                {
                    if (!string.IsNullOrEmpty(cached.ETag)) request.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);
                    if (!string.IsNullOrEmpty(cached.LastModified)) request.Headers.TryAddWithoutValidation("If-Modified-Since", cached.LastModified);
                }

                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                int status = (int)response.StatusCode;
                if (status == 304 && cached is not null)
                    return (cached.Body, cached.Status, null);
                if (RetryHelper.IsTransientResponse(response))
                    throw new HttpRequestException($"Transient HTTP {status} {response.ReasonPhrase}");
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {status} {response.ReasonPhrase}");

                if (response.Content.Headers.ContentLength is long length && length > MaxResponseBytes)
                    throw new InvalidOperationException($"Response is too large ({length:N0} bytes). Limit is {MaxResponseBytes:N0} bytes.");

                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    string? location = response.Headers.Location?.ToString();
                    return (string.Empty, status, location);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var bufferStream = new MemoryStream();
                var buffer = new byte[81920];

                while (true)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    if (bufferStream.Length + read > MaxResponseBytes)
                        throw new InvalidOperationException($"Response exceeded the {MaxResponseBytes:N0} byte safety limit.");
                    bufferStream.Write(buffer, 0, read);
                }

                Encoding encoding = TryGetEncoding(response.Content.Headers.ContentType?.CharSet) ?? new UTF8Encoding(false);
                string body = encoding.GetString(bufferStream.ToArray());
                bool fromSession = grant is not null && !string.IsNullOrWhiteSpace(grant.HeaderValue);
                var entry = new CacheEntry(body, status, response.Headers.ETag?.ToString(),
                    response.Content.Headers.LastModified?.ToString("R"), DateTimeOffset.UtcNow, fromSession);
                PutInMemory(url, entry);
                SaveToDisk(url, entry);
                return (body, status, null);
            },
            shouldRetry: RetryHelper.IsTransientHttp,
            onRetry: (ex, attempt) => Console.Error.WriteLine($"[fetch] retry {attempt}: {ex.Message}"),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static Encoding? TryGetEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset)) return null;
        charset = charset.Trim().Trim('"');
        try { return Encoding.GetEncoding(charset); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Strips markdown-link artifacts an LLM sometimes emits around URLs.</summary>
    internal static string NormalizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("The data source URL is empty.");

        string value = raw.Trim().Trim('`', '"', '\'');
        if (value.Contains("](", StringComparison.Ordinal))
        {
            int open = value.LastIndexOf("](", StringComparison.Ordinal);
            int close = value.LastIndexOf(')');
            if (close > open) value = value[(open + 2)..close];
        }

        if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            throw new ArgumentException($"'{value}' is not an absolute URL.");
        if (uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"Only http/https URLs are allowed (got '{uri.Scheme}').");

        return uri.ToString();
    }

    private static string CollapseWhitespace(string value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : Regex.Replace(value, @"\s+", " ").Trim();

    private static string Trim(string value, int max) =>
        value.Length <= max ? value.Trim() : value[..max].TrimEnd() + "…";

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException => ex.Message,
        TaskCanceledException => "The request timed out.",
        JsonException je => $"Invalid JSON returned by the endpoint: {je.Message}",
        _ => $"{ex.GetType().Name}: {ex.Message}"
    };

    public sealed class FetchResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public string Kind { get; init; } = "none";
        public object? Data { get; init; }
        public int StatusCode { get; init; }
        public long ElapsedMs { get; set; }

        public static FetchResult Ok(string kind, object? data, int status = 200) =>
            new() { Success = true, Kind = kind, Data = data, StatusCode = status };

        public static FetchResult Fail(string error, int status = 0) =>
            new() { Success = false, Error = error, StatusCode = status };
    }

    public sealed class DomNode
    {
        public string Tag { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public List<string> Classes { get; init; } = new();
        public string Text { get; init; } = string.Empty;
        public string Html { get; init; } = string.Empty;
        public Dictionary<string, string> Attributes { get; init; } = new();
    }

    public sealed class RegexHit
    {
        public int Index { get; init; }
        public string Value { get; init; } = string.Empty;
        public Dictionary<string, string> Groups { get; init; } = new();
    }
}

/// <summary>
/// Converts the common subset of CSS selectors into XPath 1.0 so HtmlAgilityPack
/// (which has no native CSS engine) can run them. Already-XPath inputs pass through.
/// Supports tag/id/class/attribute selectors, descendant/child/sibling combinators,
/// selector lists and the usual structural pseudo-classes.
/// </summary>
internal static class CssSelectorTranslator
{
    public static string ToXPath(string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return ".//*";
        string trimmed = css.Trim();
        // Characters that are never valid outside a quoted attribute value. Translating
        // them to ".//*" used to make a garbage selector silently look like a success.
        char quote = '\0';
        int brackets = 0;
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (quote != '\0')
            {
                if (c == quote && (i == 0 || trimmed[i - 1] != '\\')) quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == '[') { brackets++; continue; }
            if (c == ']') { brackets = Math.Max(0, brackets - 1); continue; }
            if (brackets == 0 && c is '!' or '@' or '$' or '%' or '^' or '&' or '?' or ';' or '{' or '}' or '<' or '\\' or '`')
                return string.Empty;
        }
        if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("./", StringComparison.Ordinal) ||
            trimmed.StartsWith("(", StringComparison.Ordinal))
            return trimmed;

        var groups = SplitTopLevel(trimmed, ',');
        var expressions = groups.Select(ConvertGroup).Where(x => x.Length > 0);
        return string.Join(" | ", expressions);
    }

    private static string ConvertGroup(string group)
    {
        var steps = new List<(string Op, string Simple)>();
        var simple = new StringBuilder();
        int depth = 0;
        char quote = '\0';
        string pendingOp = string.Empty;

        void Flush()
        {
            string text = simple.ToString().Trim();
            if (text.Length > 0) steps.Add((pendingOp, text));
            simple.Clear();
            pendingOp = string.Empty;
        }

        for (int i = 0; i < group.Length; i++)
        {
            char c = group[i];

            if (quote != '\0')
            {
                simple.Append(c);
                if (c == quote && i > 0 && group[i - 1] != '\\') quote = '\0';
                continue;
            }

            if (c is '\'' or '"') { quote = c; simple.Append(c); continue; }
            if (c is '[' or '(') { depth++; simple.Append(c); continue; }
            if (c is ']' or ')') { depth = Math.Max(0, depth - 1); simple.Append(c); continue; }

            if (depth == 0 && c is '>' or '+' or '~')
            {
                Flush();
                pendingOp = c.ToString();
                continue;
            }

            if (depth == 0 && char.IsWhiteSpace(c))
            {
                if (simple.Length > 0)
                {
                    Flush();
                    pendingOp = " ";
                }
                continue;
            }

            simple.Append(c);
        }

        Flush();
        if (steps.Count == 0) return ".//*";

        string xpath = ".//" + BuildStep(steps[0].Simple);
        for (int i = 1; i < steps.Count; i++)
        {
            string step = BuildStep(steps[i].Simple);
            xpath += steps[i].Op switch
            {
                ">" => "/" + step,
                " " => "//" + step,
                "+" => $"/following-sibling::*[1]/self::{step}",
                "~" => $"/following-sibling::{step}",
                _ => "//" + step
            };
        }
        return xpath;
    }

    private static string BuildStep(string simple)
    {
        int i = 0;
        string tag = "*";

        if (i < simple.Length && (char.IsLetter(simple[i]) || simple[i] is '*' or '_'))
        {
            int start = i;
            while (i < simple.Length && (char.IsLetterOrDigit(simple[i]) || simple[i] is '-' or '_' or '*'))
                i++;
            tag = simple[start..i];
        }

        var predicates = new StringBuilder();
        while (i < simple.Length)
        {
            char c = simple[i];
            if (c == '#')
            {
                i++;
                string id = ReadIdentifier(simple, ref i);
                if (id.Length > 0) predicates.Append($"[@id={XPathLiteral(id)}]");
            }
            else if (c == '.')
            {
                i++;
                string className = ReadIdentifier(simple, ref i);
                if (className.Length > 0)
                    predicates.Append($"[contains(concat(' ', normalize-space(@class), ' '), {XPathLiteral(" " + className + " ")})]");
            }
            else if (c == '[')
            {
                int end = FindClosing(simple, i, '[', ']');
                if (end < 0) { i++; continue; }
                predicates.Append(BuildAttributePredicate(simple[(i + 1)..end]));
                i = end + 1;
            }
            else if (c == ':')
            {
                i++;
                string name = ReadIdentifier(simple, ref i);
                string? argument = null;
                if (i < simple.Length && simple[i] == '(')
                {
                    int end = FindClosing(simple, i, '(', ')');
                    if (end > i) { argument = simple[(i + 1)..end].Trim(); i = end + 1; }
                }
                predicates.Append(BuildPseudoPredicate(name.ToLowerInvariant(), argument));
            }
            else
            {
                i++; // ignore stray pseudo-element markers and whitespace
            }
        }

        return tag + predicates;
    }

    private static string BuildAttributePredicate(string inner)
    {
        string text = inner.Trim();
        if (text.Length == 0) return string.Empty;

        (string Op, int Length)[] operators =
        {
            ("^=", 2), ("$=", 2), ("*=", 2), ("!=", 2), ("=", 1)
        };

        foreach (var (op, length) in operators)
        {
            int at = text.IndexOf(op, StringComparison.Ordinal);
            if (at <= 0) continue;

            string attribute = StripNamespace(text[..at].Trim());
            if (attribute.Length == 0) return string.Empty;

            string rawValue = text[(at + length)..].Trim();
            string value = Unquote(rawValue);
            string literal = XPathLiteral(value);

            return op switch
            {
                "=" => $"[@{attribute}={literal}]",
                "!=" => $"[not(@{attribute}={literal})]",
                "^=" => $"[starts-with(@{attribute},{literal})]",
                "$=" => $"[substring(@{attribute}, string-length(@{attribute}) - {value.Length - 1})={literal}]",
                "*=" => $"[contains(@{attribute},{literal})]",
                _ => string.Empty
            };
        }

        string onlyName = StripNamespace(text);
        return onlyName.Length > 0 ? $"[@{onlyName}]" : string.Empty;
    }

    private static string BuildPseudoPredicate(string name, string? argument)
    {
        return name switch
        {
            "first-child" => "[position()=1]",
            "last-child" => "[position()=last()]",
            "nth-child" when int.TryParse(argument, out int n) && n > 0 => $"[position()={n}]",
            "nth-child" when string.Equals(argument, "odd", StringComparison.OrdinalIgnoreCase) => "[position() mod 2 = 1]",
            "nth-child" when string.Equals(argument, "even", StringComparison.OrdinalIgnoreCase) => "[position() mod 2 = 0]",
            "nth-of-type" when int.TryParse(argument, out int nth) && nth > 0 => $"[position()={nth}]",
            "first-of-type" => "[position()=1]",
            "last-of-type" => "[position()=last()]",
            "is" or "where" or "matches" when argument is not null => BuildSelfPredicate(argument),
            "has" when argument is not null => BuildHasPredicate(argument),
            "contains" when argument is not null => $"[contains(normalize-space(.),{XPathLiteral(Unquote(argument))})]",
            "not" when argument is not null => $"[not(self::{BuildStep(argument.TrimStart(':').Trim())})]",
            "empty" => "[not(node())]",
            "checked" => "[@checked]",
            "disabled" => "[@disabled]",
            "link" => "[@href]",
            _ => string.Empty
        };
    }

    /// <summary>
    /// :has(sel) -> XPath 1.0 boolean predicate. Descendant selectors become
    /// [.//step]; a leading '&gt;' means a direct child [step]. Complex arguments
    /// reuse the normal group translator, evaluated relative to the element.
    /// </summary>
    private static string BuildHasPredicate(string argument)
    {
        string arg = argument.Trim();
        if (arg.Length == 0) return string.Empty;
        if (arg.StartsWith('>'))
        {
            string inner = ConvertGroup(arg[1..].Trim());
            string relative = inner.StartsWith(".//", StringComparison.Ordinal) ? inner[3..] : inner;
            return "[" + relative + "]";
        }
        return "[" + ConvertGroup(arg) + "]";
    }

    private static string BuildSelfPredicate(string argument)
    {
        var parts = SplitTopLevel(argument, ',')
            .Where(p => p.Length > 0)
            .Select(p => "self::" + BuildStep(p.Trim()));
        var list = parts.ToArray();
        return list.Length == 0 ? string.Empty : "[" + string.Join(" or ", list) + "]";
    }

    private static string ReadIdentifier(string text, ref int index)
    {
        int start = index;
        while (index < text.Length)
        {
            char c = text[index];
            if (char.IsLetterOrDigit(c) || c is '-' or '_' or '*') { index++; continue; }
            break;
        }
        return text[start..index];
    }

    private static string StripNamespace(string value)
    {
        int colon = value.IndexOf('|');
        if (colon >= 0) value = value[(colon + 1)..];
        var sb = new StringBuilder();
        foreach (char c in value)
            if (char.IsLetterOrDigit(c) || c is '-' or '_') sb.Append(c);
        return sb.ToString();
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0])
            return value[1..^1];
        return value;
    }

    private static string XPathLiteral(string value)
    {
        value ??= string.Empty;
        if (!value.Contains('\'')) return $"'{value}'";
        var parts = value.Split('\'');
        return "concat(" + string.Join(", \"'\", ", parts.Select(p => $"'{p}'")) + ")";
    }

    private static int FindClosing(string text, int start, char open, char close)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote && i > start && text[i - 1] != '\\') quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static List<string> SplitTopLevel(string input, char separator)
    {
        var parts = new List<string>();
        int depth = 0;
        char quote = '\0';
        int start = 0;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (quote != '\0')
            {
                if (c == quote && i > 0 && input[i - 1] != '\\') quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            if (c is '[' or '(') depth++;
            else if (c is ']' or ')') depth--;
            else if (c == separator && depth == 0)
            {
                parts.Add(input[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(input[start..].Trim());
        return parts;
    }
}
