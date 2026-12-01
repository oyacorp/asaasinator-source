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
    private const int MaxNodes = 300;
    private const int MaxMatches = 300;

    private readonly HttpClient _http;
    private readonly SessionBridge? _sessions;

    public DataService(HttpClient? httpClient = null, SessionBridge? sessions = null)
    {
        _http = httpClient ?? CreateDefaultClient();
        _sessions = sessions;
    }

    private static HttpClient CreateDefaultClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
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
    public async Task<FetchResult> FetchAsync(DataSourceSpec source, CancellationToken cancellationToken = default)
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
                DataSourceTypes.JsonApi => await FetchJsonAsync(url, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.JsonMulti => await FetchJsonMultiAsync(source.Url, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.HtmlDom => await ScrapeDomAsync(url, source.SelectorOrRegex, cancellationToken).ConfigureAwait(false),
                DataSourceTypes.HtmlRegex => await ScrapeRegexAsync(url, source.SelectorOrRegex, cancellationToken).ConfigureAwait(false),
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

    private async Task<FetchResult> FetchJsonAsync(string url, CancellationToken cancellationToken)
    {
        var (text, status) = await DownloadAsync(url, cancellationToken).ConfigureAwait(false);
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
    private async Task<FetchResult> FetchJsonMultiAsync(string raw, CancellationToken cancellationToken)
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

        var items = new List<object>();
        foreach (string entry in urls)
        {
            string normalized = NormalizeUrl(entry);
            var (text, status) = await DownloadAsync(normalized, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
            items.Add(new { url = normalized, status, data = document.RootElement.Clone() });
        }
        return FetchResult.Ok("json_multi", items, 200);
    }

    private async Task<FetchResult> ScrapeDomAsync(string url, string selector, CancellationToken cancellationToken)
    {
        var (html, status) = await DownloadAsync(url, cancellationToken).ConfigureAwait(false);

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

    private async Task<FetchResult> ScrapeRegexAsync(string url, string pattern, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return FetchResult.Fail("A regex pattern is required for HTML_REGEX.");

        var (html, status) = await DownloadAsync(url, cancellationToken).ConfigureAwait(false);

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
            var (html, status) = await DownloadAsync(normalized, cancellationToken).ConfigureAwait(false);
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

    private async Task<(string Text, int Status)> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        var grant = _sessions?.For(url);

        return await RetryHelper.RunAsync(
            async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (grant is not null && !string.IsNullOrWhiteSpace(grant.HeaderValue))
                    request.Headers.TryAddWithoutValidation(grant.HeaderName, grant.HeaderValue);

                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                int status = (int)response.StatusCode;
                if (RetryHelper.IsTransientResponse(response))
                    throw new HttpRequestException($"Transient HTTP {status} {response.ReasonPhrase}");
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {status} {response.ReasonPhrase}");

                if (response.Content.Headers.ContentLength is long length && length > MaxResponseBytes)
                    throw new InvalidOperationException($"Response is too large ({length:N0} bytes). Limit is {MaxResponseBytes:N0} bytes.");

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
                return (encoding.GetString(bufferStream.ToArray()), status);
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
        catch (ArgumentException) { return null; }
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
            "contains" when argument is not null => $"[contains(normalize-space(.),{XPathLiteral(Unquote(argument))})]",
            "not" when argument is not null => $"[not(self::{BuildStep(argument.TrimStart(':').Trim())})]",
            "empty" => "[not(node())]",
            "checked" => "[@checked]",
            "disabled" => "[@disabled]",
            "link" => "[@href]",
            _ => string.Empty
        };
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
