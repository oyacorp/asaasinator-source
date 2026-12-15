using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class LaunchTargetTests
{
    [Fact]
    public void Default_is_shell_when_nothing_is_set()
    {
        Assert.Equal("shell", LaunchTarget.Resolve(Array.Empty<string>(), null, null, null, false));
        Assert.Equal("shell", LaunchTarget.Resolve(Array.Empty<string>(), null, null, null, true));
    }

    [Fact]
    public void Flag_beats_env_ship_and_user_choice()
    {
        Assert.Equal("devbrowser", LaunchTarget.Resolve(new[] { "--launch=devbrowser" },
            "shell", "shell", "shell", true));
        Assert.Equal("devbrowser", LaunchTarget.Resolve(new[] { "--launch", "devbrowser" },
            "shell", "shell", "shell", true));
        Assert.Equal("shell", LaunchTarget.Resolve(new[] { "--launch=shell" },
            "devbrowser", "devbrowser", "devbrowser", true));
    }

    [Fact]
    public void Env_beats_ship_and_user_choice_but_ship_beats_stored_default()
    {
        Assert.Equal("devbrowser", LaunchTarget.Resolve(Array.Empty<string>(),
            "devbrowser", "shell", "shell", true));
        Assert.Equal("devbrowser", LaunchTarget.Resolve(Array.Empty<string>(),
            null, "devbrowser", "shell", false));
        Assert.Equal("shell", LaunchTarget.Resolve(Array.Empty<string>(),
            null, "devbrowser", "shell", true));
    }

    [Fact]
    public void Assistant_is_a_valid_launch_target()
    {
        Assert.Equal("assistant", LaunchTarget.Normalize("assistant"));
        Assert.Equal("assistant", LaunchTarget.Normalize("ASSISTANT"));
        Assert.Equal("assistant", LaunchTarget.Resolve(new[] { "--launch=assistant" }, null, null, null, false));
        Assert.Equal("assistant", LaunchTarget.Resolve(Array.Empty<string>(), null, "assistant", null, false));
    }

    [Fact]
    public void Unknown_values_are_safe_defaults()
    {
        Assert.Equal("shell", LaunchTarget.Normalize("file:///etc/passwd"));
        Assert.Equal("shell", LaunchTarget.Resolve(new[] { "--launch=bogus" }, null, null, null, false));
        Assert.Equal("shell", LaunchTarget.Resolve(Array.Empty<string>(), "bogus", "bogus", "bogus", false));
    }

    [Fact]
    public void Ship_json_is_read_from_the_binary_directory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "asa-ship-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(LaunchTarget.ReadShipJson(dir));
            File.WriteAllText(Path.Combine(dir, "ship.json"), "{ \"defaultLaunch\": \"devbrowser\" }");
            Assert.Equal("devbrowser", LaunchTarget.ReadShipJson(dir));
            File.WriteAllText(Path.Combine(dir, "ship.json"), "not json");
            Assert.Null(LaunchTarget.ReadShipJson(dir));
            File.WriteAllText(Path.Combine(dir, "ship.json"), "{\"other\":true}");
            Assert.Null(LaunchTarget.ReadShipJson(dir));
            File.WriteAllText(Path.Combine(dir, "ship.json"), "{\"defaultLaunch\":\"shell\",\"appControlsTheme\":\"off\"}");
            Assert.Equal("off", LaunchTarget.ShipSetting(dir, "appControlsTheme"));
            Assert.Equal("shell", LaunchTarget.ReadShipJson(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
