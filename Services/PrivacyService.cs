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

namespace asaasinator.Services;

public sealed record PrivacyApp(string Name, string DisplayName, List<string> Hosts,
    List<string> StoredCategories, List<string> Permissions, int FetchCount);

/// <summary>Read-only privacy view plus explicitly confirmed, per-app data wipe.</summary>
public sealed class PrivacyService
{
    private readonly string _connectionString;
    private readonly LlmCatalog _catalog;

    public PrivacyService(LlmCatalog catalog, string? path = null)
    {
        _catalog = catalog;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public List<PrivacyApp> Snapshot()
    {
        var result = new List<PrivacyApp>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, display_name FROM asa_apps ORDER BY name";
        var apps = new List<(string Name, string Display)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) apps.Add((reader.GetString(0), reader.GetString(1)));

        foreach (var (name, display) in apps)
        {
            var hosts = new List<string>();
            using (var hostCommand = connection.CreateCommand())
            {
                hostCommand.CommandText = "SELECT DISTINCT host FROM asa_fetch_events WHERE app_id = @name AND host <> '' ORDER BY host";
                hostCommand.Parameters.AddWithValue("@name", name);
                using var hostReader = hostCommand.ExecuteReader();
                while (hostReader.Read()) hosts.Add(hostReader.GetString(0));
            }

            int fetches = Scalar(connection, "SELECT COUNT(*) FROM asa_fetch_events WHERE app_id = @name", name);
            int versions = Scalar(connection, "SELECT COUNT(*) FROM asa_app_versions WHERE name = @name", name);
            int feedCount = Scalar(connection,
                "SELECT COUNT(*) FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name", name);

            var categories = new List<string> { "app manifest", "settings" };
            if (versions > 0) categories.Add($"{versions} saved versions");
            if (fetches > 0) categories.Add($"{fetches} fetch history records");
            if (feedCount > 0) categories.Add($"{feedCount} feed permissions");

            var permissions = new List<string>();
            using var feedCommand = connection.CreateCommand();
            feedCommand.CommandText = "SELECT name, source_app, dest_app, revoked FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name";
            feedCommand.Parameters.AddWithValue("@name", name);
            using var feedReader = feedCommand.ExecuteReader();
            while (feedReader.Read())
            {
                string state = feedReader.GetInt32(3) == 1 ? "revoked" : "active";
                permissions.Add($"{feedReader.GetString(0)}: {feedReader.GetString(1)} → {feedReader.GetString(2)} ({state})");
            }

            result.Add(new PrivacyApp(name, display, hosts, categories, permissions, fetches));
        }
        return result;
    }

    /// <summary>Provider names and tiers only — no keys, tokens or endpoint credentials.</summary>
    public List<object> Providers() => _catalog.All
        .Select(m => (object)new { label = m.Label, tier = m.Tier, provider = m.Provider })
        .ToList();

    /// <summary>
    /// Deletes only data owned by this app. Never touches credentials, session grants,
    /// other apps' records or the global settings table.
    /// </summary>
    public (bool Ok, string Message) Wipe(string name, bool confirmed)
    {
        if (!confirmed) return (false, "Wipe was not confirmed.");
        if (string.IsNullOrWhiteSpace(name)) return (false, "No app name supplied.");

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        try
        {
            void Execute(string sql, Action<SqliteCommand>? parameters = null)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                parameters?.Invoke(command);
                command.ExecuteNonQuery();
            }

            // Per-app KV is keyed by appId, which may differ from the stored name.
            // Create the table when absent so wipe works on stores that never used KV.
            Execute(@"CREATE TABLE IF NOT EXISTS asa_app_kv (
                app_id TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
                updated_at TEXT NOT NULL, PRIMARY KEY (app_id, key))");
            Execute("DELETE FROM asa_app_kv WHERE app_id = @name OR app_id = (SELECT app_id FROM asa_apps WHERE name = @name)",
                c => c.Parameters.AddWithValue("@name", name));
            Execute("DELETE FROM asa_apps WHERE name = @name", c => c.Parameters.AddWithValue("@name", name));
            Execute("DELETE FROM asa_app_versions WHERE name = @name", c => c.Parameters.AddWithValue("@name", name));
            Execute("DELETE FROM asa_fetch_events WHERE app_id = @name", c => c.Parameters.AddWithValue("@name", name));
            // Host-side semantic-search cache for this app (settings row, not app KV).
            Execute("DELETE FROM asa_settings WHERE key = @sembed",
                c => c.Parameters.AddWithValue("@sembed", SemanticSearchService.EmbeddingKeyPrefix + name));

            var grantIds = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name";
                command.Parameters.AddWithValue("@name", name);
                using var reader = command.ExecuteReader();
                while (reader.Read()) grantIds.Add(reader.GetString(0));
            }
            foreach (string id in grantIds)
                Execute("DELETE FROM asa_feed_payloads WHERE grant_id = @id", c => c.Parameters.AddWithValue("@id", id));
            Execute("DELETE FROM asa_feed_grants WHERE source_app = @name OR dest_app = @name", c => c.Parameters.AddWithValue("@name", name));

            transaction.Commit();
            return (true, $"Wiped local data for '{name}'. Other apps, credentials and session grants were untouched.");
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            return (false, "Wipe failed: " + ex.Message);
        }
    }

    private static int Scalar(SqliteConnection connection, string sql, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@name", name);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
