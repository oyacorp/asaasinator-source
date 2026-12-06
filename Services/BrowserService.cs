// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using Photino.NET;

namespace asaasinator.Services;

/// <summary>
/// Ephemeral WebView browser. It is a child native window docked under the shell's
/// browser tab, with a brand-new profile directory per run that is deleted on exit.
/// Logins and JavaScript work normally during the session; nothing is kept.
/// </summary>
public sealed class BrowserService
{
    /// <summary>Controlled by the opt-in dev filesystem setting in Program.cs.</summary>
    public static bool AllowFile { get; set; }

    private readonly PhotinoWindow _main;
    private PhotinoWindow? _window;
    private readonly List<string> _history = new();
    private int _index = -1;
    // H4: IPC messages are dispatched concurrently; the history list is not thread-safe.
    private readonly object _gate = new();

    public BrowserService(PhotinoWindow main) => _main = main;

    public string CurrentUrl => _index >= 0 && _index < _history.Count ? _history[_index] : string.Empty;
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index >= 0 && _index < _history.Count - 1;

    private PhotinoWindow EnsureWindow()
    {
        if (_window is not null) return _window;

        string initParameters = OperatingSystem.IsWindows()
            ? $"--user-data-dir=\"{AppPaths.BrowserProfileDir}\" --no-first-run --disable-features=Translate,MediaRouter"
            : string.Empty;

        _window = new PhotinoWindow(_main)
            .SetTitle("EPHEMERAL BROWSER — SESSION ONLY · WIPED ON EXIT")
            .SetUseOsDefaultSize(false)
            .SetSize(1000, 700)
            .SetResizable(true)
            .SetDevToolsEnabled(true)
            .SetBrowserControlInitParameters(initParameters);

        _window.LoadRawString("""
            <!doctype html><html><head><meta charset="utf-8"><style>
            body{font-family:system-ui;background:#08020f;color:#fdf4ff;display:grid;place-items:center;height:100vh;margin:0}
            .b{border:1px dashed #ff2bd6;padding:24px;border-radius:8px;text-align:center}
            </style></head><body><div class="b"><h2>EPHEMERAL BROWSER</h2>
            <p>Everything here dies when asaasinator exits.</p></div></body></html>
            """);
        return _window;
    }

    public void Show(int x, int y, int width, int height)
    {
        _main.Invoke(() =>
        {
            var window = EnsureWindow();
            window.SetLeft(x).SetTop(y);
            window.SetSize(Math.Max(320, width), Math.Max(240, height));
            window.Minimized = false;
            window.Topmost = true;
        });
    }

    public void Hide()
    {
        if (_window is null) return;
        try { _main.Invoke(() => { _window.Minimized = true; _window.Topmost = false; }); }
        catch (Exception ex) { Console.Error.WriteLine($"[browser] hide failed: {ex.Message}"); }
    }

    public string Navigate(string? input)
    {
        string url = NormalizeUrl(input, AllowFile);
        if (url.Length == 0) return CurrentUrl;

        lock (_gate)
        {
            if (_index < _history.Count - 1) _history.RemoveRange(_index + 1, _history.Count - _index - 1);
            _history.Add(url);
            _index = _history.Count - 1;
        }
        ApplyNavigation(url);
        return url;
    }

    public string Back()
    {
        string url;
        lock (_gate)
        {
            if (_index <= 0) return CurrentUrl;
            _index--;
            url = _history[_index];
        }
        ApplyNavigation(url);
        return url;
    }

    public string Forward()
    {
        string url;
        lock (_gate)
        {
            if (_index >= _history.Count - 1) return CurrentUrl;
            _index++;
            url = _history[_index];
        }
        ApplyNavigation(url);
        return url;
    }

    public void Reload()
    {
        if (!string.IsNullOrEmpty(CurrentUrl)) ApplyNavigation(CurrentUrl);
    }

    public void Close()
    {
        try { _window?.Close(); }
        catch { /* ignore */ }
        _window = null;
    }

    /// <summary>Advanced action: forget all remembered logins and start with a fresh profile.</summary>
    public void ClearSession()
    {
        Close();
        AppPaths.PurgeBrowserProfile();
        _history.Clear();
        _index = -1;
    }

    private void ApplyNavigation(string url)
    {
        if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && !AllowFile) return;
        try { _main.Invoke(() => EnsureWindow().Load(url)); }
        catch (Exception ex) { Console.Error.WriteLine($"[browser] navigation failed: {ex.Message}"); }
    }

    internal static string NormalizeUrl(string? input, bool allowFile = false)
    {
        string value = (input ?? string.Empty).Trim();
        if (value.Length == 0) return string.Empty;
        if (allowFile && value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(value, UriKind.Absolute, out var fileUri) ? fileUri.ToString() : string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (!Uri.TryCreate("https://" + value, UriKind.Absolute, out uri)) return string.Empty;
        }
        return uri.Scheme is "http" or "https" ? uri.ToString() : string.Empty;
    }
}
