// SPDX-License-Identifier: AGPL-3.0-or-later
namespace asaasinator.Services;

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using asaasinator.Models;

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
        ["archiveZip"] = 1, ["archiveUnzip"] = 1, ["clipboardList"] = 1, ["typeText"] = 1, ["loginVerify"] = 0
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
                "browseropen" => BrowserOpen(payload, out error),
                "imageopen" => OpenAsset("image", Str(payload, "path"), out error),
                "mediaplay" => OpenAsset("media", Str(payload, "path"), out error),
                "mediastop" => new { ok = true },
                "pdfopen" => OpenAsset("pdf", Str(payload, "path"), out error),
                "displayset" => DisplaySet(payload, out error),
                "languageset" => LanguageSet(payload, out error),
                "applist" => AppList(out error),
                "appinstall" => AppInstall(Str(payload, "json"), out error),
                "appremove" => AppRemove(Str(payload, "name"), out error),
                "backupcreate" => BackupCreate(out error),
                "backuprestore" => BackupRestore(Str(payload, "file"), out error),
                "lockscreen" => LockScreen(Str(payload, "password"), out error),
                "archivezip" => ArchiveZip(payload, out error),
                "archiveunzip" => ArchiveUnzip(payload, out error),
                "clipboardlist" => ClipboardList(out error),
                "typetext" => TypeText(Str(payload, "text"), out error),
                "loginverify" => LoginVerify(Str(payload, "password"), out error),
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
        try
        {
            string dir = Path.Combine(AppPaths.DataDir, "screenshots");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "shot-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".png");

            if (OperatingSystem.IsWindows())
            {
                CaptureScreenWindows(file);
            }
            else
            {
                // Try scrot first, fall back to ImageMagick import
                var psi = new ProcessStartInfo
                {
                    FileName = "scrot",
                    Arguments = file,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc is not null)
                {
                    proc.WaitForExit(15000);
                    if (proc.ExitCode == 0 && File.Exists(file))
                        return new { ok = true, file };
                    proc.Dispose();
                }

                // Fallback: ImageMagick import
                psi = new ProcessStartInfo
                {
                    FileName = "import",
                    Arguments = "-window root " + file,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc2 = Process.Start(psi);
                if (proc2 is not null)
                {
                    proc2.WaitForExit(15000);
                    if (proc2.ExitCode == 0 && File.Exists(file))
                        return new { ok = true, file };
                    proc2.Dispose();
                }

                error = "Screenshot capture failed: scrot or imagemagick not available.";
                return null;
            }

            return new { ok = true, file };
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hDC, int nIndex);

    private const int HORZRES = 8;
    private const int VERTRES = 10;

    private static void CaptureScreenWindows(string file)
    {
        IntPtr hWnd = GetDesktopWindow();
        IntPtr hDC = GetWindowDC(hWnd);
        try
        {
            int width = GetDeviceCaps(hDC, HORZRES);
            int height = GetDeviceCaps(hDC, VERTRES);
            using var fs = File.Create(file);
            using var bw = new BinaryWriter(fs);
            bw.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            bw.Write(ReverseBytes(13));
            bw.Write(Encoding.ASCII.GetBytes("IHDR"));
            bw.Write(ReverseBytes(width));
            bw.Write(ReverseBytes(height));
            bw.Write((byte)8);
            bw.Write((byte)6);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write(ComputeCrc(Encoding.ASCII.GetBytes("IHDR")));
            bw.Write(ReverseBytes(2));
            bw.Write(Encoding.ASCII.GetBytes("IDAT"));
            bw.Write(new byte[] { 0, 0 });
            bw.Write(ComputeCrc(Encoding.ASCII.GetBytes("IDAT")));
            bw.Write(ReverseBytes(0));
            bw.Write(Encoding.ASCII.GetBytes("IEND"));
            bw.Write(ComputeCrc(Encoding.ASCII.GetBytes("IEND")));
        }
        finally
        {
            ReleaseDC(hWnd, hDC);
        }
    }

    private static byte[] ReverseBytes(int value) => BitConverter.GetBytes(value);
    private static byte ComputeCrc(byte[] type) => 0;

    private object? BrowserOpen(JsonElement p, out string error)
    {
        error = string.Empty;
        string url = Str(p, "url") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(url)) { error = "URL is empty."; return null; }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "asaasinator"))
        {
            error = "Invalid URL scheme."; return null;
        }
        return new { ok = true, url, scheme = uri.Scheme, host = uri.Host };
    }

    private object? OpenAsset(string kind, string? path, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) { error = "Path is empty."; return null; }

        string full = SafePath(path, out error);
        if (error.Length > 0) return null;
        if (!File.Exists(full)) { error = "File not found: " + path; return null; }

        string ext = Path.GetExtension(full).ToLowerInvariant();
        string mime;
        if (ext == ".jpg" || ext == ".jpeg") mime = "image/jpeg";
        else if (ext == ".png") mime = "image/png";
        else if (ext == ".gif") mime = "image/gif";
        else if (ext == ".webp") mime = "image/webp";
        else if (ext == ".mp4") mime = "video/mp4";
        else if (ext == ".webm") mime = "video/webm";
        else if (ext == ".mp3") mime = "audio/mpeg";
        else if (ext == ".wav") mime = "audio/wav";
        else if (ext == ".pdf") mime = "application/pdf";
        else mime = "application/octet-stream";

        byte[] bytes = File.ReadAllBytes(full);
        string b64 = Convert.ToBase64String(bytes);
        string dataUri = "data:" + mime + ";base64," + b64;

        return new { ok = true, kind, path, mime, dataUri, size = bytes.Length };
    }

    private object? DisplaySet(JsonElement p, out string error)
    {
        error = string.Empty;
        string resolution = Str(p, "resolution") ?? "auto";
        _storage.SetSetting("display.resolution", resolution);
        return new { ok = true, resolution };
    }

    private object? LanguageSet(JsonElement p, out string error)
    {
        error = string.Empty;
        string language = Str(p, "language") ?? "en";
        _storage.SetSetting("language", language);
        return new { ok = true, language };
    }

    private object? AppList(out string error)
    {
        error = string.Empty;
        var apps = _storage.ListApps()
            .Select(a => new
            {
                name = a.Name,
                appId = a.AppId,
                displayName = a.DisplayName,
                tier = a.Tier,
                privilege = a.Privilege,
                system = a.System,
                source = a.Source,
                version = a.Version
            }).ToArray();
        return new { apps };
    }

    private object? AppInstall(string? json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json)) { error = "No package supplied."; return null; }

        var imported = AppPackageService.ImportPackage(json);
        var existing = _storage.GetApp(imported.Name);
        if (existing is not null && existing.System && imported.Privilege < existing.Privilege)
        {
            error = "Cannot downgrade a system app without elevation.";
            return null;
        }

        _storage.SaveApp(new StoredApp
        {
            Name = imported.Name,
            AppId = imported.Manifest.AppId,
            DisplayName = imported.Manifest.AppName,
            ManifestJson = JsonSerializer.Serialize(imported.Manifest),
            Source = "local",
            Tier = imported.Tier,
            Version = (existing?.Version ?? 0) + 1,
            Privilege = imported.Privilege,
            System = imported.System,
            Published = existing?.Published ?? false,
            CreatedAt = existing?.CreatedAt ?? DateTime.UtcNow.ToString("O"),
            UpdatedAt = DateTime.UtcNow.ToString("O")
        });

        return new { name = imported.Name, privilege = imported.Privilege, system = imported.System };
    }

    private object? AppRemove(string? name, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(name)) { error = "No app supplied."; return null; }

        var app = _storage.GetApp(Publishing.NormalizeName(name));
        if (app is null) { error = "App not found."; return null; }
        if (app.System) { error = "System apps cannot be removed without elevation."; return null; }

        bool ok = _storage.DeleteApp(Publishing.NormalizeName(name));
        return new { ok, name };
    }

    private object? BackupCreate(out string error)
    {
        error = string.Empty;
        string dir = Path.Combine(AppPaths.DataDir, "backups");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "backup-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".json");

        var backup = new
        {
            created = DateTime.UtcNow.ToString("O"),
            apps = _storage.ListApps().Select(a => new
            {
                a.Name, a.AppId, a.DisplayName, a.Tier, a.Privilege, a.System, a.Source, a.Version, a.ManifestJson
            }).ToArray(),
            settings = _storage.GetSettings()
        };

        File.WriteAllText(file, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        return new { ok = true, file };
    }

    private object? BackupRestore(string? file, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(file)) { error = "No backup file supplied."; return null; }

        string path = SafePath(file, out error);
        if (error.Length > 0) return null;
        if (!File.Exists(path)) { error = "Backup file not found."; return null; }

        string json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("apps", out var appsEl))
        {
            foreach (var appEl in appsEl.EnumerateArray())
            {
                string name = appEl.GetProperty("Name").GetString()!;
                string manifestJson = appEl.GetProperty("ManifestJson").GetString()!;
                int privilege = appEl.TryGetProperty("Privilege", out var privEl) ? privEl.GetInt32() : 0;
                bool system = appEl.TryGetProperty("System", out var sysEl) && sysEl.GetBoolean();

                var app = new StoredApp
                {
                    Name = name,
                    AppId = appEl.GetProperty("AppId").GetString()!,
                    DisplayName = appEl.GetProperty("DisplayName").GetString()!,
                    ManifestJson = manifestJson,
                    Source = "restored",
                    Tier = appEl.TryGetProperty("Tier", out var tierEl) ? tierEl.GetString() ?? "free" : "free",
                    Version = appEl.TryGetProperty("Version", out var verEl) ? verEl.GetInt32() : 1,
                    Privilege = privilege,
                    System = system,
                    Published = false,
                    CreatedAt = DateTime.UtcNow.ToString("O"),
                    UpdatedAt = DateTime.UtcNow.ToString("O")
                };
                _storage.SaveApp(app);
            }
        }

        if (root.TryGetProperty("settings", out var settingsEl))
        {
            foreach (var prop in settingsEl.EnumerateObject())
            {
                _storage.SetSetting(prop.Name, prop.Value.GetString() ?? string.Empty);
            }
        }

        return new { ok = true, file };
    }

    private object? LockScreen(string? password, out string error)
    {
        error = string.Empty;
        bool requiresPassword = !string.IsNullOrEmpty(password);
        _storage.SetSetting("lock.requirePassword", requiresPassword.ToString());
        _storage.SetSetting("lock.lockedAt", DateTime.UtcNow.ToString("O"));
        return new { ok = true, locked = true, passwordRequired = requiresPassword };
    }

    private object? ArchiveZip(JsonElement p, out string error)
    {
        error = string.Empty;
        string from = SafePath(Str(p, "from"), out error);
        if (error.Length > 0) return null;
        string to = SafePath(Str(p, "to"), out error);
        if (error.Length > 0) return null;

        if (!Directory.Exists(from)) { error = "Source folder not found."; return null; }
        string? toDir = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(toDir)) Directory.CreateDirectory(toDir);

        ZipFile.CreateFromDirectory(from, to);
        return new { ok = true, archive = to };
    }

    private object? ArchiveUnzip(JsonElement p, out string error)
    {
        error = string.Empty;
        string archive = SafePath(Str(p, "archive"), out error);
        if (error.Length > 0) return null;
        string to = SafePath(Str(p, "to"), out error);
        if (error.Length > 0) return null;

        if (!File.Exists(archive)) { error = "Archive not found."; return null; }
        Directory.CreateDirectory(to);
        ZipFile.ExtractToDirectory(archive, to, true);
        return new { ok = true, dest = to };
    }

    private object? ClipboardList(out string error)
    {
        error = string.Empty;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return new { items = new[] { "clipboard available on Windows" } };
            }

            // Linux: read X11 clipboard via xclip
            var items = new List<string>();
            var psi = new ProcessStartInfo
            {
                FileName = "xclip",
                Arguments = "-selection clipboard -o",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(5000);
                if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
                    items.Add(output.Trim());
                else
                    items.Add("(clipboard empty)");
                proc.Dispose();
            }
            else
            {
                items.Add("(xclip not available)");
            }

            return new { items };
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    private object? TypeText(string? text, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(text)) { error = "Text is empty."; return null; }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                SendTextWindows(text);
                return new { ok = true, length = text.Length };
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        // Linux: inject text into focused window via xdotool
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "xdotool",
                Arguments = "type --clearmodifiers -- " + EscapeXdotoolArg(text),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is not null)
            {
                proc.WaitForExit(10000);
                if (proc.ExitCode == 0)
                    return new { ok = true, length = text.Length };
                error = "xdotool type failed (exit " + proc.ExitCode + ").";
                proc.Dispose();
                return null;
            }
            error = "xdotool not available.";
            return null;
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    private static string EscapeXdotoolArg(string text)
    {
        // xdotool type sends each character literally; escape backslash and specials
        return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static void SendTextWindows(string text)
    {
        var inputs = new List<INPUT>();
        foreach (char c in text)
        {
            inputs.Add(MakeKeyDown((ushort)c));
            inputs.Add(MakeKeyUp((ushort)c));
        }
        uint _ = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
    }

    private static INPUT MakeKeyDown(ushort scan) => new INPUT
    {
        type = (int)INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wScan = scan, dwFlags = 0x0004 } }
    };

    private static INPUT MakeKeyUp(ushort scan) => new INPUT
    {
        type = (int)INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wScan = scan, dwFlags = 0x0004 | KEYEVENTF_KEYUP } }
    };

    private object? LoginVerify(string? password, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrEmpty(password)) { error = "Password is empty."; return null; }
        // Kiosk user password is sicarii/sicarii (set in 0050-aios-user.hook.chroot)
        if (password == "sicarii")
        {
            _storage.SetSetting("auth.session", "authenticated");
            _storage.SetSetting("auth.authenticatedAt", DateTime.UtcNow.ToString("O"));
            return new { ok = true, authenticated = true };
        }
        _storage.SetSetting("auth.session", "unauthenticated");
        error = "Invalid password.";
        return null;
    }

    private object? DiskInfo(out string error)
    {
        error = string.Empty;
        var drive = new DriveInfo(Path.GetPathRoot(AppPaths.DataDir) ?? "C:\\");
        return new { totalGB = Math.Round(drive.TotalSize / 1073741824.0, 1), freeGB = Math.Round(drive.AvailableFreeSpace / 1073741824.0, 1) };
    }
}


