using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class WizardTests
{
    [Fact]
    public void Composes_strict_prompt_without_changing_system_contract()
    {
        string prompt = WizardService.ComposePrompt(
            "top stories", "https://example.test/top", "cards");
        Assert.Contains("top stories", prompt);
        Assert.Contains("https://example.test/top", prompt);
        Assert.Contains("renderData", prompt);
        Assert.Contains("Never call fetch()", prompt);
    }

    [Theory]
    [InlineData("", "https://x.test", "cards", true, false)]
    [InlineData("data", "https://x.test", "cards", false, false)]
    [InlineData("data", "local:fixture", "table", true, true)]
    public void Requires_all_answers_and_consent(string what, string source, string display, bool consent, bool expected)
    {
        var (ok, _) = WizardService.Validate(what, source, display, consent);
        Assert.Equal(expected, ok);
    }

    [Fact]
    public void Local_fixture_has_no_network_host()
    {
        Assert.Equal("no network", WizardService.HostOf("local:fixture"));
        Assert.Equal("example.test", WizardService.HostOf("https://example.test/a"));
    }
}
