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

using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Session headers for authenticated scraping. Values live in the OS credential vault,
/// and the list of domains lives in SQLite — the browser itself handles cookie persistence.
/// The Advanced menu can clear everything.
/// </summary>
public sealed class SessionBridge
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<string, SessionGrant> _grants = new(StringComparer.OrdinalIgnoreCase);
    private readonly CredentialStore? _store;

    public SessionBridge(CredentialStore? store = null) => _store = store;

    public void Load(IEnumerable<string> domains)
    {
        foreach (string domain in domains)
        {
            string? json = _store?.Get(Key(domain));
            if (string.IsNullOrEmpty(json)) continue;
            try
            {
                var grant = JsonSerializer.Deserialize<SessionGrant>(json, Json);
                if (grant is not null) _grants[Normalize(domain)] = grant;
            }
            catch { /* corrupt entry: ignore */ }
        }
    }

    public void Set(string domain, string headerName, string headerValue)
    {
        string normalized = Normalize(domain);
        if (normalized.Length == 0 || string.IsNullOrWhiteSpace(headerName)) return;
        var grant = new SessionGrant
        {
            Domain = normalized,
            HeaderName = headerName.Trim(),
            HeaderValue = headerValue,
            CreatedAt = DateTime.UtcNow.ToString("O")
        };
        _grants[normalized] = grant;
        _store?.Store(Key(normalized), JsonSerializer.Serialize(grant, Json));
    }

    public void Clear(string? domain = null)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            foreach (string key in _grants.Keys.ToArray()) _store?.Delete(Key(key));
            _grants.Clear();
            return;
        }
        string normalized = Normalize(domain);
        _store?.Delete(Key(normalized));
        _grants.Remove(normalized);
    }

    public IEnumerable<SessionGrant> All => _grants.Values;

    public SessionGrant? For(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        string host = uri.Host.ToLowerInvariant();
        foreach (var grant in _grants.Values)
        {
            if (host.Equals(grant.Domain, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + grant.Domain, StringComparison.OrdinalIgnoreCase))
                return grant;
        }
        return null;
    }

    private static string Key(string domain) => "session." + Normalize(domain);

    private static string Normalize(string domain) => domain.Trim().ToLowerInvariant()
        .Replace("https://", "").Replace("http://", "").Split('/')[0].Split(':')[0];
}
