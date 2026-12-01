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
/// Stores named .asaworkspace documents in the normal settings store. The shell
/// never reads or writes arbitrary paths; import/export use validated JSON.
/// </summary>
public sealed class WorkspaceService
{
    private const string Key = "workspaces";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IStorageEngine _storage;
    public WorkspaceService(IStorageEngine storage) => _storage = storage;

    public List<WorkspaceSpec> List()
    {
        try
        {
            string json = _storage.GetSetting(Key, "[]") ?? "[]";
            return JsonSerializer.Deserialize<List<WorkspaceSpec>>(json, JsonOptions) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    public WorkspaceResult Save(WorkspaceSpec workspace)
    {
        string error = Validate(workspace);
        if (error.Length > 0) return Fail(error);
        var items = List();
        items.RemoveAll(w => w.Name == workspace.Name);
        workspace.SavedAt = DateTime.UtcNow.ToString("O");
        items.Add(Clone(workspace));
        Persist(items);
        return new WorkspaceResult { Success = true, Workspace = Clone(workspace) };
    }

    public WorkspaceResult Delete(string name)
    {
        var items = List();
        var found = items.FirstOrDefault(w => w.Name == name);
        if (found is null) return Fail("Workspace not found.");
        items.Remove(found);
        Persist(items);
        return new WorkspaceResult { Success = true, Workspace = found };
    }

    public WorkspaceResult Import(string json)
    {
        WorkspaceSpec? workspace;
        try { workspace = JsonSerializer.Deserialize<WorkspaceSpec>(json, JsonOptions); }
        catch (JsonException) { return Fail("Not a valid workspace file."); }
        if (workspace is null) return Fail("Not a valid workspace file.");
        return Save(workspace);
    }

    public string Export(string name)
    {
        var workspace = List().FirstOrDefault(w => w.Name == name);
        return workspace is null ? string.Empty : JsonSerializer.Serialize(workspace, new JsonSerializerOptions(JsonOptions) { WriteIndented = true });
    }

    public static string Validate(WorkspaceSpec? workspace)
    {
        if (workspace is null) return "Workspace is missing.";
        if (workspace.Format != "asaasinator-workspace" || workspace.Version != 1) return "Unsupported workspace format.";
        if (string.IsNullOrWhiteSpace(workspace.Name) || workspace.Name.Length > 48) return "Workspace name must be 1–48 characters.";
        if (workspace.WindowMode is not ("tabs" or "floating")) return "Unknown window mode.";
        if (workspace.Entries.Count > 50) return "A workspace can hold at most 50 entries.";
        foreach (var entry in workspace.Entries)
        {
            if (entry.Kind is not ("app" or "web")) return "Unknown entry kind.";
            if (entry.Uri.Length > 512 || entry.Label.Length > 120 || entry.IconKey.Length > 120) return "Entry fields are too long.";
            if (entry.Kind == "app" && !entry.Uri.StartsWith("asaasinator://", StringComparison.OrdinalIgnoreCase))
                return "App entries must use asaasinator:// URIs.";
            if (entry.Kind == "web")
            {
                if (!Uri.TryCreate(entry.Uri, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                    return "Web entries must use an absolute http or https URL.";
            }
        }
        return string.Empty;
    }

    private void Persist(List<WorkspaceSpec> items) =>
        _storage.SetSetting(Key, JsonSerializer.Serialize(items, JsonOptions));

    private static WorkspaceResult Fail(string error) => new() { Success = false, Error = error };

    private static WorkspaceSpec Clone(WorkspaceSpec w) => JsonSerializer.Deserialize<WorkspaceSpec>(
        JsonSerializer.Serialize(w, JsonOptions), JsonOptions)!;
}
