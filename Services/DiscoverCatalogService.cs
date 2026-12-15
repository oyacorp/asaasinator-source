// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text.Json;

namespace asaasinator.Services;

public sealed class DiscoverEntry
{
    public string Id { get; set; } = string.Empty;
    public string OfferId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string NameHe { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public Dictionary<string, DiscoverCapability> Capabilities { get; set; } = new();
    public DiscoverAccess Access { get; set; } = new();
    public List<DiscoverLimit> Limits { get; set; } = new();
    public int? ContextWindow { get; set; }
    public DiscoverCompatibility Compatibility { get; set; } = new();
    public List<DiscoverProvenance> Provenance { get; set; } = new();

    public string BestEvidence => Provenance.Count == 0 ? string.Empty : Provenance[0].CheckedDate;
}

public sealed class DiscoverCapability { public string State { get; set; } = "unknown"; }
public sealed class DiscoverAccess
{
    public string Classification { get; set; } = "account";
    public bool RequiresAccount { get; set; }
    public bool RequiresCredits { get; set; }
    public bool Byok { get; set; }
    public bool DevelopmentOnly { get; set; }
    public bool Promotion { get; set; }
}
public sealed class DiscoverLimit { public string Kind { get; set; } = ""; public double? Value { get; set; } public string Unit { get; set; } = ""; }
public sealed class DiscoverCompatibility { public string State { get; set; } = "unknown"; }
public sealed class DiscoverProvenance { public string Claim { get; set; } = ""; public string SourceUrl { get; set; } = ""; public string CheckedDate { get; set; } = ""; }

public sealed record DiscoverResult(bool Ok, string Source, string DatasetVersion, bool Stale,
    string Error, List<DiscoverEntry> Entries);

/// <summary>
/// Track A consumer: read-only view over the shared capability catalog artifact.
/// It can show compatibility but can never grant desktop access or start a session,
/// and it performs no network calls - the artifact ships with the app.
/// </summary>
public sealed class DiscoverCatalogService
{
    public const string EmbeddedResource = "asaasinator.catalog.capability-catalog.json";
    private readonly string _overridePath;

    public DiscoverCatalogService(string overridePath = "") => _overridePath = overridePath;

    public DiscoverResult Load()
    {
        foreach (var (source, text) in Candidates())
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                string dataset = root.TryGetProperty("datasetVersion", out var dv) ? dv.GetString() ?? "" : "";
                var entries = root.TryGetProperty("entries", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? JsonSerializer.Deserialize<List<DiscoverEntry>>(arr.GetRawText(), Options) ?? new()
                    : new List<DiscoverEntry>();
                if (entries.Count == 0) throw new JsonException("no entries");
                var offerIds = entries.Select(e => e.OfferId).ToList();
                if (offerIds.Count != offerIds.Distinct().Count()) throw new JsonException("duplicate offer ids");
                return new DiscoverResult(true, source, dataset, false, string.Empty, entries);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                Console.Error.WriteLine($"[discover] invalid catalog from {source}: {ex.Message}");
            }
        }
        return new DiscoverResult(false, "none", "", true, "No valid capability catalog available.", new());
    }

    private IEnumerable<(string Source, string Text)> Candidates()
    {
        if (!string.IsNullOrWhiteSpace(_overridePath) && File.Exists(_overridePath))
            yield return ("user", File.ReadAllText(_overridePath));
        string onDisk = Path.Combine(AppContext.BaseDirectory, "catalog", "capability-catalog.v1.json");
        if (File.Exists(onDisk)) yield return ("bundled", File.ReadAllText(onDisk));
        using var stream = typeof(DiscoverCatalogService).Assembly.GetManifestResourceStream(EmbeddedResource);
        if (stream is not null)
        {
            using var reader = new StreamReader(stream);
            yield return ("embedded", reader.ReadToEnd());
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>Text search across English/Hebrew names, provider and channel, with optional filters.</summary>
    public static List<DiscoverEntry> Search(IEnumerable<DiscoverEntry> entries, string? query,
        string? provider = null, string? kind = null, string? capability = null)
    {
        string q = (query ?? string.Empty).Trim().ToLowerInvariant();
        return entries.Where(e =>
                (provider is null or "" || string.Equals(e.Provider, provider, StringComparison.OrdinalIgnoreCase)) &&
                (kind is null or "" || string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase)) &&
                (capability is null or "" || (e.Capabilities.TryGetValue(capability, out var c) &&
                    c.State is "documented" or "tested")) &&
                (q.Length == 0 || (e.Name + " " + e.NameHe + " " + e.Provider + " " + e.Channel).ToLowerInvariant().Contains(q)))
            .OrderBy(e => e.Provider).ThenBy(e => e.Name).ToList();
    }
}
