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

namespace asaasinator.Services;

/// <summary>All writable locations used by the shell. Nothing here is inside the install folder.</summary>
public static class AppPaths
{
    /// <summary>
    /// Writable data root. Resolved defensively: in some sessions
    /// LocalApplicationData is empty (or points at the executable's folder), which
    /// used to make the app try to create a directory named after its own binary.
    /// </summary>
    public static string DataDir { get; } = ResolveDataDir();

    private static string ResolveDataDir()
    {
        var candidates = new List<string>();
        string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? string.Empty;
        if (xdg.Length > 0) candidates.Add(xdg);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) candidates.Add(local);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home)) candidates.Add(Path.Combine(home, ".local", "share"));
        candidates.Add(Path.Combine(Path.GetTempPath(), "asaasinator-data"));

        string exeDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        string? exePath = Environment.ProcessPath;
        foreach (string candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            string full;
            try { full = Path.GetFullPath(Path.Combine(candidate, "asaasinator")); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), exeDir, StringComparison.Ordinal)) continue;
            if (exePath is not null && string.Equals(full, Path.GetFullPath(exePath), StringComparison.Ordinal)) continue;
            if (File.Exists(full)) continue; // never collide with the shipped binary
            Console.Error.WriteLine($"[paths] data dir: {full}");
            return full;
        }
        string fallback = Path.Combine(Path.GetTempPath(), "asaasinator-data");
        Console.Error.WriteLine($"[paths] data dir (fallback): {fallback}");
        return fallback;
    }

    public static string SQLitePath => Path.Combine(DataDir, "asa-store.sqlite");
    public static string DuckDbPath => Path.Combine(DataDir, "asa-analytics.duckdb");
    public static string PluginsDir => Path.Combine(AppContext.BaseDirectory, "plugins");
    public static string ConfigDir => Path.Combine(AppContext.BaseDirectory, "config");

    /// <summary>
    /// Private browser profile owned by asaasinator. Logins survive launches so a normal
    /// user does not have to sign in again; it is cleared from the Advanced menu.
    /// </summary>
    public static string BrowserProfileDir => Path.Combine(DataDir, "browser-profile");

    public static void EnsureDirectories()
    {
        // Startup must reach its first window even on a damaged profile: a failed
        // directory is logged and the storage layer falls back (see Program).
        foreach (string dir in new[] { DataDir, PluginsDir, BrowserProfileDir })
        {
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { Console.Error.WriteLine($"[paths] could not create {dir}: {ex.Message}"); }
        }
    }

    public static void PurgeBrowserProfile()
    {
        try
        {
            if (Directory.Exists(BrowserProfileDir))
                Directory.Delete(BrowserProfileDir, recursive: true);
            Directory.CreateDirectory(BrowserProfileDir);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[browser] Could not clear saved logins: {ex.Message}");
        }
    }
}
