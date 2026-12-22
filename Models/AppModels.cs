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

using System.Text.Json.Serialization;

namespace asaasinator.Models;

public sealed class StoredApp
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("appId")] public string AppId { get; set; } = string.Empty;
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("manifestJson")] public string ManifestJson { get; set; } = string.Empty;
    [JsonPropertyName("source")] public string Source { get; set; } = "local";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "free";
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("published")] public bool Published { get; set; }
    [JsonPropertyName("privilege")] public int Privilege { get; set; }
    [JsonPropertyName("system")] public bool System { get; set; }
    [JsonPropertyName("createdAt")] public string CreatedAt { get; set; } = string.Empty;
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class CatalogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "app";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "free";
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("url")] public string Url { get; set; } = string.Empty;
    [JsonPropertyName("selectorOrRegex")] public string SelectorOrRegex { get; set; } = string.Empty;
    [JsonPropertyName("manifest")] public AppManifest? Manifest { get; set; }
    [JsonPropertyName("priceCents")] public int PriceCents { get; set; }
    [JsonPropertyName("currency")] public string Currency { get; set; } = "USD";
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = new();
}

public sealed class StorefrontPayload
{
    [JsonPropertyName("sources")] public List<CatalogItem> Sources { get; set; } = new();
    [JsonPropertyName("templates")] public List<CatalogItem> Templates { get; set; } = new();
    [JsonPropertyName("apps")] public List<CatalogItem> Apps { get; set; } = new();
    [JsonPropertyName("models")] public List<LlmModelInfo> Models { get; set; } = new();
    [JsonPropertyName("backend")] public string Backend { get; set; } = string.Empty;
}

public sealed class LlmModelInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("provider")] public string Provider { get; set; } = string.Empty;
    [JsonPropertyName("tier")] public string Tier { get; set; } = "free";
    [JsonPropertyName("protocol")] public string Protocol { get; set; } = "openai-chat";
    [JsonPropertyName("baseUrl")] public string BaseUrl { get; set; } = string.Empty;
    // OpenAI-compatible providers normally POST to {baseUrl}/chat/completions.
    // A provider whose compatible endpoint lives elsewhere (Pollinations: {baseUrl}/openai)
    // sets the path here.
    [JsonPropertyName("chatPath")] public string ChatPath { get; set; } = string.Empty;
    [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
    [JsonPropertyName("keyRequired")] public bool KeyRequired { get; set; } = true;
    [JsonPropertyName("contextK")] public int ContextK { get; set; }
    [JsonPropertyName("supportsResponseFormat")] public bool SupportsResponseFormat { get; set; } = true;
    [JsonPropertyName("supportsStreaming")] public bool SupportsStreaming { get; set; } = true;
    [JsonPropertyName("note")] public string Note { get; set; } = string.Empty;
}

public sealed class CheckoutResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("provider")] public string Provider { get; set; } = string.Empty;
    [JsonPropertyName("checkoutUrl")] public string CheckoutUrl { get; set; } = string.Empty;
    [JsonPropertyName("orderId")] public string OrderId { get; set; } = string.Empty;
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
}

public sealed class PluginFeedItem
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("author")] public string Author { get; set; } = string.Empty;
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = string.Empty;
    [JsonPropertyName("publishedAt")] public string PublishedAt { get; set; } = string.Empty;
}

public sealed class AppRatingSummary
{
    [JsonPropertyName("app")] public string App { get; set; } = string.Empty;
    [JsonPropertyName("average")] public double Average { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; }
    [JsonPropertyName("userRating")] public int UserRating { get; set; }
}

public sealed class AppCollection
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("apps")] public List<string> Apps { get; set; } = new();
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class Entitlement
{
    [JsonPropertyName("appId")] public string AppId { get; set; } = string.Empty;
    [JsonPropertyName("active")] public bool Active { get; set; }
    [JsonPropertyName("expiresAt")] public string ExpiresAt { get; set; } = string.Empty;
    [JsonPropertyName("source")] public string Source { get; set; } = "free";
}

public sealed class FetchEvent
{
    public string SourceType { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public bool Success { get; set; }
    public long ElapsedMs { get; set; }
    public string Timestamp { get; set; } = string.Empty;
}

public sealed class SessionGrant
{
    public string Domain { get; set; } = string.Empty;
    public string HeaderName { get; set; } = "Cookie";
    public string HeaderValue { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
}
