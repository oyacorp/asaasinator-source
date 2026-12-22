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

using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Bounds and backoff for opt-in app refresh. The host never starts background requests;
/// it only publishes policy constants so the UI cannot silently loosen them.
/// </summary>
public static class RefreshPolicy
{
    public const int MinSeconds = 15;
    public const int MaxSeconds = 3600;
    public const int MaxAttempts = 3;

    /// <summary>0 keeps refresh off; otherwise clamp to the allowed window.</summary>
    public static int Normalize(int requested)
    {
        if (requested <= 0) return 0;
        return Math.Clamp(requested, MinSeconds, MaxSeconds);
    }

    /// <summary>Exponential backoff with a 30-second ceiling for each retry attempt.</summary>
    public static TimeSpan RetryDelay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Max(0, attempt))));

    public static string Describe(DataSourceSpec source)
    {
        if (source is null) return "No data source.";
        string host = WizardService.HostOf(source.Url);
        string detail = source.Type switch
        {
            DataSourceTypes.JsonApi => "raw JSON from " + host,
            DataSourceTypes.HtmlDom => "DOM nodes matching '" + source.SelectorOrRegex + "' from " + host,
            DataSourceTypes.HtmlRegex => "regex matches from " + host,
            DataSourceTypes.None => "no network access",
            _ => source.Type + " from " + host
        };
        return detail;
    }
}
