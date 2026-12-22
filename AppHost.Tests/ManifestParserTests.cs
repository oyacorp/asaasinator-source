using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class ManifestParserTests
{
    private const string Json = """
        {"appId":"brace-test","appName":"Brace test","theme":"browser",
         "dataSource":{"type":"NONE","url":"","selectorOrRegex":""},
         "ui":{"html":"<div id=\"app-root\">literal {brace} inside a string</div>","css":"","js":""}}
        """;

    [Fact]
    public void Braces_in_prose_before_the_json_are_ignored()
    {
        string raw = "I'll use the format {appId, appName}:\n" + Json;
        var manifest = ManifestParser.Parse(raw);
        Assert.Equal("brace-test", manifest.AppId);
        Assert.Equal("Brace test", manifest.AppName);
        Assert.Contains("{brace}", manifest.Ui.Html);
    }

    [Fact]
    public void Braces_in_prose_after_the_json_are_ignored()
    {
        string raw = Json + "\nNote: keys look like {appId:key}";
        var manifest = ManifestParser.Parse(raw);
        Assert.Equal("brace-test", manifest.AppId);
    }

    [Fact]
    public void Fenced_json_with_prose_still_parses()
    {
        string raw = "```json\nHere it is {not json}:\n" + Json + "\n```";
        var manifest = ManifestParser.Parse(raw);
        Assert.Equal("brace-test", manifest.AppId);
    }

    private static string UrlJson(string urlToken, string type = "JSON_API") =>
        "{\"appId\":\"url-test\",\"appName\":\"Url test\",\"theme\":\"browser\"," +
        "\"dataSource\":{\"type\":\"" + type + "\",\"url\":" + urlToken + ",\"selectorOrRegex\":\"\"}," +
        "\"ui\":{\"html\":\"<div id='app-root'></div>\",\"css\":\"\",\"js\":\"\"}}";

    [Fact]
    public void Url_array_is_kept_whole_for_json_multi()
    {
        var manifest = ManifestParser.Parse(UrlJson("""["https://a.test/x","https://b.test/y"]""", "JSON_MULTI"));
        Assert.Equal("JSON_MULTI", manifest.DataSource.Type);
        Assert.Equal("""["https://a.test/x","https://b.test/y"]""", manifest.DataSource.Url);
        Assert.Empty(manifest.Validate());
    }

    [Fact]
    public void Url_array_for_single_url_types_keeps_the_first_entry()
    {
        var manifest = ManifestParser.Parse(UrlJson("""["https://a.test/x","https://b.test/y"]"""));
        Assert.Equal("JSON_API", manifest.DataSource.Type);
        Assert.Equal("https://a.test/x", manifest.DataSource.Url);
        Assert.Empty(manifest.Validate());
    }

    [Fact]
    public void Url_string_form_is_unchanged()
    {
        var single = ManifestParser.Parse(UrlJson("\"https://a.test/x\""));
        Assert.Equal("https://a.test/x", single.DataSource.Url);

        // A JSON_MULTI string that already holds a list stays exactly as written.
        const string listed = """["https://a.test/x", "https://b.test/y"]""";
        var multi = ManifestParser.Parse(UrlJson("\"" + listed.Replace("\"", "\\\"") + "\"", "JSON_MULTI"));
        Assert.Equal(listed, multi.DataSource.Url);
    }

    [Fact]
    public void Url_garbage_is_rejected()
    {
        Assert.Throws<LlmException>(() => ManifestParser.Parse(UrlJson("[1,2]")));
        Assert.Throws<LlmException>(() => ManifestParser.Parse(UrlJson("""{"a":"b"}""")));
        Assert.Throws<LlmException>(() => ManifestParser.Parse(UrlJson("true")));

        // null becomes empty and is still caught by validation for a network source.
        var nulled = ManifestParser.Parse(UrlJson("null"));
        Assert.Contains("dataSource.url is empty.", nulled.Validate());
    }
}
