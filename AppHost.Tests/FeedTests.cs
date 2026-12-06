using System.Text.Json;
using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class FeedTests
{
    [Fact]
    public void Object_payload_publishes_only_declared_fields()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-feeds-obj-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var feeds = new FeedService(db);
            var grant = feeds.Propose("story", "source", "dest", new[] { "title" });
            feeds.Approve(grant.Id, "source", "source");
            feeds.Approve(grant.Id, "dest", "dest");
            using var payload = JsonDocument.Parse("""{"title":"A","secret":"DO-NOT-SHARE"}""");
            Assert.True(feeds.Publish(grant.Id, "source", payload.RootElement));
            string text = JsonSerializer.Serialize(feeds.Read(grant.Id, "dest"));
            Assert.Contains("A", text);
            Assert.DoesNotContain("DO-NOT-SHARE", text);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Dual_permission_then_revocation_controls_access()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-feeds-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var feeds = new FeedService(db);
            var grant = feeds.Propose("stories", "story-reader", "digest", new[] { "title", "url" });
            Assert.Equal("pending", grant.Status);

            using var payload = JsonDocument.Parse(
                """[{"title":"A","url":"https://example.com/a","secret":"DO-NOT-SHARE"}]""");

            // Neither side alone is enough.
            feeds.Approve(grant.Id, "source", "story-reader");
            Assert.False(feeds.Publish(grant.Id, "story-reader", payload.RootElement));
            Assert.Null(feeds.Read(grant.Id, "digest"));

            feeds.Approve(grant.Id, "dest", "digest");
            Assert.True(feeds.Publish(grant.Id, "story-reader", payload.RootElement));
            var data = feeds.Read(grant.Id, "digest");
            Assert.NotNull(data);
            string text = JsonSerializer.Serialize(data);
            Assert.Contains("A", text);
            Assert.DoesNotContain("DO-NOT-SHARE", text);

            // Wrong app cannot read.
            Assert.Null(feeds.Read(grant.Id, "other-app"));

            // Revocation stops access immediately.
            Assert.True(feeds.Revoke(grant.Id));
            Assert.Null(feeds.Read(grant.Id, "digest"));
            Assert.False(feeds.Publish(grant.Id, "story-reader", payload.RootElement));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }

    [Fact]
    public void Active_grant_can_be_found_by_name()
    {
        string db = Path.Combine(Path.GetTempPath(), "asa-feeds-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var feeds = new FeedService(db);
            var grant = feeds.Propose("stories", "src", "dst", new[] { "title" });
            Assert.Null(feeds.FindActiveByName("stories")); // pending is not active
            feeds.Approve(grant.Id, "source", "src");
            feeds.Approve(grant.Id, "dest", "dst");
            Assert.NotNull(feeds.FindActiveByName("stories"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(db)) File.Delete(db);
        }
    }
}
