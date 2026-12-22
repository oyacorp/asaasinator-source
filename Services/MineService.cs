// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Microsoft.Data.Sqlite;

namespace asaasinator.Services;

public sealed record MineItem(string OfferId, string Kind, string Label, string Provider,
    string Status, int Uses, int Errors, string LastError, int Apps, int CacheHits,
    long LastMs, string LastUsed);

/// <summary>
/// The small per-user list of what this user already connected (data sources and
/// models). It references catalog entries by offer id - nothing is duplicated.
/// Diagnostics are read-only: no actions, no network.
/// </summary>
public sealed class MineService
{
    private readonly DiscoverCatalogService _catalog;
    private readonly DataService? _data;
    private readonly string _connectionString;
    private readonly string? _initError;

    public MineService(DiscoverCatalogService catalog, DataService? data = null, string? path = null)
    {
        _catalog = catalog;
        _data = data;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        // Diagnostics must never stop startup on a damaged database.
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"CREATE TABLE IF NOT EXISTS asa_mine (
                offer_id TEXT PRIMARY KEY, kind TEXT NOT NULL, label TEXT NOT NULL,
                first_seen TEXT NOT NULL, last_used TEXT NOT NULL)";
            command.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            _initError = ex.Message;
            Console.Error.WriteLine($"[mine] diagnostics store unavailable: {ex.Message}");
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Records that the user used something. Only the reference and a timestamp.</summary>
    public void Record(string offerId, string kind, string label)
    {
        if (_initError is not null || string.IsNullOrWhiteSpace(offerId)) return;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO asa_mine (offer_id, kind, label, first_seen, last_used)
            VALUES (@id, @kind, @label, @now, @now)
            ON CONFLICT(offer_id) DO UPDATE SET last_used = excluded.last_used";
        command.Parameters.AddWithValue("@id", offerId);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@label", label);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    /// <summary>Mine = what the user has, with health and usage from local stores only.</summary>
    public List<MineItem> List()
    {
        var catalog = _catalog.Load();
        var result = new List<MineItem>();
        if (_initError is not null) return result;
        using var connection = Open();
        var mine = new List<(string OfferId, string Kind, string Label, string LastUsed)>();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT offer_id, kind, label, last_used FROM asa_mine ORDER BY last_used DESC";
            using var reader = command.ExecuteReader();
            while (reader.Read()) mine.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }
        catch (SqliteException) { return result; }

        foreach (var (offerId, kind, label, lastUsed) in mine)
        {
            var entry = catalog.Entries.FirstOrDefault(e => e.OfferId == offerId)
                        ?? catalog.Entries.FirstOrDefault(e => string.Equals(e.Name, label, StringComparison.OrdinalIgnoreCase));
            string provider = entry?.Provider ?? "";
            string host = entry?.Provenance.FirstOrDefault()?.SourceUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "";

            int uses = 0, errors = 0;
            string lastError = "";
            try
            {
                using var stats = connection.CreateCommand();
                stats.CommandText = kind == "model"
                    ? "SELECT COUNT(*), COALESCE(SUM(CASE WHEN success = 0 THEN 1 ELSE 0 END), 0) FROM asa_fetch_events WHERE model_id = @key"
                    : "SELECT COUNT(*), COALESCE(SUM(CASE WHEN success = 0 THEN 1 ELSE 0 END), 0) FROM asa_fetch_events WHERE host = @key";
                stats.Parameters.AddWithValue("@key", kind == "model" ? label : host);
                using var reader = stats.ExecuteReader();
                if (reader.Read()) { uses = reader.GetInt32(0); errors = reader.GetInt32(1); }
            }
            catch (SqliteException) { /* no events yet */ }
            try
            {
                using var last = connection.CreateCommand();
                last.CommandText = "SELECT timestamp FROM asa_fetch_events WHERE success = 0 AND host = @key ORDER BY id DESC LIMIT 1";
                last.Parameters.AddWithValue("@key", host);
                lastError = last.ExecuteScalar() as string ?? "";
            }
            catch (SqliteException) { }

            int apps = 0;
            try
            {
                using var appCmd = connection.CreateCommand();
                appCmd.CommandText = host.Length > 0
                    ? "SELECT COUNT(*) FROM asa_apps WHERE manifest_json LIKE @host"
                    : "SELECT COUNT(*) FROM asa_apps WHERE manifest_json LIKE @label";
                appCmd.Parameters.AddWithValue("@host", "%" + host + "%");
                appCmd.Parameters.AddWithValue("@label", "%" + label + "%");
                apps = Convert.ToInt32(appCmd.ExecuteScalar() ?? 0);
            }
            catch (SqliteException) { }

            long lastMs = 0;
            if (_data is not null)
                lastMs = _data.LastTimings.Where(t => host.Length > 0 && t.Url.Contains(host, StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.Ms).DefaultIfEmpty(0).Max();
            int cacheHits = _data?.CacheHits ?? 0;

            string status = errors == 0 ? (uses > 0 ? "ok" : "idle") : "errors";
            result.Add(new MineItem(offerId, kind, label, provider, status, uses, errors, lastError, apps, cacheHits, lastMs, lastUsed));
        }
        return result;
    }
}
