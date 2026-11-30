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

using System.Text.Json.Serialization;

namespace asaasinator.Models;

/// <summary>
/// The CSS custom properties a theme controls. Values are validated in
/// <see cref="asaasinator.Services.ThemeService"/> before they ever reach the DOM.
/// </summary>
public sealed class ThemeTokens
{
    [JsonPropertyName("bg")] public string Bg { get; set; } = "#0a0e16";
    [JsonPropertyName("bgGrad")] public string BgGrad { get; set; } = "none";
    [JsonPropertyName("panel")] public string Panel { get; set; } = "#111827";
    [JsonPropertyName("panel2")] public string Panel2 { get; set; } = "#151d2c";
    [JsonPropertyName("border")] public string Border { get; set; } = "#26324a";
    [JsonPropertyName("text")] public string Text { get; set; } = "#e8eefb";
    [JsonPropertyName("muted")] public string Muted { get; set; } = "#8b9ab3";
    [JsonPropertyName("accent")] public string Accent { get; set; } = "#5b8cff";
    [JsonPropertyName("accent2")] public string Accent2 { get; set; } = "#22d3ee";
    [JsonPropertyName("ok")] public string Ok { get; set; } = "#34d399";
    [JsonPropertyName("warn")] public string Warn { get; set; } = "#fbbf24";
    [JsonPropertyName("err")] public string Err { get; set; } = "#fb7185";
    [JsonPropertyName("radius")] public string Radius { get; set; } = "14px";
}

public sealed class ThemeDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("builtin")] public bool Builtin { get; set; }
    [JsonPropertyName("tokens")] public ThemeTokens Tokens { get; set; } = new();
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class ThemeResult
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("theme")] public ThemeDefinition? Theme { get; set; }
    [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
}
