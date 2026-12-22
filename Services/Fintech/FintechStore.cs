// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using Microsoft.Data.Sqlite;

namespace asaasinator.Services;

/// <summary>Stored fintech connection row (references the generic OAuth connection).</summary>
public sealed record FintechConnectionRow(
    string ConnectionId, string ProviderCode, string Mode, string ConsentId,
    DateTimeOffset? LastPullAt, DateTimeOffset? LastSuccessAt, string LastError);

public sealed record StoredTransaction(
    string ExternalId, string AccountId, double Amount, string Currency,
    string BookingDate, string ValueDate, string Description, string Counterparty, string Direction);

/// <summary>
/// Financial persistence: connections (referencing oauth_connections), XS2A
/// consents, accounts, balances and idempotent transactions. Same table names
/// as the reference implementation.
/// </summary>
public sealed class FintechStore
{
    private readonly string _connectionString;

    public FintechStore(string? path = null)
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
            CREATE TABLE IF NOT EXISTS fintech_connections (
                connection_id TEXT PRIMARY KEY, provider_code TEXT NOT NULL, mode TEXT NOT NULL,
                consent_id TEXT NOT NULL DEFAULT '', last_pull_at TEXT NULL,
                last_success_at TEXT NULL, last_error TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS fintech_consents (
                id INTEGER PRIMARY KEY AUTOINCREMENT, connection_id TEXT NOT NULL,
                consent_id TEXT NOT NULL, status TEXT NOT NULL, scope TEXT NOT NULL DEFAULT '',
                valid_until TEXT NULL, raw_json TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS fintech_accounts (
                id INTEGER PRIMARY KEY AUTOINCREMENT, connection_id TEXT NOT NULL,
                external_id TEXT NOT NULL, iban TEXT NOT NULL DEFAULT '', name TEXT NOT NULL DEFAULT '',
                type TEXT NOT NULL DEFAULT '', currency TEXT NOT NULL DEFAULT '', raw_json TEXT NOT NULL DEFAULT '',
                UNIQUE(connection_id, external_id));
            CREATE TABLE IF NOT EXISTS fintech_balances (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL,
                connection_id TEXT NOT NULL, type TEXT NOT NULL, amount REAL NOT NULL,
                currency TEXT NOT NULL, last_change TEXT NOT NULL DEFAULT '', raw_json TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS fintech_transactions (
                id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL,
                connection_id TEXT NOT NULL, external_id TEXT NOT NULL, amount REAL NOT NULL,
                currency TEXT NOT NULL, booking_date TEXT NULL, value_date TEXT NULL,
                description TEXT NOT NULL DEFAULT '', counterparty TEXT NOT NULL DEFAULT '',
                direction TEXT NOT NULL, raw_json TEXT NOT NULL DEFAULT '',
                UNIQUE(connection_id, external_id));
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

    public void EnsureConnection(string connectionId, string providerCode, string mode)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO fintech_connections (connection_id, provider_code, mode)
            VALUES (@id, @code, @mode)
            ON CONFLICT(connection_id) DO NOTHING
            """;
        command.Parameters.AddWithValue("@id", connectionId);
        command.Parameters.AddWithValue("@code", providerCode);
        command.Parameters.AddWithValue("@mode", mode);
        command.ExecuteNonQuery();
    }

    public FintechConnectionRow? GetConnection(string connectionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT connection_id, provider_code, mode, consent_id, last_pull_at, last_success_at, last_error
            FROM fintech_connections WHERE connection_id = @id
            """;
        command.Parameters.AddWithValue("@id", connectionId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new FintechConnectionRow(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            ParseStamp(reader.IsDBNull(4) ? null : reader.GetString(4)),
            ParseStamp(reader.IsDBNull(5) ? null : reader.GetString(5)),
            reader.GetString(6));
    }

    public IReadOnlyList<FintechConnectionRow> ListConnections()
    {
        var rows = new List<FintechConnectionRow>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT connection_id, provider_code, mode, consent_id, last_pull_at, last_success_at, last_error
            FROM fintech_connections ORDER BY connection_id
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new FintechConnectionRow(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                ParseStamp(reader.IsDBNull(4) ? null : reader.GetString(4)),
                ParseStamp(reader.IsDBNull(5) ? null : reader.GetString(5)),
                reader.GetString(6)));
        return rows;
    }

    public void SetConsentId(string connectionId, string consentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE fintech_connections SET consent_id = @cid WHERE connection_id = @id";
        command.Parameters.AddWithValue("@cid", consentId);
        command.Parameters.AddWithValue("@id", connectionId);
        command.ExecuteNonQuery();
    }

    public void TouchSync(string connectionId, bool ok, string error, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = ok
            ? "UPDATE fintech_connections SET last_pull_at = @now, last_success_at = @now, last_error = '' WHERE connection_id = @id"
            : "UPDATE fintech_connections SET last_pull_at = @now, last_error = @err WHERE connection_id = @id";
        command.Parameters.AddWithValue("@now", Stamp(now));
        command.Parameters.AddWithValue("@err", error);
        command.Parameters.AddWithValue("@id", connectionId);
        command.ExecuteNonQuery();
    }

    public void InsertConsent(string connectionId, string consentId, string status, string scope, string? validUntil, string rawJson, DateTimeOffset now)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO fintech_consents (connection_id, consent_id, status, scope, valid_until, raw_json, created_at)
            VALUES (@conn, @cid, @status, @scope, @until, @raw, @now)
            """;
        command.Parameters.AddWithValue("@conn", connectionId);
        command.Parameters.AddWithValue("@cid", consentId);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@scope", scope);
        command.Parameters.AddWithValue("@until", (object?)validUntil ?? DBNull.Value);
        command.Parameters.AddWithValue("@raw", rawJson);
        command.Parameters.AddWithValue("@now", Stamp(now));
        command.ExecuteNonQuery();
    }

    public void UpdateConsentStatus(string consentId, string status)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE fintech_consents SET status = @status WHERE consent_id = @cid";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@cid", consentId);
        command.ExecuteNonQuery();
    }

    public string? GetConsentStatus(string consentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT status FROM fintech_consents WHERE consent_id = @cid ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("@cid", consentId);
        return command.ExecuteScalar() as string;
    }

    /// <summary>Upserts accounts; returns external_id → local id map.</summary>
    public Dictionary<string, long> UpsertAccounts(string connectionId, IReadOnlyList<NormalizedAccount> accounts)
    {
        var map = new Dictionary<string, long>(StringComparer.Ordinal);
        using var connection = Open();
        foreach (var account in accounts)
        {
            long id;
            using (var existing = connection.CreateCommand())
            {
                existing.CommandText = "SELECT id FROM fintech_accounts WHERE connection_id = @conn AND external_id = @ext LIMIT 1";
                existing.Parameters.AddWithValue("@conn", connectionId);
                existing.Parameters.AddWithValue("@ext", account.ExternalId);
                var found = existing.ExecuteScalar();
                if (found is not null)
                {
                    id = Convert.ToInt64(found);
                    using var update = connection.CreateCommand();
                    update.CommandText = """
                        UPDATE fintech_accounts SET iban = @iban, name = @name, type = @type,
                            currency = @currency, raw_json = @raw WHERE id = @id
                        """;
                    update.Parameters.AddWithValue("@iban", account.Iban);
                    update.Parameters.AddWithValue("@name", account.Name);
                    update.Parameters.AddWithValue("@type", account.Type);
                    update.Parameters.AddWithValue("@currency", account.Currency);
                    update.Parameters.AddWithValue("@raw", account.RawJson);
                    update.Parameters.AddWithValue("@id", id);
                    update.ExecuteNonQuery();
                }
                else
                {
                    using var insert = connection.CreateCommand();
                    insert.CommandText = """
                        INSERT INTO fintech_accounts (connection_id, external_id, iban, name, type, currency, raw_json)
                        VALUES (@conn, @ext, @iban, @name, @type, @currency, @raw);
                        SELECT last_insert_rowid();
                        """;
                    insert.Parameters.AddWithValue("@conn", connectionId);
                    insert.Parameters.AddWithValue("@ext", account.ExternalId);
                    insert.Parameters.AddWithValue("@iban", account.Iban);
                    insert.Parameters.AddWithValue("@name", account.Name);
                    insert.Parameters.AddWithValue("@type", account.Type);
                    insert.Parameters.AddWithValue("@currency", account.Currency);
                    insert.Parameters.AddWithValue("@raw", account.RawJson);
                    id = Convert.ToInt64(insert.ExecuteScalar());
                }
            }
            map[account.ExternalId] = id;
        }
        return map;
    }

    public void InsertBalances(string connectionId, long accountDbId, IReadOnlyList<NormalizedBalance> balances)
    {
        using var connection = Open();
        foreach (var balance in balances)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO fintech_balances (account_id, connection_id, type, amount, currency, last_change, raw_json)
                VALUES (@acc, @conn, @type, @amount, @currency, @change, @raw)
                """;
            command.Parameters.AddWithValue("@acc", accountDbId);
            command.Parameters.AddWithValue("@conn", connectionId);
            command.Parameters.AddWithValue("@type", balance.Type);
            command.Parameters.AddWithValue("@amount", balance.Amount);
            command.Parameters.AddWithValue("@currency", balance.Currency);
            command.Parameters.AddWithValue("@change", balance.LastChange);
            command.Parameters.AddWithValue("@raw", balance.RawJson);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Idempotent insert by (connection_id, external_id); returns stored count.</summary>
    public int InsertTransactions(string connectionId, long accountDbId, IReadOnlyList<NormalizedTransaction> transactions)
    {
        int stored = 0;
        using var connection = Open();
        foreach (var tx in transactions)
        {
            using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT id FROM fintech_transactions WHERE connection_id = @conn AND external_id = @ext LIMIT 1";
            exists.Parameters.AddWithValue("@conn", connectionId);
            exists.Parameters.AddWithValue("@ext", tx.ExternalId);
            if (exists.ExecuteScalar() is not null) continue;
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO fintech_transactions (account_id, connection_id, external_id, amount, currency,
                    booking_date, value_date, description, counterparty, direction, raw_json)
                VALUES (@acc, @conn, @ext, @amount, @currency, @book, @val, @desc, @cp, @dir, @raw)
                """;
            insert.Parameters.AddWithValue("@acc", accountDbId);
            insert.Parameters.AddWithValue("@conn", connectionId);
            insert.Parameters.AddWithValue("@ext", tx.ExternalId);
            insert.Parameters.AddWithValue("@amount", tx.Amount);
            insert.Parameters.AddWithValue("@currency", tx.Currency);
            insert.Parameters.AddWithValue("@book", tx.BookingDate.Length == 0 ? DBNull.Value : tx.BookingDate);
            insert.Parameters.AddWithValue("@val", tx.ValueDate.Length == 0 ? DBNull.Value : tx.ValueDate);
            insert.Parameters.AddWithValue("@desc", tx.Description.Length > 255 ? tx.Description[..255] : tx.Description);
            insert.Parameters.AddWithValue("@cp", tx.Counterparty);
            insert.Parameters.AddWithValue("@dir", tx.Direction);
            insert.Parameters.AddWithValue("@raw", tx.RawJson);
            if (insert.ExecuteNonQuery() == 1) stored++;
        }
        return stored;
    }

    public IReadOnlyList<StoredTransaction> ListTransactions(string? connectionId, int limit)
    {
        limit = Math.Clamp(limit, 1, 500);
        var rows = new List<StoredTransaction>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = connectionId is null
            ? "SELECT t.external_id, a.external_id, t.amount, t.currency, COALESCE(t.booking_date,''), COALESCE(t.value_date,''), t.description, t.counterparty, t.direction FROM fintech_transactions t LEFT JOIN fintech_accounts a ON a.id = t.account_id ORDER BY t.id DESC LIMIT @limit"
            : "SELECT t.external_id, a.external_id, t.amount, t.currency, COALESCE(t.booking_date,''), COALESCE(t.value_date,''), t.description, t.counterparty, t.direction FROM fintech_transactions t LEFT JOIN fintech_accounts a ON a.id = t.account_id WHERE t.connection_id = @conn ORDER BY t.id DESC LIMIT @limit";
        if (connectionId is not null) command.Parameters.AddWithValue("@conn", connectionId);
        command.Parameters.AddWithValue("@limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new StoredTransaction(
                reader.GetString(0), reader.IsDBNull(1) ? "" : reader.GetString(1),
                reader.GetDouble(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.GetString(6), reader.GetString(7), reader.GetString(8)));
        return rows;
    }

    public IReadOnlyList<NormalizedAccount> ListAccounts(string connectionId)
    {
        var rows = new List<NormalizedAccount>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT external_id, iban, name, type, currency, raw_json FROM fintech_accounts
            WHERE connection_id = @conn ORDER BY id
            """;
        command.Parameters.AddWithValue("@conn", connectionId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string external = reader.GetString(0);
            rows.Add(new NormalizedAccount(external, external, reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), "", reader.GetString(5)));
        }
        return rows;
    }
}
