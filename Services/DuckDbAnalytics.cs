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

using DuckDB.NET.Data;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Embedded columnar analytics. DuckDB is used for aggregations over historical
/// fetch/usage events; SQLite remains the transactional store for apps and settings.
/// Analytics is best-effort: if the native engine is unavailable, the shell still runs.
/// </summary>
public sealed class DuckDbAnalytics : IDisposable
{
    private readonly string _path;
    private DuckDBConnection? _connection;
    private bool _ready;
    // H4: Record/Aggregate arrive from concurrent IPC tasks; DuckDBConnection is not thread-safe.
    private readonly object _gate = new();

    public bool IsReady => _ready;

    public DuckDbAnalytics(string? path = null) => _path = path ?? AppPaths.DuckDbPath;

    public bool Initialize()
    {
        try
        {
            _connection = new DuckDBConnection("Data Source=" + _path);
            _connection.Open();
            Execute(@"CREATE TABLE IF NOT EXISTS fetch_events (
                source_type VARCHAR, host VARCHAR, model_id VARCHAR, app_id VARCHAR,
                success BOOLEAN, elapsed_ms BIGINT, captured_at TIMESTAMP)");
            _ready = true;
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[duckdb] analytics disabled: {ex.Message}");
            _ready = false;
            return false;
        }
    }

    public void Record(FetchEvent item)
    {
        lock (_gate)
        {
        if (!_ready || _connection is null) return;
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = @"INSERT INTO fetch_events
                (source_type, host, model_id, app_id, success, elapsed_ms, captured_at)
                VALUES (?, ?, ?, ?, ?, ?, ?)";
            Add(command, item.SourceType);
            Add(command, item.Host);
            Add(command, item.ModelId);
            Add(command, item.AppId);
            Add(command, item.Success);
            Add(command, item.ElapsedMs);
            Add(command, DateTime.UtcNow);
            command.ExecuteNonQuery();
        }
        catch (Exception ex) { Console.Error.WriteLine($"[duckdb] insert failed: {ex.Message}"); }
        }
    }

    public List<(string Label, long Count, double AvgMs)> TopSources(int limit = 10) =>
        Aggregate("source_type", limit);

    public List<(string Label, long Count, double AvgMs)> TopHosts(int limit = 10) =>
        Aggregate("host", limit);

    public List<(string Label, long Count, double AvgMs)> ModelUsage(int limit = 10) =>
        Aggregate("model_id", limit);

    private List<(string Label, long Count, double AvgMs)> Aggregate(string column, int limit)
    {
        var result = new List<(string, long, double)>();
        if (!_ready || _connection is null) return result;

        // 'column' is chosen from fixed internal callers only, never user input.
        lock (_gate)
        {
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = $@"SELECT {column} AS label, COUNT(*) AS n, AVG(elapsed_ms) AS avg_ms
                FROM fetch_events GROUP BY {column} ORDER BY n DESC LIMIT ?";
            Add(command, Math.Clamp(limit, 1, 100));
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add((reader.GetString(0), reader.GetInt64(1), reader.IsDBNull(2) ? 0 : reader.GetDouble(2)));
        }
        catch (Exception ex) { Console.Error.WriteLine($"[duckdb] query failed: {ex.Message}"); }
        }
        return result;
    }

    private void Execute(string sql)
    {
        if (_connection is null) return;
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Add(DuckDBCommand command, object value) =>
        command.Parameters.Add(new DuckDBParameter(value ?? DBNull.Value));

    public void Dispose()
    {
        try { _connection?.Close(); _connection?.Dispose(); }
        catch { /* ignore */ }
        _ready = false;
    }
}
