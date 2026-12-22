// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;
using System.Text.RegularExpressions;

namespace asaasinator.Services;

/// <summary>
/// What a sandboxed app may see: its own directory (read-only), the queue
/// directory (its only writable mount) and an explicit read-only allowlist.
/// </summary>
public sealed record SandboxSpec(
    string AppId,
    string AppDirectory,
    string QueueDirectory,
    IReadOnlyList<string> ExtraReadOnlyPaths);

/// <summary>
/// The fixed list of allowlist entries a manifest may request by name. Paths are
/// resolved here, on the shell side; a manifest can never name a path itself.
/// </summary>
public static class PrivilegedAllowlist
{
    public const int MaxEntries = 8;

    private static readonly string[] Names = { "display", "fonts", "locale" };

    public static IReadOnlyList<string> Approved => Names;

    public static bool IsApproved(string? name) =>
        name is not null && Names.Contains(name, StringComparer.Ordinal);

    public static string Describe() => string.Join(", ", Names);

    /// <summary>Maps approved names to the concrete read-only paths for this launch.</summary>
    public static IReadOnlyList<string> Resolve(IEnumerable<string>? names, string xauth)
    {
        var paths = new List<string>();
        foreach (string name in (names ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal))
        {
            switch (name)
            {
                case "display":
                    paths.Add("/tmp/.X11-unix");
                    if (File.Exists(xauth)) paths.Add(xauth);
                    break;
                case "fonts":
                    paths.Add("/etc/fonts");
                    break;
                case "locale":
                    paths.Add("/usr/share/locale");
                    break;
                default:
                    throw new ArgumentException($"Unapproved privilege allowlist entry '{name}'. Approved: {Describe()}.");
            }
        }
        return paths;
    }
}

/// <summary>
/// Tier 2 launch path: privileged work runs as a SEPARATE process walled off by
/// bwrap, never inside the shell process and never embedded in the shell window.
/// See DECISIONS.md ("App privilege: shell-level only").
/// </summary>
public static class PrivilegedSandbox
{
    public const string BwrapPath = "/usr/bin/bwrap";
    public const string PkexecPath = "/usr/bin/pkexec";

    /// <summary>Operations that belong to the shell only; apps can never request them.</summary>
    public static readonly string[] HostOnlyOperations =
    {
        "sandboxLaunch", "sandboxSpawn", "sandboxStop", "sandboxQueueDrain", "rootHelper"
    };

    private static readonly Regex AppIdPattern =
        new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);

    public static bool IsAvailable => OperatingSystem.IsLinux() && File.Exists(BwrapPath);

    /// <summary>
    /// Minimal-mount bwrap arguments. The host filesystem is invisible except
    /// for the runtime libraries, the app's own directory and the allowlist;
    /// the queue directory is the only writable mount.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(SandboxSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!AppIdPattern.IsMatch(spec.AppId ?? string.Empty))
            throw new ArgumentException("Invalid app id.", nameof(spec));
        foreach (string path in new[] { spec.AppDirectory, spec.QueueDirectory })
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new ArgumentException("Sandbox paths must be absolute.", nameof(spec));

        var args = new List<string>
        {
            // Nothing is shared with the shell: mount, pid, net, ipc, uts, user, cgroup.
            "--unshare-all",
            "--die-with-parent",
            "--new-session",
            "--proc", "/proc",
            "--dev", "/dev",
            "--tmpfs", "/tmp",
            // Runtime libraries only, read-only (Debian is merged-/usr).
            "--ro-bind", "/usr", "/usr",
            "--symlink", "usr/bin", "/bin",
            "--symlink", "usr/sbin", "/sbin",
            "--symlink", "usr/lib", "/lib",
            "--symlink", "usr/lib64", "/lib64",
            "--ro-bind-try", "/etc/ld.so.cache", "/etc/ld.so.cache",
            "--ro-bind-try", "/etc/fonts", "/etc/fonts",
            // The app's own directory: visible, but read-only (code cannot rewrite itself).
            "--ro-bind", spec.AppDirectory, spec.AppDirectory,
            // The queue: the ONLY writable mount, and the only way out.
            "--bind", spec.QueueDirectory, spec.QueueDirectory
        };
        foreach (string extra in spec.ExtraReadOnlyPaths ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(extra) || !Path.IsPathFullyQualified(extra)) continue;
            // Never widen the sandbox to the whole host or a user's home tree.
            if (extra is "/" or "/home" or "/root" or "/etc" or "/var" or "/run") continue;
            args.Add("--ro-bind-try");
            args.Add(extra);
            args.Add(extra);
        }
        args.Add("--chdir");
        args.Add(spec.AppDirectory);
        args.Add("--");
        return args;
    }

    /// <summary>The bwrap process that hosts one sandboxed app (its own window/process).</summary>
    public static ProcessStartInfo CreateStartInfo(SandboxSpec spec, string executable,
        IEnumerable<string>? appArguments = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        if (!Path.IsPathFullyQualified(executable))
            throw new ArgumentException("The sandboxed executable must be an absolute path.", nameof(executable));
        var info = new ProcessStartInfo(BwrapPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in BuildArguments(spec)) info.ArgumentList.Add(argument);
        info.ArgumentList.Add(executable);
        foreach (string argument in appArguments ?? Array.Empty<string>()) info.ArgumentList.Add(argument);
        info.Environment.Clear();
        info.Environment["HOME"] = "/tmp";
        info.Environment["PATH"] = "/usr/bin:/bin";
        info.Environment["XDG_RUNTIME_DIR"] = "/tmp";
        foreach (var (key, value) in environment ?? new Dictionary<string, string>())
            info.Environment[key] = value;
        return info;
    }

    /// <summary>
    /// Tier 3: a root helper is authenticated by the OS through pkexec and
    /// launched by the shell. Root is never granted through the app layer.
    /// </summary>
    public static ProcessStartInfo CreateRootHelperStartInfo(string executable, IEnumerable<string>? arguments = null)
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("pkexec root helpers exist only on Linux.");
        if (!Path.IsPathFullyQualified(executable))
            throw new ArgumentException("The helper must be an absolute path.", nameof(executable));
        var info = new ProcessStartInfo(PkexecPath) { UseShellExecute = false };
        info.ArgumentList.Add(executable);
        foreach (string argument in arguments ?? Array.Empty<string>()) info.ArgumentList.Add(argument);
        return info;
    }
}
