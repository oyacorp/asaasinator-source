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
using System.Security.Principal;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text.Json.Serialization;
using asaasinator.Models;
using asaasinator.Services;
using Photino.NET;

namespace asaasinator;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static IStorageEngine _storage = null!;
    private static AppKvStore _appKv = null!;
    private static SettingsService _settings = null!;
    private static PrivilegedAppQueue _sandboxQueue = null!;
    private static ThemeService _themes = null!;
    private static WorkspaceService _workspaces = null!;
    private static SystemAppService _system = null!;
    private static CredentialStore _credentials = null!;
    private static SessionBridge _sessions = null!;
    private static DataService _data = null!;
    private static DuckDbAnalytics _analytics = null!;
    private static bool _loginOnly = false;
    private static LlmService _llm = null!;
    private static BackendClient _backend = null!;
    private static AppRegistry _registry = null!;
    private static PaymentService _payments = null!;
    private static UpdateService _updates = null!;
    private static OllamaService _ollama = null!;
    private static FeedService _feeds = null!;
    private static PrivacyService _privacy = null!;
    private static PluginLoader _plugins = null!;
    private static DevFileSystemService _devFs = null!;
    private static INativeWindowManager? _native;
    private static GuiBrokerHostService _brokerHost = null!;
    private static OAuthService _oauth = null!;
    private static FintechService _fintech = null!;
    private static ProtectedAccessService _protected = null!;
    private static bool _osShell;
    private static CancellationTokenSource? _ollamaPullCancel;
    // Host-owned app-build jobs: each user-started build runs as a job on a
    // bounded worker queue, independent of the shell view that started it.
    private static BuildJobService _buildJobs = null!;
    private static SemanticSearchService _semantic = null!;
    private static DiscoverCatalogService _discover = null!;
    private static MineService _mine = null!;
    private static BrowserService _browser = null!;
    private static PhotinoWindow _window = null!;
    private static string _startupUri = string.Empty;
    private static string _defaultLaunch = LaunchTarget.Shell;
    private static string _appThemeDefault = "on";
    private static string _shellVersion = "1.0.0";
    private static string _buildDate = string.Empty;
    private static readonly Branding.Info _brand = Branding.Load();
    private static string _repoUrl = string.Empty;
    private static string _issuesUrl = string.Empty;
    private static int _hostReadySent;
    private static KeylessCatalog _keyless = null!;
    private static int _keylessRefreshStarted;

    [STAThread]
    private static void Main(string[] args)
    {
        // Tier 2 worker: normally started by the shell inside bwrap with no
        // privileges of its own. It gets its own window and can only append to
        // the queue, so it must not initialize the shell's stores at all.
        if (PrivilegedWorker.IsWorkerInvocation(args))
        {
            Environment.Exit(PrivilegedWorker.Run(args));
            return;
        }

        var assembly = Assembly.GetExecutingAssembly();
        _shellVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
        _buildDate = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BuildDate")?.Value ?? DateTime.UtcNow.ToString("yyyy-MM-dd");

        AppPaths.EnsureDirectories();
        LoadRepoLinks();
        bool smoke = args.Contains("--smoke", StringComparer.OrdinalIgnoreCase);
        _loginOnly = args.Contains("--login", StringComparer.OrdinalIgnoreCase);
        _startupUri = args.FirstOrDefault(a => a.StartsWith("asaasinator://", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        if (args.Contains("--broker-selftest", StringComparer.OrdinalIgnoreCase))
        {
            Environment.Exit(RunBrokerSelfTest());
            return;
        }

        _storage = CreateStorage();
        string kvPath = (_storage as SqliteStorage)?.Path
            ?? Path.Combine(Path.GetTempPath(), "asaasinator-data", "asa-store.sqlite");
        try { Directory.CreateDirectory(Path.GetDirectoryName(kvPath)!); } catch { /* KV reports per-request */ }
        _appKv = new AppKvStore(kvPath);
        _settings = new SettingsService(_storage);
        _sandboxQueue = new PrivilegedAppQueue();
        _themes = new ThemeService(_storage);
        _workspaces = new WorkspaceService(_storage);
        _system = new SystemAppService(_storage);
        _devFs = new DevFileSystemService(_storage);
        _native = NativeWindowManager.Create();
        _brokerHost = new GuiBrokerHostService(GuiAdapterFactory.Create(), GuiAdapterFactory.EnabledByUser(), _native);
        _semantic = new SemanticSearchService(_storage, new OllamaEmbeddingProvider());
        _discover = new DiscoverCatalogService();
        _mine = new MineService(_discover, _data, kvPath);
        string themeOverride = Environment.GetEnvironmentVariable("ASAASINATOR_APP_THEME") ?? string.Empty;
        string shipTheme = LaunchTarget.ShipSetting(AppContext.BaseDirectory, "appControlsTheme") ?? string.Empty;
        _appThemeDefault = !string.IsNullOrWhiteSpace(themeOverride) ? (themeOverride == "off" ? "off" : "on")
            : !string.IsNullOrWhiteSpace(shipTheme) ? (shipTheme == "off" ? "off" : "on")
            : (_storage.GetSetting("appControlsTheme", "on") ?? "on") == "off" ? "off" : "on";
        BrowserService.AllowFile = _devFs.Enabled;
        _defaultLaunch = LaunchTarget.Resolve(args,
            Environment.GetEnvironmentVariable("ASAASINATOR_LAUNCH"),
            LaunchTarget.ReadShipJson(AppContext.BaseDirectory),
            _settings.DefaultLaunch, _settings.DefaultLaunchChosen);
        _credentials = new CredentialStore();
        _sessions = new SessionBridge(_credentials, _storage);
        string[] rememberedDomains;
        try
        {
            rememberedDomains = JsonSerializer.Deserialize<string[]>(
                _storage.GetSetting("sessionDomains", "[]") ?? "[]") ?? Array.Empty<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine($"[sessions] remembered domains unreadable: {ex.Message}");
            rememberedDomains = Array.Empty<string>();
        }
        _sessions.Load(rememberedDomains);
        _data = new DataService(null, _sessions);
        // Generic OAuth (Layer A) + financial adapters (Layer B). Secrets live
        // only in CredentialStore; nothing token-shaped crosses the bridge.
        FintechProviders.RegisterOAuthProviders();
        var oauthStore = new OAuthStore(kvPath);
        var fintechStore = new FintechStore(kvPath);
        var oauthHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _oauth = new OAuthService(oauthStore, _credentials, oauthHttp);
        var fintechTransport = new FintechTransport(oauthStore);
        _protected = new ProtectedAccessService(path: kvPath, prompt: new ShellProtectionPrompt());
        _fintech = new FintechService(_oauth, oauthStore, fintechStore, fintechTransport, _protected);
        _data.FetchProgress = (done, total, host) =>
            Send(new { type = "fetchProgress", active = true, done, total, host });

        _analytics = new DuckDbAnalytics();
        _analytics.Initialize();

        var llmHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        _llm = new LlmService(llmHttp, new LlmCatalog(),
            () => TimeSpan.FromSeconds(EffectiveGenerationTimeout()),
            () => GenerationSampling.Effective(_settings.SamplingMode, Environment.ProcessorCount,
                GC.GetGCMemoryInfo().TotalAvailableMemoryBytes));
        // Keyless providers: the live /models lists are fetched at runtime; the
        // last-known-good cache and the bundled seed keep the picker populated
        // when a provider is unreachable.
        _keyless = new KeylessCatalog(llmHttp);
        try { ApplyKeylessCatalog(_keyless.LoadOffline()); }
        catch (Exception ex) { Console.Error.WriteLine($"[keyless] offline catalog unavailable: {ex.Message}"); }
        _buildJobs = new BuildJobService(_llm,
            onProgress: (snap, delta) => Send(new
            {
                type = "llmProgress", requestId = snap.Id, phase = snap.Phase,
                elapsedMs = snap.ElapsedMs, delta, length = delta?.Length ?? 0,
                timeoutMs = snap.TimeoutMs, remainingMs = snap.RemainingMs
            }),
            onFinished: snap =>
            {
                // Measured durations feed the hardware-aware default on the next
                // start: only real builds ever raise it (see GenerationBudget).
                if (snap.State == "succeeded")
                    _settings.GenerationRecentMs = GenerationBudget.AppendDuration(_settings.GenerationRecentMs, snap.ElapsedMs);
                Send(new
                {
                    type = "generateResult", requestId = snap.Id,
                    success = snap.State == "succeeded",
                    cancelled = snap.State == "cancelled" ? true : (bool?)null,
                    errorKind = snap.ErrorKind, error = snap.Error,
                    elapsedMs = snap.ElapsedMs, manifest = snap.Manifest
                });
            });

        var backendHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _backend = new BackendClient(backendHttp, _settings, _credentials);
        _registry = new AppRegistry(_storage, _backend);
        int seeded = 0;
        try
        {
            seeded = _registry.SeedFromDirectory("/usr/share/aios/apps") +
                     _registry.SeedFromDirectory("/usr/share/aios/system-apps") +
                     // Standalone installers ship the base roster next to the binary.
                     _registry.SeedFromDirectory(Path.Combine(AppContext.BaseDirectory, "system-apps"));
        }
        catch (Exception ex) { Console.Error.WriteLine($"[apps] seeding failed: {ex.Message}"); }
        if (seeded > 0) Console.WriteLine($"[apps] installed {seeded} first-party apps");
        _payments = new PaymentService(backendHttp);
        _updates = new UpdateService(backendHttp);
        // Local calls (including the first model load) can take far longer than the
        // 30s backend budget; give Ollama its own bounded client.
        _ollama = new OllamaService(new HttpClient { Timeout = TimeSpan.FromSeconds(180) });
        _feeds = new FeedService(kvPath);
        _privacy = new PrivacyService(_llm.Catalog, kvPath);
        _plugins = new PluginLoader(_llm, llmHttp);
        try { _plugins.LoadAll(); }
        catch (Exception ex) { Console.Error.WriteLine($"[plugins] loading failed: {ex.Message}"); }

        // Scripted shell-side launch of a Tier 2 worker (used by the Linux
        // sandbox run). The shell spawns it under bwrap, then drains the queue
        // into Mine exactly like the Mine view does.
        int sandboxLaunchIndex = Array.FindIndex(args, a => string.Equals(a, "--sandbox-launch", StringComparison.OrdinalIgnoreCase));
        if (sandboxLaunchIndex >= 0)
        {
            string appId = sandboxLaunchIndex + 1 < args.Length ? args[sandboxLaunchIndex + 1] : "sandbox-probe";
            Environment.Exit(RunSandboxLaunch(appId));
            return;
        }

        string indexPath = Path.Combine(ResolveWebRoot(), "index.html");
        bool onDisk = File.Exists(indexPath);
        string? embeddedShell = onDisk ? null : ReadEmbedded("asaasinator.wwwroot.index.html");
        if (!onDisk && embeddedShell is null)
        {
            Console.Error.WriteLine($"ERROR: Could not find wwwroot/index.html (looked in {indexPath}) or embedded shell.");
            return;
        }

        Console.WriteLine($"asaasinator starting — shell: {(onDisk ? indexPath : "embedded single-file resource")}");
        Console.WriteLine($"Models: {_llm.ModelIds.Count()} · plugins: {_plugins.Loaded.Count}");

        PhotinoWindow window;
        try
        {
            // Track A: the Windows floating assistant is the normal desktop with a
            // compact, always-on-top window - never a replacement for the OS shell.
            bool assistant = string.Equals(_defaultLaunch, LaunchTarget.Assistant, StringComparison.OrdinalIgnoreCase)
                || args.Contains("--assistant", StringComparer.OrdinalIgnoreCase);
            window = new PhotinoWindow()
                .SetTitle(assistant ? "aSaaSinator Assistant" : "aSaaSinator")
                .SetUseOsDefaultSize(false)
                .SetSize(assistant ? 460 : 1440, assistant ? 720 : 900)
                .SetMinSize(assistant ? 320 : 940, assistant ? 400 : 620)
                .Center()
                .SetResizable(true)
                .SetDevToolsEnabled(true)
                // The shell is a raw string; right-click Reload would blank it.
                .SetContextMenuEnabled(false)
                .RegisterCustomSchemeHandler("asaasinator", _registry.HandleCustomScheme)
                .RegisterWebMessageReceivedHandler(OnWebMessage);
            if (assistant) window.Topmost = true;
            // The OS shell is the desktop: fullscreen and frameless from the first
            // start (the openbox rule and wmctrl loop are only fallbacks now).
            // The OS marker comes from the image; the env override lets the fast
            // test VM behave exactly like the ISO without rebuilding it.
            bool osShell = !assistant && OperatingSystem.IsLinux() &&
                (File.Exists("/etc/aios/flavor.env") ||
                 Environment.GetEnvironmentVariable("ASAASINATOR_OS_SHELL") == "1");
            _osShell = osShell;
            if (osShell)
            {
                window.SetFullScreen(true);
                window.SetChromeless(true);
            }
            TrySetWindowIcon(window);

            // Load as a raw string in both cases: this lets Photino inject its JS bridge
            // before the shell script runs (file:// loads were racing with injection).
            string shellHtml;
            try
            {
                shellHtml = onDisk ? File.ReadAllText(indexPath) : embeddedShell!;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[shell] could not read {indexPath}: {ex.Message}");
                string? embedded = embeddedShell ?? ReadEmbedded("asaasinator.wwwroot.index.html");
                shellHtml = embedded ?? "<!doctype html><html><body style=\"font-family:sans-serif;margin:2rem\">" +
                    "<h1>aSaaSinator could not load its shell</h1>" +
                    "<p>The saved interface could not be read, so the app is in limited mode. " +
                    "Close this window, check that your profile folder is writable, and relaunch. " +
                    "Details are printed to the terminal that started the app.</p></body></html>";
            }
            window.LoadRawString(ApplyWallpaper(shellHtml));
            _window = window;

            _browser = new BrowserService(_window);
            if (smoke)
            {
                Console.WriteLine("SMOKE_OK");
                Environment.Exit(0);
                return;
            }
            if (_loginOnly)
            {
                // Load the login screen app instead of the main shell
                // H1: the app lives at the OS path, not under the user data dir.
                string loginAppPath = new[]
                {
                    "/usr/share/aios/system-apps/login-screen/login-screen.asaapp",
                    Path.Combine(AppContext.BaseDirectory, "system-apps", "login-screen", "login-screen.asaapp"),
                    Path.Combine(AppPaths.DataDir, "..", "share", "aios", "system-apps", "login-screen", "login-screen.asaapp")
                }.FirstOrDefault(File.Exists) ?? string.Empty;
                if (File.Exists(loginAppPath))
                {
                    string loginJson = File.ReadAllText(loginAppPath);
                    try
                    {
                        using var doc = JsonDocument.Parse(loginJson);
                        var manifest = doc.RootElement.GetProperty("manifest");
                        var ui = manifest.GetProperty("ui");
                        string loginHtml = ui.GetProperty("html").GetString()!;
                        string loginCss = ui.GetProperty("css").GetString()!;
                        string loginJs = ui.GetProperty("js").GetString()!;
                        // H2: the login app expects mount(ctx); provide the bridge-backed
                        // context instead of leaving the screen inert.
                        string bridge = "<script>(function(){window.__loginSeq=0;window.__loginPending={};" +
                            "function post(t,p){return new Promise(function(resolve){var id='login-'+(++window.__loginSeq);window.__loginPending[id]=resolve;" +
                            "try{window.external.sendMessage(JSON.stringify(Object.assign({type:t,requestId:id},p||{})));}catch(e){delete window.__loginPending[id];resolve({success:false,error:String(e)});}});}" +
                            "try{window.external.receiveMessage(function(raw){try{var m=JSON.parse(raw);if(m&&m.requestId&&window.__loginPending[m.requestId]){var r=window.__loginPending[m.requestId];delete window.__loginPending[m.requestId];r(m);}}catch(e){}});}catch(e){}" +
                            "var ctx={container:document.querySelector('#app-root')||document.body,appId:'login-screen',appName:'Login Screen',theme:'midnight'," +
                            "escape:function(v){return String(v==null?'':v).replace(/[&<>\"']/g,function(c){return ({'&':'&amp;','<':'&lt;','>':'&gt;','\"':'&quot;',\"'\":'&#39;'})[c];});}," +
                            "log:function(){},fetchData:function(){return Promise.resolve(null);},post:post," +
                            "storage:{get:function(){return Promise.resolve(null);},set:function(){return Promise.resolve(true);},remove:function(){return Promise.resolve(true);}}};" +
                            "if(typeof mount==='function')mount(ctx);})();</script>";
                        string fullHtml = $"<html><head><style>{loginCss}</style></head><body>{loginHtml}<script>{loginJs}</script>{bridge}</body></html>";
                        window.LoadRawString(ApplyWallpaper(fullHtml));
                    }
                    catch
                    {
                        window.LoadRawString(ApplyWallpaper(embeddedShell!));
                    }
                }
                else
                {
                    window.LoadRawString(ApplyWallpaper(embeddedShell!));
                }
                _window = window;
                _browser = new BrowserService(_window);
                _window.WaitForClose();
                return;
            }
            _window.WaitForClose();
        }
        catch (Exception ex) when (ex is DllNotFoundException or ApplicationException or TypeInitializationException)
        {
            if (!NativeDependencyHint.IsWebKitError(ex) && !NativeDependencyHint.IsWebView2Error(ex)) throw;
            if (OperatingSystem.IsWindows())
            {
                NativeDependencyHint.ShowWindowsError();
            }
            else
            {
                Console.Error.WriteLine(NativeDependencyHint.Message);
            }
            Environment.Exit(1);
            return;
        }
        catch (Exception ex) when (smoke)
        {
            Console.Error.WriteLine("SMOKE_FAIL: " + ex.Message);
            Environment.Exit(1);
            return;
        }

        // Host quit: cancel active and queued builds cleanly. No partial
        // registry entries are published and builds do not survive shutdown.
        _buildJobs.Dispose();
        ShellProtectionPrompt.CancelAll();
        _oauth.Dispose();
        _brokerHost.Dispose();
        _browser.Close();
        _analytics.Dispose();
        Console.WriteLine("asaasinator exited — browser logins kept in the private profile (Advanced → Clear).");
    }

    /// <summary>
    /// The OS wallpaper is the shell's own background image, so the aSaaSinator
    /// window is the desktop rather than a window over a stock desktop. The JPG
    /// is embedded for the single-file build and inlined as a data URI because
    /// LoadRawString has no file:// base URL.
    /// </summary>
    private static string ApplyWallpaper(string html)
    {
        const string token = "__AIOS_WALLPAPER__";
        if (!html.Contains(token, StringComparison.Ordinal)) return html;
        string fallback = "linear-gradient(transparent,transparent)";
        try
        {
            byte[] bytes;
            string onDisk = Path.Combine(AppContext.BaseDirectory, "assets", "aios-wallpaper.jpg");
            if (File.Exists(onDisk))
            {
                bytes = File.ReadAllBytes(onDisk);
            }
            else
            {
                using var stream = typeof(Program).Assembly.GetManifestResourceStream("asaasinator.assets.aios-wallpaper.jpg");
                if (stream is null) return html.Replace(token, fallback, StringComparison.Ordinal);
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }
            string uri = "url(\"data:image/jpeg;base64," + Convert.ToBase64String(bytes) + "\")";
            return html.Replace(token, uri, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[wallpaper] {ex.Message}");
            return html.Replace(token, fallback, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Window icons are cosmetic. A missing or unsupported icon file must never
    /// abort startup — especially in a kiosk image where assets are not shipped
    /// next to the single-file binary.
    /// </summary>
    private static void TrySetWindowIcon(PhotinoWindow window)
    {
        try
        {
            string name = OperatingSystem.IsWindows() ? "asaasinator.ico" : "asaasinator-192.png";
            string path = Path.Combine(AppContext.BaseDirectory, "assets", name);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"[icon] {path} not found; continuing without a window icon.");
                return;
            }
            window.SetIconFile(path);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[icon] SetIconFile failed: {ex.Message}");
        }
    }

    private static void OnWebMessage(object? sender, string message) => _ = Task.Run(() => DispatchAsync(message));

    private static async Task DispatchAsync(string raw)
    {
        string requestId = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            requestId = GetString(root, "requestId") ?? string.Empty;
            string type = GetString(root, "type") ?? string.Empty;

            switch (type)
            {
                // An explicit Retry (retry>0) must re-send hostReady even if an
                // earlier announcement never reached the page: limited mode would
                // otherwise be unrecoverable until restart.
                case "ready": SendHostReady(force: GetInt(root, "retry", 0) > 0); break;
                case "ping": Send(new { type = "pong", requestId }); break;
                case "jsError":
                    Console.Error.WriteLine($"[js] {GetString(root, "message")} at line {GetInt(root, "line", 0)}");
                    break;
                case "setTheme":
                    {
                        string theme = GetString(root, "theme") ?? "browser";
                        if (_themes.All().Any(t => t.Id == theme)) _settings.Theme = theme;
                    }
                    break;
                case "themeList": Send(new { type = "themeList", requestId, themes = _themes.All(), current = _settings.Theme }); break;
                case "themeSave": HandleThemeSave(root, requestId); break;
                case "themeDelete": HandleThemeDelete(root, requestId); break;
                case "themeDuplicate": HandleThemeDuplicate(root, requestId); break;
                case "workspaceList": Send(new { type = "workspaceList", requestId, workspaces = _workspaces.List() }); break;
                case "workspaceSave": HandleWorkspaceSave(root, requestId); break;
                case "workspaceDelete": HandleWorkspaceDelete(root, requestId); break;
                case "workspaceImport": HandleWorkspaceImport(root, requestId); break;
                case "workspaceExport": HandleWorkspaceExport(root, requestId); break;
                case "generate": await HandleGenerateAsync(root, requestId).ConfigureAwait(false); break;
                case "generateCancel": HandleGenerateCancel(root); break;
                case "generateAttach": HandleGenerateAttach(root, requestId); break;
                case "generateJobs": Send(new { type = "generateJobList", requestId, jobs = _buildJobs.ListJobs().Select(JobToJson).ToArray() }); break;
                case "fetch": await HandleFetchAsync(root, requestId).ConfigureAwait(false); break;
                case "models": SendModels(requestId); break;
                case "ollamaModels":
                    {
                        var models = await _ollama.ListModelsAsync().ConfigureAwait(false);
                        Send(new
                        {
                            type = "ollamaModels", requestId, models,
                            baseUrl = OllamaService.BaseUrl,
                            available = models.Count > 0,
                            message = models.Count > 0
                                ? "Detected installed Ollama models. Selecting one does not download anything."
                                : "No Ollama daemon/models found at " + OllamaService.BaseUrl + ". Install Ollama and pull a model yourself; this app will not download models."
                        });
                    }
                    break;
                case "mineList": SendMineList(requestId); break;
                case "discoverList":
                    {
                        var catalog = _discover.Load();
                        var matches = DiscoverCatalogService.Search(catalog.Entries, GetString(root, "query"),
                            GetString(root, "provider"), GetString(root, "kind"), GetString(root, "capability"));
                        Send(new
                        {
                            type = "discoverList", requestId,
                            success = catalog.Ok, source = catalog.Source,
                            datasetVersion = catalog.DatasetVersion, stale = catalog.Stale, error = catalog.Error,
                            entries = matches.Select(e => new
                            {
                                e.Id, e.Name, e.NameHe, e.Provider, e.Kind, e.Channel,
                                compatibility = e.Compatibility, access = e.Access,
                                capabilities = e.Capabilities.ToDictionary(k => k.Key, v => v.Value.State),
                                provenance = e.Provenance
                            }).ToArray()
                        });
                    }
                    break;
                case "osStatus": SendOsStatus(requestId); break;
                case "ollamaProbe": await HandleOllamaProbeAsync(requestId).ConfigureAwait(false); break;
                case "ollamaModelInfo": await HandleOllamaModelInfoAsync(root, requestId).ConfigureAwait(false); break;
                case "ollamaPull": await HandleOllamaPullAsync(root, requestId).ConfigureAwait(false); break;
                case "ollamaPullCancel":
                    _ollamaPullCancel?.Cancel();
                    SendOk("ollamaPullCancel", requestId);
                    break;
                case "ollamaInstallPlan": SendOllamaInstallPlan(requestId); break;
                case "ollamaHardware": SendOllamaHardware(requestId); break;
                case "ollamaRecommend": SendOllamaRecommend(requestId); break;
                case "ollamaWait": await HandleOllamaWaitAsync(requestId).ConfigureAwait(false); break;
                case "ollamaUseExisting": await HandleOllamaUseExistingAsync(requestId).ConfigureAwait(false); break;
                case "storefront": await SendStorefrontAsync(requestId).ConfigureAwait(false); break;
                case "backendLogin": await HandleBackendLoginAsync(root, requestId).ConfigureAwait(false); break;
                case "appSave": HandleAppSave(root, requestId); break;
                case "sysCall": HandleSysCall(root, requestId); break;
                case "apiKeySet": HandleApiKeySet(root, requestId); break;
                case "appList": SendApps(requestId); break;
                case "appOpen": HandleAppOpen(root, requestId); break;
                case "appDelete": HandleAppDelete(root, requestId); break;
                case "appPublish": await HandlePublishAsync(root, requestId).ConfigureAwait(false); break;
                case "backendPlugins": Send(new { type = "backendPlugins", requestId, plugins = await _backend.GetPluginsAsync().ConfigureAwait(false) }); break;
                case "backendPluginPublish": await HandlePluginPublishAsync(root, requestId).ConfigureAwait(false); break;
                case "backendPluginLocal": Send(new { type = "backendPluginLocal", requestId, plugins = ListLocalPlugins() }); break;
                case "backendRatingGet":
                    {
                        var summary = await _backend.GetRatingAsync(GetString(root, "app") ?? string.Empty).ConfigureAwait(false);
                        Send(new { type = "backendRating", requestId, rating = summary });
                        break;
                    }
                case "backendRate": await HandleRateAppAsync(root, requestId).ConfigureAwait(false); break;
                case "backendCollections": Send(new { type = "backendCollections", requestId, collections = await _backend.GetCollectionsAsync().ConfigureAwait(false) }); break;
                case "backendCollectionSave": await HandleCollectionSaveAsync(root, requestId).ConfigureAwait(false); break;
                case "appExport": HandleAppExport(root, requestId); break;
                case "appImport": HandleAppImport(root, requestId); break;
                case "appInspect":
                    {
                        try { Send(new { type = "packagePreview", requestId, preview = AppPackageService.Inspect(GetString(root, "json") ?? string.Empty) }); }
                        catch (Exception ex) { Send(new { type = "packagePreview", requestId, success = false, error = ex.Message }); }
                    }
                    break;
                case "feedFixture":
                    {
                        string which = GetString(root, "which") ?? string.Empty;
                        var fixture = which == "digest" ? SeedCatalog.Digest() : SeedCatalog.StoryReader();
                        Send(new { type = "feedFixtureResult", requestId, success = true, manifest = fixture });
                    }
                    break;
                case "wizardCompose":
                    {
                        string what = GetString(root, "what") ?? string.Empty;
                        string source = GetString(root, "source") ?? string.Empty;
                        string display = GetString(root, "display") ?? string.Empty;
                        bool consent = root.TryGetProperty("consent", out var consentNode) && consentNode.ValueKind == JsonValueKind.True;
                        var validation = WizardService.Validate(what, source, display, consent);
                        Send(new
                        {
                            type = "wizardComposeResult", requestId, success = validation.Ok,
                            error = validation.Error,
                            prompt = validation.Ok ? WizardService.ComposePrompt(what, source, display) : null,
                            host = WizardService.HostOf(source),
                            useFixture = source.StartsWith("local:", StringComparison.OrdinalIgnoreCase)
                        });
                    }
                    break;
                case "privacySnapshot":
                    Send(new
                    {
                        type = "privacySnapshot", requestId,
                        apps = _privacy.Snapshot(), providers = _privacy.Providers()
                    });
                    break;
                case "appWipe":
                    {
                        string target = GetString(root, "name") ?? string.Empty;
                        bool confirm = root.TryGetProperty("confirm", out var c) && c.ValueKind == JsonValueKind.True;
                        var result = _privacy.Wipe(target, confirm);
                        Send(new { type = "wipeResult", requestId, success = result.Ok, message = result.Message });
                        SendApps(string.Empty);
                        SendFeeds(string.Empty);
                    }
                    break;
                case "feedList": SendFeeds(requestId); break;
                case "feedPropose": HandleFeedPropose(root, requestId); break;
                case "feedApprove": HandleFeedApprove(root, requestId); break;
                case "feedRevoke": HandleFeedRevoke(root, requestId); break;
                case "feedPublish": HandleFeedPublish(root, requestId); break;
                case "feedRead": HandleFeedRead(root, requestId); break;
                case "appVersions": HandleAppVersions(root, requestId); break;
                case "appVersionDiff": HandleAppVersionDiff(root, requestId); break;
                case "appRestore": HandleAppRestore(root, requestId); break;
                case "payments": SendPayments(requestId); break;
                case "checkout": await HandleCheckoutAsync(root, requestId).ConfigureAwait(false); break;
                case "entitlements": await SendEntitlementsAsync(requestId).ConfigureAwait(false); break;
                case "storageGet":
                case "storageSet":
                case "storageRemove": HandleStorage(type, root, requestId); break;
                case "settingsGet": SendSettings(requestId); break;
                case "settingsSet": HandleSettingsSet(root); break;
                case "browserShow": HandleBrowserShow(root, requestId); break;
                case "browserHide": _browser.Hide(); Send(new { type = "browserState", requestId, visible = false }); break;
                case "browserNavigate": SendBrowserState(requestId, _browser.Navigate(GetString(root, "url"))); break;
                case "devFsState": SendDevFsState(requestId); break;
                case "devFsEnable": HandleDevFsEnable(requestId); break;
                case "devFsDisable": HandleDevFsDisable(requestId); break;
                case "devFsChooseRoot": HandleDevFsChooseRoot(requestId); break;
                case "devFsRead": HandleDevFsRead(root, requestId); break;
                case "devFsWrite": HandleDevFsWrite(root, requestId); break;
                case "devFsList": HandleDevFsList(root, requestId); break;
                case "browserBack": SendBrowserState(requestId, _browser.Back()); break;
                case "browserForward": SendBrowserState(requestId, _browser.Forward()); break;
                case "browserReload": _browser.Reload(); SendBrowserState(requestId, _browser.CurrentUrl); break;
                case "browserClose": _browser.Close(); break;
                case "browserReader": await HandleBrowserReaderAsync(root, requestId).ConfigureAwait(false); break;
                case "browserSession": HandleBrowserSession(root, requestId); break;
                case "browserSessionClear":
                    _sessions.Clear(GetString(root, "domain"));
                    PersistSessionDomains();
                    SendOk("browserSessionCleared", requestId);
                    break;
                case "loginVerify":
                    HandleLoginVerify(root, requestId);
                    break;
                case "browserClearSession":
                    _sessions.Clear();
                    PersistSessionDomains();
                    _browser.ClearSession();
                    SendOk("browserSessionCleared", requestId);
                    break;
                case "plugins": Send(new { type = "plugins", requestId, plugins = _plugins.Loaded }); break;
                case "nativeList": SendNativeList(requestId); break;
                case "semanticSearch": await HandleSemanticSearchAsync(root, requestId).ConfigureAwait(false); break;
                case "nativeFocus": HandleNative(root, requestId, "focus"); break;
                case "nativeMinimize": HandleNative(root, requestId, "minimize"); break;
                case "nativeClose": HandleNative(root, requestId, "close"); break;
                case "oauthProviders": SendOAuthProviders(requestId); break;
                case "oauthConnect": await HandleOAuthConnectAsync(root, requestId).ConfigureAwait(false); break;
                case "oauthConnections": SendOAuthConnections(requestId); break;
                case "oauthDisconnect": await HandleOAuthDisconnectAsync(root, requestId).ConfigureAwait(false); break;
                case "oauthCallback": await HandleOAuthCallbackAsync(root, requestId).ConfigureAwait(false); break;
                case "fintechProviders": SendFintechProviders(requestId); break;
                case "fintechConnect": await HandleFintechConnectAsync(root, requestId).ConfigureAwait(false); break;
                case "fintechConnections": await SendFintechConnectionsAsync(requestId).ConfigureAwait(false); break;
                case "fintechSync": await HandleFintechSyncAsync(root, requestId).ConfigureAwait(false); break;
                case "fintechTransactions": await SendFintechTransactionsAsync(root, requestId).ConfigureAwait(false); break;
                case "fintechRevoke": await HandleFintechRevokeAsync(root, requestId).ConfigureAwait(false); break;
                case "protectedApprovalDecision":
                    ShellProtectionPrompt.Decide(GetString(root, "approvalId") ?? "",
                        root.TryGetProperty("approved", out var ap) && ap.ValueKind == JsonValueKind.True);
                    break;
                case "protectedRevoke": HandleProtectedRevoke(root, requestId); break;
                case "protectedSourceAdd": HandleProtectedSourceAdd(root, requestId); break;
                case "protectedSourceRemove": HandleProtectedSourceRemove(root, requestId); break;
                case "brokerStatus":
                case "brokerTargets": SendBrokerState(requestId); break;
                case "brokerStart": HandleBrokerStart(requestId); break;
                case "brokerStop": HandleBrokerStop(requestId); break;
                case "brokerGrant": HandleBrokerGrant(root, requestId); break;
                case "brokerCapture": HandleBrokerCapture(root, requestId); break;
                case "brokerClick": HandleBrokerClick(root, requestId); break;
                case "brokerLaunch": HandleBrokerLaunch(requestId); break;
                case "brokerStopTarget": HandleBrokerStopTarget(root, requestId); break;
                case "brokerRevoke": HandleBrokerRevoke(root, requestId); break;
                case "sourceHealth":
                    {
                        var health = await _data.CheckSourceAsync(GetString(root, "url") ?? string.Empty).ConfigureAwait(false);
                        Send(new { type = "sourceHealthResult", requestId, ok = health.Ok, status = health.Status, elapsedMs = health.ElapsedMs, error = health.Error });
                    }
                    break;
                case "analytics": SendAnalytics(requestId); break;
                case "updateCheck":
                    Send(new { type = "updateInfo", requestId, info = await _updates.CheckAsync().ConfigureAwait(false) });
                    break;
                default: Send(new { type = "error", requestId, error = $"Unknown message type '{type}'." }); break;
            }
        }
        catch (JsonException ex)
        {
            Send(new { type = "error", requestId, error = "Malformed IPC JSON: " + ex.Message });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ipc] {ex}");
            Send(new { type = "error", requestId, error = Friendly(ex) });
        }
    }

    private static async Task HandleGenerateAsync(JsonElement root, string requestId)
    {
        string prompt = GetString(root, "prompt") ?? string.Empty;
        string apiKey = GetString(root, "apiKey") ?? string.Empty;
        string modelId = GetString(root, "modelId") ?? string.Empty;
        string? modelOverride = GetString(root, "model");
        bool streaming = root.TryGetProperty("streaming", out var s) && s.ValueKind == JsonValueKind.True && _settings.Streaming;

        if (string.IsNullOrWhiteSpace(modelId))
        {
            // No silent provider switch: only an explicitly requested provider may
            // fill in a default model.
            string? provider = GetString(root, "provider");
            if (string.IsNullOrWhiteSpace(provider))
            {
                Send(new { type = "generateResult", requestId, success = false, error = "Choose a model first." });
                return;
            }
            modelId = _llm.Catalog.DefaultFor(provider).Id;
        }

        Console.WriteLine($"[generate] model={modelId} stream={streaming} prompt=\"{Truncate(prompt, 80)}\"");

        // The host owns the build as a job on a bounded worker queue,
        // independent of the shell view that started it. This handler
        // returns immediately; progress and the final result arrive via the
        // BuildJobService callbacks wired at startup. Cancellation stays
        // tied to this build's request id (the job id).
        if (!_buildJobs.TryEnqueue(requestId, modelId, prompt, apiKey, modelOverride, streaming,
                EffectiveGenerationTimeout() * 1000L, out var queueError))
        {
            Send(new { type = "generateResult", requestId, success = false, errorKind = "queue_full", error = queueError, elapsedMs = 0 });
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Cancels the named build job (or the most recent active one when unnamed).</summary>
    private static void HandleGenerateCancel(JsonElement root)
    {
        string id = GetString(root, "requestId") ?? string.Empty;
        if (_buildJobs.Cancel(id.Length > 0 ? id : null))
            Console.WriteLine($"[generate] cancel requested for {id}");
    }

    /// <summary>Reattaches a view to an existing build job by id (never starts a second build).</summary>
    private static void HandleGenerateAttach(JsonElement root, string requestId)
    {
        string jobId = GetString(root, "jobId") ?? string.Empty;
        var snap = _buildJobs.Get(jobId);
        Send(new { type = "generateJobState", requestId, job = snap is null ? null : JobToJson(snap) });
    }

    private static object JobToJson(BuildJobSnapshot snap) => new
    {
        id = snap.Id, state = snap.State, phase = snap.Phase,
        elapsedMs = snap.ElapsedMs, output = snap.Output,
        errorKind = snap.ErrorKind, error = snap.Error,
        appName = snap.AppName, manifest = snap.Manifest,
        timeoutMs = snap.TimeoutMs, remainingMs = snap.RemainingMs
    };

    /// <summary>
    /// The generation budget for this machine: the user's setting when set,
    /// otherwise a hardware-aware default (cores/RAM) raised by measured
    /// build durations from this machine.
    /// </summary>
    private static int EffectiveGenerationTimeout() =>
        GenerationBudget.EffectiveSeconds(
            _settings.GenerationTimeoutSeconds,
            Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            GenerationBudget.ParseDurations(_settings.GenerationRecentMs));

    private static async Task HandleFetchAsync(JsonElement root, string requestId)
    {
        DataSourceSpec? source = null;
        if (root.TryGetProperty("dataSource", out var element) && element.ValueKind == JsonValueKind.Object)
            source = JsonSerializer.Deserialize<DataSourceSpec>(element.GetRawText(), JsonOptions);

        if (source is null)
        {
            Send(new { type = "fetchResult", requestId, success = false, error = "No dataSource in fetch request." });
            return;
        }

        // Protected data-source gate: classification uses the URL host only
        // (never fetched content) and the host-derived caller identity.
        string fetchCaller = GetString(root, "appId") ?? "";
        var fetchCap = ProtectedRegistry.ClassifyFetch(source.Url, _protected.ListUserPatterns());
        if (fetchCap.IsProtected && !await _protected.AuthorizeAsync(fetchCaller, fetchCap).ConfigureAwait(false))
        {
            Send(new { type = "fetchResult", requestId, success = false, error = "Protected source requires user approval." });
            return;
        }

        // Keep the shell's fetch indicator honest: on while a fetch is in flight.
        Send(new { type = "fetchProgress", active = true, appId = GetString(root, "appId") ?? string.Empty });
        DataService.FetchResult result;
        try
        {
            result = await _data.FetchAsync(source, default, GetString(root, "appId") ?? string.Empty).ConfigureAwait(false);
        }
        finally
        {
            Send(new { type = "fetchProgress", active = false });
        }
        var host = string.Empty;
        try { host = new Uri(DataService.NormalizeUrl(source.Url)).Host; } catch { /* ignore */ }

        var item = new FetchEvent
        {
            SourceType = source.Type,
            Host = host,
            ModelId = GetString(root, "modelId") ?? string.Empty,
            AppId = GetString(root, "appId") ?? string.Empty,
            Success = result.Success,
            ElapsedMs = result.ElapsedMs,
            Timestamp = DateTime.UtcNow.ToString("O")
        };
        _storage.RecordFetch(item);
        _analytics.Record(item);
        // Mine = what this user connected. Reference only (offer id or external host).
        try
        {
            if (host.Length > 0)
            {
                var match = _discover.Load().Entries.FirstOrDefault(e =>
                    e.Provenance.Any(p => p.SourceUrl.Contains(host, StringComparison.OrdinalIgnoreCase)));
                _mine.Record(match?.OfferId ?? "external:" + host, "source", match?.Name ?? host);
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"[mine] {ex.Message}"); }
        // Dev profiler: per-source timings, never secrets or page content.
        Send(new
        {
            type = "fetchProfile", appId = item.AppId, totalMs = result.ElapsedMs,
            sources = _data.LastTimings
        });

        Send(new
        {
            type = "fetchResult", requestId, success = result.Success, kind = result.Kind,
            data = result.Data, error = result.Error, statusCode = result.StatusCode, elapsedMs = result.ElapsedMs
        });
    }

    /// <summary>
    /// Opens the profile store, falling back to a temporary database and finally
    /// to memory. A corrupt/unwritable profile database used to abort startup
    /// before any window existed; the shell now opens (with whatever store it
    /// could get) and the failure is logged instead.
    /// </summary>
    private static IStorageEngine CreateStorage()
    {
        try
        {
            var storage = new SqliteStorage();
            storage.Initialize();
            return storage;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[storage] profile database unavailable ({ex.Message}); trying a temporary store.");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "asaasinator-data");
        try
        {
            Directory.CreateDirectory(tempDir);
            var storage = new SqliteStorage(Path.Combine(tempDir, "asa-store.sqlite"));
            storage.Initialize();
            Console.Error.WriteLine($"[storage] using temporary store at {tempDir} for this session.");
            return storage;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[storage] temporary store unavailable ({ex.Message}); continuing in memory.");
            return new InMemoryStorage();
        }
    }

    private static void LoadRepoLinks()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "config", "repo.json");
            if (!File.Exists(path)) return; // flag off: no repo link is shipped
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            _repoUrl = document.RootElement.GetProperty("repoUrl").GetString() ?? string.Empty;
            _issuesUrl = document.RootElement.GetProperty("issuesUrl").GetString() ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException)
        {
            _repoUrl = string.Empty;
            _issuesUrl = string.Empty;
        }
    }

    private static void SendHostReady(bool force = false)
    {
        if (!force)
        {
            // Diagnostic knob (default off): delay the first announcement so the
            // shell's bounded-wait/limited-mode path can be exercised against
            // the real packaged app. An explicit Retry (force) bypasses it.
            int delayMs = int.TryParse(
                Environment.GetEnvironmentVariable("ASAASINATOR_HOST_READY_DELAY_MS"), out int parsed)
                ? Math.Clamp(parsed, 0, 120000) : 0;
            if (delayMs > 0)
            {
                int previous = Interlocked.CompareExchange(ref _hostReadySent, 2, 0);
                if (previous == 0)
                    _ = Task.Delay(delayMs).ContinueWith(_ => SendHostReady(force: true));
                return; // delayed already scheduled, or announcement already sent
            }
            if (Interlocked.Exchange(ref _hostReadySent, 1) == 1) return;
        }
        Interlocked.Exchange(ref _hostReadySent, 1);
        Send(new
        {
            type = "hostReady",
            host = "desktop",
            version = _shellVersion,
            buildDate = _buildDate,
            repoUrl = _repoUrl,
            issuesUrl = _issuesUrl,
            credentialStoreWarning = _credentials.Warning,
            brand = new { productName = _brand.ProductName, osName = _brand.OsName, tagline = _brand.Tagline, accent = _brand.Accent },
            providers = _llm.ProviderKeys.ToArray(),
            plugins = _plugins.Loaded,
            theme = _settings.Theme,
            themes = _themes.All(),
            defaultLaunch = _defaultLaunch,
            // The shell reads its windowing flavor from here. Without this the OS
            // image never got floating windows (Android already injects it).
            flavor = _osShell ? "shell" : "desktop",
            osShell = _osShell,
            appControlsThemeDefault = _appThemeDefault,
            devFs = new { enabled = _devFs.Enabled, root = _devFs.Root },
            mountMode = _settings.MountMode,
            streaming = _settings.Streaming,
            ollamaModel = _settings.OllamaModel,
            startupUri = _startupUri,
            refreshPolicy = new
            {
                minSeconds = RefreshPolicy.MinSeconds,
                maxSeconds = RefreshPolicy.MaxSeconds,
                maxAttempts = RefreshPolicy.MaxAttempts,
                backoffBaseMs = 1000
            }
        });
        SendModels(string.Empty);
        _ = RefreshKeylessCatalogAsync();
        SendApps(string.Empty);
        SendFeeds(string.Empty);
        if (!string.IsNullOrEmpty(_startupUri))
            Send(new { type = "openUri", requestId = string.Empty, uri = _startupUri });
    }

    private static void SendModels(string requestId) => Send(new
    {
        type = "models",
        requestId,
        free = _llm.Catalog.Free,
        paid = _llm.Catalog.Paid,
        all = _llm.Catalog.All,
        pluginIds = _plugins.Loaded
    });

    /// <summary>Merges keyless-provider models into the catalog and registers their providers.</summary>
    private static void ApplyKeylessCatalog(IReadOnlyList<LlmModelInfo> models)
    {
        if (models.Count == 0) return;
        _llm.Catalog.MergeKeyless(models);
        _llm.RegisterCatalogModels(models);
    }

    /// <summary>One-shot background refresh of the live keyless model lists.</summary>
    private static async Task RefreshKeylessCatalogAsync()
    {
        if (_keyless is null || Interlocked.Exchange(ref _keylessRefreshStarted, 1) == 1) return;
        try
        {
            var result = await _keyless.RefreshAsync().ConfigureAwait(false);
            if (result.Models.Count > 0)
            {
                ApplyKeylessCatalog(result.Models);
                SendModels(string.Empty);
            }
            Console.WriteLine($"[keyless] models={result.Models.Count} live=[{string.Join(",", result.LiveProviders)}] " +
                              $"cache=[{string.Join(",", result.CachedProviders)}] seed=[{string.Join(",", result.SeedProviders)}]");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[keyless] refresh failed: {ex.Message}");
        }
    }

    private static async Task SendStorefrontAsync(string requestId)
    {
        var store = await _backend.GetStorefrontAsync().ConfigureAwait(false);
        Send(new { type = "storefront", requestId, storefront = store });
    }

    private sealed record LocalPluginInfo(string Name, string File, string Sha256, long Bytes);

    // Local plugin DLLs with their sha256, so the shell can publish exact hashes.
    private static List<LocalPluginInfo> ListLocalPlugins()
    {
        var result = new List<LocalPluginInfo>();
        try
        {
            if (!Directory.Exists(AppPaths.PluginsDir)) return result;
            foreach (string file in Directory.EnumerateFiles(AppPaths.PluginsDir, "*.dll"))
            {
                byte[] bytes = File.ReadAllBytes(file);
                string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
                result.Add(new LocalPluginInfo(Path.GetFileNameWithoutExtension(file), Path.GetFileName(file), hash, bytes.LongLength));
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"[plugins] local list failed: {ex.Message}"); }
        return result;
    }

    private static async Task HandlePluginPublishAsync(JsonElement root, string requestId)
    {
        string file = GetString(root, "file") ?? string.Empty;
        string sha256 = GetString(root, "sha256") ?? string.Empty;
        // The hash must match the local DLL exactly; never trust a shell-supplied hash.
        var local = ListLocalPlugins().FirstOrDefault(p => p.File == file);
        if (local is null || !string.Equals(local.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
        {
            Send(new { type = "backendPluginPublishResult", requestId, success = false, message = "Local plugin not found or hash mismatch." });
            return;
        }
        var result = await _backend.PublishPluginAsync(
            local.Name,
            GetString(root, "version") ?? "1.0.0",
            GetString(root, "description") ?? string.Empty,
            local.Sha256).ConfigureAwait(false);
        Send(new { type = "backendPluginPublishResult", requestId, success = result.Ok, message = result.Message });
    }

    private static async Task HandleRateAppAsync(JsonElement root, string requestId)
    {
        string app = GetString(root, "app") ?? string.Empty;
        int stars = GetInt(root, "stars", 0);
        if (app.Length == 0 || stars < 1 || stars > 5)
        {
            Send(new { type = "backendRateResult", requestId, success = false, message = "Rating needs an app and 1-5 stars." });
            return;
        }
        var result = await _backend.RateAppAsync(app, stars).ConfigureAwait(false);
        Send(new { type = "backendRateResult", requestId, success = result.Ok, message = result.Message });
    }

    private static async Task HandleCollectionSaveAsync(JsonElement root, string requestId)
    {
        string name = GetString(root, "name") ?? string.Empty;
        var apps = new List<string>();
        if (root.TryGetProperty("apps", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String) apps.Add(item.GetString() ?? string.Empty);
        if (name.Length == 0 || name.Length > 48)
        {
            Send(new { type = "backendCollectionSaveResult", requestId, success = false, message = "Collection name must be 1-48 characters." });
            return;
        }
        var result = await _backend.SaveCollectionAsync(name, apps).ConfigureAwait(false);
        Send(new { type = "backendCollectionSaveResult", requestId, success = result.Ok, message = result.Message });
    }

    private static async Task HandleBackendLoginAsync(JsonElement root, string requestId)
    {
        bool ok = await _backend.LoginAsync(GetString(root, "email") ?? "", GetString(root, "password") ?? "").ConfigureAwait(false);
        Send(new { type = "backendLoginResult", requestId, success = ok, message = ok ? "Connected." : "Login failed." });
    }

    private static void HandleApiKeySet(JsonElement root, string requestId)
    {
        string provider = GetString(root, "provider") ?? "openai";
        string key = GetString(root, "key") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(key))
        {
            Send(new { type = "apiKeyResult", requestId, success = false, error = "Provider and key are required." });
            return;
        }
        try
        {
            _credentials.Store("llm:" + Publishing.Slug(provider), key);
            Send(new { type = "apiKeyResult", requestId, success = true, provider });
        }
        catch (Exception ex)
        {
            Send(new { type = "apiKeyResult", requestId, success = false, error = ex.Message });
        }
    }

    private static void HandleSysCall(JsonElement root, string requestId)
    {
        string appId = GetString(root, "appId") ?? string.Empty;
        string op = GetString(root, "op") ?? string.Empty;
        var data = _system.Execute(appId, op, root, out string error);
        // H9: browserOpen is the one op that needs the shell's real browser window.
        if (string.IsNullOrEmpty(error) && op.Equals("browserOpen", StringComparison.OrdinalIgnoreCase))
        {
            string url = GetString(root, "url") ?? string.Empty;
            try { _browser.Show(80, 120, 1000, 680); _browser.Navigate(url); }
            catch (Exception ex) { error = ex.Message; }
        }
        Send(new { type = "sysResult", requestId, success = string.IsNullOrEmpty(error), data, error });
    }

    private static void HandleAppSave(JsonElement root, string requestId)
    {
        AppManifest? manifest = null;
        if (root.TryGetProperty("manifest", out var m) && m.ValueKind == JsonValueKind.Object)
            manifest = JsonSerializer.Deserialize<AppManifest>(m.GetRawText(), JsonOptions);
        if (manifest is null)
        {
            Send(new { type = "appSaved", requestId, success = false, error = "No manifest supplied." });
            return;
        }
        // G2: never overwrite a saved app silently; the shell must confirm first.
        string requested = GetString(root, "name") ?? string.Empty;
        string targetName = Publishing.IsValidName(requested) ? Publishing.NormalizeName(requested) : Publishing.Slug(manifest.AppId);
        bool overwrite = root.TryGetProperty("overwrite", out var ow) && ow.ValueKind == JsonValueKind.True;
        if (!overwrite && _registry.FindByName(targetName) is not null)
        {
            Send(new
            {
                type = "appSaved", requestId, success = false, conflict = true,
                error = $"An app named '{targetName}' already exists. Confirm to overwrite it."
            });
            return;
        }
        var result = _registry.SaveValidated(manifest, GetString(root, "name"), GetString(root, "tier") ?? "free");
        if (!result.Ok)
        {
            Send(new
            {
                type = "appSaved", requestId, success = false,
                error = result.Error, problems = result.Problems
            });
            return;
        }
        var app = result.App!;
        Send(new { type = "appSaved", requestId, success = true, app, uri = Publishing.ToUri(app.Name) });
    }

    private static void HandleAppExport(JsonElement root, string requestId)
    {
        try
        {
            AppManifest? manifest = null;
            if (root.TryGetProperty("manifest", out var m) && m.ValueKind == JsonValueKind.Object)
                manifest = JsonSerializer.Deserialize<AppManifest>(m.GetRawText(), JsonOptions);

            string? name = GetString(root, "name");
            if (manifest is null && !string.IsNullOrEmpty(name))
            {
                var stored = _registry.FindByName(name);
                if (stored is not null)
                    manifest = JsonSerializer.Deserialize<AppManifest>(stored.ManifestJson, JsonOptions);
            }

            if (manifest is null)
            {
                Send(new { type = "appExportResult", requestId, success = false, error = "No app to export." });
                return;
            }

            string tier = GetString(root, "tier") ?? "free";
            string json = AppPackageService.Export(manifest, name ?? manifest.AppId, tier);
            string fileName = AppPackageService.SuggestedFileName(
                Publishing.IsValidName(name ?? string.Empty) ? name! : manifest.AppId);
            Send(new { type = "appExportResult", requestId, success = true, json, fileName });
        }
        catch (Exception ex)
        {
            Send(new { type = "appExportResult", requestId, success = false, error = ex.Message });
        }
    }

    private static void HandleAppImport(JsonElement root, string requestId)
    {
        try
        {
            var (manifest, name, tier) = AppPackageService.Import(GetString(root, "json") ?? string.Empty);
            var app = _registry.Save(manifest, name, tier, "imported");
            Send(new
            {
                type = "appImported", requestId, success = true, app,
                uri = Publishing.ToUri(app.Name), manifest
            });
        }
        catch (Exception ex)
        {
            Send(new { type = "appImported", requestId, success = false, error = ex.Message });
        }
    }

    private static void SendFeeds(string requestId) =>
        Send(new { type = "feedList", requestId, grants = _feeds.List() });

    private static void HandleFeedPropose(JsonElement root, string requestId)
    {
        var fields = root.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToArray()
            : Array.Empty<string>();
        var grant = _feeds.Propose(
            GetString(root, "name") ?? "feed",
            GetString(root, "sourceApp") ?? string.Empty,
            GetString(root, "destApp") ?? string.Empty,
            fields);
        SendFeeds(string.Empty);
        Send(new { type = "feedResult", requestId, success = true, grant });
    }

    private static void HandleFeedApprove(JsonElement root, string requestId)
    {
        bool ok = _feeds.Approve(
            GetString(root, "id") ?? string.Empty,
            GetString(root, "side") ?? string.Empty,
            GetString(root, "app") ?? string.Empty);
        SendFeeds(string.Empty);
        Send(new { type = "feedResult", requestId, success = ok, message = ok ? "Permission recorded." : "Grant or app mismatch." });
    }

    private static void HandleFeedRevoke(JsonElement root, string requestId)
    {
        bool ok = _feeds.Revoke(GetString(root, "id") ?? string.Empty);
        SendFeeds(string.Empty);
        Send(new { type = "feedResult", requestId, success = ok, message = ok ? "Feed revoked." : "Grant not found." });
    }

    private static void HandleFeedPublish(JsonElement root, string requestId)
    {
        if (!root.TryGetProperty("data", out var data))
        {
            Send(new { type = "feedResult", requestId, success = false, message = "No feed data supplied." });
            return;
        }
        string id = GetString(root, "id") ?? string.Empty;
        if (string.IsNullOrEmpty(id))
            id = _feeds.FindActiveByName(GetString(root, "feed") ?? string.Empty,
                sourceApp: GetString(root, "sourceApp"))?.Id ?? string.Empty;
        bool ok = _feeds.Publish(
            id,
            GetString(root, "sourceApp") ?? string.Empty,
            data);
        Send(new { type = "feedResult", requestId, success = ok, message = ok ? "Feed published." : "Feed not active for this source app." });
    }

    private static void HandleFeedRead(JsonElement root, string requestId)
    {
        string id = GetString(root, "id") ?? string.Empty;
        if (string.IsNullOrEmpty(id))
            id = _feeds.FindActiveByName(GetString(root, "feed") ?? string.Empty,
                destApp: GetString(root, "destApp"))?.Id ?? string.Empty;
        var data = _feeds.Read(
            id,
            GetString(root, "destApp") ?? string.Empty);
        Send(new
        {
            type = "feedResult", requestId, success = data is not null, data,
            message = data is null ? "Feed not active for this destination app." : null
        });
    }

    private static void HandleAppVersions(JsonElement root, string requestId)
    {
        string name = Publishing.NormalizeName(GetString(root, "name") ?? string.Empty);
        var versions = _storage.ListVersions(name)
            .Select(v => new { version = v.Version, createdAt = v.CreatedAt }).ToArray();
        Send(new { type = "appVersions", requestId, name, versions });
    }

    private static void HandleAppVersionDiff(JsonElement root, string requestId)
    {
        string name = Publishing.NormalizeName(GetString(root, "name") ?? string.Empty);
        int version = GetInt(root, "version", 0);
        string? oldJson = _storage.GetVersion(name, version);
        var current = _registry.FindByName(name);
        Send(new
        {
            type = "appVersionDiff", requestId, name, version,
            success = oldJson is not null && current is not null,
            oldJson,
            newJson = current?.ManifestJson,
            error = oldJson is null ? "Version not found." : current is null ? "App not found." : null
        });
    }

    private static void HandleAppRestore(JsonElement root, string requestId)
    {
        try
        {
            string name = Publishing.NormalizeName(GetString(root, "name") ?? string.Empty);
            int version = GetInt(root, "version", 0);
            string? json = _storage.GetVersion(name, version);
            if (json is null)
            {
                Send(new { type = "appRestored", requestId, success = false, error = "Version not found." });
                return;
            }
            var manifest = JsonSerializer.Deserialize<AppManifest>(json, JsonOptions)
                ?? throw new LlmException("Stored version could not be parsed.");
            string tier = _registry.FindByName(name)?.Tier ?? "free";
            var app = _registry.Save(manifest, name, tier, "restored");
            Send(new { type = "appRestored", requestId, success = true, manifest, uri = Publishing.ToUri(app.Name) });
        }
        catch (Exception ex)
        {
            Send(new { type = "appRestored", requestId, success = false, error = ex.Message });
        }
    }

    private static void SendApps(string requestId) =>
        Send(new
        {
            type = "appList", requestId,
            apps = _registry.List().Select(a => new
            {
                name = a.Name, appId = a.AppId, displayName = a.DisplayName, tier = a.Tier,
                uri = Publishing.ToUri(a.Name), source = a.Source, version = a.Version,
                privilege = a.Privilege, system = a.System,
                // Lightweight list: cards need identity and data-source info only.
                // Full app code is loaded on demand by appOpen.
                manifest = ManifestSummary(a.ManifestJson)
            }).ToArray()
        });

    private static object? ManifestSummary(string manifestJson)
    {
        try
        {
            using var document = JsonDocument.Parse(manifestJson);
            var root = document.RootElement;
            return new
            {
                appId = root.TryGetProperty("appId", out var id) ? id.GetString() : string.Empty,
                appName = root.TryGetProperty("appName", out var name) ? name.GetString() : string.Empty,
                theme = root.TryGetProperty("theme", out var theme) ? theme.GetString() : string.Empty,
                dataSource = root.TryGetProperty("dataSource", out var ds)
                    ? JsonSerializer.Deserialize<DataSourceSpec>(ds.GetRawText(), JsonOptions) ?? new DataSourceSpec()
                    : new DataSourceSpec { Type = "NONE" }
            };
        }
        catch (JsonException) { return null; }
    }

    private static void HandleAppOpen(JsonElement root, string requestId)
    {
        string uri = GetString(root, "uri") ?? string.Empty;
        var manifest = _registry.ResolveUri(uri);
        string host = string.Empty;
        try { host = new Uri(uri).Host; } catch { /* not a URI: no stored identity */ }
        var stored = string.IsNullOrEmpty(host) ? null : _registry.FindByName(host);

        // A privileged app is never embedded in the shell window: the shell
        // launches it as a separate bwrap'd process and reports that instead.
        if (manifest?.Privilege is not null)
        {
            var launch = LaunchPrivilegedApp(stored?.Name ?? manifest.AppId, manifest);
            if (launch.Process is not null)
            {
                var process = launch.Process;
                process.OutputDataReceived += (_, e) => { if (e.Data is not null) Console.WriteLine("[sandbox] " + e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Console.Error.WriteLine("[sandbox] " + e.Data); };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            Send(new
            {
                type = "appResolved", requestId,
                success = launch.Ok,
                privileged = true,
                message = launch.Message,
                error = launch.Ok ? null : launch.Message
            });
            return;
        }

        Send(new
        {
            type = "appResolved", requestId,
            success = manifest is not null,
            manifest,
            name = stored?.Name ?? string.Empty,
            system = stored?.System ?? false,
            source = stored?.Source ?? string.Empty,
            error = manifest is null ? $"No saved app for '{uri}'." : null
        });
    }

    private static void HandleAppDelete(JsonElement root, string requestId)
    {
        bool ok = _registry.Delete(GetString(root, "name") ?? string.Empty);
        Send(new { type = "appDeleted", requestId, success = ok });
        SendApps(string.Empty);
    }

    private static async Task HandlePublishAsync(JsonElement root, string requestId)
    {
        var result = await _registry.PublishAsync(
            GetString(root, "name") ?? string.Empty,
            GetString(root, "publisherKey") ?? string.Empty).ConfigureAwait(false);
        Send(new { type = "publishResult", requestId, success = result.Ok, message = result.Message });
    }

    private static void SendPayments(string requestId) => Send(new
    {
        type = "payments", requestId,
        providers = _payments.Providers.Select(p => new { p.Id, p.Label })
    });

    private static async Task HandleCheckoutAsync(JsonElement root, string requestId)
    {
        string appId = GetString(root, "appId") ?? string.Empty;
        string provider = GetString(root, "provider") ?? "stripe";
        int price = root.TryGetProperty("priceCents", out var p) && p.TryGetInt32(out int v) ? v : 0;
        var result = await _payments.CheckoutAsync(appId, provider, price, "USD").ConfigureAwait(false);
        Send(new { type = "checkoutResult", requestId, result });
    }

    private static async Task SendEntitlementsAsync(string requestId) =>
        Send(new { type = "entitlements", requestId, entitlements = await _backend.GetEntitlementsAsync().ConfigureAwait(false) });

    private static void SendSettings(string requestId) => Send(new
    {
        type = "settings", requestId,
        values = _settings.All(),
        generationTimeoutEffectiveSec = EffectiveGenerationTimeout(),
        samplingEffective = GenerationSampling.Effective(_settings.SamplingMode,
            Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)
    });

    // Per-app key/value storage for generated apps (Bridge API v1: storageGet/storageSet/storageRemove).
    // The shell fills in appId from the running app; values are strings.
    private static void HandleStorage(string type, JsonElement root, string requestId)
    {
        // The shell owns app identity: it overwrites appId in the iframe bridge and
        // blocks storage* in ctx.post for shadow apps, so app code cannot forge it.
        // Do not track a global "current app" here — focusing another instance does
        // not remount apps, so a global id would silently cross wire their storage.
        string appId = GetString(root, "appId") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(appId))
        {
            Send(new { type = "storageResult", requestId, success = false, error = "No app id supplied." });
            return;
        }
        string key = GetString(root, "key") ?? string.Empty;
        string? error = null;
        string? value = null;
        bool ok;
        switch (type)
        {
            case "storageGet":
                ok = _appKv.TryGet(appId, key, out value, out error);
                break;
            case "storageSet":
                string? newValue = GetString(root, "value");
                if (newValue is null) { ok = false; error = "value must be a string"; }
                else ok = _appKv.TrySet(appId, key, newValue, out error);
                break;
            default:
                ok = _appKv.TryRemove(appId, key, out error);
                break;
        }
        Send(new { type = "storageResult", requestId, success = ok, value, error });
    }

    private static void HandleSettingsSet(JsonElement root)
    {
        string key = GetString(root, "key") ?? string.Empty;
        string value = GetString(root, "value") ?? string.Empty;
        if (key.Length == 0 || key is "customThemes" or "devFsAccess" or "devFsRoot" or "defaultLaunchChosen" or "workspaces" or "generationRecentMs")
            return; // these have dedicated, validated handlers (recent build timings are host-written only)
        if (key == "generationTimeoutSec")
        {
            // 0 = automatic (hardware-aware); anything else is clamped to sane bounds.
            int seconds = int.TryParse(value, out int parsed) ? parsed : 0;
            _storage.SetSetting(key, (seconds <= 0 ? 0 : Math.Clamp(seconds, GenerationBudget.MinSeconds, GenerationBudget.MaxSeconds)).ToString());
            return;
        }
        if (key == "sampling")
        {
            _settings.SamplingMode = value;
            return;
        }
        _storage.SetSetting(key, value);
        if (key == "defaultLaunch") _settings.DefaultLaunchChosen = true;
    }

    private static void HandleThemeSave(JsonElement root, string requestId)
    {
        ThemeDefinition? theme = null;
        try
        {
            if (root.TryGetProperty("theme", out var node))
                theme = JsonSerializer.Deserialize<ThemeDefinition>(node.GetRawText(), JsonOptions);
        }
        catch (JsonException) { }
        var result = theme is null
            ? new ThemeResult { Success = false, Error = "Invalid theme data." }
            : _themes.Save(theme);
        SendThemeResult("themeSaved", requestId, result);
    }

    private static void HandleThemeDelete(JsonElement root, string requestId) =>
        SendThemeResult("themeDeleted", requestId, _themes.Delete(GetString(root, "id") ?? string.Empty));

    private static void HandleThemeDuplicate(JsonElement root, string requestId)
    {
        string name = GetString(root, "name") ?? string.Empty;
        var result = _themes.Duplicate(GetString(root, "id") ?? string.Empty,
            string.IsNullOrWhiteSpace(name) ? null : name);
        SendThemeResult("themeDuplicated", requestId, result);
    }

    private static void SendThemeResult(string type, string requestId, ThemeResult result)
    {
        Send(new { type, requestId, success = result.Success, theme = result.Theme, error = result.Error });
        Send(new { type = "themeList", requestId = string.Empty, themes = _themes.All(), current = _settings.Theme });
    }

    private static void HandleWorkspaceSave(JsonElement root, string requestId)
    {
        WorkspaceSpec? workspace = null;
        try
        {
            if (root.TryGetProperty("workspace", out var node))
                workspace = JsonSerializer.Deserialize<WorkspaceSpec>(node.GetRawText(), JsonOptions);
        }
        catch (JsonException) { }
        var result = workspace is null
            ? new WorkspaceResult { Success = false, Error = "Invalid workspace data." }
            : _workspaces.Save(workspace);
        Send(new { type = "workspaceSaved", requestId, success = result.Success, workspace = result.Workspace, error = result.Error });
    }

    private static void HandleWorkspaceDelete(JsonElement root, string requestId)
    {
        var result = _workspaces.Delete(GetString(root, "name") ?? string.Empty);
        Send(new { type = "workspaceDeleted", requestId, success = result.Success, error = result.Error });
    }

    private static void HandleWorkspaceImport(JsonElement root, string requestId)
    {
        var result = _workspaces.Import(GetString(root, "json") ?? string.Empty);
        Send(new { type = "workspaceImported", requestId, success = result.Success, workspace = result.Workspace, error = result.Error });
    }

    private static void HandleWorkspaceExport(JsonElement root, string requestId)
    {
        string json = _workspaces.Export(GetString(root, "name") ?? string.Empty);
        if (json.Length == 0)
            Send(new { type = "workspaceExported", requestId, success = false, error = "Workspace not found." });
        else
            Send(new { type = "workspaceExported", requestId, success = true, json, fileName = Publishing.Slug(GetString(root, "name") ?? "workspace") + ".asaworkspace" });
    }

    private static async Task HandleSemanticSearchAsync(JsonElement root, string requestId)
    {
        string query = GetString(root, "query") ?? string.Empty;
        var result = await _semantic.SearchAsync(query).ConfigureAwait(false);
        Send(new { type = "semanticSearchResult", requestId, success = result.Ok, mode = result.Mode, names = result.Names, error = result.Error });
    }

    private static async Task HandleOllamaProbeAsync(string requestId)
    {
        var status = await _ollama.ProbeAsync().ConfigureAwait(false);
        Send(new
        {
            type = "ollamaStatus", requestId,
            state = status.State.ToString(),
            remote = status.Remote,
            message = status.Message,
            nextStep = status.NextStep,
            models = status.Models.Select(m => m.Name).ToArray(),
            modelDetails = status.Models.Select(m => new { name = m.Name, sizeBytes = m.SizeBytes }).ToArray()
        });
    }

    private static async Task HandleOllamaModelInfoAsync(JsonElement root, string requestId)
    {
        string model = GetString(root, "model") is { Length: > 0 } requested ? requested : OllamaService.DefaultModel;
        long? size = await _ollama.GetModelSizeAsync(model).ConfigureAwait(false);
        Send(new
        {
            type = "ollamaModelInfo", requestId,
            model,
            sizeBytes = size,
            verified = size.HasValue,
            error = size.HasValue ? null : "Could not verify the download size (registry unreachable)."
        });
    }

    private static async Task HandleOllamaPullAsync(JsonElement root, string requestId)
    {
        // Only an explicit user action reaches this; the size was shown first.
        string model = GetString(root, "model") ?? OllamaService.DefaultModel;
        _ollamaPullCancel?.Dispose();
        _ollamaPullCancel = new CancellationTokenSource();
        var progress = new Progress<(string Status, long Completed, long Total)>(p =>
            Send(new { type = "ollamaPullProgress", model, status = p.Status, completed = p.Completed, total = p.Total }));
        var result = await _ollama.PullAsync(model, progress, _ollamaPullCancel.Token).ConfigureAwait(false);
        bool verified = false;
        string? error = result.Error;
        if (result.Ok)
        {
            // "Downloaded" is not the same as "answers": prove it with one tiny
            // request before calling the model ready or making it the default.
            var check = await _ollama.VerifyModelAsync(model, _ollamaPullCancel.Token).ConfigureAwait(false);
            verified = check.Ok;
            if (!check.Ok) error = $"Download finished but the model did not answer a tiny test request: {check.Error}";
        }
        bool ready = result.Ok && verified;
        // Local by default: a verified model becomes (and stays) the selected model.
        if (ready)
        {
            _settings.Model = "ollama-local";
            _settings.OllamaModel = model;
        }
        Send(new { type = "ollamaPullResult", requestId, model, success = ready, verified,
            error = ready ? null : error,
            defaultModel = ready ? "ollama-local" : null });
    }

    /// <summary>
    /// Reuses an already-working local Ollama install instead of downloading a
    /// second copy: pick the configured model when present, otherwise the
    /// catalog default, otherwise the smallest installed model; verify it with
    /// one tiny request; persist it as the default local model.
    /// </summary>
    private static async Task HandleOllamaUseExistingAsync(string requestId)
    {
        var status = await _ollama.ProbeAsync().ConfigureAwait(false);
        if (status.Models.Count == 0)
        {
            Send(new { type = "ollamaUseResult", requestId, success = false, verified = false,
                error = status.Message + " " + status.NextStep });
            return;
        }

        static string BaseName(string name) => name.Split(':', 2)[0].Trim();
        string configured = _settings.OllamaModel;
        string catalogDefault = _llm.Catalog.Get("ollama-local")?.Model ?? string.Empty;
        var chosen =
            (!string.IsNullOrWhiteSpace(configured) ? status.Models.FirstOrDefault(m =>
                string.Equals(m.Name, configured, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(BaseName(m.Name), BaseName(configured), StringComparison.OrdinalIgnoreCase)) : null) ??
            (!string.IsNullOrWhiteSpace(catalogDefault) ? status.Models.FirstOrDefault(m =>
                string.Equals(m.Name, catalogDefault, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(BaseName(m.Name), BaseName(catalogDefault), StringComparison.OrdinalIgnoreCase)) : null) ??
            status.Models.OrderBy(m => m.SizeBytes > 0 ? m.SizeBytes : long.MaxValue).First();

        var check = await _ollama.VerifyModelAsync(chosen.Name).ConfigureAwait(false);
        if (!check.Ok)
        {
            Send(new { type = "ollamaUseResult", requestId, success = false, verified = false, model = chosen.Name,
                error = $"Found installed model {chosen.Name}, but a tiny test request failed: {check.Error} " +
                        "You can retry, or download the recommended model instead." });
            return;
        }

        _settings.Model = "ollama-local";
        _settings.OllamaModel = chosen.Name;
        Send(new { type = "ollamaUseResult", requestId, success = true, verified = true, model = chosen.Name,
            defaultModel = "ollama-local",
            message = $"Reusing installed local model {chosen.Name} (no download). It is now the default model." });
    }

    private static void SendOllamaInstallPlan(string requestId)
    {
        var plan = OllamaSetup.InstallPlan();
        Send(new { type = "ollamaInstallPlan", requestId, os = plan.Os, url = plan.Url, command = plan.Command, steps = plan.Steps });
    }

    private static void SendOllamaHardware(string requestId)
    {
        var hardware = OllamaSetup.DetectHardware();
        Send(new
        {
            type = "ollamaHardware", requestId,
            cores = hardware.ProcessorCount, memoryBytes = hardware.MemoryBytes,
            gpuName = hardware.GpuName, vramBytes = hardware.VramBytes
        });
    }

    private static void SendOllamaRecommend(string requestId)
    {
        var recommendation = OllamaSetup.Recommend(OllamaSetup.DetectHardware());
        Send(new
        {
            type = "ollamaRecommend", requestId,
            recommended = new
            {
                tag = recommendation.Recommended.Tag,
                label = recommendation.Recommended.Label,
                sizeBytes = recommendation.Recommended.ApproxBytes
            },
            alternatives = recommendation.Alternatives.Select(a => new { tag = a.Tag, label = a.Label, sizeBytes = a.ApproxBytes }).ToArray(),
            reason = recommendation.Reason,
            disclaimer = recommendation.Disclaimer
        });
    }

    private static async Task HandleOllamaWaitAsync(string requestId)
    {
        // The user installed Ollama; wait for the daemon to answer, bounded.
        DateTime deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            var status = await _ollama.ProbeAsync().ConfigureAwait(false);
            if (status.State == OllamaState.Ready)
            {
                Send(new { type = "ollamaWaitResult", requestId, ready = true, message = status.Message });
                return;
            }
            await Task.Delay(2000).ConfigureAwait(false);
        }
        Send(new
        {
            type = "ollamaWaitResult", requestId, ready = false,
            message = "Ollama did not answer yet. Make sure the installer finished, then try again."
        });
    }

    private static void SendOsStatus(string requestId)
    {
        var status = OsStatusService.Read();
        Send(new { type = "osStatusResult", requestId, battery = status.Battery, network = status.Network });
    }

    private static void SendMineList(string requestId)
    {
        // One-way channel from sandboxed apps: only schema-valid records become
        // Mine entries, and the app never learns what was accepted.
        try
        {
            foreach (MineRecord record in _sandboxQueue.DrainAll())
                _mine.Record(record.OfferId, "source", record.Label);
        }
        catch (Exception ex) { Console.Error.WriteLine($"[sandbox] queue drain: {ex.Message}"); }
        Send(new
        {
            type = "mineList", requestId,
            items = _mine.List().Select(i => new
            {
                i.OfferId, i.Kind, i.Label, i.Provider, i.Status, i.Uses, i.Errors,
                i.LastError, i.Apps, i.CacheHits, i.LastMs, i.LastUsed
            }).ToArray(),
            cache = new
            {
                hits = _data.CacheHits,
                maxBytes = _data.CacheMaxBytes,
                ttlSeconds = (int)_data.CacheTtl.TotalSeconds
            },
            grants = _protected.ListGrants().Select(g => new { g.GrantId, g.AppId, g.SourceKey, g.SourceLabel, g.Operation, g.Scopes, g.GrantedAt }).ToArray(),
            userPatterns = _protected.ListUserPatterns()
        });
    }

    private static string ResolveXauth()
    {
        string auth = Environment.GetEnvironmentVariable("XAUTHORITY") ?? string.Empty;
        if (auth.Length > 0) return auth;
        try
        {
            foreach (string dir in Directory.EnumerateDirectories("/run/user"))
            {
                string? candidate = Directory.EnumerateFiles(dir, ".mutter-Xwaylandauth.*").FirstOrDefault();
                if (candidate is not null) return candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return string.Empty;
    }

    /// <summary>
    /// Shell-side Tier 2 launch for ANY app package that requested the
    /// privileged tier: its own dir (read-only in the sandbox), an explicit
    /// allowlist resolved from the approved names, and the one-way queue.
    /// </summary>
    private static (bool Ok, string Message, System.Diagnostics.Process? Process) LaunchPrivilegedApp(
        string name, AppManifest manifest)
    {
        var problems = manifest.Validate();
        if (problems.Count > 0) return (false, "Invalid app: " + string.Join(" ", problems), null);
        if (manifest.Privilege is null) return (false, "This app did not request the privileged tier.", null);
        if (!OperatingSystem.IsLinux()) return (false, "Privileged apps run only on Linux.", null);
        if (!PrivilegedSandbox.IsAvailable) return (false, "bwrap is not installed.", null);

        string queueDir = Path.Combine(AppPaths.DataDir, "sandbox-queue");
        string appDir = Path.Combine(AppPaths.DataDir, "sandbox-apps", name);
        try
        {
            Directory.CreateDirectory(queueDir);
            Directory.CreateDirectory(appDir);
            File.WriteAllText(Path.Combine(appDir, "app.json"), JsonSerializer.Serialize(manifest, JsonOptions));

            // The worker executable lives in the app's own (sandbox-readable) dir.
            string source = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "asaasinator");
            string worker = Path.Combine(appDir, "worker");
            if (!File.Exists(worker) || new FileInfo(worker).Length != new FileInfo(source).Length)
            {
                // The previous worker is deliberately non-writable (r-x), so replace it, never rewrite it.
                if (File.Exists(worker)) File.Delete(worker);
                File.Copy(source, worker, overwrite: true);
            }
            File.SetUnixFileMode(worker, UnixFileMode.UserRead | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            string auth = ResolveXauth();
            var extra = PrivilegedAllowlist.Resolve(manifest.Privilege.Allowlist, auth);
            var spec = new SandboxSpec(name, appDir, queueDir, extra);
            var environment = new Dictionary<string, string>
            {
                ["DISPLAY"] = Environment.GetEnvironmentVariable("DISPLAY") ?? ":0",
                ["XAUTHORITY"] = auth,
                ["GDK_BACKEND"] = "x11",
                ["LIBGL_ALWAYS_SOFTWARE"] = "1"
            };
            var info = PrivilegedSandbox.CreateStartInfo(spec, worker,
                new[] { PrivilegedWorker.Flag, "--app-id", name, "--queue-dir", queueDir, "--app-dir", appDir },
                environment);
            Console.WriteLine($"[sandbox] app={name} tier={manifest.Privilege.Tier} allowlist=[{string.Join(", ", manifest.Privilege.Allowlist)}] queue={queueDir}");
            var process = System.Diagnostics.Process.Start(info);
            return process is null
                ? (false, "Could not start the sandboxed worker.", null)
                : (true, "Running in its own sandboxed window.", process);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return (false, "Sandbox launch failed: " + ex.Message, null);
        }
    }

    /// <summary>
    /// Scripted shell-side run of the privileged path (used by the Linux VM
    /// e2e script): resolve a package, launch it, wait, then drain the queue
    /// into Mine exactly like the Mine view does.
    /// </summary>
    private static int RunSandboxLaunch(string appId)
    {
        var stored = _registry.FindByName(appId);
        if (stored is null)
        {
            Console.Error.WriteLine($"[sandbox] no saved app named '{appId}'.");
            return 2;
        }
        AppManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<AppManifest>(stored.ManifestJson, JsonOptions); }
        catch (JsonException) { manifest = null; }
        if (manifest is null)
        {
            Console.Error.WriteLine($"[sandbox] '{appId}' has an unreadable manifest.");
            return 2;
        }

        var launch = LaunchPrivilegedApp(stored.Name, manifest);
        Console.WriteLine("[sandbox] " + launch.Message);
        if (!launch.Ok || launch.Process is null) return 2;

        using var process = launch.Process;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(true); } catch { }
            Console.Error.WriteLine("[sandbox] worker timed out.");
        }
        foreach (string line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Console.WriteLine(line.TrimEnd());
        foreach (string line in stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(8))
            Console.Error.WriteLine("[worker:err] " + line.TrimEnd());

        int imported = 0;
        foreach (MineRecord record in _sandboxQueue.DrainAll())
        {
            _mine.Record(record.OfferId, "source", record.Label);
            imported++;
            Console.WriteLine($"[mine] accepted {record.OfferId} · {record.Label} · {record.Origin}");
        }
        Console.WriteLine($"[mine] imported {imported} record(s)");
        foreach (var item in _mine.List().Where(i => i.OfferId.StartsWith("sandbox-", StringComparison.Ordinal)))
            Console.WriteLine($"[mine] list: {item.OfferId} · {item.Label} · uses {item.Uses}");
        return imported > 0 ? 0 : 1;
    }

    private static void SendNativeList(string requestId) => Send(new
    {
        type = "nativeList", requestId,
        supported = _native is not null,
        windows = (_native?.List() ?? new List<NativeWindow>()).Select(w =>
        {
            var icon = (_native as LinuxNativeWindowManager)?.TryReadIcon(w.Id);
            return new
            {
                w.Id, w.Title, w.ProcessId, w.ProcessName,
                icon = icon is null ? null : new
                {
                    width = icon.Value.Width, height = icon.Value.Height, pixels = icon.Value.Pixels
                }
            };
        }).ToArray()
    });

    private static void HandleNative(JsonElement root, string requestId, string action)
    {
        bool ok = false;
        if (_native is not null && root.TryGetProperty("id", out var idNode) && idNode.TryGetInt64(out long id))
            ok = action switch
            {
                "focus" => _native.Focus(id),
                "minimize" => _native.Minimize(id),
                "close" => _native.Close(id),
                _ => false
            };
        Send(new { type = "nativeResult", requestId, action, success = ok });
        SendNativeList(string.Empty);
    }

    // ---------- generic OAuth + fintech bridge (desktop only) ----------

    private static void SendOAuthProviders(string requestId) =>
        Send(new
        {
            type = "oauthProviders", requestId,
            providers = OAuthProviders.All().Select(p => new { code = p.Code, name = p.DisplayName, kind = p.Kind }).ToArray()
        });

    private static async Task HandleOAuthConnectAsync(JsonElement root, string requestId)
    {
        string providerCode = GetString(root, "providerCode") ?? "";
        string displayName = GetString(root, "displayName") ?? "";
        string callerAppId = GetString(root, "callerAppId") ?? "";
        var provider = OAuthProviders.Get(providerCode);
        var cap = ProtectedRegistry.ClassifyOAuth(provider, providerCode, "connect",
            $"provider:{providerCode}", provider?.DisplayName ?? providerCode,
            (provider?.DefaultScopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (cap.IsProtected && !await _protected.AuthorizeAsync(callerAppId, cap).ConfigureAwait(false))
        {
            Send(new { type = "oauthConnectResult", requestId, success = false, connectionId = "", authorizeUrl = (string?)null, error = "Protected provider requires user approval." });
            return;
        }
        var result = _oauth.BeginConnect(providerCode, displayName);
        if (result.Ok && result.AuthorizeUrl is not null) OpenSystemBrowser(result.AuthorizeUrl);
        Send(new { type = "oauthConnectResult", requestId, success = result.Ok, connectionId = result.ConnectionId, authorizeUrl = result.AuthorizeUrl, error = result.Ok ? null : result.Error });
    }

    private static void SendOAuthConnections(string requestId) =>
        Send(new
        {
            type = "oauthConnections", requestId,
            connections = _oauth.ListConnections().Select(c => new { c.ConnectionId, c.ProviderCode, c.DisplayName, c.Status, c.TokenExpiresAt }).ToArray()
        });

    private static async Task HandleOAuthDisconnectAsync(JsonElement root, string requestId)
    {
        string connectionId = GetString(root, "connectionId") ?? "";
        string callerAppId = GetString(root, "callerAppId") ?? "";
        var info = _oauth.GetConnection(connectionId);
        var cap = ProtectedRegistry.ClassifyOAuth(
            info is null ? null : OAuthProviders.Get(info.ProviderCode), info?.ProviderCode ?? "", "disconnect",
            $"connection:{connectionId}", info?.DisplayName ?? "connection", Array.Empty<string>());
        if (!await _protected.AuthorizeAsync(callerAppId, cap).ConfigureAwait(false))
        {
            Send(new { type = "oauthDisconnectResult", requestId, success = false, error = "Protected operation requires user approval." });
            return;
        }
        await _oauth.DisconnectAsync(connectionId).ConfigureAwait(false);
        Send(new { type = "oauthDisconnectResult", requestId, success = true });
    }

    private static async Task HandleOAuthCallbackAsync(JsonElement root, string requestId)
    {
        string? state = GetString(root, "state");
        string? code = GetString(root, "code");
        var (ok, connectionId, error) = await _oauth.HandleCallbackAsync(state, code).ConfigureAwait(false);
        Send(new { type = "oauthCallbackResult", requestId, success = ok, connectionId, error = ok ? null : error });
    }

    private static void SendFintechProviders(string requestId) =>
        Send(new
        {
            type = "fintechProviders", requestId,
            providers = FintechProviders.All.Select(m => new { code = m.Code, name = m.Name, kind = m.Kind, specVersion = m.SpecVersion }).ToArray()
        });

    private static async Task HandleFintechConnectAsync(JsonElement root, string requestId)
    {
        string providerCode = GetString(root, "providerCode") ?? "";
        string displayName = GetString(root, "displayName") ?? "";
        string callerAppId = GetString(root, "callerAppId") ?? "";
        var result = await _fintech.ConnectAsync(providerCode, displayName, callerAppId).ConfigureAwait(false);
        if (result.Ok && result.AuthorizeUrl is not null) OpenSystemBrowser(result.AuthorizeUrl);
        Send(new { type = "fintechConnectResult", requestId, success = result.Ok, connectionId = result.ConnectionId, authorizeUrl = result.AuthorizeUrl, error = result.Ok ? null : result.Error });
    }

    private static async Task SendFintechConnectionsAsync(string requestId)
    {
        var connections = await _fintech.ListConnectionsAsync().ConfigureAwait(false);
        Send(new
        {
            type = "fintechConnections", requestId,
            connections = connections.Select(c => new { c.ConnectionId, c.ProviderCode, c.DisplayName, status = c.OAuthStatus, c.Mode, c.ConsentStatus, c.TokenExpiresAt }).ToArray()
        });
    }

    private static async Task HandleFintechSyncAsync(JsonElement root, string requestId)
    {
        string connectionId = GetString(root, "connectionId") ?? "";
        string? from = GetString(root, "from");
        string? to = GetString(root, "to");
        string callerAppId = GetString(root, "callerAppId") ?? "";
        var result = await _fintech.SyncAsync(connectionId, from, to, callerAppId).ConfigureAwait(false);
        Send(new
        {
            type = "fintechSyncResult", requestId, success = result.Ok,
            result.Accounts, result.Transactions, result.Balances,
            error = result.Ok ? null : result.Error
        });
    }

    private static async Task SendFintechTransactionsAsync(JsonElement root, string requestId)
    {
        string? connectionId = GetString(root, "connectionId");
        int limit = GetInt(root, "limit", 50);
        string callerAppId = GetString(root, "callerAppId") ?? "";
        var (ok, transactions, error) = await _fintech.TransactionsAsync(
            string.IsNullOrEmpty(connectionId) ? null : connectionId, limit, callerAppId).ConfigureAwait(false);
        Send(new
        {
            type = "fintechTransactions", requestId, success = ok, error = ok ? null : error,
            transactions = transactions.Select(t => new { t.ExternalId, t.AccountId, t.Amount, t.Currency, t.BookingDate, t.ValueDate, t.Description, t.Counterparty, t.Direction }).ToArray()
        });
    }

    private static async Task HandleFintechRevokeAsync(JsonElement root, string requestId)
    {
        string connectionId = GetString(root, "connectionId") ?? "";
        string callerAppId = GetString(root, "callerAppId") ?? "";
        bool ok = await _fintech.RevokeAsync(connectionId, callerAppId).ConfigureAwait(false);
        Send(new { type = "fintechRevokeResult", requestId, success = ok });
    }

    private static void HandleProtectedRevoke(JsonElement root, string requestId)
    {
        string grantId = GetString(root, "grantId") ?? "";
        bool ok = _protected.Revoke(grantId);
        Send(new { type = "protectedResult", requestId, success = ok });
        SendMineList(string.Empty);
    }

    private static void HandleProtectedSourceAdd(JsonElement root, string requestId)
    {
        string host = GetString(root, "host") ?? "";
        _protected.AddUserPattern(HostOnly(host));
        Send(new { type = "protectedResult", requestId, success = true });
        SendMineList(string.Empty);
    }

    private static void HandleProtectedSourceRemove(JsonElement root, string requestId)
    {
        string host = GetString(root, "host") ?? "";
        _protected.RemoveUserPattern(host);
        Send(new { type = "protectedResult", requestId, success = true });
        SendMineList(string.Empty);
    }

    private static string HostOnly(string value)
    {
        string v = value.Trim();
        if (Uri.TryCreate(v.Contains("://") ? v : "https://" + v, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri.Host;
        return v;
    }

    /// <summary>
    /// Shell-modal approval prompt. Only top-frame shell JS can answer
    /// (protectedApprovalDecision is not an app-allowed bridge type), and the
    /// prompt times out to a deny. One prompt at a time is shown by the shell;
    /// concurrent requests queue behind the 3-minute timeout each.
    /// </summary>
    private sealed class ShellProtectionPrompt : IProtectionPrompt
    {
        private static readonly Dictionary<string, TaskCompletionSource<bool>> Pending = new(StringComparer.Ordinal);
        private static readonly object Gate = new();
        private static int _seq;

        public async Task<bool> AskAsync(ProtectionPrompt prompt)
        {
            string id = "apr-" + Interlocked.Increment(ref _seq) + "-" + Guid.NewGuid().ToString("N")[..6];
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (Gate) Pending[id] = tcs;
            Send(new
            {
                type = "protectedApprovalRequest", approvalId = id,
                appId = prompt.AppId, sourceLabel = prompt.SourceLabel,
                operationLabel = prompt.OperationLabel, scopes = prompt.Scopes
            });
            var winner = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromMinutes(3))).ConfigureAwait(false);
            lock (Gate) Pending.Remove(id);
            return winner == tcs.Task && tcs.Task.Result;
        }

        public static void Decide(string approvalId, bool approved)
        {
            TaskCompletionSource<bool>? tcs;
            lock (Gate) Pending.TryGetValue(approvalId, out tcs);
            tcs?.TrySetResult(approved);
        }

        public static void CancelAll()
        {
            lock (Gate)
            {
                foreach (var tcs in Pending.Values) tcs.TrySetResult(false);
                Pending.Clear();
            }
        }
    }

    private static void OpenSystemBrowser(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[oauth] could not open system browser: {ex.Message}");
        }
    }

    private static void SendBrokerState(string requestId)
    {
        var broker = _brokerHost.Broker;
        Send(new
        {
            type = "brokerState", requestId,
            enabled = _brokerHost.UserEnabled,
            running = _brokerHost.Running,
            platform = _brokerHost.Adapter.Platform,
            targets = _brokerHost.ListTargets().Select(t => new { handle = t.Handle, pid = t.ProcessId, appName = t.AppName, title = t.Title }).ToArray(),
            grants = broker?.Grants.Select(g => new { grantId = g.GrantId, appId = g.AppId, targetKey = g.TargetKey, operations = g.Operations, expiresAt = g.ExpiresAt }).ToArray() ?? Array.Empty<object>(),
            auditEntries = broker?.Audit.Count ?? 0
        });
    }

    private static void BrokerResult(string requestId, bool ok, string error, object? extra = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["type"] = "brokerResult", ["requestId"] = requestId, ["success"] = ok, ["error"] = ok ? null : error
        };
        if (extra is not null)
            foreach (var prop in extra.GetType().GetProperties())
                payload[prop.Name] = prop.GetValue(extra);
        Send(payload);
        SendBrokerState(string.Empty);
    }

    private static void HandleBrokerStart(string requestId)
    {
        var (ok, error) = _brokerHost.Start();
        BrokerResult(requestId, ok, error);
    }

    private static void HandleBrokerStop(string requestId)
    {
        _brokerHost.Stop();
        BrokerResult(requestId, true, string.Empty);
    }

    private static void HandleBrokerGrant(JsonElement root, string requestId)
    {
        long handle = GetInt64(root, "handle", 0);
        var (ok, error, grantId) = _brokerHost.GrantForTarget(handle);
        BrokerResult(requestId, ok, error, ok ? new { grantId, handle } : null);
    }

    private static void HandleBrokerCapture(JsonElement root, string requestId)
    {
        string grantId = GetString(root, "grantId") ?? string.Empty;
        var outcome = _brokerHost.Capture(grantId);
        BrokerResult(requestId, outcome.Ok, outcome.Error, outcome.Ok ? new
        {
            grantId, observationId = outcome.ObservationId, width = outcome.Width, height = outcome.Height,
            imageDataUri = outcome.Preview is null ? null : "data:image/png;base64," + Convert.ToBase64String(outcome.Preview)
        } : null);
    }

    private static void HandleBrokerClick(JsonElement root, string requestId)
    {
        string grantId = GetString(root, "grantId") ?? string.Empty;
        string observationId = GetString(root, "observationId") ?? string.Empty;
        int x = GetInt(root, "x", -1);
        int y = GetInt(root, "y", -1);
        var result = _brokerHost.Click(grantId, observationId, x, y);
        BrokerResult(requestId, result.Ok, result.Error);
    }

    private static void HandleBrokerLaunch(string requestId)
    {
        var (ok, error, target, grantId) = _brokerHost.LaunchTestTarget();
        BrokerResult(requestId, ok, error, ok ? new
        {
            grantId, handle = target!.Handle, title = target.Title, appName = target.AppName
        } : null);
    }

    private static void HandleBrokerStopTarget(JsonElement root, string requestId)
    {
        var (ok, error) = _brokerHost.StopTestTarget();
        BrokerResult(requestId, ok, error);
    }

    private static void HandleBrokerRevoke(JsonElement root, string requestId)
    {
        string grantId = GetString(root, "grantId") ?? string.Empty;
        _brokerHost.Revoke(grantId);
        BrokerResult(requestId, true, string.Empty);
    }

    /// <summary>
    /// Real-window broker milestone without the UI: launch the allowlisted test
    /// app, grant, capture, click its centre, stop it cleanly. Prints one PASS/FAIL
    /// line per step; exits 0 only when every platform step behaved as designed.
    /// </summary>
    private static int RunBrokerSelfTest()
    {
        int failures = 0;
        void Check(string name, bool pass, string detail)
        {
            Console.WriteLine(pass ? $"PASS {name} {detail}" : $"FAIL {name} {detail}");
            if (!pass) failures++;
        }
        try
        {
            using var host = new GuiBrokerHostService(GuiAdapterFactory.Create(), enabled: true);
            var (started, startError) = host.Start();
            Check("start", started, startError);
            if (!started) return 1;
            var (launched, launchError, target, grantId) = host.LaunchTestTarget();
            Check("launch", launched, launchError + (target is null ? "" : $" handle={target.Handle} title='{target.Title}'"));
            if (!launched || target is null || grantId is null) return 1;
            Thread.Sleep(400);
            var capture = host.Capture(grantId);
            bool captureOk = capture.Ok || (OperatingSystem.IsWindows() && capture.Error.Contains("not implemented"));
            Check("capture", captureOk, capture.Ok ? $"{capture.Width}x{capture.Height} preview={(capture.Preview?.Length ?? 0)}B" : capture.Error);
            if (capture.Ok && capture.ObservationId is not null)
            {
                Thread.Sleep(300); // broker pacing
                var click = host.Click(grantId, capture.ObservationId, capture.Width / 2, capture.Height / 2);
                Check("click-center", click.Ok, click.Error);
            }
            var (stopped, stopError) = host.StopTestTarget();
            Check("stop-target", stopped, stopError);
            Thread.Sleep(600);
            bool gone = host.ListTargets().All(t => t.Handle != target.Handle);
            Check("window-gone", gone, gone ? "closed" : "still listed");
            host.Stop();
            Check("broker-stopped", !host.Running && host.Broker is null, host.Running ? "still running" : "grants revoked");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL selftest-exception " + ex.Message);
            return 1;
        }
        Console.WriteLine(failures == 0 ? "BROKER_SELFTEST_PASS" : "BROKER_SELFTEST_FAIL");
        return failures == 0 ? 0 : 1;
    }

    private static void SendDevFsState(string requestId) => Send(new
    {
        type = "devFsState", requestId, enabled = _devFs.Enabled, root = _devFs.Root
    });

    private static void HandleDevFsEnable(string requestId)
    {
        _devFs.Enable();
        BrowserService.AllowFile = true;
        Send(new { type = "devFsEnabled", requestId, success = true, enabled = true, root = _devFs.Root });
    }

    private static void HandleDevFsDisable(string requestId)
    {
        _devFs.Disable();
        BrowserService.AllowFile = false;
        Send(new { type = "devFsDisabled", requestId, success = true, enabled = false, root = string.Empty });
    }

    private static void HandleDevFsChooseRoot(string requestId)
    {
        if (!_devFs.Enabled)
        {
            Send(new { type = "devFsRootResult", requestId, success = false, error = "Experimental dev filesystem access is off." });
            return;
        }
        string[]? picked = null;
        try
        {
            _window.Invoke(() => picked = _window.ShowOpenFolder(
                "Choose the folder dev mode may read and write", AppPaths.DataDir, false));
        }
        catch (Exception ex)
        {
            Send(new { type = "devFsRootResult", requestId, success = false, error = ex.Message });
            return;
        }
        if (picked is null || picked.Length == 0 || string.IsNullOrWhiteSpace(picked[0]))
        {
            Send(new { type = "devFsRootResult", requestId, success = false, error = "No folder was chosen." });
            return;
        }
        bool ok = _devFs.SetRoot(picked[0], out string error);
        Send(new { type = "devFsRootResult", requestId, success = ok, error, root = _devFs.Root });
    }

    private static void HandleDevFsRead(JsonElement root, string requestId)
    {
        var result = _devFs.Read(GetString(root, "path"));
        Send(new { type = "devFsReadResult", requestId, success = result.Success, error = result.Error, content = result.Content });
    }

    private static void HandleDevFsWrite(JsonElement root, string requestId)
    {
        var result = _devFs.Write(GetString(root, "path"), GetString(root, "content"));
        Send(new { type = "devFsWriteResult", requestId, success = result.Success, error = result.Error });
    }

    private static void HandleDevFsList(JsonElement root, string requestId)
    {
        var result = _devFs.List(GetString(root, "path"));
        Send(new { type = "devFsListResult", requestId, success = result.Success, error = result.Error, entries = result.Entries });
    }

    private static void HandleBrowserShow(JsonElement root, string requestId)
    {
        int x = GetInt(root, "x", 80), y = GetInt(root, "y", 120);
        int w = GetInt(root, "width", 1000), h = GetInt(root, "height", 680);
        _browser.Show(x, y, w, h);
        Send(new { type = "browserState", requestId, visible = true, url = _browser.CurrentUrl });
    }

    private static void SendBrowserState(string requestId, string url) => Send(new
    {
        type = "browserState", requestId, visible = true, url,
        canBack = _browser.CanGoBack, canForward = _browser.CanGoForward
    });

    private static void HandleLoginVerify(JsonElement root, string requestId)
    {
        // S7: one password check for both entry points (real OS account, throttled).
        var result = _system.VerifyKioskPassword(GetString(root, "password"));
        Send(new { type = "loginResult", requestId, success = result.Ok, error = result.Ok ? null : result.Error });
        if (result.Ok && _loginOnly)
        {
            Console.WriteLine("LOGIN_SUCCESS");
            Environment.Exit(0);
        }
    }

    private static void HandleBrowserSession(JsonElement root, string requestId)
    {
        string domain = GetString(root, "domain") ?? string.Empty;
        string header = GetString(root, "headerName") ?? "Cookie";
        string value = GetString(root, "headerValue") ?? string.Empty;
        _sessions.Set(domain, header, value);
        PersistSessionDomains();
        Send(new { type = "browserSession", requestId, success = true, domain = SessionDomain(domain), headerName = header });
    }

    private static async Task HandleBrowserReaderAsync(JsonElement root, string requestId)
    {
        string url = GetString(root, "url") ?? string.Empty;
        var result = await _data.FetchBrowserPageAsync(url).ConfigureAwait(false);
        Send(new
        {
            type = "browserReaderResult", requestId, success = result.Success,
            html = result.Success ? result.Data as string : null,
            url, error = result.Error, statusCode = result.StatusCode
        });
    }

    private static void SendAnalytics(string requestId) => Send(new
    {
        type = "analytics", requestId,
        sources = _analytics.TopSources(),
        hosts = _analytics.TopHosts(),
        models = _analytics.ModelUsage()
    });

    private static void PersistSessionDomains() => _storage.SetSetting(
        "sessionDomains",
        JsonSerializer.Serialize(_sessions.All.Select(g => g.Domain).Distinct().ToArray()));

    private static void SendOk(string type, string requestId) => Send(new { type, requestId, success = true });

    private static void Send(object payload)
    {
        try { _window.SendWebMessage(JsonSerializer.Serialize(payload, JsonOptions)); }
        catch (Exception ex) { Console.Error.WriteLine($"[ipc] Could not send web message: {ex.Message}"); }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long GetInt64(JsonElement element, string name, long fallback) =>
        element.TryGetProperty(name, out var v) && v.TryGetInt64(out long n) ? n : fallback;

    private static int GetInt(JsonElement element, string name, int fallback) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out int number) ? number : fallback;

    private static string SessionDomain(string value) => value.Trim().ToLowerInvariant()
        .Replace("https://", "").Replace("http://", "").Split('/')[0].Split(':')[0];

    private static string Friendly(Exception ex) => ex switch
    {
        LlmException or ArgumentException or HttpRequestException => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}"
    };

    private static string Truncate(string value, int max) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length <= max ? value : value[..max] + "…";

    internal static string? ReadEmbedded(string name)
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ResolveWebRoot()
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"),
            Path.Combine(Directory.GetCurrentDirectory(), "..", "wwwroot")
        };
        foreach (string candidate in candidates)
        {
            string full = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(full, "index.html"))) return full;
        }
        return Path.Combine(AppContext.BaseDirectory, "wwwroot");
    }
}



