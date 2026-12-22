// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace asaasinator.Services;

/// <summary>
/// Shared transport for all adapters. BOI/NextGenPSD2 rules: TLS, QWAC client
/// certificate when configured, QSEAL signing (Digest always; Signature +
/// TPP-Signature-Certificate when QSEAL material is configured) on every
/// non-OAuth call, X-Request-ID, Consent-ID, retry on 5xx/429 only, audit.
/// </summary>
public sealed class FintechTransport
{
    private readonly OAuthStore _audit;
    private readonly HttpClient? _http;

    public FintechTransport(OAuthStore audit, HttpClient? http = null)
    {
        _audit = audit;
        _http = http;
    }

    public async Task<JsonElement?> SendAsync(FintechContext ctx, string method, string path,
        JsonNode? body, string auditAction = "")
    {
        string baseUrl = (ctx.BaseUrl ?? "").TrimEnd('/');
        if (baseUrl.Length == 0) return null;
        string url = baseUrl + "/" + path.TrimStart('/');
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase))
            return null;

        string requestId = Guid.NewGuid().ToString();
        string payload = body?.ToJsonString() ?? "";
        bool oauthCall = path.Contains("oauth", StringComparison.OrdinalIgnoreCase) ||
                         path.Contains("/token", StringComparison.OrdinalIgnoreCase);

        var headers = new List<KeyValuePair<string, string>>
        {
            new("Accept", "application/json"),
            new("X-Request-ID", requestId),
            new("PSU-IP-Address", LocalAddress())
        };
        if (!string.IsNullOrEmpty(ctx.AccessToken)) headers.Add(new("Authorization", "Bearer " + ctx.AccessToken));
        if (!string.IsNullOrEmpty(ctx.ConsentId)) headers.Add(new("Consent-ID", ctx.ConsentId));
        if (!oauthCall)
            foreach (var h in SignHeaders(ctx, method.ToUpperInvariant(), path, payload, requestId))
                headers.Add(h);

        HttpClient client = _http ?? CreateClient(ctx);
        bool ownClient = _http is null;
        try
        {
            for (int attempt = 0; attempt <= 2; attempt++)
            {
                var started = DateTimeOffset.UtcNow;
                string error = "";
                int status = 0;
                string raw = "";
                try
                {
                    using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), url);
                    foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
                    if (!string.IsNullOrEmpty(payload))
                    {
                        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                        // Content-Type must be exactly application/json (StringContent sets charset too).
                        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                    }
                    using var response = await client.SendAsync(request);
                    status = (int)response.StatusCode;
                    raw = await response.Content.ReadAsStringAsync();
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    error = ex.Message;
                }
                int ms = (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
                bool ok = error.Length == 0 && status >= 200 && status < 300;
                _audit.Audit(ctx.ConnectionId, "out", path, method.ToUpperInvariant(), status, ok, ms, error, DateTimeOffset.UtcNow);
                if (ok)
                {
                    if (!string.IsNullOrWhiteSpace(auditAction))
                        _audit.Audit(auditAction, "http=" + status, ctx.ConnectionId, DateTimeOffset.UtcNow);
                    try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw).RootElement.Clone(); }
                    catch (JsonException) { return JsonDocument.Parse("{\"raw\":null}").RootElement.Clone(); }
                }
                if (status >= 400 && status < 500 && status != 429) break;
            }
            return null;
        }
        finally
        {
            if (ownClient) client.Dispose();
        }
    }

    private HttpClient CreateClient(FintechContext ctx)
    {
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
        if (!string.IsNullOrEmpty(ctx.QwacCertPath) && !string.IsNullOrEmpty(ctx.QwacKeyPath) &&
            File.Exists(ctx.QwacCertPath) && File.Exists(ctx.QwacKeyPath))
        {
            try
            {
                var cert = X509Certificate2.CreateFromPem(
                    File.ReadAllText(ctx.QwacCertPath), File.ReadAllText(ctx.QwacKeyPath));
                handler.ClientCertificates.Add(cert);
                if (!string.IsNullOrEmpty(ctx.QwacCaPath) && File.Exists(ctx.QwacCaPath))
                {
                    // Custom CA bundle: trust it in addition to system roots.
                    var ca = X509Certificate2.CreateFromPemFile(ctx.QwacCaPath);
                    using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                    store.Open(OpenFlags.ReadWrite);
                    store.Add(ca);
                    store.Close();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[fintech] QWAC certificate load failed: {ex.Message}");
            }
        }
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>Digest always; full QSEAL signature when cert+key are configured (mirrors fintech_sign_headers).</summary>
    internal static List<KeyValuePair<string, string>> SignHeaders(
        FintechContext ctx, string method, string path, string body, string requestId)
    {
        var headers = new List<KeyValuePair<string, string>>
        {
            new("Digest", "SHA-256=" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body))))
        };
        if (string.IsNullOrEmpty(ctx.QsealCertPath) || string.IsNullOrEmpty(ctx.QsealKeyPath) ||
            !File.Exists(ctx.QsealCertPath) || !File.Exists(ctx.QsealKeyPath))
            return headers;
        try
        {
            string certPem = File.ReadAllText(ctx.QsealCertPath);
            string keyPem = File.ReadAllText(ctx.QsealKeyPath);
            using var cert = X509Certificate2.CreateFromPem(certPem);
            using var rsa = cert.GetRSAPrivateKey() ?? RSA.Create();
            if (cert.GetRSAPrivateKey() is null)
            {
                rsa.ImportFromPem(keyPem);
            }
            string date = DateTimeOffset.UtcNow.ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", System.Globalization.CultureInfo.InvariantCulture);
            string baseString =
                $"{method.ToLowerInvariant()} {path}\ndate: {date}\ndigest: {headers[0].Value}\nx-request-id: {requestId}";
            byte[] signature = rsa.SignData(Encoding.ASCII.GetBytes(baseString), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            string keyId = "SN=" + cert.GetSerialNumberString();
            headers.Add(new("Date", date));
            headers.Add(new("Signature",
                $"keyId=\"{keyId}\",algorithm=\"rsa-sha256\",headers=\"(request-target) date digest x-request-id\",signature=\"{Convert.ToBase64String(signature)}\""));
            string certB64 = Convert.ToBase64String(cert.RawData);
            headers.Add(new("TPP-Signature-Certificate", certB64));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[fintech] QSEAL signing failed: {ex.Message}");
        }
        return headers;
    }

    internal static string LocalAddress()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                        return addr.Address.ToString();
            }
        }
        catch { /* fall through */ }
        return "127.0.0.1";
    }
}
