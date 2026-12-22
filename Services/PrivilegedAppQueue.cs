// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace asaasinator.Services;

/// <summary>One validated record an app measured or marked (consumed by Mine).</summary>
public sealed record MineRecord(string OfferId, string Label, string Origin);

/// <summary>
/// The one-way channel from a sandboxed app to the shell: the app may only
/// append JSON lines to its queue file. The shell validates each record against
/// the schema below and discards everything else. There is no return channel
/// into the app and the shell never writes to the queue.
/// </summary>
public sealed class PrivilegedAppQueue
{
    public const int MaxLineBytes = 2048;
    public const int MaxRecordsPerDrain = 100;

    private static readonly Regex AppIdPattern =
        new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);

    private static readonly Regex OfferIdPattern =
        new("^[a-z0-9][a-z0-9._:-]{0,127}$", RegexOptions.CultureInvariant);

    private static readonly string[] Fields = { "v", "kind", "offerId", "label", "origin" };

    private readonly string _root;

    public PrivilegedAppQueue(string? root = null) =>
        _root = root ?? Path.Combine(AppPaths.DataDir, "sandbox-queue");

    /// <summary>The single file a sandboxed app is allowed to append to.</summary>
    public string QueuePath(string appId)
    {
        if (!AppIdPattern.IsMatch(appId ?? string.Empty))
            throw new ArgumentException("Invalid app id.", nameof(appId));
        return Path.Combine(_root, appId + ".jsonl");
    }

    /// <summary>Schema check for one line; null means the record must be discarded.</summary>
    public static MineRecord? TryParse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (Encoding.UTF8.GetByteCount(line) > MaxLineBytes) return null;
        JsonDocument document;
        try { document = JsonDocument.Parse(line); }
        catch (JsonException) { return null; }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            // Exactly the documented shape: unknown or duplicate fields are discarded.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (Array.IndexOf(Fields, property.Name) < 0) return null;
                if (!seen.Add(property.Name)) return null;
            }

            if (!root.TryGetProperty("v", out JsonElement version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) || v != 1)
                return null;
            if (!root.TryGetProperty("kind", out JsonElement kind) ||
                kind.ValueKind != JsonValueKind.String || kind.GetString() != "mine")
                return null;
            if (!root.TryGetProperty("offerId", out JsonElement offer) ||
                offer.ValueKind != JsonValueKind.String)
                return null;
            string offerId = offer.GetString() ?? string.Empty;
            if (!OfferIdPattern.IsMatch(offerId)) return null;
            if (!root.TryGetProperty("label", out JsonElement labelElement) ||
                labelElement.ValueKind != JsonValueKind.String)
                return null;
            string label = labelElement.GetString() ?? string.Empty;
            if (label.Length is 0 or > 64 || label.Any(char.IsControl)) return null;

            string origin = "measured";
            if (root.TryGetProperty("origin", out JsonElement originElement))
            {
                if (originElement.ValueKind != JsonValueKind.String) return null;
                origin = originElement.GetString() ?? string.Empty;
                if (origin is not ("measured" or "marked")) return null;
            }
            return new MineRecord(offerId, label, origin);
        }
    }

    public sealed record DrainResult(IReadOnlyList<MineRecord> Records, int Dropped);

    /// <summary>
    /// Reads and validates one app's queue, then removes it. The sandbox never
    /// learns the outcome: validation happens entirely on the shell side.
    /// </summary>
    public DrainResult Drain(string appId)
    {
        string path = QueuePath(appId);
        var records = new List<MineRecord>();
        int dropped = 0;
        if (!File.Exists(path)) return new DrainResult(records, dropped);

        // Move first so a running app's later appends go to a fresh file and are
        // never lost between reading and deleting.
        string processing = path + ".processing";
        try { File.Move(path, processing, overwrite: true); }
        catch (IOException) { return new DrainResult(records, dropped); }

        string[] lines;
        try { lines = File.ReadAllLines(processing); }
        catch (IOException) { return new DrainResult(records, dropped); }
        finally { try { File.Delete(processing); } catch (IOException) { } }

        foreach (string line in lines)
        {
            if (records.Count >= MaxRecordsPerDrain) { dropped++; continue; }
            MineRecord? record = TryParse(line);
            if (record is null || records.Any(r => r.OfferId == record.OfferId)) { dropped++; continue; }
            records.Add(record);
        }
        return new DrainResult(records, dropped);
    }

    /// <summary>Drains every sandboxed app's queue (called by the shell, never by apps).</summary>
    public IReadOnlyList<MineRecord> DrainAll()
    {
        var all = new List<MineRecord>();
        if (!Directory.Exists(_root)) return all;
        foreach (string file in Directory.EnumerateFiles(_root, "*.jsonl"))
        {
            string appId = Path.GetFileNameWithoutExtension(file);
            if (!AppIdPattern.IsMatch(appId))
            {
                try { File.Delete(file); } catch (IOException) { }
                continue;
            }
            all.AddRange(Drain(appId).Records);
        }
        return all;
    }
}
