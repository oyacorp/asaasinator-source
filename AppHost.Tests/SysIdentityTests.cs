// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using asaasinator.Services;
using Xunit;

namespace AppHost.Tests;

public class SysIdentityTests
{
    // S2 regression: a manifest that claims a system app's appId must not inherit
    // that app's privilege. The shell now sends "untrusted-<appId>" for apps that
    // were not opened from the registry, which can never match a stored app.
    [Fact]
    public void Untrusted_identity_never_resolves_to_a_stored_app()
    {
        string path = Path.Combine(Path.GetTempPath(), "asa-id-" + Guid.NewGuid().ToString("N") + ".sqlite");
        try
        {
            var storage = new SqliteStorage(path);
            storage.Initialize();
            storage.SaveApp(new asaasinator.Models.StoredApp
            {
                Name = "terminal", AppId = "terminal", DisplayName = "Terminal",
                ManifestJson = "{}", Source = "os-bundle", Privilege = 2, System = true,
                CreatedAt = DateTime.UtcNow.ToString("O"), UpdatedAt = DateTime.UtcNow.ToString("O")
            });
            var service = new SystemAppService(storage);

            // A generated app declaring appId "terminal" is identified as untrusted-terminal.
            var result = service.Execute("untrusted-terminal", "procList", default, out string error);
            Assert.Null(result);
            Assert.Contains("Unknown app", error);

            // The real stored terminal app keeps its privilege.
            var ok = service.Execute("terminal", "procList", default, out string okError);
            Assert.NotNull(ok);
            Assert.Equal(string.Empty, okError);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
