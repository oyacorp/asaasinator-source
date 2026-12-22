using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class GenerationSamplingTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Fact]
    public void Weak_hardware_gets_the_proven_pair()
    {
        Assert.Equal(new OllamaSampling(0.4, 1.3), GenerationSampling.ForHardware(2, 2 * Gb));
        // Few cores stay slow even with plenty of RAM.
        Assert.Equal(new OllamaSampling(0.4, 1.3), GenerationSampling.ForHardware(2, 16 * Gb));
    }

    [Fact]
    public void Stronger_hardware_keeps_provider_defaults()
    {
        Assert.Equal(new OllamaSampling(null, null), GenerationSampling.ForHardware(8, 16 * Gb));
    }

    [Fact]
    public void Auto_uses_the_hardware_profile()
    {
        Assert.Equal(new OllamaSampling(0.4, 1.3), GenerationSampling.Effective("auto", 2, 2 * Gb));
        Assert.Equal(new OllamaSampling(null, null), GenerationSampling.Effective("auto", 8, 16 * Gb));
    }

    [Fact]
    public void Manual_override_wins_over_the_hardware_default()
    {
        Assert.Equal(new OllamaSampling(0.4, 1.3), GenerationSampling.Effective("deterministic", 8, 16 * Gb));
        Assert.Equal(new OllamaSampling(0.8, 1.1), GenerationSampling.Effective("balanced", 2, 2 * Gb));
        Assert.Equal(new OllamaSampling(1.0, 1.05), GenerationSampling.Effective("creative", 2, 2 * Gb));
    }

    [Fact]
    public void Unknown_modes_fall_back_to_auto()
    {
        Assert.Equal("auto", GenerationSampling.Normalize("nonsense"));
        Assert.Equal(GenerationSampling.ForHardware(2, 2 * Gb), GenerationSampling.Effective("nonsense", 2, 2 * Gb));
    }
}
