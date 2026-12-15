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
using Microsoft.Data.Sqlite;

namespace asaasinator.Services;

public sealed record FeedGrant(
    string Id, string Name, string SourceApp, string DestApp,
    string FieldsJson, string Status, string CreatedAt);

/// <summary>
/// Named JSON feeds over the existing app RPC. A grant exists only when BOTH sides
/// explicitly approve; reads never carry credentials or unrelated stored data.
/// </summary>
public sealed class FeedService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _connectionString;

    public FeedService(string? path = null)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path ?? AppPaths.SQLitePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"CREATE TABLE IF NOT EXISTS asa_feed_grants (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, source_app TEXT NOT NULL, dest_app TEXT NOT NULL,
            fields_json TEXT NOT NULL, source_approved INTEGER DEFAULT 0, dest_approved INTEGER DEFAULT 0,
            revoked INTEGER DEFAULT 0, created_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS asa_feed_payloads (
            grant_id TEXT PRIMARY KEY, payload TEXT NOT NULL, updated_at TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public List<FeedGrant> List()
    {
        var result = new List<FeedGrant>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM asa_feed_grants ORDER BY created_at DESC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            bool revoked = reader.GetInt32(reader.GetOrdinal("revoked")) == 1;
            bool source = reader.GetInt32(reader.GetOrdinal("source_approved")) == 1;
            bool dest = reader.GetInt32(reader.GetOrdinal("dest_approved")) == 1;
            string status = revoked ? "revoked" : (source && dest ? "active" : "pending");
            result.Add(new FeedGrant(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), status, reader.GetString(7)));
        }
        return result;
    }

    public FeedGrant Propose(string name, string sourceApp, string destApp, IEnumerable<string> fields)
    {
        var grant = new FeedGrant(
            "feed_" + Guid.NewGuid().ToString("N")[..10], name, sourceApp, destApp,
            JsonSerializer.Serialize(fields.Distinct().ToArray(), Json), "pending", DateTime.UtcNow.ToString("O"));
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO asa_feed_grants
            (id,name,source_app,dest_app,fields_json,source_approved,dest_approved,revoked,created_at)
            VALUES (@id,@name,@source,@dest,@fields,0,0,0,@created)";
        command.Parameters.AddWithValue("@id", grant.Id);
        command.Parameters.AddWithValue("@name", grant.Name);
        command.Parameters.AddWithValue("@source", grant.SourceApp);
        command.Parameters.AddWithValue("@dest", grant.DestApp);
        command.Parameters.AddWithValue("@fields", grant.FieldsJson);
        command.Parameters.AddWithValue("@created", grant.CreatedAt);
        command.ExecuteNonQuery();
        return grant;
    }

    public bool Approve(string id, string side, string appName)
    {
        string column = side == "source" ? "source_approved" : side == "dest" ? "dest_approved" : string.Empty;
        if (column.Length == 0) return false;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE asa_feed_grants SET {column} = 1 WHERE id = @id AND " +
                              (side == "source" ? "source_app" : "dest_app") + " = @app AND revoked = 0";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@app", appName);
        return command.ExecuteNonQuery() > 0;
    }

    public bool Revoke(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE asa_feed_grants SET revoked = 1 WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public bool Publish(string id, string sourceApp, JsonElement data)
    {
        var grant = Find(id);
        if (grant is null || grant.Status != "active" || grant.SourceApp != sourceApp) return false;

        // Keep only declared fields; never forward credentials or extra properties.
        string[] fields = JsonSerializer.Deserialize<string[]>(grant.FieldsJson, Json) ?? Array.Empty<string>();
        var allowed = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (data.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<Dictionary<string, object?>>();
            foreach (var item in data.EnumerateArray())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (string field in fields)
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty(field, out var value))
                        row[field] = value.Clone();
                rows.Add(row);
            }
            using var memory = new MemoryStream();
            JsonSerializer.Serialize(memory, rows, Json);
            return Store(grant.Id, Encoding.UTF8.GetString(memory.ToArray()));
        }

        // Object payloads are the common case: copy the declared fields instead of
        // dropping everything (the array branch below already does this per row).
        if (data.ValueKind == JsonValueKind.Object)
            foreach (string field in fields)
                if (data.TryGetProperty(field, out var value))
                    allowed[field] = value.Clone();

        using var stream = new MemoryStream();
        JsonSerializer.Serialize(stream, allowed, Json);
        return Store(grant.Id, Encoding.UTF8.GetString(stream.ToArray()));
    }

    public JsonElement? Read(string id, string destApp)
    {
        var grant = Find(id);
        if (grant is null || grant.Status != "active" || grant.DestApp != destApp) return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM asa_feed_payloads WHERE grant_id = @id";
        command.Parameters.AddWithValue("@id", id);
        string? payload = command.ExecuteScalar() as string;
        if (payload is null) return null;
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.Clone();
    }

    private bool Store(string id, string payload)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO asa_feed_payloads (grant_id,payload,updated_at) VALUES (@id,@payload,@time)
            ON CONFLICT(grant_id) DO UPDATE SET payload=excluded.payload, updated_at=excluded.updated_at";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@payload", payload);
        command.Parameters.AddWithValue("@time", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
        return true;
    }

    /// <summary>
    /// Resolves a feed by name for a specific app on a specific side. When two
    /// active grants share a name, the caller's app selects its own grant instead
    /// of silently picking the newest one.
    /// </summary>
    public FeedGrant? FindActiveByName(string name, string? sourceApp = null, string? destApp = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        string sql = "SELECT id FROM asa_feed_grants WHERE name = @name AND revoked = 0";
        if (sourceApp is not null) sql += " AND source_app = @source";
        if (destApp is not null) sql += " AND dest_app = @dest";
        sql += " ORDER BY created_at DESC LIMIT 1";
        command.CommandText = sql;
        command.Parameters.AddWithValue("@name", name);
        if (sourceApp is not null) command.Parameters.AddWithValue("@source", sourceApp);
        if (destApp is not null) command.Parameters.AddWithValue("@dest", destApp);
        string? id = command.ExecuteScalar() as string;
        if (id is null) return null;
        var grant = Find(id);
        return grant is not null && grant.Status == "active" ? grant : null;
    }

    private FeedGrant? Find(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM asa_feed_grants WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        bool revoked = reader.GetInt32(reader.GetOrdinal("revoked")) == 1;
        bool source = reader.GetInt32(reader.GetOrdinal("source_approved")) == 1;
        bool dest = reader.GetInt32(reader.GetOrdinal("dest_approved")) == 1;
        return new FeedGrant(id, reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), revoked ? "revoked" : source && dest ? "active" : "pending", reader.GetString(7));
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
