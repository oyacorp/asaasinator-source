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
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "asaasinator");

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
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(PluginsDir);
        Directory.CreateDirectory(BrowserProfileDir);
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
