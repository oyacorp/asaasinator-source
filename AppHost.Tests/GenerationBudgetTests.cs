using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class GenerationBudgetTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Fact]
    public void Weak_hardware_gets_the_largest_default()
    {
        Assert.Equal(900, GenerationBudget.HardwareDefaultSeconds(2, 2 * Gb));
        // Few cores stay slow even with plenty of RAM.
        Assert.Equal(900, GenerationBudget.HardwareDefaultSeconds(2, 16 * Gb));
    }

    [Fact]
    public void Mid_hardware_gets_the_middle_default()
    {
        Assert.Equal(450, GenerationBudget.HardwareDefaultSeconds(4, 8 * Gb));
    }

    [Fact]
    public void Fast_hardware_keeps_a_tight_default()
    {
        Assert.Equal(240, GenerationBudget.HardwareDefaultSeconds(16, 32 * Gb));
    }

    [Fact]
    public void Measured_build_duration_raises_the_default()
    {
        // 400 s measured -> 600 s headroom on a mid machine.
        Assert.Equal(600, GenerationBudget.EffectiveSeconds(0, 4, 8 * Gb, new long[] { 400_000 }));
        // The weak machine is already at its floor for a short build.
        Assert.Equal(900, GenerationBudget.EffectiveSeconds(0, 2, 2 * Gb, new long[] { 60_000 }));
    }

    [Fact]
    public void Manual_override_wins_over_the_default()
    {
        Assert.Equal(120, GenerationBudget.EffectiveSeconds(120, 2, 2 * Gb, new long[] { 400_000 }));
        Assert.Equal(1800, GenerationBudget.EffectiveSeconds(1800, 16, 32 * Gb));
    }

    [Fact]
    public void Overrides_are_clamped()
    {
        Assert.Equal(GenerationBudget.MinSeconds, GenerationBudget.EffectiveSeconds(1, 4, 8 * Gb));
        Assert.Equal(GenerationBudget.MaxSeconds, GenerationBudget.EffectiveSeconds(99999, 4, 8 * Gb));
    }

    [Fact]
    public void Recent_durations_round_trip_and_stay_bounded()
    {
        string csv = string.Empty;
        for (int i = 1; i <= 12; i++) csv = GenerationBudget.AppendDuration(csv, i * 1000);
        var list = GenerationBudget.ParseDurations(csv);
        Assert.Equal(10, list.Count);
        Assert.Equal(3000, list[0]);
        Assert.Equal(12000, list[^1]);
        Assert.Empty(GenerationBudget.ParseDurations("garbage,,"));
    }
}
