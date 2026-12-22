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
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Local app registry and asaasinator:// custom-scheme resolver.
/// Apps are stored in SQLite; published copies live on the PHP backend.
/// </summary>
public sealed class AppRegistry
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IStorageEngine _storage;
    private readonly BackendClient _backend;

    public AppRegistry(IStorageEngine storage, BackendClient backend)
    {
        _storage = storage;
        _backend = backend;
    }

    public StoredApp Save(AppManifest manifest, string? requestedName, string tier = "free", string source = "local", int privilege = 0, bool system = false)
    {
        string name = Publishing.IsValidName(requestedName ?? string.Empty)
            ? Publishing.NormalizeName(requestedName!)
            : Publishing.Slug(string.IsNullOrWhiteSpace(manifest.AppId) ? "app" : manifest.AppId);

        var existing = _storage.GetApp(name);
        var app = new StoredApp
        {
            Name = name,
            AppId = manifest.AppId,
            DisplayName = manifest.AppName,
            ManifestJson = JsonSerializer.Serialize(manifest, Json),
            Source = source,
            Tier = tier,
            Version = (existing?.Version ?? 0) + 1,
            Privilege = privilege,
            System = system,
            Published = existing?.Published ?? false,
            CreatedAt = existing?.CreatedAt ?? DateTime.UtcNow.ToString("O"),
            UpdatedAt = DateTime.UtcNow.ToString("O")
        };
        _storage.SaveApp(app);
        return app;
    }

    /// <summary>
    /// Validate and normalize a manifest before storing it. Used by the appSave
    /// IPC path so garbage manifests cannot collapse onto the same "app" name.
    /// </summary>
    public (bool Ok, string Error, IReadOnlyList<string> Problems, StoredApp? App)
        SaveValidated(AppManifest manifest, string? requestedName, string tier = "free")
    {
        var problems = manifest.Validate();
        if (problems.Count > 0)
            return (false, "Invalid app: " + string.Join(" ", problems), problems, null);

        manifest.AppId = Publishing.Slug(manifest.AppId);
        return (true, string.Empty, Array.Empty<string>(), Save(manifest, requestedName, tier));
    }

    /// <summary>
    /// Installs first-party .asaapp bundles shipped with an OS image. Existing
    /// apps are never overwritten, so user edits survive upgrades.
    /// </summary>
    public int SeedFromDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        int installed = 0;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.asaapp"); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[apps] could not list {directory}: {ex.Message}");
            return 0;
        }
        foreach (string file in files)
        {
            try
            {
                var app = AppPackageService.ImportPackage(File.ReadAllText(file));
                if (_storage.GetApp(app.Name) is not null) continue;
                Save(app.Manifest, app.Name, app.Tier, "os-bundle", app.Privilege, app.System);
                installed++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[apps] skipped {Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return installed;
    }

    public List<StoredApp> List() => _storage.ListApps();

    public StoredApp? FindByName(string name) => _storage.GetApp(Publishing.NormalizeName(name));

    public bool Delete(string name, bool elevated = false)
    {
        var app = _storage.GetApp(Publishing.NormalizeName(name));
        if (app is null) return false;
        if (app.System && !elevated) return false;
        return _storage.DeleteApp(Publishing.NormalizeName(name));
    }

    public AppManifest? ResolveUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.Scheme, "asaasinator", StringComparison.OrdinalIgnoreCase))
            return null;

        string host = parsed.Host;
        if (!host.EndsWith(".faketld", StringComparison.OrdinalIgnoreCase)) return null;

        var app = _storage.GetApp(Publishing.NormalizeName(host));
        return app is null ? null : JsonSerializer.Deserialize<AppManifest>(app.ManifestJson, Json);
    }

    public async Task<(bool Ok, string Message)> PublishAsync(string name, string publisherKey)
    {
        var check = Publishing.ValidatePublisherKey(publisherKey);
        if (!check.Ok) return check;

        var app = FindByName(name);
        if (app is null) return (false, $"No local app named '{name}'.");

        var result = await _backend.PublishAsync(name, app.ManifestJson, publisherKey).ConfigureAwait(false);
        if (result.Ok)
        {
            app.Published = true;
            app.Source = "backend";
            _storage.SaveApp(app);
        }
        return (result.Ok, result.Message);
    }

    /// <summary>Photino custom-scheme callback. Returns an informational page, never app code.</summary>
    public Stream HandleCustomScheme(object? sender, string scheme, string url, out string contentType)
    {
        contentType = "text/html; charset=utf-8";
        string host = string.Empty;
        try { host = new Uri(url).Host; } catch { /* ignore */ }

        var app = _storage.GetApp(Publishing.NormalizeName(host));
        string title = app?.DisplayName ?? "Unknown app";
        string html =
            "<!doctype html><html><head><meta charset=\"utf-8\"><title>" + Escape(title) + "</title>" +
            "<style>body{font-family:system-ui;background:#0b0f17;color:#e8eefb;display:grid;place-items:center;height:100vh;margin:0}" +
            ".card{border:1px solid #26324a;border-radius:14px;padding:28px;max-width:460px;text-align:center;background:#111827}" +
            "code{color:#22d3ee}</style></head><body><div class=\"card\">" +
            "<h1>" + Escape(title) + "</h1><p>This app is managed by <strong>asaasinator</strong>.</p>" +
            "<p>Switch to the Workbench tab to run it. URI: <code>" + Escape(url) + "</code></p>" +
            "</div></body></html>";
        return new MemoryStream(Encoding.UTF8.GetBytes(html));
    }

    private static string Escape(string value) => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);
}
