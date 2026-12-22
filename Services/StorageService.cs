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

using Microsoft.Data.Sqlite;
using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

public interface IStorageEngine
{
    void Initialize();
    void SaveApp(StoredApp app);
    StoredApp? GetApp(string name);
    List<StoredApp> ListApps();
    bool DeleteApp(string name);
    void SetSetting(string key, string value);
    string? GetSetting(string key, string? fallback = null);
    Dictionary<string, string> GetSettings();
    void RecordFetch(FetchEvent item);
    List<FetchEvent> RecentFetches(int limit);
    void SaveVersion(string name, int version, string manifestJson, string createdAt);
    List<(int Version, string CreatedAt)> ListVersions(string name);
    string? GetVersion(string name, int version);
}

/// <summary>Transactional local store: saved apps, preferences and fetch history.</summary>
public sealed class SqliteStorage : IStorageEngine
{
    private readonly string _connectionString;

    /// <summary>The database file this store opened (used to keep the app-KV store on the same file).</summary>
    public string Path { get; }

    public SqliteStorage(string? path = null)
    {
        Path = path ?? AppPaths.SQLitePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public void Initialize()
    {
        using var connection = Open();
        using (var pragma = connection.CreateCommand())
        {
            // H12: concurrent IPC handlers write through separate connections.
            pragma.CommandText = "PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
            try { pragma.CommandText = "PRAGMA journal_mode=WAL;"; pragma.ExecuteNonQuery(); } catch { /* network fs */ }
        }
        using var command = connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS asa_apps (
                name TEXT PRIMARY KEY,
                app_id TEXT NOT NULL,
                display_name TEXT NOT NULL,
                manifest_json TEXT NOT NULL,
                source TEXT DEFAULT 'local',
                tier TEXT DEFAULT 'free',
                version INTEGER DEFAULT 1,
                published INTEGER DEFAULT 0,
                privilege INTEGER DEFAULT 0,
                system INTEGER DEFAULT 0,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS asa_app_versions (
                name TEXT NOT NULL,
                version INTEGER NOT NULL,
                manifest_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                PRIMARY KEY (name, version)
            );
            CREATE TABLE IF NOT EXISTS asa_settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS asa_fetch_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source_type TEXT NOT NULL,
                host TEXT NOT NULL,
                model_id TEXT DEFAULT '',
                app_id TEXT DEFAULT '',
                success INTEGER NOT NULL,
                elapsed_ms INTEGER NOT NULL,
                timestamp TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_asa_fetch_time ON asa_fetch_events(timestamp);";
        command.ExecuteNonQuery();
        foreach (string alter in new[]
        {
            "ALTER TABLE asa_apps ADD COLUMN privilege INTEGER DEFAULT 0",
            "ALTER TABLE asa_apps ADD COLUMN system INTEGER DEFAULT 0"
        })
        {
            try { using var c = connection.CreateCommand(); c.CommandText = alter; c.ExecuteNonQuery(); }
            catch { /* column already exists */ }
        }
    }

    public void SaveApp(StoredApp app)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT INTO asa_apps (name, app_id, display_name, manifest_json, source, tier, version, published, privilege, system, created_at, updated_at)
            VALUES (@name, @appId, @displayName, @manifest, @source, @tier, @version, @published, @privilege, @system, @created, @updated)
            ON CONFLICT(name) DO UPDATE SET
                app_id = excluded.app_id,
                display_name = excluded.display_name,
                manifest_json = excluded.manifest_json,
                source = excluded.source,
                tier = excluded.tier,
                version = excluded.version,
                published = excluded.published,
                privilege = excluded.privilege,
                system = excluded.system,
                updated_at = excluded.updated_at;";
        command.Parameters.AddWithValue("@name", app.Name);
        command.Parameters.AddWithValue("@appId", app.AppId);
        command.Parameters.AddWithValue("@displayName", app.DisplayName);
        command.Parameters.AddWithValue("@manifest", app.ManifestJson);
        command.Parameters.AddWithValue("@source", app.Source);
        command.Parameters.AddWithValue("@tier", app.Tier);
        command.Parameters.AddWithValue("@version", app.Version);
        command.Parameters.AddWithValue("@published", app.Published ? 1 : 0);
        command.Parameters.AddWithValue("@privilege", app.Privilege);
        command.Parameters.AddWithValue("@system", app.System ? 1 : 0);
        command.Parameters.AddWithValue("@created", Stamp(app.CreatedAt));
        command.Parameters.AddWithValue("@updated", Stamp(app.UpdatedAt));
        command.ExecuteNonQuery();
        // A version row is created when the app is saved, not when the app was first
        // created; otherwise every history entry shows the same original timestamp.
        SaveVersion(app.Name, app.Version, app.ManifestJson, app.UpdatedAt);
    }

    public StoredApp? GetApp(string name)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM asa_apps WHERE name = @name";
        command.Parameters.AddWithValue("@name", name);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadApp(reader) : null;
    }

    public List<StoredApp> ListApps()
    {
        var result = new List<StoredApp>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM asa_apps ORDER BY updated_at DESC";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result.Add(ReadApp(reader));
        return result;
    }

    public bool DeleteApp(string name)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        void Exec(string sql)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("@name", name);
            command.ExecuteNonQuery();
        }
        // H11: remove everything the app owns, not just the app row.
        // The KV table is owned by AppKvStore; create it when this store never used it.
        Exec(@"CREATE TABLE IF NOT EXISTS asa_app_kv (
            app_id TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
            updated_at TEXT NOT NULL, PRIMARY KEY (app_id, key))");
        Exec("DELETE FROM asa_app_kv WHERE app_id = @name OR app_id = (SELECT app_id FROM asa_apps WHERE name = @name)");
        Exec("DELETE FROM asa_app_versions WHERE name = @name");
        Exec("DELETE FROM asa_fetch_events WHERE app_id = @name");
        try
        {
            Exec("DELETE FROM asa_feed_payloads WHERE grant_id IN (SELECT id FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name)");
            Exec("DELETE FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { /* feed tables not created in this store */ }
        int deleted;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM asa_apps WHERE name = @name";
            command.Parameters.AddWithValue("@name", name);
            deleted = command.ExecuteNonQuery();
        }
        transaction.Commit();
        return deleted > 0;
    }

    public void SetSetting(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO asa_settings (key, value) VALUES (@key, @value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        command.ExecuteNonQuery();
    }

    public string? GetSetting(string key, string? fallback = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM asa_settings WHERE key = @key";
        command.Parameters.AddWithValue("@key", key);
        return command.ExecuteScalar() as string ?? fallback;
    }

    public Dictionary<string, string> GetSettings()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value FROM asa_settings";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
        return result;
    }

    public void RecordFetch(FetchEvent item)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO asa_fetch_events
            (source_type, host, model_id, app_id, success, elapsed_ms, timestamp)
            VALUES (@type, @host, @model, @app, @success, @elapsed, @timestamp)";
        command.Parameters.AddWithValue("@type", item.SourceType);
        command.Parameters.AddWithValue("@host", item.Host);
        command.Parameters.AddWithValue("@model", item.ModelId);
        command.Parameters.AddWithValue("@app", item.AppId);
        command.Parameters.AddWithValue("@success", item.Success ? 1 : 0);
        command.Parameters.AddWithValue("@elapsed", item.ElapsedMs);
        command.Parameters.AddWithValue("@timestamp", Stamp(item.Timestamp));
        command.ExecuteNonQuery();
    }

    public List<FetchEvent> RecentFetches(int limit)
    {
        var result = new List<FetchEvent>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM asa_fetch_events ORDER BY id DESC LIMIT @limit";
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 1000));
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new FetchEvent
            {
                SourceType = reader.GetString(reader.GetOrdinal("source_type")),
                Host = reader.GetString(reader.GetOrdinal("host")),
                ModelId = reader.GetString(reader.GetOrdinal("model_id")),
                AppId = reader.GetString(reader.GetOrdinal("app_id")),
                Success = reader.GetInt32(reader.GetOrdinal("success")) == 1,
                ElapsedMs = reader.GetInt64(reader.GetOrdinal("elapsed_ms")),
                Timestamp = reader.GetString(reader.GetOrdinal("timestamp"))
            });
        }
        return result;
    }

    public void SaveVersion(string name, int version, string manifestJson, string createdAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT OR REPLACE INTO asa_app_versions (name, version, manifest_json, created_at)
            VALUES (@name, @version, @manifest, @created)";
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@manifest", manifestJson);
        command.Parameters.AddWithValue("@created", Stamp(createdAt));
        command.ExecuteNonQuery();
    }

    public List<(int Version, string CreatedAt)> ListVersions(string name)
    {
        var result = new List<(int, string)>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version, created_at FROM asa_app_versions WHERE name = @name ORDER BY version DESC";
        command.Parameters.AddWithValue("@name", name);
        using var reader = command.ExecuteReader();
        while (reader.Read()) result.Add((reader.GetInt32(0), reader.GetString(1)));
        return result;
    }

    public string? GetVersion(string name, int version)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT manifest_json FROM asa_app_versions WHERE name = @name AND version = @version";
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@version", version);
        return command.ExecuteScalar() as string;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static StoredApp ReadApp(SqliteDataReader reader) => new()
    {
        Name = reader.GetString(reader.GetOrdinal("name")),
        AppId = reader.GetString(reader.GetOrdinal("app_id")),
        DisplayName = reader.GetString(reader.GetOrdinal("display_name")),
        ManifestJson = reader.GetString(reader.GetOrdinal("manifest_json")),
        Source = reader.GetString(reader.GetOrdinal("source")),
        Tier = reader.GetString(reader.GetOrdinal("tier")),
        Version = reader.GetInt32(reader.GetOrdinal("version")),
        Published = reader.GetInt32(reader.GetOrdinal("published")) == 1,
        Privilege = reader.GetInt32(reader.GetOrdinal("privilege")),
        System = reader.GetInt32(reader.GetOrdinal("system")) == 1,
        CreatedAt = reader.GetString(reader.GetOrdinal("created_at")),
        UpdatedAt = reader.GetString(reader.GetOrdinal("updated_at"))
    };

    private static string Stamp(string value) =>
        string.IsNullOrEmpty(value) ? DateTime.UtcNow.ToString("O") : value;
}

/// <summary>
/// Last-resort in-memory store. Used only when neither the profile database nor a
/// temporary one can be opened (corrupt/unwritable storage): the shell must still
/// open instead of dying before the first window. Nothing here survives exit.
/// </summary>
public sealed class InMemoryStorage : IStorageEngine
{
    private readonly Dictionary<string, StoredApp> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _settings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FetchEvent> _fetches = new();
    private readonly Dictionary<(string Name, int Version), (string Json, string Created)> _versions = new();
    private readonly object _gate = new();

    public void Initialize() { }

    private static StoredApp Copy(StoredApp app) => new()
    {
        Name = app.Name, AppId = app.AppId, DisplayName = app.DisplayName, ManifestJson = app.ManifestJson,
        Source = app.Source, Tier = app.Tier, Version = app.Version, Published = app.Published,
        Privilege = app.Privilege, System = app.System, CreatedAt = app.CreatedAt, UpdatedAt = app.UpdatedAt
    };

    public void SaveApp(StoredApp app)
    {
        lock (_gate)
        {
            _apps[app.Name] = Copy(app);
            _versions[(app.Name, app.Version)] = (app.ManifestJson, app.UpdatedAt);
        }
    }

    public StoredApp? GetApp(string name)
    {
        lock (_gate) return _apps.TryGetValue(name, out var app) ? Copy(app) : null;
    }

    public List<StoredApp> ListApps()
    {
        lock (_gate) return _apps.Values.Select(Copy).OrderByDescending(a => a.UpdatedAt, StringComparer.Ordinal).ToList();
    }

    public bool DeleteApp(string name)
    {
        lock (_gate)
        {
            bool removed = _apps.Remove(name);
            foreach (var key in _versions.Keys.Where(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)).ToList())
                _versions.Remove(key);
            _fetches.RemoveAll(f => string.Equals(f.AppId, name, StringComparison.OrdinalIgnoreCase));
            return removed;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (_gate) _settings[key] = value;
    }

    public string? GetSetting(string key, string? fallback = null)
    {
        lock (_gate) return _settings.TryGetValue(key, out var value) ? value : fallback;
    }

    public Dictionary<string, string> GetSettings()
    {
        lock (_gate) return new Dictionary<string, string>(_settings, StringComparer.OrdinalIgnoreCase);
    }

    public void RecordFetch(FetchEvent item)
    {
        lock (_gate) _fetches.Add(item);
    }

    public List<FetchEvent> RecentFetches(int limit)
    {
        lock (_gate) return _fetches.OrderByDescending(f => f.Timestamp, StringComparer.Ordinal).Take(Math.Clamp(limit, 1, 1000)).ToList();
    }

    public void SaveVersion(string name, int version, string manifestJson, string createdAt)
    {
        lock (_gate) _versions[(name, version)] = (manifestJson, createdAt);
    }

    public List<(int Version, string CreatedAt)> ListVersions(string name)
    {
        lock (_gate) return _versions.Where(kv => string.Equals(kv.Key.Name, name, StringComparison.OrdinalIgnoreCase))
            .Select(kv => (kv.Key.Version, kv.Value.Created)).OrderByDescending(v => v.Version).ToList();
    }

    public string? GetVersion(string name, int version)
    {
        lock (_gate) return _versions.TryGetValue((name, version), out var value) ? value.Json : null;
    }
}

/// <summary>Persisted non-secret preferences.</summary>
public sealed class SettingsService
{
    private readonly IStorageEngine _storage;

    public SettingsService(IStorageEngine storage) => _storage = storage;

    public string Theme
    {
        get => _storage.GetSetting("theme", "browser") ?? "browser";
        set => _storage.SetSetting("theme", value);
    }

    /// <summary>First-run launch target: "shell" (Hit List) or "devbrowser".</summary>
    public string DefaultLaunch
    {
        get => _storage.GetSetting("defaultLaunch", LaunchTarget.Shell) ?? LaunchTarget.Shell;
        set => _storage.SetSetting("defaultLaunch", value);
    }

    /// <summary>True once the user picked "Start in" themselves; beats a shipped ship.json.</summary>
    public bool DefaultLaunchChosen
    {
        get => bool.TryParse(_storage.GetSetting("defaultLaunchChosen", "false"), out bool value) && value;
        set => _storage.SetSetting("defaultLaunchChosen", value.ToString());
    }

    public string Provider
    {
        get => _storage.GetSetting("provider", "openai") ?? "openai";
        set => _storage.SetSetting("provider", value);
    }

    public string Model
    {
        get => _storage.GetSetting("model", string.Empty) ?? string.Empty;
        set => _storage.SetSetting("model", value);
    }

    /// <summary>The installed local Ollama model name chosen for the "ollama-local" provider.</summary>
    public string OllamaModel
    {
        get => _storage.GetSetting("ollamaModel", string.Empty) ?? string.Empty;
        set => _storage.SetSetting("ollamaModel", value);
    }

    public string BackendUrl
    {
        get => _storage.GetSetting("backendUrl", "http://localhost:8080") ?? "http://localhost:8080";
        set => _storage.SetSetting("backendUrl", value);
    }

    public string MountMode
    {
        get => _storage.GetSetting("mountMode", "iframe") ?? "iframe";
        set => _storage.SetSetting("mountMode", value);
    }

    public bool Streaming
    {
        get => bool.TryParse(_storage.GetSetting("streaming", "true"), out bool value) && value;
        set => _storage.SetSetting("streaming", value.ToString());
    }

    /// <summary>App-generation budget in seconds; 0 = hardware-aware default.</summary>
    public int GenerationTimeoutSeconds
    {
        get => int.TryParse(_storage.GetSetting("generationTimeoutSec", "0"), out int value) && value > 0 ? value : 0;
        set => _storage.SetSetting("generationTimeoutSec", Math.Max(0, value).ToString());
    }

    /// <summary>Rolling list (ms) of recent build durations measured on this machine.</summary>
    public string GenerationRecentMs
    {
        get => _storage.GetSetting("generationRecentMs", string.Empty) ?? string.Empty;
        set => _storage.SetSetting("generationRecentMs", value);
    }

    /// <summary>Local-model sampling: "auto" (hardware-derived) or a manual preset.</summary>
    public string SamplingMode
    {
        get => GenerationSampling.Normalize(_storage.GetSetting("sampling", GenerationSampling.Auto));
        set => _storage.SetSetting("sampling", GenerationSampling.Normalize(value));
    }

    public string Language
    {
        get => _storage.GetSetting("language", "en") ?? "en";
        set => _storage.SetSetting("language", value);
    }

    /// <summary>UI convenience only — which tab was open. No browsing data is stored.</summary>
    public string ActiveTab
    {
        get => _storage.GetSetting("activeTab", "workbench") ?? "workbench";
        set => _storage.SetSetting("activeTab", value);
    }

    /// <summary>Remembered address-bar text. Cookies, history and page data are NOT stored.</summary>
    public string BrowserLastUrl
    {
        get => _storage.GetSetting("browserLastUrl", string.Empty) ?? string.Empty;
        set => _storage.SetSetting("browserLastUrl", value);
    }

    public Dictionary<string, string> All() => _storage.GetSettings();
}
