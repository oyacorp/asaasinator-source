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

using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using asaasinator.Models;

namespace asaasinator.Services;

public sealed record PackagePreview(
    string Name, string Description, string Title, string Subtitle, string Theme,
    List<string> DataSources, List<string> Permissions, List<string> Warnings);

/// <summary>
/// Portable .asaapp package. Export is a local, inert write — it never publishes or
/// sends anything. Version 2 adds descriptive metadata while version 1 still imports.
/// </summary>
public static class AppPackageService
{
    public const string Format = "asaasinator-app";
    public const int Version = 2;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string Export(AppManifest manifest, string? name, string tier = "free")
    {
        var problems = manifest.Validate();
        if (problems.Count > 0) throw new ArgumentException("Cannot export: " + string.Join(" ", problems));

        string appName = Publishing.IsValidName(name ?? string.Empty)
            ? Publishing.NormalizeName(name!)
            : Publishing.Slug(manifest.AppId);

        var safeManifest = JsonSerializer.Deserialize<AppManifest>(JsonSerializer.Serialize(manifest, Json)) ?? manifest;
        if (!string.IsNullOrWhiteSpace(safeManifest.DataSource.Url))
            safeManifest.DataSource.Url = Redact(safeManifest.DataSource.Url);

        string host = WizardService.HostOf(safeManifest.DataSource.Url);
        var package = new AppPackage
        {
            Format = Format,
            Version = Version,
            ExportedAt = DateTime.UtcNow.ToString("O"),
            Name = appName,
            Tier = string.IsNullOrWhiteSpace(tier) ? "free" : tier,
            Manifest = safeManifest,
            Description = "A self-contained asaasinator micro-app: " + safeManifest.AppName + ".",
            PreviewCard = new PackagePreviewCard
            {
                Title = safeManifest.AppName,
                Subtitle = "appId: " + safeManifest.AppId + " · theme: " + safeManifest.Theme,
                Theme = safeManifest.Theme
            },
            DataSources = new List<PackageDataSource>
            {
                new() { Type = safeManifest.DataSource.Type, Host = host, Selector = safeManifest.DataSource.SelectorOrRegex }
            },
            Permissions = host == "no network"
                ? new List<string> { "no network access" }
                : new List<string> { "network: " + host }
        };
        return JsonSerializer.Serialize(package, Json);
    }

    public sealed record ImportedApp(AppManifest Manifest, string Name, string Tier, int Privilege, bool System);

    public static ImportedApp ImportPackage(string json)
    {
        var package = Parse(json);
        if (package.Manifest is null) throw new ArgumentException("The package has no manifest.");

        var problems = package.Manifest.Validate();
        if (problems.Count > 0) throw new ArgumentException("Invalid app in package: " + string.Join(" ", problems));

        // The appId is part of the stored identity too: slug it so the manifest
        // cannot carry a name the asaasinator:// scheme would never resolve.
        package.Manifest.AppId = Publishing.Slug(package.Manifest.AppId);
        string name = Publishing.IsValidName(package.Name ?? string.Empty)
            ? Publishing.NormalizeName(package.Name!)
            : package.Manifest.AppId;
        int privilege = package.Privilege is >= 0 and <= 2 ? package.Privilege : 0;
        return new ImportedApp(package.Manifest, name, package.Tier ?? "free", privilege, package.System);
    }

    public static (AppManifest Manifest, string Name, string Tier) Import(string json)
    {
        var app = ImportPackage(json);
        return (app.Manifest, app.Name, app.Tier);
    }

    /// <summary>Metadata-only view for the pre-install card. Never executes app code.</summary>
    public static PackagePreview Inspect(string json)
    {
        var package = Parse(json);
        var warnings = new List<string>();
        var manifest = package.Manifest ?? new AppManifest();

        string actualHost = WizardService.HostOf(manifest.DataSource.Url);
        foreach (var declared in package.DataSources ?? new List<PackageDataSource>())
        {
            if (!string.IsNullOrWhiteSpace(declared.Host) &&
                !string.Equals(declared.Host, actualHost, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Declared host '{declared.Host}' differs from manifest host '{actualHost}'.");
        }
        if (string.IsNullOrWhiteSpace(manifest.DataSource.Url) && manifest.DataSource.Type != "NONE")
            warnings.Add("Manifest has no data URL but declares a network data type.");
        if (IsPrivateAddress(manifest.DataSource.Url))
            warnings.Add($"This app will reach a local/private address ({actualHost}); it may talk to services on your machine or network.");

        string host = WizardService.HostOf(manifest.DataSource.Url);
        var permissions = (package.Permissions?.Count ?? 0) > 0
            ? package.Permissions!.ToList()
            : new List<string> { host == "no network" ? "no network access" : "network: " + host };

        return new PackagePreview(
            package.Name ?? manifest.AppId,
            package.Description ?? "No description provided.",
            package.PreviewCard?.Title ?? manifest.AppName,
            package.PreviewCard?.Subtitle ?? "appId: " + manifest.AppId,
            package.PreviewCard?.Theme ?? manifest.Theme,
            (package.DataSources ?? new List<PackageDataSource>())
                .Select(d => $"{d.Type} · {d.Host} · {d.Selector}").ToList(),
            permissions,
            warnings);
    }

    private static AppPackage Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("The package is empty.");
        AppPackage? package;
        try { package = JsonSerializer.Deserialize<AppPackage>(json, Json); }
        catch (JsonException ex) { throw new ArgumentException("Invalid package JSON: " + ex.Message); }
        if (package is null || package.Format != Format)
            throw new ArgumentException("This is not an asaasinator app package.");
        if (package.Version is < 1 or > Version)
            throw new ArgumentException($"Unsupported package version {package.Version}.");
        return package;
    }

    public static string SuggestedFileName(string name) => Publishing.Slug(name) + ".asaapp";

    /// <summary>Localhost, loopback and RFC1918 hosts deserve an explicit pre-install warning.</summary>
    private static bool IsPrivateAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https")) return false;

        string host = uri.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;

        byte[] bytes = ip.GetAddressBytes();
        return bytes[0] == 127 || bytes[0] == 10 ||
               (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
               (bytes[0] == 192 && bytes[1] == 168);
    }

    private static string Redact(string url)
    {
        try
        {
            var uri = new Uri(url);
            if (string.IsNullOrEmpty(uri.Query)) return url;
            var pairs = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(pair =>
                {
                    string key = pair.Split('=', 2)[0];
                    return IsSecretKey(key) ? key + "=REDACTED" : pair;
                });
            return new UriBuilder(uri) { Query = string.Join("&", pairs) }.Uri.ToString();
        }
        catch { return url; }
    }

    private static bool IsSecretKey(string key)
    {
        key = key.ToLowerInvariant();
        return key.Contains("key") || key.Contains("token") || key.Contains("secret") ||
               key.Contains("password") || key.Contains("auth");
    }

    private sealed class AppPackage
    {
        [JsonPropertyName("format")] public string Format { get; set; } = AppPackageService.Format;
        [JsonPropertyName("version")] public int Version { get; set; } = AppPackageService.Version;
        [JsonPropertyName("exportedAt")] public string ExportedAt { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("tier")] public string Tier { get; set; } = "free";
        [JsonPropertyName("privilege")] public int Privilege { get; set; }
        [JsonPropertyName("system")] public bool System { get; set; }
        [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
        [JsonPropertyName("previewCard")] public PackagePreviewCard? PreviewCard { get; set; }
        [JsonPropertyName("dataSources")] public List<PackageDataSource>? DataSources { get; set; }
        [JsonPropertyName("permissions")] public List<string>? Permissions { get; set; }
        [JsonPropertyName("manifest")] public AppManifest? Manifest { get; set; }
    }

    private sealed class PackagePreviewCard
    {
        [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
        [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = string.Empty;
        [JsonPropertyName("theme")] public string Theme { get; set; } = string.Empty;
    }

    private sealed class PackageDataSource
    {
        [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
        [JsonPropertyName("host")] public string Host { get; set; } = string.Empty;
        [JsonPropertyName("selector")] public string Selector { get; set; } = string.Empty;
    }
}
