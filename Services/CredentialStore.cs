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

using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AdysTech.CredentialManager;

namespace asaasinator.Services;

/// <summary>Secret storage abstraction (OS store / encrypted file / in-memory test fake).</summary>
public interface ICredentialStore
{
    string Warning { get; }
    void Store(string key, string secret);
    string? Get(string key);
    void Delete(string key);
}

/// <summary>
/// Secrets never go into SQLite or plain files. Windows keeps using Credential Manager.
/// On Linux/macOS the OS store is tried first via libsecret's secret-tool; when that is
/// unavailable an AES-GCM encrypted file under AppPaths.DataDir is used, with an
/// in-memory fallback only when even that cannot be written.
/// </summary>
public sealed class CredentialStore : ICredentialStore
{
    private const string TargetPrefix = "asaasinator:";
    private const string WarningText =
        "Secrets are memory-only for this session: no OS credential store or writable encrypted file was found. " +
        "API keys will be lost when asaasinator exits. Install libsecret (secret-tool) or make the data directory writable.";

    private readonly Dictionary<string, string> _fallback = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly bool _isWindows = OperatingSystem.IsWindows();
    private readonly bool _hasSecretTool;
    private Dictionary<string, string>? _encryptedSecrets;
    private bool _memoryOnly;

    public CredentialStore() : this(AppPaths.DataDir) { }

    /// <summary>Test seam: point the encrypted fallback at any directory.</summary>
    public CredentialStore(string fallbackDirectory)
    {
        _filePath = Path.Combine(fallbackDirectory, "credentials.enc");
        _hasSecretTool = !_isWindows && FindOnPath("secret-tool");
        if (!_isWindows && !_hasSecretTool)
        {
            _encryptedSecrets = EncryptedCredentialFile.Load(_filePath, out bool broken);
            if (broken) _memoryOnly = true;
        }
    }

    /// <summary>Non-empty when secrets cannot survive a restart; surfaced once in Settings.</summary>
    public string Warning => _memoryOnly ? WarningText : string.Empty;

    public void Store(string key, string secret)
    {
        if (string.IsNullOrEmpty(secret)) { Delete(key); return; }

        if (_isWindows)
        {
            try
            {
                CredentialManager.SaveCredentials(TargetPrefix + key, new NetworkCredential(key, secret));
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[credentials] OS store unavailable for '{key}': {ex.Message}");
                lock (_gate) _fallback[key] = secret;
                _memoryOnly = true;
                return;
            }
        }

        if (_hasSecretTool && SecretTool("store", key, secret) is not null) return;
        if (StoreEncrypted(key, secret)) return;

        lock (_gate) _fallback[key] = secret;
        _memoryOnly = true;
    }

    public string? Get(string key)
    {
        if (_isWindows)
        {
            try
            {
                var credential = CredentialManager.GetCredentials(TargetPrefix + key);
                if (credential is not null && !string.IsNullOrEmpty(credential.Password))
                    return credential.Password;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[credentials] OS read failed for '{key}': {ex.Message}");
            }
            lock (_gate) return _fallback.TryGetValue(key, out string? value) ? value : null;
        }

        if (_hasSecretTool && SecretTool("lookup", key, null) is { } fromTool &&
            !string.IsNullOrEmpty(fromTool))
            return fromTool;

        var encrypted = EncryptedSecrets();
        if (encrypted.TryGetValue(key, out string? stored) && !string.IsNullOrEmpty(stored))
            return stored;

        lock (_gate) return _fallback.TryGetValue(key, out string? value) ? value : null;
    }

    public void Delete(string key)
    {
        if (_isWindows)
        {
            try { CredentialManager.RemoveCredentials(TargetPrefix + key); }
            catch { /* ignore */ }
        }
        else
        {
            if (_hasSecretTool) SecretTool("clear", key, null);
            var secrets = EncryptedSecrets();
            secrets.Remove(key);
            EncryptedCredentialFile.Save(_filePath, secrets, out _);
        }
        lock (_gate) _fallback.Remove(key);
    }

    private Dictionary<string, string> EncryptedSecrets()
    {
        lock (_gate)
            return _encryptedSecrets ??= EncryptedCredentialFile.Load(_filePath, out _);
    }

    private bool StoreEncrypted(string key, string secret)
    {
        var secrets = EncryptedSecrets();
        secrets[key] = secret;
        EncryptedCredentialFile.Save(_filePath, secrets, out bool broken);
        if (broken)
        {
            secrets.Remove(key);
            return false;
        }
        _memoryOnly = false;
        return true;
    }

    private static bool FindOnPath(string executable)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return false;
        foreach (string dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { if (File.Exists(Path.Combine(dir, executable))) return true; }
            catch { /* ignore malformed PATH entries */ }
        }
        return false;
    }

    /// <summary>libsecret CLI: secret-tool store/lookup/clear service asaasinator key &lt;key&gt;.</summary>
    private static string? SecretTool(string action, string key, string? secret)
    {
        string label = "asaasinator " + key.Replace("\"", "\\\"");
        string args = action == "store"
            ? $"store --label \"{label}\" service asaasinator key {Quote(key)}"
            : $"{action} service asaasinator key {Quote(key)}";

        try
        {
            var psi = new ProcessStartInfo("secret-tool")
            {
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = secret is not null
            };
            using var process = Process.Start(psi);
            if (process is null) return null;
            if (secret is not null)
            {
                process.StandardInput.Write(secret);
                process.StandardInput.Close();
            }
            string output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(5000)) { process.Kill(entireProcessTree: true); return null; }
            if (process.ExitCode != 0) return null;
            return action == "lookup" ? output.TrimEnd('\r', '\n') : string.Empty;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[credentials] secret-tool {action} failed: {ex.Message}");
            return null;
        }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}

/// <summary>
/// AES-GCM encrypted credential file. The key is derived from machine-specific
/// material plus the current user; the file is chmod 600 on Unix. This is a
/// last-resort fallback for headless machines, not a replacement for libsecret.
/// </summary>
public static class EncryptedCredentialFile
{
    private sealed class Payload
    {
        public int V { get; set; } = 1;
        public string Salt { get; set; } = string.Empty;
        public string Nonce { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static Dictionary<string, string> Load(string path, out bool broken)
    {
        broken = false;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return result;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(File.ReadAllText(path), Json);
            if (payload is null || payload.V != 1) throw new InvalidDataException("Unsupported credential file.");
            byte[] salt = Convert.FromBase64String(payload.Salt);
            byte[] nonce = Convert.FromBase64String(payload.Nonce);
            byte[] tag = Convert.FromBase64String(payload.Tag);
            byte[] cipher = Convert.FromBase64String(payload.Data);
            byte[] plain = new byte[cipher.Length];
            using var aes = new AesGcm(DeriveKey(salt), 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            foreach (var item in JsonSerializer.Deserialize<Dictionary<string, string>>(plain, Json) ?? new())
                result[item.Key] = item.Value;
        }
        catch (Exception ex)
        {
            broken = true;
            Console.Error.WriteLine($"[credentials] encrypted file unreadable: {ex.Message}");
        }
        return result;
    }

    public static void Save(string path, Dictionary<string, string> secrets, out bool broken)
    {
        broken = false;
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(secrets, Json);
            byte[] cipher = new byte[plain.Length];
            byte[] tag = new byte[16];
            using (var aes = new AesGcm(DeriveKey(salt), 16))
                aes.Encrypt(nonce, plain, cipher, tag);
            var payload = new Payload
            {
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Data = Convert.ToBase64String(cipher)
            };
            // Create with owner-only permissions from the start: chmod-after-create
            // leaves a brief world-readable window on shared machines.
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json));
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.None
            };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(path, options))
                stream.Write(bytes);
        }
        catch (Exception ex)
        {
            broken = true;
            Console.Error.WriteLine($"[credentials] encrypted file unavailable: {ex.Message}");
        }
    }

    private static byte[] DeriveKey(byte[] salt)
    {
        string machine = ReadMachineId();
        string material = machine + "|" + Environment.UserName + "|asaasinator-v1";
        return Rfc2898DeriveBytes.Pbkdf2(material, salt, 100_000, HashAlgorithmName.SHA256, 32);
    }

    private static string ReadMachineId()
    {
        foreach (string candidate in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            try { if (File.Exists(candidate)) return File.ReadAllText(candidate).Trim(); }
            catch { /* ignore */ }
        }
        return Environment.MachineName;
    }
}
