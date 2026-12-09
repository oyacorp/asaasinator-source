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

using System.Text;

namespace asaasinator.Services;

/// <summary>Composes a user request onto the existing strict manifest prompt contract.</summary>
public static class WizardService
{
    public static string ComposePrompt(string what, string source, string display)
    {
        var prompt = new StringBuilder();
        prompt.Append("Build a self-contained micro-app. Goal: ").Append(Trim(what, 300)).Append(". ");
        prompt.Append("Data source: ").Append(Trim(source, 500)).Append(". ");
        prompt.Append("Display style: ").Append(Trim(display, 100)).Append(". ");
        prompt.Append("Use a single #app-root element, scope CSS to it, and define renderData(data, ctx) ");
        prompt.Append("or mount(ctx). Never call fetch() directly; declare the data source in the manifest.");
        return prompt.ToString();
    }

    public static (bool Ok, string Error) Validate(string what, string source, string display, bool consent)
    {
        if (string.IsNullOrWhiteSpace(what)) return (false, "Describe what data you want.");
        if (string.IsNullOrWhiteSpace(source)) return (false, "Choose where the data comes from.");
        if (string.IsNullOrWhiteSpace(display)) return (false, "Choose how to display it.");
        if (!consent) return (false, "Confirm the host/data access before generating.");
        return (true, string.Empty);
    }

    public static string HostOf(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
            return "no network";

        // JSON_MULTI stores an array of URLs in the url field.
        if (source.TrimStart().StartsWith('['))
        {
            try
            {
                var urls = System.Text.Json.JsonSerializer.Deserialize<string[]>(source) ?? Array.Empty<string>();
                var hosts = urls.Select(HostOf).Where(h => h != "no network" && h != "unknown host").Distinct().ToArray();
                return hosts.Length > 0 ? string.Join(", ", hosts) : "unknown host";
            }
            catch { return "unknown host"; }
        }

        try { return new Uri(source).Host; } catch { return "unknown host"; }
    }

    private static string Trim(string value, int max) =>
        string.IsNullOrWhiteSpace(value) ? "(unspecified)" : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max] + "…";
}
