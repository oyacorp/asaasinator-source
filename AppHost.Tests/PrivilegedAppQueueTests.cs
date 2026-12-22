using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class PrivilegedAppQueueTests
{
    [Fact]
    public void Valid_records_round_trip()
    {
        var record = PrivilegedAppQueue.TryParse(
            """{"v":1,"kind":"mine","offerId":"spaceflight-news","label":"Spaceflight News","origin":"measured"}""");
        Assert.NotNull(record);
        Assert.Equal("spaceflight-news", record!.OfferId);
        Assert.Equal("Spaceflight News", record.Label);
        Assert.Equal("measured", record.Origin);
        // origin is optional and defaults to measured
        Assert.Equal("measured", PrivilegedAppQueue.TryParse(
            """{"v":1,"kind":"mine","offerId":"a.b:c","label":"X"}""")!.Origin);
    }

    // (b) Malformed or out-of-schema records are dropped.
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"v":2,"kind":"mine","offerId":"a","label":"b"}""")]
    [InlineData("""{"v":1,"kind":"grant","offerId":"a","label":"b"}""")]
    [InlineData("""{"v":1,"kind":"mine","offerId":"BAD ID","label":"b"}""")]
    [InlineData("""{"v":1,"kind":"mine","offerId":"a","label":"b","privilege":"root"}""")]
    [InlineData("""{"v":1,"kind":"mine","offerId":"a","label":"b","origin":"root"}""")]
    [InlineData("""{"v":1,"kind":"mine","offerId":"a","label":"\u0007"}""")]
    public void Malformed_or_out_of_schema_records_are_dropped(string line) =>
        Assert.Null(PrivilegedAppQueue.TryParse(line));

    [Fact]
    public void Oversized_lines_are_dropped()
    {
        string padded = """{"v":1,"kind":"mine","offerId":"a","label":"b"}""" + new string(' ', 3000);
        Assert.Null(PrivilegedAppQueue.TryParse(padded));
    }

    [Fact]
    public void Drain_keeps_only_valid_records_and_removes_the_queue()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var queue = new PrivilegedAppQueue(root);
            File.WriteAllLines(queue.QueuePath("demo-app"), new[]
            {
                """{"v":1,"kind":"mine","offerId":"one","label":"One"}""",
                "garbage",
                """{"v":1,"kind":"mine","offerId":"two","label":"Two","origin":"marked"}""",
                """{"v":1,"kind":"mine","offerId":"one","label":"Duplicate"}"""
            });
            var result = queue.Drain("demo-app");
            Assert.Equal(2, result.Records.Count);
            Assert.Equal(2, result.Dropped);
            Assert.False(File.Exists(queue.QueuePath("demo-app")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Queue_paths_are_confined_to_valid_app_ids()
    {
        var queue = new PrivilegedAppQueue(Path.GetTempPath());
        Assert.Throws<ArgumentException>(() => queue.QueuePath("../etc/passwd"));
        Assert.EndsWith("demo-app.jsonl", queue.QueuePath("demo-app"), StringComparison.Ordinal);
    }

    // (3) End to end: a sandboxed worker appends valid and malformed records;
    // only the valid ones reach Mine.
    [Fact]
    public void Worker_records_reach_mine_only_when_valid()
    {
        string root = Path.Combine(Path.GetTempPath(), "asa-e2e-" + Guid.NewGuid().ToString("N"));
        string db = Path.Combine(root, "asa-store.sqlite");
        Directory.CreateDirectory(root);
        try
        {
            var storage = new SqliteStorage(db);
            storage.Initialize();
            var mine = new MineService(new DiscoverCatalogService(), null, db);
            var queue = new PrivilegedAppQueue(Path.Combine(root, "queue"));
            Directory.CreateDirectory(Path.Combine(root, "queue"));
            // Exactly what the sandboxed worker appends: valid records plus garbage.
            File.WriteAllLines(queue.QueuePath("sandbox-probe"), new[]
            {
                """{"v":1,"kind":"mine","offerId":"sandbox-probe","label":"Sandbox Probe","origin":"measured"}""",
                """{"v":1,"kind":"mine","offerId":"sandbox-probe-marked","label":"Sandbox Probe (marked)","origin":"marked"}""",
                """{"v":1,"kind":"mine","offerId":"BAD ID","label":"x","privilege":"root"}""",
                "not json at all",
                """{"v":2,"kind":"mine","offerId":"other","label":"y"}"""
            });

            foreach (MineRecord record in queue.DrainAll())
                mine.Record(record.OfferId, "source", record.Label);

            var items = mine.List();
            Assert.Contains(items, i => i.OfferId == "sandbox-probe" && i.Label == "Sandbox Probe");
            Assert.Contains(items, i => i.OfferId == "sandbox-probe-marked");
            Assert.DoesNotContain(items, i => i.OfferId == "BAD ID");
            Assert.DoesNotContain(items, i => i.OfferId == "other");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }
}
