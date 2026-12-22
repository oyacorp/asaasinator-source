using System.Diagnostics;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivilegedSandboxTests
{
    private static string Shell()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "wwwroot", "index.html");
            if (File.Exists(candidate)) return File.ReadAllText(candidate).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("wwwroot/index.html");
    }

    private static string Slice(string text, string start, string end)
    {
        int from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0) return string.Empty;
        from += start.Length;
        int to = text.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? string.Empty : text[from..to];
    }

    private static SandboxSpec Spec(string root) => new(
        "demo-app",
        Path.Combine(root, "app"),
        Path.Combine(root, "queue"),
        new[] { "/run/user/1000/display-auth" });

    [Fact]
    public void Sandbox_arguments_are_minimal_mount_and_isolated()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-demo");
        var args = PrivilegedSandbox.BuildArguments(Spec(root));

        Assert.Contains("--unshare-all", args);
        Assert.Contains("--die-with-parent", args);
        // The host root is never mounted, and the only writable bind is the queue.
        Assert.DoesNotContain("/", args);
        Assert.Equal(1, args.Count(a => a == "--bind"));
        int bindAt = args.ToList().IndexOf("--bind");
        Assert.Equal(Path.Combine(root, "queue"), args[bindAt + 1]);
        // The app's own directory is read-only.
        int appAt = args.ToList().IndexOf(Path.Combine(root, "app"));
        Assert.True(appAt > 0 && args[appAt - 1] == "--ro-bind");
    }

    [Fact]
    public void Invalid_specs_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PrivilegedSandbox.BuildArguments(
            new SandboxSpec("../escape", "/tmp/app", "/tmp/queue", Array.Empty<string>())));
        Assert.Throws<ArgumentException>(() => PrivilegedSandbox.BuildArguments(
            new SandboxSpec("demo", "relative/app", "/tmp/queue", Array.Empty<string>())));
    }

    // (a) Real isolation check. Runs automatically on Linux when bubblewrap is
    // installed (CI installs it; the Debian VM has it); elsewhere it is a no-op.
    [Fact]
    public void Sandbox_cannot_read_host_files_outside_the_allowlist()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(PrivilegedSandbox.BwrapPath)) return;
        string root = Path.Combine(Path.GetTempPath(), "asa-bwrap-" + Guid.NewGuid().ToString("N"));
        string appDir = Path.Combine(root, "app");
        string queueDir = Path.Combine(root, "queue");
        string secretDir = Path.Combine(root, "secret");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(queueDir);
        Directory.CreateDirectory(secretDir);
        string secret = Path.Combine(secretDir, "host-only.txt");
        File.WriteAllText(secret, "top-secret");
        File.WriteAllText(Path.Combine(appDir, "own.txt"), "mine");
        try
        {
            Assert.Equal(string.Empty, Run(Spec(root), "/bin/cat", secret));
            Assert.Equal("mine", Run(Spec(root), "/bin/cat", Path.Combine(appDir, "own.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string Run(SandboxSpec spec, string exe, string argument)
    {
        ProcessStartInfo info = PrivilegedSandbox.CreateStartInfo(spec, exe, new[] { argument });
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(20000);
        return output.Trim();
    }

    [Fact]
    public void Root_helpers_go_through_pkexec_never_the_app_layer()
    {
        if (!OperatingSystem.IsLinux())
        {
            // The root path is Linux-only; nothing else may be used on other platforms.
            Assert.Throws<PlatformNotSupportedException>(() =>
                PrivilegedSandbox.CreateRootHelperStartInfo("/usr/lib/asa-helper"));
            return;
        }
        ProcessStartInfo info = PrivilegedSandbox.CreateRootHelperStartInfo("/usr/lib/asa-helper", new[] { "--apply" });
        Assert.Equal(PrivilegedSandbox.PkexecPath, info.FileName);
        Assert.Equal("/usr/lib/asa-helper", info.ArgumentList[0]);
        Assert.Equal("--apply", info.ArgumentList[1]);
    }

    // (c) No privileged API is reachable from any app process: the app bridge is
    // allowlist-only (the shell's ALLOWED_FOR_APPS), and none of the host-only
    // sandbox operations may appear there. This test fails the build on a
    // regression (dotnet test --warnaserror already fails CI on test failure).
    [Fact]
    public void No_privileged_api_is_allowed_for_apps()
    {
        string html = Shell();
        string allowed = Slice(html, "const ALLOWED_FOR_APPS=[", "];");
        string blocked = Slice(html, "const BLOCKED_FOR_APPS=[", "];");
        Assert.False(string.IsNullOrEmpty(allowed));
        Assert.False(string.IsNullOrEmpty(blocked));
        foreach (string op in PrivilegedSandbox.HostOnlyOperations)
        {
            Assert.DoesNotContain("'" + op + "'", allowed);
            Assert.Contains("'" + op + "'", blocked);
        }
    }

    // (4) No path may widen the allowlist: even an explicit allowlist entry for
    // the host root, a home tree or /etc is dropped, and the app dir cannot be "/".
    [Fact]
    public void Allowlist_cannot_widen_to_the_host()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-widen");
        var spec = new SandboxSpec("demo-app", Path.Combine(root, "app"), Path.Combine(root, "queue"),
            new[] { "/", "/home", "/root", "/etc", "/var", "/run", Path.Combine(root, "fonts") });
        var args = PrivilegedSandbox.BuildArguments(spec);
        Assert.DoesNotContain("/", args);
        Assert.DoesNotContain("/home", args);
        Assert.DoesNotContain("/root", args);
        Assert.DoesNotContain("/etc", args);
        Assert.DoesNotContain("/var", args);
        Assert.DoesNotContain("/run", args);
        Assert.Contains(Path.Combine(root, "fonts"), args);
    }
}
