// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Models;
using asaasinator.Services;
using System.Text.Json;
using Xunit;

namespace AppHost.Tests;

public class LinuxSystemAppTests
{
    // EscapeXdotoolArg is platform-independent and testable anywhere.
    [Fact]
    public void EscapeXdotoolArg_handles_backslashes_and_quotes()
    {
        var service = new SystemAppService(null!);
        var type = service.GetType();
        var method = type.GetMethod("EscapeXdotoolArg",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        string escaped = (string)method.Invoke(null, new object[] { "hello\"world\\test" })!;
        Assert.Equal("hello\\\"world\\\\test", escaped);

        string simple = (string)method.Invoke(null, new object[] { "plain text" })!;
        Assert.Equal("plain text", simple);
    }

    [Fact(Skip = "Requires Linux with scrot or imagemagick installed")]
    public void ScreenShot_linux_uses_scrot_or_import()
    {
        Assert.True(OperatingSystem.IsLinux());
        var service = new SystemAppService(null!);
        string error;
        var result = service.Execute("screenshot", "screenshot", System.Text.Json.JsonDocument.Parse("{}").RootElement, out error);
        Assert.True((bool)result!.GetType().GetProperty("ok")!.GetValue(result)!);
        Assert.NotNull(result.GetType().GetProperty("file")!.GetValue(result));
    }

    [Fact(Skip = "Requires Linux with xclip installed")]
    public void ClipboardList_linux_uses_xclip()
    {
        Assert.True(OperatingSystem.IsLinux());
        var service = new SystemAppService(null!);
        string error;
        var result = service.Execute("clipboard", "clipboardlist", System.Text.Json.JsonDocument.Parse("{}").RootElement, out error);
        Assert.NotNull(result);
        var itemsProp = result.GetType().GetProperty("items")!.GetValue(result) as System.Collections.IEnumerable;
        Assert.NotNull(itemsProp);
    }

    [Fact(Skip = "Requires Linux with xdotool installed")]
    public void TypeText_linux_uses_xdotool()
    {
        Assert.True(OperatingSystem.IsLinux());
        var service = new SystemAppService(null!);
        string error;
        var payload = System.Text.Json.JsonDocument.Parse("{\"text\":\"hello linux\"}").RootElement;
        var result = service.Execute("on-screen-keyboard", "typetext", payload, out error);
        Assert.True((bool)result!.GetType().GetProperty("ok")!.GetValue(result)!);
    }
}
