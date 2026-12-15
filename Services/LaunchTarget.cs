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

using System.Text.Json;

namespace asaasinator.Services;

/// <summary>
/// Resolves the first launch target. Precedence is command-line flag,
/// environment variable, an explicit user choice, a shipped ship.json and
/// finally the stored setting / safe default. Nothing here is persisted: the
/// shell's own saved mode always wins once the user has switched modes.
/// </summary>
public static class LaunchTarget
{
    public const string Shell = "shell";
    public const string DevBrowser = "devbrowser";
    /// <summary>Compact always-on-top assistant window over the normal desktop.</summary>
    public const string Assistant = "assistant";
    private const string FlagPrefix = "--launch=";

    public static string Normalize(string? value) =>
        string.Equals(value, DevBrowser, StringComparison.OrdinalIgnoreCase) ? DevBrowser
        : string.Equals(value, Assistant, StringComparison.OrdinalIgnoreCase) ? Assistant
        : Shell;

    public static string? FlagValue(IEnumerable<string> args)
    {
        var list = args as IList<string> ?? args.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            string arg = list[i] ?? string.Empty;
            if (arg.StartsWith(FlagPrefix, StringComparison.OrdinalIgnoreCase))
                return arg[FlagPrefix.Length..];
            if (arg.Equals("--launch", StringComparison.OrdinalIgnoreCase) && i + 1 < list.Count)
                return list[i + 1];
        }
        return null;
    }

    public static string Resolve(IEnumerable<string> args, string? environment, string? shipped,
        string? stored, bool userChosen)
    {
        string? flag = FlagValue(args);
        if (!string.IsNullOrWhiteSpace(flag)) return Normalize(flag);
        if (!string.IsNullOrWhiteSpace(environment)) return Normalize(environment);
        if (userChosen) return Normalize(stored);
        if (!string.IsNullOrWhiteSpace(shipped)) return Normalize(shipped);
        return Normalize(stored);
    }

    /// <summary>Reads one string setting from ship.json next to the running binary.</summary>
    public static string? ShipSetting(string directory, string key)
    {
        try
        {
            string path = Path.Combine(directory, "ship.json");
            if (!File.Exists(path)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty(key, out var node) ||
                node.ValueKind != JsonValueKind.String) return null;
            return node.GetString();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads ship.json next to the running binary, if present and valid.</summary>
    public static string? ReadShipJson(string directory)
    {
        try
        {
            string path = Path.Combine(directory, "ship.json");
            if (!File.Exists(path)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("defaultLaunch", out var node) ||
                node.ValueKind != JsonValueKind.String) return null;
            return node.GetString();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
