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

using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

namespace asaasinator.Services;

/// <summary>
/// Discovers ILLMProvider implementations from DLLs in the plugins folder.
/// Load contexts are collectible; an explicit allow-list (plugins/allowed.json) is
/// required, and no DLL loads without it — plugin code runs in-process.
/// </summary>
public sealed class PluginLoader
{
    private readonly List<AssemblyLoadContext> _contexts = new();
    private readonly LlmService _llm;
    private readonly HttpClient _http;

    public PluginLoader(LlmService llm, HttpClient http)
    {
        _llm = llm;
        _http = http;
    }

    public List<string> Loaded { get; } = new();

    public List<string> LoadAll()
    {
        Loaded.Clear();
        if (!Directory.Exists(AppPaths.PluginsDir)) return Loaded;

        var allow = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string allowFile = Path.Combine(AppPaths.PluginsDir, "allowed.json");
        if (File.Exists(allowFile))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(allowFile));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in doc.RootElement.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.String)
                            allow[entry.GetString() ?? string.Empty] = null;
                        else if (entry.ValueKind == JsonValueKind.Object &&
                                 entry.TryGetProperty("file", out var f))
                            allow[f.GetString() ?? string.Empty] =
                                entry.TryGetProperty("sha256", out var hash) ? hash.GetString() : null;
                    }
                }
            }
            catch (Exception ex) { Console.Error.WriteLine($"[plugins] allow-list: {ex.Message}"); }
        }

        // Fail closed: without an explicit allow-list no third-party DLL is loaded.
        // Otherwise any process able to write into the install folder could gain
        // in-process code execution on the next launch.
        if (allow.Count == 0)
        {
            if (Directory.GetFiles(AppPaths.PluginsDir, "*.dll").Length > 0)
                Console.Error.WriteLine("[plugins] no allowed.json allow-list — skipping all provider DLLs.");
            return Loaded;
        }

        foreach (string dll in Directory.GetFiles(AppPaths.PluginsDir, "*.dll"))
        {
            string file = Path.GetFileName(dll);
            if (!allow.TryGetValue(file, out string? expectedHash)) continue;
            // S10: a filename alone is not a trust decision - require the hash.
            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                Console.Error.WriteLine($"[plugins] {file}: no sha256 in allowed.json - skipped.");
                continue;
            }
            string actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll)));
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[plugins] {file}: SHA256 mismatch - skipped.");
                continue;
            }
            try
            {
                var context = new AssemblyLoadContext("plugin-" + file, isCollectible: true);
                var assembly = context.LoadFromAssemblyPath(dll);
                _contexts.Add(context);

                foreach (Type type in assembly.GetTypes())
                {
                    if (!typeof(ILLMProvider).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface) continue;
                    var instance = Create(type);
                    if (instance is null) continue;
                    string key = "plugin:" + type.Name;
                    if (instance is IConfigurableLLMProvider configurable)
                        _llm.RegisterModelProvider(key, configurable);
                    Loaded.Add(key + " (" + file + ")");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[plugins] {file}: {ex.Message}");
            }
        }
        return Loaded;
    }

    private ILLMProvider? Create(Type type)
    {
        try { return Activator.CreateInstance(type, _http) as ILLMProvider; }
        catch { /* fall through */ }
        try { return Activator.CreateInstance(type) as ILLMProvider; }
        catch (Exception ex) { Console.Error.WriteLine($"[plugins] cannot create {type.Name}: {ex.Message}"); return null; }
    }
}
