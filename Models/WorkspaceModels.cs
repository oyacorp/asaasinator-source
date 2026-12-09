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

public sealed class WorkspaceEntry
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "app";
    [JsonPropertyName("uri")] public string Uri { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("iconKey")] public string IconKey { get; set; } = string.Empty;
}

public sealed class WorkspaceSpec
{
    [JsonPropertyName("format")] public string Format { get; set; } = "asaasinator-workspace";
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("savedAt")] public string SavedAt { get; set; } = string.Empty;
    [JsonPropertyName("windowMode")] public string WindowMode { get; set; } = "tabs";
    [JsonPropertyName("homeScreen")] public string HomeScreen { get; set; } = "hitlist";
    [JsonPropertyName("theme")] public string Theme { get; set; } = "browser";
    [JsonPropertyName("autosave")] public bool Autosave { get; set; }
    [JsonPropertyName("entries")] public List<WorkspaceEntry> Entries { get; set; } = new();
    [JsonPropertyName("positions")] public Dictionary<string, string> Positions { get; set; } = new();
}

public sealed class WorkspaceResult
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("workspace")] public WorkspaceSpec? Workspace { get; set; }
    [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
}
