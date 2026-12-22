// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System;
using System.Runtime.InteropServices;

namespace asaasinator.Services;

/// <summary>
/// Turns the native WebKit/Photino load failure into an actionable message instead
/// of an unhandled exception and core dump on a fresh Linux machine.
/// </summary>
public static class NativeDependencyHint
{
    public const string Message =
        "aSaaSinator needs WebKit2GTK 4.1. Install with:\n" +
        "  sudo apt install libwebkit2gtk-4.1-0 libgtk-3-0t64 libnotify4   (Debian 13; older releases use libgtk-3-0)\n" +
        "  sudo dnf install webkit2gtk4.1          (Fedora)\n" +
        "  sudo pacman -S webkit2gtk-4.1           (Arch)\n" +
        "See install.sh for the full dependency list.";

    public const string WindowsMessage =
        "aSaaSinator needs the Microsoft Edge WebView2 runtime.\n" +
        "Install it from https://developer.microsoft.com/microsoft-edge/webview2/ " +
        "(or run the Evergreen installer) and launch aSaaSinator again.";

    public static bool IsWebView2Error(Exception? error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            string text = (current.Message ?? string.Empty) + " " + current.GetType().FullName;
            if (text.Contains("WebView2", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("CoreWebView2", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>True when the exception chain points at a missing WebKit/Photino native library.</summary>
    public static bool IsWebKitError(Exception? error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            string text = (current.Message ?? string.Empty) + " " + current.GetType().FullName;
            if (text.Contains("webkit", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Photino.Native", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    private const uint MB_OK = 0x00000000;
    private const uint MB_ICONERROR = 0x00000010;

    /// <summary>Shows a Windows message box with the WebView2 download link.</summary>
    public static void ShowWindowsError()
    {
        if (OperatingSystem.IsWindows())
        {
            MessageBoxW(IntPtr.Zero, WindowsMessage, "aSaaSinator - missing dependency", MB_OK | MB_ICONERROR);
        }
    }
}
