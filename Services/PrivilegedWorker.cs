// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

using System.Text;
using System.Text.Json;
using asaasinator.Models;
using Photino.NET;

namespace asaasinator.Services;

/// <summary>
/// The Tier 2 worker: a SEPARATE process the shell spawns through
/// <see cref="PrivilegedSandbox"/>. It runs one privileged app package in its
/// OWN window (never embedded in the shell window) and can only append JSON
/// records to the queue. It never receives anything back: no reply is sent to
/// the app. See DECISIONS.md ("App privilege: shell-level only").
/// </summary>
public static class PrivilegedWorker
{
    public const string Flag = "--sandbox-worker";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static bool IsWorkerInvocation(string[] args) =>
        args.Contains(Flag, StringComparer.OrdinalIgnoreCase);

    private static string? ValueOf(string[] args, string key)
    {
        int index = Array.FindIndex(args, a => string.Equals(a, key, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>Runs the worker in this process (invoked from Main inside the sandbox).</summary>
    public static int Run(string[] args)
    {
        if (!OperatingSystem.IsLinux())
        {
            Console.Error.WriteLine("[worker] The privileged worker runs only on Linux.");
            return 2;
        }
        string queueDir = ValueOf(args, "--queue-dir") ?? Path.Combine(AppPaths.DataDir, "sandbox-queue");
        string appDir = ValueOf(args, "--app-dir") ?? Path.Combine(AppContext.BaseDirectory, "sandbox-apps");
        bool probe = args.Contains("--probe", StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(queueDir);
        string queueFile = Path.Combine(queueDir, (Path.GetFileName(appDir) ?? "app") + ".jsonl");

        AppManifest? manifest = LoadApp(appDir);
        if (manifest is null)
        {
            Console.Error.WriteLine("[worker] no readable app.json in " + appDir);
            return 2;
        }
        if (manifest.Privilege is null)
        {
            Console.Error.WriteLine("[worker] app did not request the privileged tier; refusing to run.");
            return 2;
        }
        var problems = manifest.Validate();
        if (problems.Count > 0)
        {
            Console.Error.WriteLine("[worker] invalid privileged app: " + string.Join(" ", problems));
            return 2;
        }

        void Append(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string single = line.ReplaceLineEndings(" ").Trim();
            // Bounded and append-only: the shell validates the schema afterwards.
            if (Encoding.UTF8.GetByteCount(single) > PrivilegedAppQueue.MaxLineBytes) return;
            using var stream = new FileStream(queueFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(single);
            Console.WriteLine("[worker] appended " + single);
        }

        PhotinoWindow? window = null;
        window = new PhotinoWindow()
            .SetTitle("Privileged app: " + manifest.AppName)
            .SetUseOsDefaultSize(false)
            .SetSize(760, 520)
            .Center()
            .SetResizable(true)
            .SetDevToolsEnabled(false)
            .SetContextMenuEnabled(false)
            .RegisterWebMessageReceivedHandler((_, message) =>
            {
                // One-way: the app can only hand records over; nothing is ever sent back.
                if (string.Equals(message, "__close__", StringComparison.Ordinal))
                {
                    window?.Close();
                    return;
                }
                Append(message);
            });
        window.LoadRawString(BuildAppHtml(manifest));

        if (probe)
        {
            // Test fixture convenience: never leave a probe window behind.
            var timer = new System.Timers.Timer(20000) { AutoReset = false };
            timer.Elapsed += (_, _) => { try { window.Close(); } catch { } };
            timer.Start();
        }
        window.WaitForClose();
        return 0;
    }

    private static AppManifest? LoadApp(string appDir)
    {
        try
        {
            string path = Path.Combine(appDir, "app.json");
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<AppManifest>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    /// <summary>
    /// The worker's window document. The app gets a deliberately tiny context:
    /// no network, no storage, no host data - only the ability to hand records
    /// over. Anything else is rejected inside the sandbox.
    /// </summary>
    private static string BuildAppHtml(AppManifest manifest)
    {
        string bridge = BridgeJs
            .Replace("__APP_ID__", JsonSerializer.Serialize(manifest.AppId ?? string.Empty))
            .Replace("__APP_NAME__", JsonSerializer.Serialize(manifest.AppName ?? string.Empty))
            .Replace("__THEME__", JsonSerializer.Serialize(manifest.Theme ?? "browser"));
        string js = (manifest.Ui.Js ?? string.Empty)
            .Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
        return "<!doctype html><html><head><meta charset=\"utf-8\"><style>"
            + (manifest.Ui.Css ?? string.Empty)
            + "</style></head><body>"
            + (manifest.Ui.Html ?? string.Empty)
            + "<script>" + js + "</script><script>" + bridge + "</script></body></html>";
    }

    private const string BridgeJs = """
        (function(){
          function post(type,payload){
            if(type!=='mineRecord')return Promise.reject(new Error('Blocked in the privileged sandbox: '+type));
            var record=Object.assign({},payload||{},{v:1,kind:'mine'});
            try{ window.external.sendMessage(JSON.stringify(record)); return Promise.resolve({appended:true}); }
            catch(e){ return Promise.reject(e); }
          }
          var ctx={
            container:document.querySelector('#app-root')||document.body,
            appId:__APP_ID__, appName:__APP_NAME__, theme:__THEME__,
            escape:function(v){return String(v==null?'':v).replace(/[&<>"']/g,function(c){return({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'})[c];});},
            log:function(){}, post:post
          };
          if(typeof mount==='function')mount(ctx);
        })();
        """;
}
