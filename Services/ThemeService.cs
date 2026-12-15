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
using System.Text.RegularExpressions;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Theme catalog and editor. Built-in themes are code-defined and immutable;
/// user themes are persisted through the storage engine and can be created,
/// edited, duplicated and deleted. All values are validated before storage so
/// the shell never injects unchecked CSS into the DOM.
/// </summary>
public sealed class ThemeService
{
    private const string SettingKey = "customThemes";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex ColorPattern = new("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly Regex RadiusPattern = new("^\\d{1,3}px$", RegexOptions.Compiled);
    private static readonly Regex IdPattern = new("^custom-[a-z0-9-]{1,48}$", RegexOptions.Compiled);

    /// <summary>Backdrop presets. The shell maps these keys to fixed gradient strings.</summary>
    public static readonly string[] Backdrops = { "none", "blue", "warm", "aurora", "nord", "neon" };

    private static readonly Dictionary<string, ThemeDefinition> Defaults = BuildDefaults();

    private readonly IStorageEngine _storage;

    public ThemeService(IStorageEngine storage) => _storage = storage;

    public bool IsBuiltin(string id) => Defaults.ContainsKey(id);

    public List<ThemeDefinition> All()
    {
        var result = Defaults.Values.Select(Clone).ToList();
        result.AddRange(LoadCustom().Select(Clone));
        return result;
    }

    public ThemeResult Save(ThemeDefinition theme)
    {
        if (theme is null) return Fail("No theme was supplied.");
        string id = (theme.Id ?? string.Empty).Trim();
        if (id.Length > 0 && IsBuiltin(id)) return Fail("Built-in themes cannot be edited. Duplicate one to make your own.");

        string name = (theme.Name ?? string.Empty).Trim();
        if (name.Length is < 1 or > 48) return Fail("Theme name must be 1–48 characters.");

        string error = Validate(theme.Tokens);
        if (error.Length > 0) return Fail(error);

        var custom = LoadCustom();
        ThemeDefinition? existing = id.Length > 0
            ? custom.FirstOrDefault(t => t.Id == id)
            : null;
        if (id.Length > 0 && existing is null && !IdPattern.IsMatch(id))
            return Fail("Theme id must start with 'custom-' and contain only lowercase letters, digits and dashes.");

        if (existing is null)
        {
            id = NewId(name, custom);
            existing = new ThemeDefinition { Id = id, Builtin = false };
            custom.Add(existing);
        }

        existing.Name = name;
        existing.Builtin = false;
        existing.Tokens = CloneTokens(theme.Tokens);
        existing.UpdatedAt = DateTime.UtcNow.ToString("O");
        Persist(custom);
        return new ThemeResult { Success = true, Theme = Clone(existing) };
    }

    public ThemeResult Delete(string id)
    {
        if (IsBuiltin(id)) return Fail("Built-in themes cannot be deleted.");
        var custom = LoadCustom();
        ThemeDefinition? theme = custom.FirstOrDefault(t => t.Id == id);
        if (theme is null) return Fail("Theme not found.");
        custom.Remove(theme);
        Persist(custom);
        return new ThemeResult { Success = true, Theme = Clone(theme) };
    }

    public ThemeResult Duplicate(string id, string? name = null)
    {
        ThemeDefinition? source = All().FirstOrDefault(t => t.Id == id);
        if (source is null) return Fail("Theme not found.");

        string baseName = string.IsNullOrWhiteSpace(name) ? source.Name + " copy" : name.Trim();
        var custom = LoadCustom();
        string uniqueName = baseName;
        for (int i = 2; custom.Any(t => t.Name == uniqueName) || All().Any(t => t.Id != id && t.Name == uniqueName); i++)
            uniqueName = baseName + " " + i;

        var copy = new ThemeDefinition
        {
            Id = NewId(uniqueName, custom),
            Name = uniqueName,
            Builtin = false,
            Tokens = CloneTokens(source.Tokens),
            UpdatedAt = DateTime.UtcNow.ToString("O")
        };
        custom.Add(copy);
        Persist(custom);
        return new ThemeResult { Success = true, Theme = Clone(copy) };
    }

    private static string Validate(ThemeTokens? tokens)
    {
        if (tokens is null) return "Theme tokens are missing.";
        string[] colors =
        {
            tokens.Bg, tokens.Panel, tokens.Panel2, tokens.Border, tokens.Text,
            tokens.Muted, tokens.Accent, tokens.Accent2, tokens.Ok, tokens.Warn, tokens.Err
        };
        if (colors.Any(c => !ColorPattern.IsMatch(c ?? string.Empty)))
            return "Colors must be hex values such as #1a73e8 or #fff.";
        if (!Backdrops.Contains(tokens.BgGrad ?? string.Empty))
            return "Unknown backdrop preset.";
        if (!RadiusPattern.IsMatch(tokens.Radius ?? string.Empty))
            return "Corner radius must be a pixel value such as 12px.";
        return string.Empty;
    }

    private static string NewId(string name, List<ThemeDefinition> existing)
    {
        string slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) slug = "theme";
        if (slug.Length > 36) slug = slug[..36].Trim('-');
        string id = "custom-" + slug;
        for (int i = 2; existing.Any(t => t.Id == id); i++)
            id = "custom-" + slug + "-" + i;
        return id;
    }

    private List<ThemeDefinition> LoadCustom()
    {
        string json = _storage.GetSetting(SettingKey, "[]") ?? "[]";
        try
        {
            return JsonSerializer.Deserialize<List<ThemeDefinition>>(json, JsonOptions) ?? new List<ThemeDefinition>();
        }
        catch (JsonException)
        {
            return new List<ThemeDefinition>();
        }
    }

    private void Persist(List<ThemeDefinition> themes) =>
        _storage.SetSetting(SettingKey, JsonSerializer.Serialize(themes, JsonOptions));

    private static ThemeResult Fail(string error) => new() { Success = false, Error = error };

    private static ThemeDefinition Clone(ThemeDefinition source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Builtin = source.Builtin,
        Tokens = CloneTokens(source.Tokens),
        UpdatedAt = source.UpdatedAt
    };

    private static ThemeTokens CloneTokens(ThemeTokens t) => new()
    {
        Bg = t.Bg, BgGrad = t.BgGrad, Panel = t.Panel, Panel2 = t.Panel2,
        Border = t.Border, Text = t.Text, Muted = t.Muted, Accent = t.Accent,
        Accent2 = t.Accent2, Ok = t.Ok, Warn = t.Warn, Err = t.Err, Radius = t.Radius
    };

    private static ThemeTokens Tokens(string bg, string grad, string panel, string panel2, string border,
        string text, string muted, string accent, string accent2, string ok, string warn, string err, string radius) =>
        new()
        {
            Bg = bg, BgGrad = grad, Panel = panel, Panel2 = panel2, Border = border,
            Text = text, Muted = muted, Accent = accent, Accent2 = accent2,
            Ok = ok, Warn = warn, Err = err, Radius = radius
        };

    private static Dictionary<string, ThemeDefinition> BuildDefaults()
    {
        var items = new[]
        {
            new ThemeDefinition { Id = "browser", Name = "Browser", Builtin = true, Tokens = Tokens(
                "#f8f9fb", "none", "#ffffff", "#f1f4f9", "#dbe1ec", "#0b1020", "#4a5878",
                "#0057d9", "#41b6ff", "#188038", "#e37400", "#d93025", "10px") },
            new ThemeDefinition { Id = "light", Name = "Light", Builtin = true, Tokens = Tokens(
                "#fbf7f0", "warm", "#fffdf9", "#faf5ec", "#e7dcc9", "#3b2f24", "#8a7a68",
                "#b45309", "#0f766e", "#188038", "#e37400", "#d93025", "14px") },
            new ThemeDefinition { Id = "midnight", Name = "Midnight", Builtin = true, Tokens = Tokens(
                "#0a0e16", "blue", "#111827", "#151d2c", "#26324a", "#e8eefb", "#8b9ab3",
                "#5b8cff", "#22d3ee", "#34d399", "#fbbf24", "#fb7185", "14px") },
            new ThemeDefinition { Id = "aurora", Name = "Aurora", Builtin = true, Tokens = Tokens(
                "#071018", "aurora", "#0d1b26", "#102431", "#1e4352", "#d8f3f7", "#7fb0bd",
                "#22d3ee", "#a78bfa", "#34d399", "#fbbf24", "#fb7185", "16px") },
            new ThemeDefinition { Id = "nord", Name = "Nord", Builtin = true, Tokens = Tokens(
                "#2e3440", "nord", "#3b4252", "#434c5e", "#4c566a", "#eceff4", "#a9b4c6",
                "#88c0d0", "#a3be8c", "#a3be8c", "#ebcb8b", "#bf616a", "12px") },
            new ThemeDefinition { Id = "cyberpunk", Name = "Cyberpunk", Builtin = true, Tokens = Tokens(
                "#08020f", "neon", "#12051e", "#1a0a2b", "#5b1a6b", "#fdf4ff", "#c084fc",
                "#ff2bd6", "#39ff14", "#39ff14", "#ffe066", "#ff4d6d", "4px") },
            new ThemeDefinition { Id = "dark", Name = "Dark", Builtin = true, Tokens = Tokens(
                "#121317", "none", "#1c1e24", "#24272e", "#353944", "#f2f4f8", "#a0a8b8",
                "#7aa2f7", "#9ece6a", "#4ade80", "#fbbf24", "#fb7185", "12px") }
        };
        return items.ToDictionary(t => t.Id);
    }
}

