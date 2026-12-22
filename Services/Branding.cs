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

/// <summary>Reads the same branding.json the Android build uses.</summary>
public sealed class Branding
{
    public sealed record Info(string ProductName, string OsName, string Tagline, string Accent);

    public static Info Load()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, "android", "shared", "branding.json");
                if (File.Exists(path)) return Parse(path);
                string copy = Path.Combine(dir.FullName, "assets", "branding.json");
                if (File.Exists(copy)) return Parse(copy);
            }
        }
        return new Info("aSaaSinator", "aSaaSinator AI/OS", "Your apps. Born on demand. One SaaS at a time.", "#1a73e8");
    }

    private static Info Parse(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            return new Info(
                root.GetProperty("productName").GetString() ?? "asaasinator",
                root.GetProperty("osName").GetString() ?? "AIOS",
                root.GetProperty("tagline").GetString() ?? "Your apps. Born on demand. One SaaS at a time.",
                root.GetProperty("accent").GetString() ?? "#1a73e8");
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException)
        {
            return new Info("aSaaSinator", "aSaaSinator AI/OS", "Your apps. Born on demand. One SaaS at a time.", "#1a73e8");
        }
    }
}
