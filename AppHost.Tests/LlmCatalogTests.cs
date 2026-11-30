using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class LlmCatalogTests
{
    private static LlmCatalog Catalog() =>
        new(Path.Combine(AppContext.BaseDirectory, "config", "llm-catalog.json"));

    [Fact]
    public void Every_catalog_provider_defaults_to_its_own_model()
    {
        var catalog = Catalog();
        var providers = catalog.All.Select(m => m.Provider)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.NotEmpty(providers);

        foreach (string provider in providers)
        {
            var model = catalog.DefaultFor(provider);
            Assert.Equal(provider, model.Provider);
        }
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("google")]
    [InlineData("groq")]
    public void Known_latent_providers_no_longer_default_to_openai(string provider)
    {
        Assert.NotEqual("openai", Catalog().DefaultFor(provider).Provider);
    }

    [Fact]
    public void Unknown_provider_throws_instead_of_silently_using_openai()
    {
        var error = Assert.Throws<ArgumentException>(() => Catalog().DefaultFor("not-a-provider"));
        Assert.Contains("not-a-provider", error.Message);
    }
}
