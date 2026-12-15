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
/// The exact JSON contract the LLM is asked to emit. See LlmService.SystemPrompt.
/// </summary>
public sealed class AppManifest
{
    [JsonPropertyName("appId")]
    public string AppId { get; set; } = string.Empty;

    [JsonPropertyName("appName")]
    public string AppName { get; set; } = string.Empty;

    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "dark";

    [JsonPropertyName("dataSource")]
    public DataSourceSpec DataSource { get; set; } = new();

    [JsonPropertyName("ui")]
    public UiSpec Ui { get; set; } = new();

    /// <summary>Basic validation used before a manifest is handed to the web view.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(AppId)) problems.Add("appId is empty.");
        if (string.IsNullOrWhiteSpace(AppName)) problems.Add("appName is empty.");
        if (string.IsNullOrWhiteSpace(Ui.Html)) problems.Add("ui.html is empty.");
        // G4: bound model output before it reaches SQLite and the DOM.
        if ((AppName ?? string.Empty).Length > 64) problems.Add("appName is longer than 64 characters.");
        if ((Ui.Html ?? string.Empty).Length > 2_000_000) problems.Add("ui.html is larger than 2 MB.");
        if ((Ui.Css ?? string.Empty).Length > 2_000_000) problems.Add("ui.css is larger than 2 MB.");
        if ((Ui.Js ?? string.Empty).Length > 2_000_000) problems.Add("ui.js is larger than 2 MB.");
        if ((DataSource.Url ?? string.Empty).Length > 2048) problems.Add("dataSource.url is longer than 2048 characters.");

        var type = (DataSource.Type ?? string.Empty).Trim().ToUpperInvariant();
        if (type is not ("JSON_API" or "JSON_MULTI" or "HTML_DOM" or "HTML_REGEX" or "NONE"))
            problems.Add($"dataSource.type '{DataSource.Type}' is not supported.");

        if (type != "NONE" && string.IsNullOrWhiteSpace(DataSource.Url))
            problems.Add("dataSource.url is empty.");

        if (type is "HTML_DOM" or "HTML_REGEX" && string.IsNullOrWhiteSpace(DataSource.SelectorOrRegex))
            problems.Add("dataSource.selectorOrRegex is empty.");

        return problems;
    }
}

public sealed class DataSourceSpec
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "JSON_API";

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("selectorOrRegex")]
    public string SelectorOrRegex { get; set; } = string.Empty;

    /// <summary>Optional app-requested auto-refresh interval in seconds. 0 means off.</summary>
    [JsonPropertyName("refreshIntervalSec")]
    public int RefreshIntervalSec { get; set; }
}

public sealed class UiSpec
{
    [JsonPropertyName("html")]
    public string Html { get; set; } = string.Empty;

    [JsonPropertyName("css")]
    public string Css { get; set; } = string.Empty;

    [JsonPropertyName("js")]
    public string Js { get; set; } = string.Empty;
}

public static class DataSourceTypes
{
    public const string JsonApi = "JSON_API";
    public const string JsonMulti = "JSON_MULTI";
    public const string HtmlDom = "HTML_DOM";
    public const string HtmlRegex = "HTML_REGEX";
    public const string None = "NONE";
}
