// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace asaasinator.Services;

/// <summary>
/// Enforces protected-capability grants per (app, source, operation, scopes).
/// The caller identity is always supplied by host code from the verified
/// instance context — never from app payloads. Grants live in SQLite
/// (`protected_grants`); user-marked protected hosts in
/// `protected_user_sources`. Revocation flips one row and takes effect on the
/// very next authorization check, without touching any connection/token.
/// </summary>
public sealed class ProtectedAccessService
{
    private readonly string _connectionString;
    private readonly IProtectionPrompt? _prompt;
    private readonly Func<DateTimeOffset> _clock;

    public ProtectedAccessService(string? path = null, IProtectionPrompt? prompt = null, Func<DateTimeOffset>? clock = null)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        _prompt = prompt;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS protected_grants (
                id TEXT PRIMARY KEY, app_id TEXT NOT NULL, source_key TEXT NOT NULL,
                source_label TEXT NOT NULL, operation TEXT NOT NULL, scopes_json TEXT NOT NULL,
                granted_at TEXT NOT NULL, revoked_at TEXT NULL);
            CREATE INDEX IF NOT EXISTS idx_protected_grants_lookup
                ON protected_grants(app_id, source_key, operation, revoked_at);
            CREATE TABLE IF NOT EXISTS protected_user_sources (
                host TEXT PRIMARY KEY, created_at TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private DateTimeOffset Now() => _clock();
    private static string Stamp(DateTimeOffset at) => at.ToUniversalTime().ToString("O");

    /// <summary>
    /// Authorizes one capability for a host-derived caller identity. Ordinary
    /// capabilities pass immediately. Protected ones need a live grant whose
    /// scopes cover the request; otherwise the user is prompted (deny by
    /// default when no prompt UI exists or the user refuses).
    /// </summary>
    public async Task<bool> AuthorizeAsync(string callerAppId, ProtectedCapability capability)
    {
        if (!capability.IsProtected) return true;
        if (string.IsNullOrWhiteSpace(callerAppId)) return false;
        var grant = FindGrant(callerAppId, capability);
        if (grant is not null) return true;
        if (_prompt is null) return false;
        bool approved = await _prompt.AskAsync(new ProtectionPrompt(
            callerAppId, capability.SourceKey, capability.SourceLabel,
            capability.Operation, capability.OperationLabel, capability.Scopes));
        if (!approved) return false;
        InsertGrant(callerAppId, capability);
        return true;
    }

    private ProtectedGrantInfo? FindGrant(string appId, ProtectedCapability capability)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, app_id, source_key, source_label, operation, scopes_json, granted_at
            FROM protected_grants
            WHERE app_id = @app AND source_key = @src AND operation = @op AND revoked_at IS NULL
            ORDER BY granted_at DESC LIMIT 1
            """;
        command.Parameters.AddWithValue("@app", appId);
        command.Parameters.AddWithValue("@src", capability.SourceKey);
        command.Parameters.AddWithValue("@op", capability.Operation);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var info = new ProtectedGrantInfo(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), ParseScopes(reader.GetString(5)),
            DateTimeOffset.TryParse(reader.GetString(6), out var at) ? at : DateTimeOffset.MinValue);
        // Scope expansion needs a new approval: stored scopes must cover the ask.
        return capability.Scopes.All(s => info.Scopes.Contains(s, StringComparer.OrdinalIgnoreCase)) ? info : null;
    }

    private void InsertGrant(string appId, ProtectedCapability capability)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO protected_grants (id, app_id, source_key, source_label, operation, scopes_json, granted_at)
            VALUES (@id, @app, @src, @label, @op, @scopes, @now)
            """;
        command.Parameters.AddWithValue("@id", "grant_" + Guid.NewGuid().ToString("N")[..12]);
        command.Parameters.AddWithValue("@app", appId);
        command.Parameters.AddWithValue("@src", capability.SourceKey);
        command.Parameters.AddWithValue("@label", capability.SourceLabel);
        command.Parameters.AddWithValue("@op", capability.Operation);
        command.Parameters.AddWithValue("@scopes", JsonSerializer.Serialize(capability.Scopes));
        command.Parameters.AddWithValue("@now", Stamp(Now()));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ProtectedGrantInfo> ListGrants(string? appId = null)
    {
        var result = new List<ProtectedGrantInfo>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = appId is null
            ? "SELECT id, app_id, source_key, source_label, operation, scopes_json, granted_at FROM protected_grants WHERE revoked_at IS NULL ORDER BY granted_at DESC"
            : "SELECT id, app_id, source_key, source_label, operation, scopes_json, granted_at FROM protected_grants WHERE revoked_at IS NULL AND app_id = @app ORDER BY granted_at DESC";
        if (appId is not null) command.Parameters.AddWithValue("@app", appId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(new ProtectedGrantInfo(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), ParseScopes(reader.GetString(5)),
                DateTimeOffset.TryParse(reader.GetString(6), out var at) ? at : DateTimeOffset.MinValue));
        return result;
    }

    /// <summary>Immediate revocation of one grant. Connections/tokens are untouched.</summary>
    public bool Revoke(string grantId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE protected_grants SET revoked_at = @now WHERE id = @id AND revoked_at IS NULL";
        command.Parameters.AddWithValue("@now", Stamp(Now()));
        command.Parameters.AddWithValue("@id", grantId);
        return command.ExecuteNonQuery() == 1;
    }

    // ---------- user-marked protected sources ----------

    public IReadOnlyList<string> ListUserPatterns()
    {
        var result = new List<string>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT host FROM protected_user_sources ORDER BY host";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    public void AddUserPattern(string host)
    {
        host = host.Trim().ToLowerInvariant();
        if (host.Length == 0) return;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO protected_user_sources (host, created_at) VALUES (@host, @now)";
        command.Parameters.AddWithValue("@host", host);
        command.Parameters.AddWithValue("@now", Stamp(Now()));
        command.ExecuteNonQuery();
    }

    public void RemoveUserPattern(string host)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM protected_user_sources WHERE host = @host";
        command.Parameters.AddWithValue("@host", host.Trim().ToLowerInvariant());
        command.ExecuteNonQuery();
    }

    private static IReadOnlyList<string> ParseScopes(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>(); }
        catch (JsonException) { return new List<string>(); }
    }
}
