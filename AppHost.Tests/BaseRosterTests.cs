// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class BaseRosterTests
{
    private static string Repo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "system-apps"))) return dir.FullName;
        throw new DirectoryNotFoundException("system-apps");
    }

    private static List<string> Roster() =>
        File.ReadAllLines(Path.Combine(Repo(), "system-apps", "roster.txt"))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();

    // One roster defines the base set, and Game Plan is part of it.
    [Fact]
    public void Roster_is_unique_and_contains_game_plan()
    {
        var roster = Roster();
        Assert.Contains("game-plan", roster);
        Assert.Contains("system-settings", roster);
        Assert.Contains("login-screen", roster);
        Assert.Equal(roster.Count, roster.Distinct().Count());
        Assert.True(roster.Count >= 17, $"expected at least 17 base apps, found {roster.Count}");
    }

    // Every roster entry has a valid, importable .asaapp package.
    [Fact]
    public void Every_roster_app_is_a_valid_package()
    {
        foreach (string app in Roster())
        {
            string path = Path.Combine(Repo(), "system-apps", app, app + ".asaapp");
            Assert.True(File.Exists(path), "missing package: " + path);
            var imported = AppPackageService.ImportPackage(File.ReadAllText(path));
            Assert.Equal(app, imported.Name);
            Assert.True(imported.System, app + " must be a system app");
            Assert.Empty(imported.Manifest.Validate());
        }
    }

    // The runtime discovers shipped packages without any manual import.
    [Fact]
    public void Shipped_packages_are_registered_automatically_and_once()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-roster-" + Guid.NewGuid().ToString("N") + ".sqlite");
        string dir = Path.Combine(Path.GetTempPath(), "asa-roster-apps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var roster = Roster();
            foreach (string app in roster)
                File.Copy(Path.Combine(Repo(), "system-apps", app, app + ".asaapp"), Path.Combine(dir, app + ".asaapp"));

            var storage = new SqliteStorage(db);
            storage.Initialize();
            var registry = new AppRegistry(storage, new BackendClient(new HttpClient(),
                new SettingsService(storage), new CredentialStore(Path.GetTempPath())));

            Assert.Equal(roster.Count, registry.SeedFromDirectory(dir));
            Assert.Equal(roster.Count, registry.List().Count);
            Assert.Equal(0, registry.SeedFromDirectory(dir)); // idempotent: no duplicate instance
            Assert.NotNull(registry.FindByName("game-plan"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
