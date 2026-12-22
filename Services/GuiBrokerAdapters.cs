// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace asaasinator.Services;

/// <summary>Creates the real-window adapter for the current platform.</summary>
public static class GuiAdapterFactory
{
    public static IGuiAdapter Create() =>
        OperatingSystem.IsLinux() ? new LinuxGuiAdapter()
        : OperatingSystem.IsWindows() ? new WindowsGuiAdapter()
        : new UnsupportedGuiAdapter();

    /// <summary>True only when the user opted in. The broker is off by default.</summary>
    public static bool EnabledByUser() =>
        string.Equals(Environment.GetEnvironmentVariable("ASAASINATOR_BROKER"), "1", StringComparison.Ordinal);
}

/// <summary>Every operation denied. Used where no real adapter exists.</summary>
public sealed class UnsupportedGuiAdapter : IGuiAdapter
{
    public string Platform => "unsupported";
    public IReadOnlyList<BrokerTarget> ListTargets() => Array.Empty<BrokerTarget>();
    public bool TryGetBounds(BrokerTarget target, out int width, out int height, out string error)
    { width = 0; height = 0; error = "no GUI adapter on this platform"; return false; }
    public bool IsForeground(BrokerTarget target) => false;
    public bool IsProtected(BrokerTarget target) => true;
    public byte[]? CaptureStill(BrokerTarget target, out string error)
    { error = "no GUI adapter on this platform"; return null; }
    public string? AccessibilityTree(BrokerTarget target, out string error)
    { error = "no GUI adapter on this platform"; return null; }
    public bool Click(BrokerTarget target, int x, int y, out string error)
    { error = "no GUI adapter on this platform"; return false; }
    public bool Scroll(BrokerTarget target, int x, int y, int delta, out string error)
    { error = "no GUI adapter on this platform"; return false; }
    public bool Key(BrokerTarget target, string key, out string error)
    { error = "no GUI adapter on this platform"; return false; }
}

/// <summary>
/// Real X11 adapter for the aSaaSinator AI/OS image (openbox + wmctrl/xdotool/scrot,
/// the same tools the shell already uses). Window-relative broker coordinates are
/// converted to screen coordinates here; the broker never sees this mapping.
/// </summary>
public sealed class LinuxGuiAdapter : IGuiAdapter
{
    public string Platform => "linux-x11";

    private static (string Out, int Code) Run(string tool, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = tool,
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
            return (proc.HasExited ? output : string.Empty, proc.ExitCode);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return (string.Empty, -1);
        }
    }

    private static string Id(long handle) => "0x" + handle.ToString("x");

    public IReadOnlyList<BrokerTarget> ListTargets()
    {
        var (output, code) = Run("wmctrl", "-lp");
        if (code != 0) return Array.Empty<BrokerTarget>();
        return LinuxNativeWindowManager.ParseWmctrl(output)
            .Select(w => new BrokerTarget(w.Id, w.ProcessId, ReadComm(w.ProcessId), w.Title))
            .ToList();
    }

    private static string ReadComm(int pid)
    {
        try
        {
            string comm = File.ReadAllText($"/proc/{pid}/comm").Trim();
            return comm.Length > 0 ? comm : "window";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "window";
        }
    }

    /// <summary>Reads "Absolute upper-left X: N / Width: N / Height: N" (testable offline).</summary>
    public static bool ParseXwininfo(string output, out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;
        if (string.IsNullOrEmpty(output)) return false;
        var mx = Regex.Match(output, @"Absolute upper-left X:\s*(-?\d+)");
        var my = Regex.Match(output, @"Absolute upper-left Y:\s*(-?\d+)");
        var mw = Regex.Match(output, @"^\s*Width:\s*(\d+)", RegexOptions.Multiline);
        var mh = Regex.Match(output, @"^\s*Height:\s*(\d+)", RegexOptions.Multiline);
        if (!mx.Success || !my.Success || !mw.Success || !mh.Success) return false;
        x = int.Parse(mx.Groups[1].Value);
        y = int.Parse(my.Groups[1].Value);
        width = int.Parse(mw.Groups[1].Value);
        height = int.Parse(mh.Groups[1].Value);
        return width > 0 && height > 0;
    }

    private static bool TryGeometry(BrokerTarget target, out int x, out int y, out int width, out int height)
    {
        var (output, code) = Run("xwininfo", "-id", Id(target.Handle));
        if (code != 0) { x = y = width = height = 0; return false; }
        return ParseXwininfo(output, out x, out y, out width, out height);
    }

    public bool TryGetBounds(BrokerTarget target, out int width, out int height, out string error)
    {
        if (TryGeometry(target, out _, out _, out width, out height)) { error = ""; return true; }
        error = "could not read window geometry (xwininfo unavailable or window gone)";
        return false;
    }

    public bool IsForeground(BrokerTarget target)
    {
        var (output, code) = Run("xdotool", "getactivewindow");
        return code == 0 && long.TryParse(output.Trim(), out long active) && active == target.Handle;
    }

    /// <summary>Password prompts and the shell itself are never broker targets.</summary>
    public bool IsProtected(BrokerTarget target) =>
        target.ProcessId == Environment.ProcessId ||
        target.Title.Contains("password", StringComparison.OrdinalIgnoreCase);

    public byte[]? CaptureStill(BrokerTarget target, out string error)
    {
        error = "";
        if (!TryGeometry(target, out int x, out int y, out int w, out int h))
        { error = "could not read window geometry for capture"; return null; }
        string file = Path.Combine(Path.GetTempPath(), "asa-broker-" + Guid.NewGuid().ToString("N")[..12] + ".png");
        try
        {
            // Prefer a direct window grab (ImageMagick): it returns real pixels even
            // when the capture runs under a Wayland compositor, where a root-window
            // grab (scrot) comes back black. Fall back to the scrot region grab,
            // which is the path that works on the Openbox/Xorg OS image.
            var (importOut, importCode) = Run("import", "-window", Id(target.Handle), file);
            if (importCode != 0 || !File.Exists(file))
            {
                var (_, code) = Run("scrot", "-a", $"{x},{y},{w},{h}", file);
                if (code != 0 || !File.Exists(file))
                { error = "capture failed (import/scrot unavailable or display denied): " + importOut.Trim(); return null; }
            }
            return File.ReadAllBytes(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "capture read failed: " + ex.Message;
            return null;
        }
        finally
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { /* temp cleanup is best-effort */ }
        }
    }

    public string? AccessibilityTree(BrokerTarget target, out string error)
    {
        // No AT-SPI bridge is wired into the OS image yet. Deny honestly instead of
        // inventing a tree the model could mistake for real controls.
        error = "accessibility tree is not available through the Linux adapter yet";
        return null;
    }

    private bool ScreenPoint(BrokerTarget target, int x, int y, out int sx, out int sy, out string error)
    {
        if (!TryGeometry(target, out int gx, out int gy, out int w, out int h))
        { sx = sy = 0; error = "could not read window geometry"; return false; }
        if (x < 0 || y < 0 || x >= w || y >= h) { sx = sy = 0; error = "point is outside the window"; return false; }
        sx = gx + x; sy = gy + y; error = "";
        return true;
    }

    public bool Click(BrokerTarget target, int x, int y, out string error)
    {
        if (!ScreenPoint(target, x, y, out int sx, out int sy, out error)) return false;
        return Run("xdotool", "mousemove", sx.ToString(), sy.ToString(), "click", "1").Code == 0;
    }

    public bool Scroll(BrokerTarget target, int x, int y, int delta, out string error)
    {
        if (!ScreenPoint(target, x, y, out int sx, out int sy, out error)) return false;
        string button = delta >= 0 ? "5" : "4";
        for (int i = 0; i < Math.Abs(delta); i++)
        {
            if (Run("xdotool", "mousemove", sx.ToString(), sy.ToString(), "click", button).Code != 0)
            { error = "xdotool scroll failed"; return false; }
        }
        error = "";
        return true;
    }

    /// <summary>Broker-approved keys mapped to xdotool names (testable offline).</summary>
    public static bool TryMapKey(string key, out string xdotoolKey)
    {
        xdotoolKey = key switch
        {
            "Tab" => "Tab",
            "Escape" => "Escape",
            "ArrowUp" => "Up",
            "ArrowDown" => "Down",
            "ArrowLeft" => "Left",
            "ArrowRight" => "Right",
            "Enter" => "Return",
            "Backspace" => "BackSpace",
            _ => ""
        };
        return xdotoolKey.Length > 0;
    }

    public bool Key(BrokerTarget target, string key, out string error)
    {
        if (!TryMapKey(key, out string mapped)) { error = "key is not in the approved set"; return false; }
        if (Run("xdotool", "key", "--clearmodifiers", mapped).Code == 0) { error = ""; return true; }
        error = "xdotool key failed";
        return false;
    }
}

/// <summary>
/// Real Win32 adapter: listing, bounds, focus and input are real. Still capture and
/// the accessibility tree are denied honestly (no encoder/AT bridge wired yet),
/// matching the shell screenshot path which reports the same on Windows.
/// </summary>
public sealed class WindowsGuiAdapter : IGuiAdapter
{
    private readonly WindowsNativeWindowManager _native = new();

    public string Platform => "windows";

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public IReadOnlyList<BrokerTarget> ListTargets() =>
        _native.List().Select(w => new BrokerTarget(w.Id, w.ProcessId, w.ProcessName, w.Title)).ToList();

    public bool TryGetBounds(BrokerTarget target, out int width, out int height, out string error)
    {
        width = 0; height = 0; error = "";
        if (GetWindowRect(new IntPtr(target.Handle), out var r))
        {
            width = r.Right - r.Left; height = r.Bottom - r.Top; error = "";
            return width > 0 && height > 0;
        }
        error = "could not read window geometry";
        return false;
    }

    public bool IsForeground(BrokerTarget target) =>
        GetForegroundWindow() == new IntPtr(target.Handle);

    public bool IsProtected(BrokerTarget target) =>
        target.ProcessId == Environment.ProcessId ||
        target.Title.Contains("password", StringComparison.OrdinalIgnoreCase);

    public byte[]? CaptureStill(BrokerTarget target, out string error)
    {
        error = "still capture is not implemented on the Windows adapter yet";
        return null;
    }

    public string? AccessibilityTree(BrokerTarget target, out string error)
    {
        error = "accessibility tree is not available through the Windows adapter yet";
        return null;
    }

    public bool Click(BrokerTarget target, int x, int y, out string error)
    {
        if (!TryGetBounds(target, out int w, out int h, out error)) return false;
        if (x < 0 || y < 0 || x >= w || y >= h) { error = "point is outside the window"; return false; }
        var hwnd = new IntPtr(target.Handle);
        SetForegroundWindow(hwnd);
        if (!GetWindowRect(hwnd, out var r)) { error = "could not read window geometry"; return false; }
        SetCursorPos(r.Left + x, r.Top + y);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        error = "";
        return true;
    }

    public bool Scroll(BrokerTarget target, int x, int y, int delta, out string error)
    {
        if (!TryGetBounds(target, out int w, out int h, out error)) return false;
        if (x < 0 || y < 0 || x >= w || y >= h) { error = "point is outside the window"; return false; }
        var hwnd = new IntPtr(target.Handle);
        SetForegroundWindow(hwnd);
        if (!GetWindowRect(hwnd, out var r)) { error = "could not read window geometry"; return false; }
        SetCursorPos(r.Left + x, r.Top + y);
        mouse_event(MOUSEEVENTF_WHEEL, 0, 0, (uint)(delta * 120), UIntPtr.Zero);
        error = "";
        return true;
    }

    /// <summary>Broker-approved keys mapped to virtual keys (testable offline).</summary>
    public static bool TryMapKey(string key, out byte vk)
    {
        vk = key switch
        {
            "Tab" => 0x09,
            "Escape" => 0x1B,
            "ArrowUp" => 0x26,
            "ArrowDown" => 0x28,
            "ArrowLeft" => 0x25,
            "ArrowRight" => 0x27,
            "Enter" => 0x0D,
            "Backspace" => 0x08,
            _ => (byte)0
        };
        return vk != 0;
    }

    public bool Key(BrokerTarget target, string key, out string error)
    {
        if (!TryMapKey(key, out byte vk)) { error = "key is not in the approved set"; return false; }
        SetForegroundWindow(new IntPtr(target.Handle));
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        error = "";
        return true;
    }
}
