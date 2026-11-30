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

using System.Reflection;
using System.Text.Json;

namespace asaasinator.Services;

public sealed record UpdateInfo(bool Available, string Current, string Latest, string Url, string Notes);

/// <summary>Checks GitHub Releases for a newer version. Best-effort and offline-safe.</summary>
public sealed class UpdateService
{
    /// <summary>Last-resort slug. Ship a new value in ship.json or config when the repo moves.</summary>
    public const string FallbackRepo = "sniffis-commits/aSaasinator";

    private readonly HttpClient _http;

    /// <summary>The owner/name actually used for release checks.</summary>
    public string Repo { get; }

    public UpdateService(HttpClient? http = null) : this(http, AppContext.BaseDirectory) { }

    /// <summary>Test seam: resolve repo settings from a specific install directory.</summary>
    public UpdateService(HttpClient? http, string baseDirectory)
    {
        Repo = ResolveRepo(baseDirectory);
        _http = http ?? new HttpClient();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("asaasinator/" + CurrentVersion);
    }

    public string CurrentVersion => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3)
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "1.0.0";

    public async Task<UpdateInfo> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateInfo(false, CurrentVersion, CurrentVersion, string.Empty, "No release found.");

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string tag = json.RootElement.GetProperty("tag_name").GetString() ?? string.Empty;
            string latest = tag.TrimStart('v');
            string url = json.RootElement.GetProperty("html_url").GetString() ?? string.Empty;
            string notes = json.RootElement.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty;

            bool available = Version.TryParse(latest, out var remote) &&
                             Version.TryParse(CurrentVersion, out var local) && remote > local;
            return new UpdateInfo(available, CurrentVersion, latest, url, notes.Length > 400 ? notes[..400] + "…" : notes);
        }
        catch (Exception ex)
        {
            return new UpdateInfo(false, CurrentVersion, CurrentVersion, string.Empty, "Update check failed: " + ex.Message);
        }
    }

    private static string ResolveRepo(string baseDirectory)
    {
        // 1. ship.json next to the binary wins (the release pipeline writes it).
        string? fromShip = LaunchTarget.ShipSetting(baseDirectory, "repo")
            ?? LaunchTarget.ShipSetting(baseDirectory, "updateRepo");
        if (IsSlug(fromShip)) return Normalize(fromShip!);

        // 2. config files shipped with the app.
        foreach (string file in new[] { "config/update.json", "config/site.json" })
        {
            string? fromConfig = ReadString(Path.Combine(baseDirectory, file), "repo", "updateRepo", "repoSlug");
            if (IsSlug(fromConfig)) return Normalize(fromConfig!);
        }
        return FallbackRepo;
    }

    private static string? ReadString(string path, params string[] keys)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (string key in keys)
                if (document.RootElement.TryGetProperty(key, out var node) && node.ValueKind == JsonValueKind.String)
                    return node.GetString();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    private static bool IsSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string[] parts = Normalize(value!).Split('/');
        return parts.Length == 2 && parts.All(p => p.Length > 0 && !p.Any(char.IsWhiteSpace));
    }

    /// <summary>Accepts "owner/name" or a full https://github.com/owner/name URL.</summary>
    private static string Normalize(string value)
    {
        string text = value.Trim();
        int marker = text.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0) text = text[(marker + "github.com/".Length)..];
        return text.Trim('/');
    }
}
