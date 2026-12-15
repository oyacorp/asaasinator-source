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
}
