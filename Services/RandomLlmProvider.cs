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

using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Offline test provider: no key, no network. Produces a random seeded manifest so you
/// can exercise generation → mount → fetch → render without a real LLM account.
/// </summary>
public sealed class RandomLlmProvider : ProviderBase
{
    public RandomLlmProvider(HttpClient http) : base(http) { }

    public override string DefaultModel => "random-test";

    public override Task<AppManifest> GenerateAppAsync(
        string userPrompt, string apiKey, string? model, CancellationToken cancellationToken) =>
        Task.FromResult(SeedCatalog.RandomManifest(userPrompt));
}
