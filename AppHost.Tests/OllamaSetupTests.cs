using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class OllamaSetupTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static HardwareProfile Hw(double ramGb, int cores = 8, long vram = 0, string gpu = "") =>
        new(cores, (long)(ramGb * Gb), gpu, vram);

    [Theory]
    [InlineData(2, "qwen2.5-coder:1.5b")]
    [InlineData(4, "qwen2.5-coder:3b")]
    [InlineData(8, "qwen2.5-coder:7b")]
    [InlineData(32, "qwen2.5-coder:14b")]
    public void Recommendation_follows_detected_capacity(double ramGb, string expected)
    {
        var recommendation = OllamaSetup.Recommend(Hw(ramGb));
        Assert.Equal(expected, recommendation.Recommended.Tag);
        // Smaller and larger alternatives are offered with their sizes.
        Assert.Contains(recommendation.Alternatives, a => a.Tag == "qwen2.5-coder:0.5b");
        Assert.All(recommendation.Alternatives, a => Assert.True(a.ApproxBytes > 0));
        Assert.Contains("Theoretical estimate", recommendation.Disclaimer);
        Assert.Contains("RAM", recommendation.Reason);
    }

    [Fact]
    public void Vram_can_raise_the_recommendation()
    {
        var recommendation = OllamaSetup.Recommend(Hw(8, vram: 16 * Gb, gpu: "Test GPU"));
        Assert.Equal("qwen2.5-coder:14b", recommendation.Recommended.Tag);
        Assert.Contains("Test GPU", recommendation.Reason);
        Assert.Contains("VRAM", recommendation.Reason);
    }

    [Fact]
    public void Install_plan_matches_the_current_os()
    {
        var plan = OllamaSetup.InstallPlan();
        string expected = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
        Assert.Equal(expected, plan.Os);
        Assert.StartsWith("https://ollama.com/", plan.Url);
        Assert.False(string.IsNullOrWhiteSpace(plan.Command));
        Assert.NotEmpty(plan.Steps);
    }

    [Fact]
    public void Hardware_detection_reports_real_machine_values()
    {
        var hardware = OllamaSetup.DetectHardware();
        Assert.True(hardware.ProcessorCount >= 1);
        Assert.True(hardware.MemoryBytes > 0);
        Assert.True(hardware.MemoryGb > 0);
    }

    [Fact]
    public void The_shell_selects_the_local_model_when_no_model_is_saved()
    {
        string? path = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) { path = candidate; break; }
        }
        Assert.NotNull(path);
        Assert.Contains("els.model.value='ollama-local'", File.ReadAllText(path!));
    }
}
