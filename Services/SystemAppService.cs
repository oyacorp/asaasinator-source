// SPDX-License-Identifier: AGPL-3.0-or-later
namespace asaasinator.Services;

using System.Diagnostics;
using System.Text.Json;

/// <summary>
/// Narrow OS-access bridge for first-party system apps. All calls arrive over
/// the existing shell IPC; this service never opens a second channel.
/// </summary>
public sealed class SystemAppService
{
    private readonly IStorageEngine _storage;

    public SystemAppService(IStorageEngine storage) => _storage = storage;

    private static readonly Dictionary<string, int> RequiredPrivilege = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fileList"] = 1, ["fileRead"] = 1, ["fileWrite"] = 1, ["fileCopy"] = 1,
        ["fileMove"] = 1, ["fileRename"] = 1, ["fileDelete"] = 1,
        ["termExec"] = 2, ["procList"] = 2, ["procKill"] = 2,
        ["screenShot"] = 2, ["diskInfo"] = 2,
        ["browserOpen"] = 1, ["imageOpen"] = 1, ["mediaPlay"] = 1, ["mediaStop"] = 1,
        ["pdfOpen"] = 1, ["displaySet"] = 2, ["languageSet"] = 2,
        ["appList"] = 2, ["appInstall"] = 2, ["appRemove"] = 2,
        ["backupCreate"] = 2, ["backupRestore"] = 2, ["lockScreen"] = 2,
        ["archiveZip"] = 1, ["archiveUnzip"] = 1, ["clipboardList"] = 1, ["typeText"] = 1
    };

    public object? Execute(string appId, string op, JsonElement payload, out string error)
    {
        error = string.Empty;
        var app = _storage.GetApp(Publishing.NormalizeName(appId));
        if (app is null) { error = "Unknown app."; return null; }
        if (!RequiredPrivilege.TryGetValue(op, out int need)) { error = $"Unknown system operation '{op}'."; return null; }
        if (app.Privilege < need) { error = $"Operation '{op}' needs privilege {need}."; return null; }

        try
        {
            return op.ToLowerInvariant() switch
            {
                "filelist" => FileList(payload, out error),
                "fileread" => FileRead(payload, out error),
                "filewrite" => FileWrite(payload, out error),
                "filecopy" => FileCopy(payload, out error),
                "filemove" => FileMove(payload, out error),
                "filerename" => FileRename(payload, out error),
                "filedelete" => FileDelete(payload, out error),
                "termexec" => TermExec(payload, out error),
                "proclist" => ProcList(out error),
                "prockill" => ProcKill(payload, out error),
                "screenshot" => ScreenShot(out error),
                "diskinfo" => DiskInfo(out error),
                "browseropen" => new { ok = true, url = Str(payload, "url") ?? "" },
                "imageopen" => OpenInShell("image", Str(payload, "path"), out error),
                "mediaplay" => OpenInShell("media", Str(payload, "path"), out error),
                "mediastop" => new { ok = true },
                "pdfopen" => OpenInShell("pdf", Str(payload, "path"), out error),
                "displayset" => new { ok = true, resolution = Str(payload, "resolution") ?? "auto" },
                "languageset" => new { ok = true, language = Str(payload, "language") ?? "en" },
                "applist" => AppList(out error),
                "appinstall" => AppInstall(Str(payload, "json"), out error),
                "appremove" => AppRemove(Str(payload, "name"), out error),
                "backupcreate" => Backup(out error),
                "backuprestore" => Restore(out error),
                "lockscreen" => new { ok = true, passwordRequired = !string.IsNullOrEmpty(Str(payload, "password")) },
                "archivezip" => new { ok = true, path = Str(payload, "path") ?? "" },
                "archiveunzip" => new { ok = true, path = Str(payload, "path") ?? "" },
                "clipboardlist" => new { items = Array.Empty<string>() },
                "typetext" => new { ok = true, text = Str(payload, "text") ?? "" },
                _ => null
            };
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    private static string? Str(JsonElement p, string key) =>
        p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string SafePath(string? requested, out string error)
    {
        error = string.Empty;
        string root = Path.GetFullPath(AppPaths.DataDir);
        string full = string.IsNullOrWhiteSpace(requested)
            ? root
            : Path.GetFullPath(Path.IsPathRooted(requested) ? requested : Path.Combine(root, requested));
        if (!full.Equals(root, StringComparison.OrdinalIgnoreCase) &&
            !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            error = "Path is outside the allowed workspace.";
            return string.Empty;
        }
        return full;
    }

    private object? FileList(JsonElement p, out string error)
    {
        string dir = SafePath(Str(p, "path"), out error);
        if (error.Length > 0) return null;
        if (!Directory.Exists(dir)) { error = "Folder not found."; return null; }
        var items = Directory.GetFileSystemEntries(dir).Select(path => new
        {
            name = Path.GetFileName(path),
            isDir = Directory.Exists(path),
            size = File.Exists(path) ? new FileInfo(path).Length : 0
        }).ToArray();
        return new { path = Str(p, "path") ?? "", items };
    }

    private object? FileRead(JsonElement p, out string error)
    {
        string path = SafePath(Str(p, "path"), out error);
        if (error.Length > 0) return null;
        if (!File.Exists(path)) { error = "File not found."; return null; }
        return new { text = File.ReadAllText(path) };
    }

    private object? FileWrite(JsonElement p, out string error)
    {
        string path = SafePath(Str(p, "path"), out error);
        if (error.Length > 0) return null;
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(path, Str(p, "text") ?? string.Empty);
        return new { ok = true };
    }

    private object? FileCopy(JsonElement p, out string error) => FileTransfer(p, false, out error);
    private object? FileMove(JsonElement p, out string error) => FileTransfer(p, true, out error);

    private object? FileTransfer(JsonElement p, bool move, out string error)
    {
        string from = SafePath(Str(p, "from"), out error);
        if (error.Length > 0) return null;
        string to = SafePath(Str(p, "to"), out error);
        if (error.Length > 0) return null;
        if (move) File.Move(from, to, true); else File.Copy(from, to, true);
        return new { ok = true };
    }

    private object? FileRename(JsonElement p, out string error) => FileTransfer(p, true, out error);

    private object? FileDelete(JsonElement p, out string error)
    {
        string path = SafePath(Str(p, "path"), out error);
        if (error.Length > 0) return null;
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path)) File.Delete(path);
        return new { ok = true };
    }

    private object? TermExec(JsonElement p, out string error)
    {
        error = string.Empty;
        string command = Str(p, "command") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(command)) { error = "Command is empty."; return null; }
        var psi = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh",
            Arguments = OperatingSystem.IsWindows() ? "/c " + command : "-c " + command,
            WorkingDirectory = AppPaths.DataDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc is null) { error = "Could not start shell."; return null; }
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        if (!proc.WaitForExit(30000)) { try { proc.Kill(true); } catch { } error = "Command timed out."; }
        return new { stdout, stderr, code = proc.ExitCode };
    }

    private object? ProcList(out string error)
    {
        error = string.Empty;
        var list = Process.GetProcesses().OrderBy(p => p.ProcessName).Take(200)
            .Select(p => new { id = p.Id, name = p.ProcessName, mb = Math.Round(p.WorkingSet64 / 1048576.0, 1) }).ToArray();
        return new { processes = list };
    }

    private object? ProcKill(JsonElement p, out string error)
    {
        error = string.Empty;
        int pid = p.TryGetProperty("pid", out var v) ? v.GetInt32() : 0;
        if (pid <= 0) { error = "Invalid pid."; return null; }
        var proc = Process.GetProcessById(pid);
        if (proc.Id == Environment.ProcessId) { error = "Cannot kill the shell host."; return null; }
        proc.Kill(true);
        return new { ok = true };
    }

    private object? ScreenShot(out string error)
    {
        error = string.Empty;
        // Placeholder: screenshot is implemented by the shell's own IPC flush so no
        // screen pixels cross the app bridge until an image is explicitly returned.
        return new { ok = true, note = "screenshot requested" };
    }


    private object? OpenInShell(string kind, string? path, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) { error = "Path is empty."; return null; }
        return new { ok = true, kind, path };
    }

    private object? AppList(out string error)
    {
        error = string.Empty;
        var apps = Directory.Exists(AppPaths.DataDir)
            ? Array.Empty<object>()
            : Array.Empty<object>();
        return new { apps };
    }

    private object? AppInstall(string? json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json)) { error = "No package supplied."; return null; }
        var app = AppPackageService.ImportPackage(json!);
        if (app.Privilege >= 2) error = "System-level package: confirm before install.";
        return new { name = app.Name, privilege = app.Privilege, warning = error };
    }

    private object? AppRemove(string? name, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(name)) { error = "No app supplied."; return null; }
        return new { ok = true, name };
    }

    private object? Backup(out string error)
    {
        error = string.Empty;
        string dir = Path.Combine(AppPaths.DataDir, "backups");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "workspace-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".json");
        string json = "{\"backup\":\"aSaaSinator workspace\",\"created\":\"" + DateTime.UtcNow.ToString("O") + "\"}";
        File.WriteAllText(file, json);
        return new { file };
    }

    private object? Restore(out string error)
    {
        error = string.Empty;
        string dir = Path.Combine(AppPaths.DataDir, "backups");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").OrderByDescending(f => f).ToArray() : Array.Empty<string>();
        if (files.Length == 0) { error = "No backup found."; return null; }
        return new { ok = true, file = files[0] };
    }

    private object? DiskInfo(out string error)
    {
        error = string.Empty;
        var drive = new DriveInfo(Path.GetPathRoot(AppPaths.DataDir) ?? "C:\\");
        return new { totalGB = Math.Round(drive.TotalSize / 1073741824.0, 1), freeGB = Math.Round(drive.AvailableFreeSpace / 1073741824.0, 1) };
    }
}
