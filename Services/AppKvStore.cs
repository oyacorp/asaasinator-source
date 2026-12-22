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

using System.Text;
using Microsoft.Data.Sqlite;

namespace asaasinator.Services;

/// <summary>
/// Per-app key/value storage behind the bridge messages storageGet, storageSet and
/// storageRemove (see shared/BRIDGE_API.md). Generated apps cannot use localStorage in
/// the sandboxed iframe, so ctx.storage goes through here. Keys are namespaced by appId.
/// Uses its own table in the same SQLite file and does not touch IStorageEngine.
/// </summary>
public sealed class AppKvStore
{
    public const int MaxKeyLength = 128;
    public const int MaxValueBytes = 256 * 1024;
    public const int MaxKeysPerApp = 500;

    private readonly string _connectionString;
    private readonly string? _initError;

    public AppKvStore(string? path = null)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        // A corrupt/unwritable profile database must not stop the shell before its
        // first window: remember the failure and report it per storage request.
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS asa_app_kv (
                    app_id TEXT NOT NULL,
                    key TEXT NOT NULL,
                    value TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    PRIMARY KEY (app_id, key)
                );";
            command.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            _initError = ex.Message;
            Console.Error.WriteLine($"[storage] app KV store unavailable: {ex.Message}");
        }
    }

    /// <summary>Reads a value. A missing key is success with a null value.</summary>
    public bool TryGet(string appId, string key, out string? value, out string? error)
    {
        value = null;
        if (_initError is not null) { error = _initError; return false; }
        if (!ValidateIds(appId, key, out error)) return false;
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM asa_app_kv WHERE app_id = @app AND key = @key";
            command.Parameters.AddWithValue("@app", appId);
            command.Parameters.AddWithValue("@key", key);
            value = command.ExecuteScalar() as string;
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public bool TrySet(string appId, string key, string value, out string? error)
    {
        if (_initError is not null) { error = _initError; return false; }
        if (!ValidateIds(appId, key, out error)) return false;
        if (Encoding.UTF8.GetByteCount(value) > MaxValueBytes)
        {
            error = $"value is larger than {MaxValueBytes / 1024} KB";
            return false;
        }
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            // P7: a single atomic statement closes the count-then-insert race.
            command.CommandText = @"INSERT INTO asa_app_kv (app_id, key, value, updated_at)
                SELECT @app, @key, @value, @updated
                WHERE (SELECT COUNT(*) FROM asa_app_kv WHERE app_id = @app) < @max
                   OR EXISTS (SELECT 1 FROM asa_app_kv WHERE app_id = @app AND key = @key)
                ON CONFLICT(app_id, key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at";
            command.Parameters.AddWithValue("@app", appId);
            command.Parameters.AddWithValue("@key", key);
            command.Parameters.AddWithValue("@value", value);
            command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("o"));
            command.Parameters.AddWithValue("@max", MaxKeysPerApp);
            if (command.ExecuteNonQuery() == 0)
            {
                error = $"this app already stores {MaxKeysPerApp} keys";
                return false;
            }
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    /// <summary>Deletes a key. Removing a key that does not exist is still success.</summary>
    public bool TryRemove(string appId, string key, out string? error)
    {
        if (_initError is not null) { error = _initError; return false; }
        if (!ValidateIds(appId, key, out error)) return false;
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM asa_app_kv WHERE app_id = @app AND key = @key";
            command.Parameters.AddWithValue("@app", appId);
            command.Parameters.AddWithValue("@key", key);
            command.ExecuteNonQuery();
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private static bool ValidateIds(string appId, string key, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > MaxKeyLength) { error = "appId is missing or too long"; return false; }
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength) { error = $"key is missing or longer than {MaxKeyLength} characters"; return false; }
        return true;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
