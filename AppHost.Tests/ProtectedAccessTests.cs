// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public sealed class QueuePrompt : IProtectionPrompt
{
    public Queue<bool> Decisions { get; } = new();
    public List<ProtectionPrompt> Asked { get; } = new();
    public Task<bool> AskAsync(ProtectionPrompt prompt)
    {
        Asked.Add(prompt);
        return Task.FromResult(Decisions.Count > 0 && Decisions.Dequeue());
    }
}

public class ProtectedAccessTests
{
    private static string Db() => Path.Combine(Path.GetTempPath(), "asa-prot-" + Guid.NewGuid().ToString("N") + ".db");

    private static (OAuthService Oauth, FintechService Fintech, FintechStore Store, ProtectedAccessService Protection, FakeCredentialStore Creds)
        Stack(QueuePrompt prompt)
    {
        FintechProviders.RegisterOAuthProviders();
        string db = Db();
        var creds = new FakeCredentialStore();
        var audit = new OAuthStore(db);
        var oauth = new OAuthService(audit, creds, new HttpClient(new StubHttpHandler()));
        var store = new FintechStore(db);
        var protection = new ProtectedAccessService(db, prompt);
        var fintech = new FintechService(oauth, audit, store,
            new FintechTransport(audit, new HttpClient(new StubHttpHandler())), protection);
        return (oauth, fintech, store, protection, creds);
    }

    private static async Task WaitForTransactions(FintechStore store, string connectionId, int expected)
    {
        for (int i = 0; i < 50 && store.ListTransactions(connectionId, 10).Count < expected; i++)
            await Task.Delay(100);
    }

    [Fact]
    public async Task Public_read_stays_ordinary_without_prompt()
    {
        var prompt = new QueuePrompt();
        var protection = new ProtectedAccessService(Db(), prompt);
        var cap = ProtectedRegistry.ClassifyFetch("https://api.coingecko.com/api/v3/coins/markets", protection.ListUserPatterns());
        Assert.False(cap.IsProtected);
        Assert.True(await protection.AuthorizeAsync("some-app", cap));
        Assert.Empty(prompt.Asked);
    }

    [Fact]
    public async Task Unknown_and_banking_denied_by_default()
    {
        var prompt = new QueuePrompt(); // empty queue = deny everything
        var protection = new ProtectedAccessService(Db(), prompt);
        var unknown = ProtectedRegistry.ClassifyFetch("https://unknown.example/data", protection.ListUserPatterns());
        Assert.True(unknown.IsProtected);
        Assert.False(await protection.AuthorizeAsync("app-a", unknown));

        var banking = ProtectedRegistry.ClassifyFintech("connection:c1", "Bank connection Demo", "read", new[] { "transactions" });
        Assert.True(banking.IsProtected);
        Assert.False(await protection.AuthorizeAsync("app-a", banking));

        var noPrompt = new ProtectedAccessService(Db(), null);
        Assert.False(await noPrompt.AuthorizeAsync("app-a", banking));
    }

    [Fact]
    public async Task Denial_stays_denied_and_is_asked_again()
    {
        var prompt = new QueuePrompt();
        var protection = new ProtectedAccessService(Db(), prompt);
        var cap = ProtectedRegistry.ClassifyFintech("connection:c1", "Bank connection Demo", "read", new[] { "transactions" });
        Assert.False(await protection.AuthorizeAsync("app-a", cap));
        Assert.False(await protection.AuthorizeAsync("app-a", cap));
        Assert.Equal(2, prompt.Asked.Count);
        Assert.Empty(protection.ListGrants());
    }

    [Fact]
    public async Task Approval_is_scoped_to_app_connection_and_operation()
    {
        var prompt = new QueuePrompt();
        var (oauth, fintech, store, _, _) = Stack(prompt);
        prompt.Decisions.Enqueue(true); // connect (provider sandbox)
        var begin = await fintech.ConnectAsync("sandbox", "Demo", "app-a");
        Assert.True(begin.Ok, begin.Error);
        string conn = begin.ConnectionId;
        await WaitForTransactions(store, conn, 2);

        prompt.Decisions.Enqueue(true); // read grant for app-a
        var (okRead, items, _) = await fintech.TransactionsAsync(conn, 50, "app-a");
        Assert.True(okRead);
        Assert.Equal(2, items.Count);
        int askedAfterGrant = prompt.Asked.Count;

        // Same app + same read: cached grant, no new prompt.
        var (okAgain, _, _) = await fintech.TransactionsAsync(conn, 50, "app-a");
        Assert.True(okAgain);
        Assert.Equal(askedAfterGrant, prompt.Asked.Count);

        // Sync is a different operation: read approval does not permit it.
        prompt.Decisions.Enqueue(false);
        var sync = await fintech.SyncAsync(conn, null, null, "app-a");
        Assert.False(sync.Ok);
        Assert.Contains("protected", sync.Error);

        // Disconnect is protected too and not covered by the read grant.
        prompt.Decisions.Enqueue(false);
        Assert.False(await fintech.RevokeAsync(conn, "app-a"));
        Assert.NotNull(oauth.GetConnection(conn)); // bank connection untouched
        oauth.Dispose();
    }

    [Fact]
    public async Task Second_app_is_denied_even_when_first_is_approved()
    {
        var prompt = new QueuePrompt();
        var (_, fintech, store, _, _) = Stack(prompt);
        prompt.Decisions.Enqueue(true); // connect app-a
        var begin = await fintech.ConnectAsync("sandbox", "Demo", "app-a");
        Assert.True(begin.Ok, begin.Error);
        string conn = begin.ConnectionId;
        await WaitForTransactions(store, conn, 2);

        prompt.Decisions.Enqueue(true); // read grant app-a only
        Assert.True((await fintech.TransactionsAsync(conn, 50, "app-a")).Ok);

        prompt.Decisions.Enqueue(false); // app-b asks, user denies
        var (okB, itemsB, _) = await fintech.TransactionsAsync(conn, 50, "app-b");
        Assert.False(okB);
        Assert.Empty(itemsB);
        Assert.Contains(prompt.Asked, p => p.AppId == "app-b");
    }

    [Fact]
    public async Task Scope_expansion_and_new_connection_require_new_approval()
    {
        var prompt = new QueuePrompt();
        var (_, fintech, store, protection, _) = Stack(prompt);
        prompt.Decisions.Enqueue(true); // connect #1
        var first = await fintech.ConnectAsync("sandbox", "Demo", "app-a");
        Assert.True(first.Ok, first.Error);
        await WaitForTransactions(store, first.ConnectionId, 2);
        prompt.Decisions.Enqueue(true); // read grant #1
        Assert.True((await fintech.TransactionsAsync(first.ConnectionId, 50, "app-a")).Ok);

        // Same app, same operation, different connection (source): prompt again.
        // (The provider-level connect grant carries over, so connect #2 asks nothing;
        // the per-connection read below must still prompt.)
        var second = await fintech.ConnectAsync("sandbox", "Demo 2", "app-a");
        Assert.True(second.Ok, second.Error);
        await WaitForTransactions(store, second.ConnectionId, 2);
        int askedBefore = prompt.Asked.Count;
        prompt.Decisions.Enqueue(false); // deny read on second connection
        var (okSecond, _, _) = await fintech.TransactionsAsync(second.ConnectionId, 50, "app-a");
        Assert.False(okSecond);
        Assert.Equal(askedBefore + 1, prompt.Asked.Count);

        // Broader scopes than granted also re-prompt at the service level.
        var narrow = new ProtectedCapability($"connection:{first.ConnectionId}", "Bank", "read", "Read",
            new[] { "transactions" }, IsProtected: true);
        Assert.True(await protection.AuthorizeAsync("app-a", narrow)); // covered by read grant (transactions)
        var broad = narrow with { Scopes = new[] { "transactions", "accounts" } };
        prompt.Decisions.Enqueue(false);
        Assert.False(await protection.AuthorizeAsync("app-a", broad));
    }

    [Fact]
    public async Task Revocation_blocks_cached_reads_immediately_without_disconnecting()
    {
        var prompt = new QueuePrompt();
        var (oauth, fintech, store, protection, creds) = Stack(prompt);
        prompt.Decisions.Enqueue(true); // connect
        var begin = await fintech.ConnectAsync("sandbox", "Demo", "app-a");
        Assert.True(begin.Ok, begin.Error);
        string conn = begin.ConnectionId;
        await WaitForTransactions(store, conn, 2);

        prompt.Decisions.Enqueue(true); // read app-a
        Assert.True((await fintech.TransactionsAsync(conn, 50, "app-a")).Ok);
        prompt.Decisions.Enqueue(true); // read app-b
        Assert.True((await fintech.TransactionsAsync(conn, 50, "app-b")).Ok);

        var grantA = protection.ListGrants("app-a").Single(g => g.Operation == "read");
        Assert.True(protection.Revoke(grantA.GrantId));

        // Revoked app is blocked immediately, even for cached rows...
        prompt.Decisions.Enqueue(false);
        var (okRevoked, itemsRevoked, _) = await fintech.TransactionsAsync(conn, 50, "app-a");
        Assert.False(okRevoked);
        Assert.Empty(itemsRevoked);
        // ...the other app's grant still works...
        Assert.True((await fintech.TransactionsAsync(conn, 50, "app-b")).Ok);
        // ...and the bank connection itself is untouched (no disconnect).
        Assert.NotNull(oauth.GetConnection(conn));
        Assert.False(string.IsNullOrEmpty(creds.Get($"oauth.{conn}.access_token")));
        oauth.Dispose();
    }

    [Fact]
    public async Task User_marked_hosts_become_protected_and_can_be_unmarked()
    {
        var prompt = new QueuePrompt();
        var protection = new ProtectedAccessService(Db(), prompt);
        var open = ProtectedRegistry.ClassifyFetch("https://api.coingecko.com/x", protection.ListUserPatterns());
        Assert.False(open.IsProtected);

        protection.AddUserPattern("api.coingecko.com");
        var marked = ProtectedRegistry.ClassifyFetch("https://api.coingecko.com/x", protection.ListUserPatterns());
        Assert.True(marked.IsProtected);
        Assert.False(await protection.AuthorizeAsync("app-a", marked)); // deny by default queue

        protection.RemoveUserPattern("api.coingecko.com");
        var unmarked = ProtectedRegistry.ClassifyFetch("https://api.coingecko.com/x", protection.ListUserPatterns());
        Assert.False(unmarked.IsProtected);
    }

    [Fact]
    public void Registry_classifies_oauth_kinds_and_destructive_ops()
    {
        var bank = new OAuthProviderConfig("bank_x", "Bank X", "bank", "", "", null, "AIS", true, "", "");
        Assert.True(ProtectedRegistry.ClassifyOAuth(bank, "bank_x", "connect", "provider:bank_x", "Bank X", new[] { "AIS" }).IsProtected);
        var pub = new OAuthProviderConfig("pub", "Public", "oauth2", "", "", null, "openid", true, "", "");
        Assert.False(ProtectedRegistry.ClassifyOAuth(pub, "pub", "connect", "provider:pub", "Public", new[] { "openid" }).IsProtected);
        Assert.True(ProtectedRegistry.ClassifyOAuth(pub, "pub", "disconnect", "connection:c1", "Public", Array.Empty<string>()).IsProtected);
        Assert.True(ProtectedRegistry.ClassifyOAuth(null, "nope", "connect", "provider:nope", "Nope", Array.Empty<string>()).IsProtected);
    }
}
