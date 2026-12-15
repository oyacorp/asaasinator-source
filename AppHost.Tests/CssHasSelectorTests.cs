using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class CssHasSelectorTests
{
    // 16 regression: :has() is translated now, for descendant and child forms.
    [Theory]
    [InlineData("div:has(span)", ".//div[.//span]")]
    [InlineData("div:has(> span)", ".//div[span]")]
    [InlineData("article:has(.price)", ".//article[.//*[contains(concat(' ', normalize-space(@class), ' '), ' price ')]]")]
    public void Has_is_translated_to_a_boolean_xpath_predicate(string css, string expected)
    {
        Assert.Equal(expected, CssSelectorTranslator.ToXPath(css));
    }

    [Fact]
    public void Empty_has_argument_is_ignored()
    {
        Assert.Equal(".//div", CssSelectorTranslator.ToXPath("div:has()"));
    }
}
