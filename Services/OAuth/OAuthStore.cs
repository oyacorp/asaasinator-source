// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Microsoft.Data.Sqlite;

namespace asaasinator.Services;

/// <summary>
/// Generic OAuth2 persistence: connections, one-time states, and the shared
/// api_calls audit table. No tokens or secrets live here — those are only in
/// CredentialStore. Nothing in these tables is provider-domain specific.
/// </summary>
public sealed class OAuthStore
{
    private readonly string _connectionString;

    public OAuthStore(string? path = null)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS oauth_connections (
                id TEXT PRIMARY KEY, provider_code TEXT NOT NULL, display_name TEXT NOT NULL,
                status TEXT NOT NULL, token_expires_at TEXT NULL,
                created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS oauth_states (
                id INTEGER PRIMARY KEY AUTOINCREMENT, connection_id TEXT NOT NULL,
                state_hash TEXT NOT NULL, expires_at TEXT NOT NULL, used_at TEXT NULL);
            CREATE INDEX IF NOT EXISTS idx_oauth_states_hash ON oauth_states(state_hash);
            CREATE TABLE IF NOT EXISTS api_calls (
                id INTEGER PRIMARY KEY AUTOINCREMENT, connection_id TEXT NULL,
                direction TEXT NOT NULL, endpoint TEXT NOT NULL, method TEXT NOT NULL,
                http_status INTEGER NOT NULL, ok INTEGER NOT NULL, duration_ms INTEGER NOT NULL,
                error TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL DEFAULT '');
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static string Stamp(DateTimeOffset at) => at.ToUniversalTime().ToString("O");

    private static DateTimeOffset? ParseStamp(string? value) =>
        value is not null && DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;

    private static OAuthConnectionRow ReadRow(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        ParseStamp(reader.IsDBNull(4) ? null : reader.GetString(4)),
        ParseStamp(reader.GetString(5)) ?? DateTimeOffset.MinValue,
        ParseStamp(reader.GetString(6)) ?? DateTimeOffset.MinValue);

    private const string Columns = "id, provider_code, display_name, status, token_expires_at, created_at, updated_at";

    public void CreateConnection(string connectionId, string providerCode, string displayName, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO oauth_connections ({Columns})
            VALUES (@id, @code, @name, 'pending', NULL, @now, @now)
            """;
        command.Parameters.AddWithValue("@id", connectionId);
        command.Parameters.AddWithValue("@code", providerCode);
        command.Parameters.AddWithValue("@name", displayName);
        command.Parameters.AddWithValue("@now", Stamp(now));
        command.ExecuteNonQuery();
    }

    public OAuthConnectionRow? GetConnection(string connectionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM oauth_connections WHERE id = @id";
        command.Parameters.AddWithValue("@id", connectionId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    public IReadOnlyList<OAuthConnectionInfo> ListConnections()
    {
        var result = new List<OAuthConnectionInfo>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM oauth_connections ORDER BY created_at DESC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = ReadRow(reader);
            result.Add(ToInfo(row));
        }
        return result;
    }

    public void SetStatus(string connectionId, string status, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE oauth_connections SET status = @status, updated_at = @now WHERE id = @id";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@now", Stamp(now));
        command.Parameters.AddWithValue("@id", connectionId);
        command.ExecuteNonQuery();
    }

    public void SetTokenExpiry(string connectionId, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE oauth_connections SET token_expires_at = @exp, updated_at = @now WHERE id = @id";
        command.Parameters.AddWithValue("@exp", Stamp(expiresAt));
        command.Parameters.AddWithValue("@now", Stamp(now));
        command.Parameters.AddWithValue("@id", connectionId);
        command.ExecuteNonQuery();
    }

    public void DeleteConnection(string connectionId)
    {
        using var connection = Open();
        using (var states = connection.CreateCommand())
        {
            states.CommandText = "DELETE FROM oauth_states WHERE connection_id = @id";
            states.Parameters.AddWithValue("@id", connectionId);
            states.ExecuteNonQuery();
        }
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM oauth_connections WHERE id = @id";
        command.Parameters.AddWithValue("@id", connectionId);
        command.ExecuteNonQuery();
    }

    public void InsertState(string connectionId, string stateHash, DateTimeOffset expiresAt)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO oauth_states (connection_id, state_hash, expires_at) VALUES (@id, @hash, @exp)";
        command.Parameters.AddWithValue("@id", connectionId);
        command.Parameters.AddWithValue("@hash", stateHash);
        command.Parameters.AddWithValue("@exp", Stamp(expiresAt));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Validates and consumes a state hash (single use): returns the connection id
    /// when the state exists, is unused and unexpired; marks it used atomically.
    /// </summary>
    public string? ConsumeState(string stateHash, DateTimeOffset now)
    {
        using var connection = Open();
        using var select = connection.CreateCommand();
        select.CommandText = """
            SELECT id, connection_id FROM oauth_states
            WHERE state_hash = @hash AND used_at IS NULL AND expires_at > @now LIMIT 1
            """;
        select.Parameters.AddWithValue("@hash", stateHash);
        select.Parameters.AddWithValue("@now", Stamp(now));
        long rowId;
        string connectionId;
        using (var reader = select.ExecuteReader())
        {
            if (!reader.Read()) return null;
            rowId = reader.GetInt64(0);
            connectionId = reader.GetString(1);
        }
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE oauth_states SET used_at = @now WHERE id = @row AND used_at IS NULL";
        update.Parameters.AddWithValue("@now", Stamp(now));
        update.Parameters.AddWithValue("@row", rowId);
        return update.ExecuteNonQuery() == 1 ? connectionId : null;
    }

    /// <summary>Shared audit sink (also used by the financial transport layer).</summary>
    public void Audit(string? connectionId, string direction, string endpoint, string method,
        int httpStatus, bool ok, int durationMs, string error, DateTimeOffset now)
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO api_calls (connection_id, direction, endpoint, method, http_status, ok, duration_ms, error, created_at)
                VALUES (@conn, @dir, @ep, @method, @status, @ok, @ms, @err, @now)
                """;
            command.Parameters.AddWithValue("@conn", string.IsNullOrEmpty(connectionId) ? DBNull.Value : connectionId);
            command.Parameters.AddWithValue("@dir", Truncate(direction, 32));
            command.Parameters.AddWithValue("@ep", Truncate(endpoint, 255));
            command.Parameters.AddWithValue("@method", Truncate(method, 16));
            command.Parameters.AddWithValue("@status", httpStatus);
            command.Parameters.AddWithValue("@ok", ok ? 1 : 0);
            command.Parameters.AddWithValue("@ms", durationMs);
            command.Parameters.AddWithValue("@err", Truncate(error, 500));
            command.Parameters.AddWithValue("@now", Stamp(now));
            command.ExecuteNonQuery();
        }
        catch (SqliteException) { /* audit is best-effort */ }
    }

    public void Audit(string action, string detail, string? connectionId, DateTimeOffset now) =>
        Audit(connectionId, "internal", action, "INTERNAL", 0, true, 0, detail, now);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    internal static OAuthConnectionInfo ToInfo(OAuthConnectionRow row) =>
        new(row.ConnectionId, row.ProviderCode, row.DisplayName, row.Status, row.TokenExpiresAt);
}
