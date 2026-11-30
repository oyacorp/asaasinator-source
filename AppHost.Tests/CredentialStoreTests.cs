using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class CredentialStoreTests
{
    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "asa-cred-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Encrypted_file_round_trips_secrets_between_instances()
    {
        string dir = TempDir();
        try
        {
            string path = Path.Combine(dir, "credentials.enc");
            var original = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["openai"] = "sk-test-key",
                ["backend"] = "session-token"
            };
            EncryptedCredentialFile.Save(path, original, out bool saveBroken);
            Assert.False(saveBroken);
            Assert.DoesNotContain("sk-test-key", File.ReadAllText(path), StringComparison.Ordinal);

            var loaded = EncryptedCredentialFile.Load(path, out bool loadBroken);
            Assert.False(loadBroken);
            Assert.Equal("sk-test-key", loaded["openai"]);
            Assert.Equal("session-token", loaded["backend"]);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Tampered_encrypted_file_is_rejected_instead_of_returning_secrets()
    {
        string dir = TempDir();
        try
        {
            string path = Path.Combine(dir, "credentials.enc");
            EncryptedCredentialFile.Save(path, new Dictionary<string, string> { ["openai"] = "sk-test-key" }, out _);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            string data = doc.RootElement.GetProperty("data").GetString()!;
            string corrupt = (data[0] == 'A' ? 'B' : 'A') + data[1..];
            var tampered = new Dictionary<string, string>();
            foreach (var property in doc.RootElement.EnumerateObject())
                tampered[property.Name] = property.Name == "data"
                    ? corrupt
                    : property.Value.ValueKind == System.Text.Json.JsonValueKind.String
                        ? property.Value.GetString()!
                        : property.Value.GetRawText();
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(tampered));

            var loaded = EncryptedCredentialFile.Load(path, out bool broken);
            Assert.True(broken);
            Assert.Empty(loaded);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
