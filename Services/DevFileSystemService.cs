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

namespace asaasinator.Services;

public sealed class DevFsResult
{
    public bool Success { get; init; }
    public string Error { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public string[] Entries { get; init; } = Array.Empty<string>();
}

/// <summary>
/// C# enforcer for the opt-in developer filesystem capability. The shell only
/// flips the toggle; every path decision happens here. Sandboxed generated apps
/// can never reach these methods (the shell blocks the IPC names for them).
/// </summary>
public sealed class DevFileSystemService
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // Never exposed by the "always available" data-dir rule: saved browser logins
    // and the encrypted credential fallback.
    private static readonly string BrowserProfileRoot = Canonicalize(AppPaths.BrowserProfileDir);
    private static readonly string CredentialFile =
        Canonicalize(Path.Combine(AppPaths.DataDir, "credentials.enc"));

    private readonly IStorageEngine _storage;
    private string _root = string.Empty;

    public DevFileSystemService(IStorageEngine storage)
    {
        _storage = storage;
        DataDirRoot = Canonicalize(AppPaths.DataDir);

        bool saved = bool.TryParse(storage.GetSetting("devFsAccess", "false"), out bool enabled) && enabled;
        string? savedRoot = storage.GetSetting("devFsRoot", null);
        if (saved && !string.IsNullOrWhiteSpace(savedRoot) && IsDirectoryRootCandidate(savedRoot, out string canonical))
        {
            _root = canonical;
            Enabled = true; // restore a previously enabled, validated root
        }
        else
        {
            // A fresh install is always off, and an on-setting without a valid
            // root is never trusted.
            Enabled = false;
            Persist(false, string.Empty);
        }
    }

    public bool Enabled { get; private set; }
    public string Root => _root;
    public string DataDirRoot { get; }

    public void Enable()
    {
        Enabled = true;
        Persist(true, _root);
    }

    public void Disable()
    {
        Enabled = false;
        _root = string.Empty;
        Persist(false, string.Empty);
    }

    public bool SetRoot(string? path, out string error)
    {
        if (!Enabled) { error = "Experimental dev filesystem access is off."; return false; }
        if (!IsDirectoryRootCandidate(path, out string canonical))
        {
            error = "Choose an existing folder that is not your home or drive root.";
            return false;
        }
        _root = canonical;
        Persist(true, _root);
        error = string.Empty;
        return true;
    }

    public DevFsResult Read(string? path)
    {
        if (!IsAllowed(path, out string error)) return Denied(error);
        string safe = Canonicalize(path!);
        try { return new DevFsResult { Success = true, Content = File.ReadAllText(safe) }; }
        catch (Exception ex) { return Failed(ex.Message); }
    }

    public DevFsResult Write(string? path, string? content)
    {
        if (!IsAllowed(path, out string error)) return Denied(error);
        try
        {
            string safe = Canonicalize(path!);
            string? parent = Path.GetDirectoryName(safe);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.WriteAllText(safe, content ?? string.Empty);
            return new DevFsResult { Success = true };
        }
        catch (Exception ex) { return Failed(ex.Message); }
    }

    public DevFsResult List(string? path)
    {
        if (!IsAllowed(path, out string error)) return Denied(error);
        try
        {
            string safe = Canonicalize(path!);
            if (!Directory.Exists(safe)) return Failed("Folder not found.");
            return new DevFsResult
            {
                Success = true,
                Entries = Directory.GetFileSystemEntries(safe).Select(Path.GetFileName).ToArray()!
            };
        }
        catch (Exception ex) { return Failed(ex.Message); }
    }

    /// <summary>The app's own data dir is always available; the chosen root is opt-in only.</summary>
    public bool IsAllowed(string? path, out string error)
    {
        if (string.IsNullOrWhiteSpace(path)) { error = "A path is required."; return false; }

        // These are denied unconditionally, even if the user chose the data dir as
        // the dev root. Browser logins and API keys must never be reachable via devFs.
        if (IsWithin(BrowserProfileRoot, path!) ||
            string.Equals(Canonicalize(path!), CredentialFile, PathComparison))
        {
            error = "Access denied: saved browser logins and credentials are not available to devFs.";
            return false;
        }

        if (Enabled && !string.IsNullOrEmpty(_root) && IsWithin(_root, path!)) { error = string.Empty; return true; }
        if (IsWithin(DataDirRoot, path!)) { error = string.Empty; return true; }
        error = Enabled && string.IsNullOrEmpty(_root)
            ? "No root folder chosen yet."
            : "Access denied: path is outside the allowed folder.";
        return false;
    }

    private void Persist(bool enabled, string root)
    {
        _storage.SetSetting("devFsAccess", enabled.ToString());
        _storage.SetSetting("devFsRoot", root);
    }

    private static DevFsResult Denied(string error) => new() { Success = false, Error = error };
    private static DevFsResult Failed(string error) => new() { Success = false, Error = "Filesystem error: " + error };

    /// <summary>
    /// Resolve every existing component so symlinks (including intermediate
    /// ones) cannot escape the allowed root.
    /// </summary>
    public static string Canonicalize(string path)
    {
        string full = Path.GetFullPath(path);
        string drive = Path.GetPathRoot(full) ?? string.Empty;
        string current = drive;
        foreach (string part in full[drive.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo? item = Directory.Exists(current)
                ? new DirectoryInfo(current)
                : File.Exists(current) ? new FileInfo(current) : null;
            if (item is not null && (item.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                FileSystemInfo? target = item.ResolveLinkTarget(true);
                if (target is not null) current = Path.GetFullPath(target.FullName);
            }
        }
        return Path.GetFullPath(current);
    }

    public static bool IsWithin(string root, string candidate)
    {
        string allowed = Canonicalize(root).TrimEnd(Path.DirectorySeparatorChar);
        string actual = Canonicalize(candidate).TrimEnd(Path.DirectorySeparatorChar);
        if (allowed.Length == 0) return false;
        return string.Equals(actual, allowed, PathComparison) ||
               actual.StartsWith(allowed + Path.DirectorySeparatorChar, PathComparison);
    }

    private static bool IsDirectoryRootCandidate(string? path, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        string full = Path.GetFullPath(path);
        string drive = Path.GetPathRoot(full) ?? string.Empty;
        if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar),
                drive.TrimEnd(Path.DirectorySeparatorChar), PathComparison)) return false;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && string.Equals(full.TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar), PathComparison)) return false;
        canonical = Canonicalize(full);
        return Directory.Exists(canonical);
    }
}
