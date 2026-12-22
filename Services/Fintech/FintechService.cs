// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace asaasinator.Services;

/// <summary>
/// High-level financial service used by the bridge: connect (generic OAuth +
/// XS2A consent), sync accounts/balances/transactions into the shared model,
/// list connections and transactions, revoke. Normalization mirrors the
/// reference implementation field for field (official BOI/XS2A payloads).
/// Mode is sandbox by default; live stays behind env configuration + TODO
/// certificates (FISP license required, out of scope).
/// </summary>
public sealed class FintechService
{
    private readonly OAuthService _oauth;
    private readonly OAuthStore _audit;
    private readonly FintechStore _store;
    private readonly IReadOnlyDictionary<string, IFintechAdapter> _adapters;
    private readonly Xs2aConsentService _consents;
    private readonly ProtectedAccessService? _protection;

    public FintechService(OAuthService oauth, OAuthStore audit, FintechStore store, FintechTransport transport,
        ProtectedAccessService? protection = null)
    {
        _oauth = oauth;
        _audit = audit;
        _store = store;
        _protection = protection;
        _adapters = FintechAdapters.CreateAll(transport);
        _consents = new Xs2aConsentService(oauth, audit, store, _adapters);
        // After OAuth completes (browser callback or instant sandbox), create the
        // XS2A consent and run the first sync automatically.
        _oauth.OnConnected = connectionId => _ = AutoAfterConnectAsync(connectionId);
    }

    public Xs2aConsentService Consents => _consents;

    /// <summary>Starts generic OAuth for a provider; consent+sync follow via OnConnected.</summary>
    public async Task<OAuthBeginResult> ConnectAsync(string providerCode, string displayName, string? callerAppId = null)
    {
        var meta = FintechProviders.Get(providerCode);
        if (meta is null) return new OAuthBeginResult(false, "", null, "Unknown provider.");
        if (callerAppId is not null && _protection is not null)
        {
            var cap = ProtectedRegistry.ClassifyFintech(
                $"provider:{providerCode}", meta.Name, "connect",
                new[] { "accounts", "balances", "transactions" });
            if (!await _protection.AuthorizeAsync(callerAppId, cap))
                return new OAuthBeginResult(false, "", null, "Protected provider requires user approval.");
        }
        var begin = _oauth.BeginConnect(providerCode, displayName);
        if (!begin.Ok) return begin;
        _store.EnsureConnection(begin.ConnectionId, providerCode, "sandbox");
        return begin;
    }

    private string ConnectionLabel(string connectionId)
    {
        var info = _oauth.GetConnection(connectionId);
        var row = _store.GetConnection(connectionId);
        string name = info?.DisplayName ?? row?.ProviderCode ?? "connection";
        return $"Bank connection {name}";
    }

    private async Task<bool> AuthorizeConnectionAsync(string? callerAppId, string connectionId, string operation, string[] scopes)
    {
        if (callerAppId is null || _protection is null) return true;
        var cap = ProtectedRegistry.ClassifyFintech(
            $"connection:{connectionId}", ConnectionLabel(connectionId), operation, scopes);
        return await _protection.AuthorizeAsync(callerAppId, cap);
    }

    private async Task AutoAfterConnectAsync(string connectionId)
    {
        try
        {
            var row = _store.GetConnection(connectionId);
            if (row is null)
            {
                var info = _oauth.GetConnection(connectionId);
                if (info is null) return;
                _store.EnsureConnection(connectionId, info.ProviderCode, "sandbox");
                row = _store.GetConnection(connectionId);
                if (row is null) return;
            }
            if (row.ConsentId.Length == 0)
                await _consents.CreateAsync(connectionId);
            var sync = await SyncAsync(connectionId, null, null);
            if (!sync.Ok) Console.Error.WriteLine($"[fintech] first sync failed for {connectionId}: {sync.Error}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[fintech] post-connect flow failed: {ex.Message}");
        }
    }

    public async Task<FintechSyncResult> SyncAsync(string connectionId, string? from, string? to, string? callerAppId = null)
    {
        var started = DateTimeOffset.UtcNow;
        if (!await AuthorizeConnectionAsync(callerAppId, connectionId, "sync", new[] { "accounts", "balances", "transactions" }))
            return new FintechSyncResult(false, 0, 0, 0, "protected_source_requires_approval");
        var row = _store.GetConnection(connectionId);
        if (row is null)
        {
            var info = _oauth.GetConnection(connectionId);
            if (info is not null)
            {
                _store.EnsureConnection(connectionId, info.ProviderCode, "sandbox");
                row = _store.GetConnection(connectionId);
            }
        }
        if (row is null) return new FintechSyncResult(false, 0, 0, 0, "unknown_connection");
        string? token = await _oauth.EnsureTokenAsync(connectionId);
        if (token is null && row.Mode != "sandbox")
            return new FintechSyncResult(false, 0, 0, 0, "token_unavailable");
        var (ctx, adapter, buildError) = await FintechContextBuilder.BuildAsync(_oauth, _store, _adapters, connectionId);
        if (ctx is null || adapter is null) return new FintechSyncResult(false, 0, 0, 0, buildError);

        var accounts = await adapter.AccountsAsync(ctx);
        if (accounts is null)
        {
            _store.TouchSync(connectionId, false, "accounts_failed", DateTimeOffset.UtcNow);
            return new FintechSyncResult(false, 0, 0, 0, "accounts_failed");
        }
        var map = _store.UpsertAccounts(connectionId, accounts);
        int balancesCount = 0, transactionsCount = 0;
        foreach (var account in accounts)
        {
            if (!map.TryGetValue(account.ExternalId, out long dbId) || dbId <= 0) continue;
            var balances = await adapter.BalancesAsync(ctx, account.ExternalId);
            if (balances is not null)
            {
                _store.InsertBalances(connectionId, dbId, balances);
                balancesCount += balances.Count;
            }
            var transactions = await adapter.TransactionsAsync(ctx, account.ExternalId,
                from ?? DateTimeOffset.UtcNow.AddDays(-30).ToString("yyyy-MM-dd"),
                to ?? DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"), "booked");
            if (transactions is not null)
                transactionsCount += _store.InsertTransactions(connectionId, dbId, transactions);
        }
        _store.TouchSync(connectionId, true, "", DateTimeOffset.UtcNow);
        _audit.Audit("sync_complete",
            $"accounts={accounts.Count} balances={balancesCount} tx={transactionsCount} ms={(int)(DateTimeOffset.UtcNow - started).TotalMilliseconds}",
            connectionId, DateTimeOffset.UtcNow);
        return new FintechSyncResult(true, accounts.Count, balancesCount, transactionsCount, "");
    }

    /// <summary>Revokes the XS2A consent (best effort), then disconnects OAuth (deletes secrets).</summary>
    public async Task<bool> RevokeAsync(string connectionId, string? callerAppId = null)
    {
        if (!await AuthorizeConnectionAsync(callerAppId, connectionId, "disconnect", Array.Empty<string>()))
            return false;
        try { await _consents.RevokeAsync(connectionId); } catch (Exception ex) { Console.Error.WriteLine($"[fintech] consent revoke: {ex.Message}"); }
        await _oauth.DisconnectAsync(connectionId);
        return true;
    }

    /// <summary>Gated transaction read (including cached rows): external callers need a read grant.</summary>
    public async Task<(bool Ok, IReadOnlyList<StoredTransaction> Items, string Error)> TransactionsAsync(
        string? connectionId, int limit, string? callerAppId = null)
    {
        if (callerAppId is not null && connectionId is not null)
        {
            if (!await AuthorizeConnectionAsync(callerAppId, connectionId, "read", new[] { "transactions" }))
                return (false, Array.Empty<StoredTransaction>(), "protected_source_requires_approval");
        }
        return (true, Transactions(connectionId, limit), "");
    }

    public async Task<IReadOnlyList<FintechConnectionInfo>> ListConnectionsAsync()
    {
        var result = new List<FintechConnectionInfo>();
        foreach (var row in _store.ListConnections())
        {
            var info = _oauth.GetConnection(row.ConnectionId);
            string consentStatus = row.ConsentId.Length == 0 ? "none" : await _consents.StatusAsync(row.ConnectionId);
            result.Add(new FintechConnectionInfo(
                row.ConnectionId, row.ProviderCode,
                info?.DisplayName ?? row.ProviderCode,
                info?.Status ?? "unknown", row.Mode, consentStatus, info?.TokenExpiresAt));
        }
        return result;
    }

    public IReadOnlyList<StoredTransaction> Transactions(string? connectionId, int limit) =>
        _store.ListTransactions(connectionId, limit);

    public IReadOnlyList<NormalizedAccount> Accounts(string connectionId) =>
        _store.ListAccounts(connectionId);
}

/// <summary>
/// Official-payload → normalized-model mapping. Faithful port of the reference
/// normalizers (field names from the BOI Implementation Guidelines v1.6 YAML).
/// </summary>
internal static class FintechNormalizers
{
    private const string DefaultCurrency = "ILS";

    private static string Str(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
            if (obj.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
                if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
            }
        return "";
    }

    private static JsonElement? Arr(JsonElement response, string direct, string nested)
    {
        if (response.TryGetProperty(direct, out var d)) return d;
        if (response.TryGetProperty("data", out var data) && data.TryGetProperty(nested, out var n)) return n;
        return null;
    }

    private static string RawOf(JsonElement value) => value.GetRawText();

    /// <summary>Official payloads send amounts as JSON strings ("4210.50") or numbers.</summary>
    private static double ParseAmount(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double parsed))
            return parsed;
        return 0;
    }

    public static IReadOnlyList<NormalizedAccount> NormalizeAccounts(string providerCode, JsonElement response)
    {
        var outList = new List<NormalizedAccount>();
        var items = Arr(response, "accounts", "accounts");
        if (items is null || items.Value.ValueKind != JsonValueKind.Array) return outList;
        foreach (var account in items.Value.EnumerateArray())
        {
            if (account.ValueKind != JsonValueKind.Object) continue;
            string id = Str(account, "resourceId", "accountId", "id", "iban");
            if (id.Length == 0) continue;
            string name = Str(account, "name", "description");
            outList.Add(new NormalizedAccount(
                Id: id, ExternalId: id, Iban: Str(account, "iban"), Name: name,
                Type: Str(account, "accountType"),
                Currency: (Str(account, "currency").Length == 0 ? DefaultCurrency : Str(account, "currency")).ToUpperInvariant(),
                ProviderCode: providerCode, RawJson: RawOf(account)));
        }
        return outList;
    }

    public static IReadOnlyList<NormalizedBalance> NormalizeBalances(JsonElement response, string accountId)
    {
        var outList = new List<NormalizedBalance>();
        var items = Arr(response, "balances", "balances");
        if (items is null || items.Value.ValueKind != JsonValueKind.Array) return outList;
        foreach (var balance in items.Value.EnumerateArray())
        {
            if (balance.ValueKind != JsonValueKind.Object) continue;
            var amountEl = balance.TryGetProperty("amount", out var a) ? a : default;
            double amount = 0;
            string currency = DefaultCurrency;
            if (amountEl.ValueKind == JsonValueKind.Object)
            {
                amount = amountEl.TryGetProperty("amount", out var v) ? ParseAmount(v) : 0;
                currency = Str(amountEl, "currency");
            }
            else amount = ParseAmount(amountEl);
            string type = Str(balance, "balanceType");
            outList.Add(new NormalizedBalance(
                AccountId: accountId, Type: type.Length == 0 ? "closing" : type,
                Amount: amount, Currency: (currency.Length == 0 ? DefaultCurrency : currency).ToUpperInvariant(),
                LastChange: Str(balance, "lastChangeDateTime"), RawJson: RawOf(balance)));
        }
        return outList;
    }

    public static IReadOnlyList<NormalizedTransaction> NormalizeTransactions(
        string providerCode, JsonElement response, string accountId)
    {
        var outList = new List<NormalizedTransaction>();
        JsonElement? report = Arr(response, "transactions", "transactions");
        if (report is null || report.Value.ValueKind != JsonValueKind.Object) return outList;
        foreach (string bucket in new[] { "booked", "pending" })
        {
            if (!report.Value.TryGetProperty(bucket, out var items) || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var tx in items.EnumerateArray())
            {
                if (tx.ValueKind != JsonValueKind.Object) continue;
                var amountEl = tx.TryGetProperty("transactionAmount", out var ta) ? ta
                    : tx.TryGetProperty("amount", out var am) ? am : default;
                double value = 0;
                string currency = DefaultCurrency;
                if (amountEl.ValueKind == JsonValueKind.Object)
                {
                    value = amountEl.TryGetProperty("amount", out var v) ? ParseAmount(v) : 0;
                    currency = Str(amountEl, "currency");
                }
                else value = ParseAmount(amountEl);

                string description = Str(tx, "remittanceInformationUnstructured", "remittanceInformationStructured", "description");
                if (description.Length == 0) description = "Bank transaction";
                string counterparty = Str(tx, "creditorName", "debtorName");
                string external = Str(tx, "transactionId", "entryReference");
                if (external.Length == 0)
                    external = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(RawOf(tx)))).ToLowerInvariant();
                string indicator = Str(tx, "creditDebitIndicator");
                string direction = value < 0 || (bucket == "booked" && indicator == "DBIT") ? "debit" : "credit";

                var raw = JsonNode.Parse(RawOf(tx))?.AsObject() ?? new JsonObject();
                raw["_bucket"] = bucket;

                outList.Add(new NormalizedTransaction(
                    ExternalId: $"{(providerCode.Length == 0 ? "ob" : providerCode)}:{external}",
                    AccountId: accountId,
                    Amount: Math.Abs(value),
                    Currency: (currency.Length == 0 ? DefaultCurrency : currency).ToUpperInvariant(),
                    BookingDate: Str(tx, "bookingDate"),
                    ValueDate: Str(tx, "valueDate"),
                    Description: description,
                    Counterparty: counterparty,
                    Direction: direction,
                    RawJson: raw.ToJsonString()));
            }
        }
        return outList;
    }
}
