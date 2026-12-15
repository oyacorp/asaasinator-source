// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace asaasinator.Services;

public sealed record NativeWindow(long Id, string Title, int ProcessId, string ProcessName);

/// <summary>
/// Lists and controls the host's native windows so the floating assistant can
/// manage them without replacing the OS taskbar. Shell-only: the sandbox
/// allowlist never exposes these IPC types to generated apps.
/// </summary>
public interface INativeWindowManager
{
    List<NativeWindow> List();
    bool Focus(long id);
    bool Minimize(long id);
    bool Close(long id);
}

public static class NativeWindowManager
{
    public static INativeWindowManager? Create() =>
        OperatingSystem.IsWindows() ? new WindowsNativeWindowManager()
        : OperatingSystem.IsLinux() ? new LinuxNativeWindowManager()
        : null;
}

/// <summary>Win32 implementation (EnumWindows + window messages).</summary>
public sealed class WindowsNativeWindowManager : INativeWindowManager
{
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const int SW_RESTORE = 9;
    private const int SW_MINIMIZE = 6;
    private const uint WM_CLOSE = 0x0010;

    public List<NativeWindow> List()
    {
        var result = new List<NativeWindow>();
        int self = Environment.ProcessId;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || GetWindowTextLength(hWnd) == 0) return true;
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == self) return true;
            var title = new System.Text.StringBuilder(512);
            GetWindowText(hWnd, title, title.Capacity);
            string name = title.ToString();
            if (string.IsNullOrWhiteSpace(name)) return true;
            string processName = string.Empty;
            try { processName = Process.GetProcessById((int)pid).ProcessName; } catch { /* exited */ }
            result.Add(new NativeWindow(hWnd.ToInt64(), name, (int)pid, processName));
            return true;
        }, IntPtr.Zero);
        return result.OrderBy(w => w.ProcessName).ThenBy(w => w.Title).ToList();
    }

    public bool Focus(long id)
    {
        var h = new IntPtr(id);
        ShowWindow(h, SW_RESTORE);
        return SetForegroundWindow(h);
    }

    public bool Minimize(long id) => ShowWindow(new IntPtr(id), SW_MINIMIZE);

    public bool Close(long id) => PostMessage(new IntPtr(id), WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
}

/// <summary>
/// X11 implementation through wmctrl (EWMH), which the aSaaSinator AI/OS image
/// already installs. Wayland compositors without wmctrl simply list nothing.
/// </summary>
public sealed class LinuxNativeWindowManager : INativeWindowManager
{
    private static (string Out, int Code) Run(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "wmctrl",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc is null) return (string.Empty, -1);
            string output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);
            return (output, proc.ExitCode);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (string.Empty, -1);
        }
    }

    public List<NativeWindow> List()
    {
        var (output, code) = Run("-lp");
        return code == 0 ? ParseWmctrl(output) : new List<NativeWindow>();
    }

    /// <summary>Parses "0x03c00007  0 1234  host Title text" lines (testable offline).</summary>
    public static List<NativeWindow> ParseWmctrl(string output)
    {
        var result = new List<NativeWindow>();
        int self = Environment.ProcessId;
        foreach (string line in (output ?? string.Empty).Split('\n'))
        {
            string trimmed = line.TrimEnd('\r');
            if (trimmed.Length == 0) continue;
            string[] parts = trimmed.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[2], out int pid) || pid == self) continue;
            if (!long.TryParse(parts[0].Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out long id)) continue;
            result.Add(new NativeWindow(id, parts[4], pid, string.Empty));
        }
        return result;
    }

    private static string Id(long id) => "0x" + id.ToString("x");

    /// <summary>
    /// Reads the first _NET_WM_ICON frame (ARGB) with xprop. The shell turns the
    /// pixels into an image; no image codec is needed here.
    /// </summary>
    public (int Width, int Height, uint[] Pixels)? TryReadIcon(long id)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "xprop",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-id");
            psi.ArgumentList.Add(Id(id));
            psi.ArgumentList.Add("_NET_WM_ICON");
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            string output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);
            int eq = output.IndexOf('=');
            if (eq < 0) return null;
            var numbers = System.Text.RegularExpressions.Regex.Matches(output[(eq + 1)..], @"\d+")
                .Select(m => ulong.Parse(m.Value)).ToList();
            if (numbers.Count < 3) return null;
            int w = (int)numbers[0], h = (int)numbers[1];
            if (w <= 0 || h <= 0 || w > 64 || h > 64 || numbers.Count < 2 + w * h) return null;
            var pixels = new uint[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (uint)numbers[2 + i];
            return (w, h, pixels);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or FormatException or OverflowException)
        {
            return null;
        }
    }

    public bool Focus(long id) => Run("-ia", Id(id)).Code == 0;
    public bool Minimize(long id) => Run("-ir", Id(id), "-b", "add,hidden").Code == 0;
    public bool Close(long id) => Run("-ic", Id(id)).Code == 0;
}
