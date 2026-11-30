using asaasinator.Models;
using asaasinator.Services;
using System.Text.Json;
using Xunit;

namespace AppHost.Tests;

public class WorkspaceTests
{
    private static (WorkspaceService Service, string Path) NewService()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-ws-" + Guid.NewGuid().ToString("N") + ".sqlite");
        var storage = new SqliteStorage(path);
        storage.Initialize();
        return (new WorkspaceService(storage), path);
    }

    private static void Cleanup(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(path)) File.Delete(path);
    }

    private static WorkspaceSpec Sample(string name = "Today") => new()
    {
        Name = name,
        WindowMode = "floating",
        HomeScreen = "asaasinator://weather.faketld",
        Entries =
        {
            new WorkspaceEntry { Kind = "app", Uri = "asaasinator://weather.faketld", Label = "Weather" },
            new WorkspaceEntry { Kind = "web", Uri = "https://example.test", Label = "Docs" }
        },
        Positions = { ["app-1"] = "{\"left\":40,\"top\":60}" }
    };

    [Fact]
    public void Save_list_round_trip_export_and_delete()
    {
        var (service, db) = NewService();
        try
        {
            Assert.True(service.Save(Sample()).Success);
            Assert.Single(service.List());
            string json = service.Export("Today");
            Assert.Contains("asaasinator-workspace", json);
            Assert.True(service.Delete("Today").Success);
            Assert.Empty(service.List());
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public void Import_accepts_valid_json_and_rejects_bad_scheme()
    {
        var (service, db) = NewService();
        try
        {
            string json = JsonSerializer.Serialize(Sample("Import"));
            Assert.True(service.Import(json).Success);

            var bad = Sample("Bad");
            bad.Entries[1].Uri = "file:///etc/passwd";
            Assert.False(service.Save(bad).Success);
            Assert.DoesNotContain(service.List(), w => w.Name == "Bad");
        }
        finally { Cleanup(db); }
    }

    [Fact]
    public void Validation_rejects_oversized_and_unknown_entries()
    {
        var (service, db) = NewService();
        try
        {
            var ws = Sample();
            ws.Version = 9;
            Assert.False(service.Save(ws).Success);
            ws.Version = 1;
            ws.Entries[0].Kind = "virus";
            Assert.False(service.Save(ws).Success);
            ws.Entries[0].Kind = "app";
            for (int i = 0; i < 51; i++) ws.Entries.Add(new WorkspaceEntry { Kind = "app", Uri = "asaasinator://a.faketld" });
            Assert.False(service.Save(ws).Success);
        }
        finally { Cleanup(db); }
    }
}
