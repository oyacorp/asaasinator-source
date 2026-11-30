# aSaaSinator

A modular  AI-OS desktop shell built with **C# / .NET 8 + Photino.NET**. It asks one of 15 cloud LLMs for a micro-app manifest (HTML + CSS + JS + a data strategy), executes every network request natively in C# (CORS-free), and mounts the result without reloading the shell.

---

## Standalone Distribution

This section describes the standalone **software** download from the saasinator-dist GitLab project. It is **not** an operating system image; it is a single-file desktop application that runs on Windows, macOS, and Linux.

### Per-Platform Requirements

| Platform | Required Runtime | Installation |
|----------|-----------------|--------------|
| **Linux (x86_64 / arm64)** | glibc 2.38+ (Debian 13+, Ubuntu 24.04+, Fedora 39+), GLIBCXX 3.4.31+, WebKit2GTK 4.1 (libwebkit2gtk-4.1-0 Debian/Ubuntu, webkit2gtk4.1 Fedora, webkit2gtk-4.1 Arch) | install.sh detects missing packages and prompts to install them |
| **Windows (x64 / arm64)** | Microsoft Edge WebView2 runtime (Evergreen) | https://developer.microsoft.com/microsoft-edge/webview2/ ; app shows message box with download link if missing |
| **macOS (x64 / arm64)** | System WKWebView (built into macOS); macOS 10.13+ 64-bit; Gatekeeper may require explicit launch | Copy .app from zip/DMG to Applications; Control-click then Open on first run

### One-Line Install

- Linux: ash ./install.sh (installs deps, copies binary to ~/.local/opt/asaasinator, symlinks ~/.local/bin/asaasinator, creates .desktop)
- macOS: Unzip DMG/ZIP, copy Saasinator.app to Applications, Control-click then Open first run
- Windows: Unzip, run Saasinator.exe (message box with download link if WebView2 missing)

> ⚠️ **Not a self-contained binary.** Requires the system WebView/WebKit runtime above. Single-file binary depends on native libraries present on target OS.




## Shell Modes

The shell boots into Hit List, a phone-style home screen: your saved apps as large icons, a Ctrl K Spotlight-style omnibox (describe an app to build it, or type a name to open it), apps open full-screen under a thin top bar (back / refresh / edit), and a single gear opens Settings (model + API key, theme, accent, language, updates). Developer mode keeps the full workbench (tabs, sidebar, catalog, browser) one switch away: Ctrl Shift D, the DEV pill on the home screen, the Hit List pill in dev mode, or the switch in Settings. Nothing was removed - both modes share the same live state, and a mounted app keeps running across the switch. The mode persists in localStorage.




## Shipping

Package the app as software (not an OS) with a chosen first launch target:

./ship.sh --launch=shell        # zip opens on the Hit List (default)
./ship.sh --launch=devbrowser   # zip opens on the full workbench
ship.bat --launch=devbrowser    # Windows equivalent

The scripts run the existing single-file publish, write ship.json next to the binary with the chosen defaultLaunch, and produce dist/asaasinator-<version>-<rid>-<launch>.zip. Delete ship.json to fall back to shell. An optional second argument sets the RID (e.g. ./ship.sh --launch=shell linux-arm64). The same choice is available in Settings -> Start in; once you pick it there, your choice beats a shipped default. A --launch=... flag or ASAASINATOR_LAUNCH environment variable overrides both for that run. A mode you already saved with Ctrl+Shift+D always wins after first run.




## Highlights

- Seeded storefront works without the backend.
- Import / export apps ship as .asaapp JSON packages.
- Saved workspaces save/opens .asaworkspace files.




- Offline test builder generates a random seeded micro-app with no API key or network.
- Extra provider entries OpenCode local OpenRouter free slot NVIDIA NIM.
- Global navbar launcher language switcher type an http(s) address to open the web tab type anything else to open a saved app by name.
- Six polished themes default plus Light Midnight Aurora Nord and Cyberpunk.
- 21 catalog entries through three generic adapters openai-chat anthropic-messages gemini-generate. Anthropic does not stream in this build.
- Streaming generation with live token progress in the sidebar.
- Single-file build build-single.bat build-single.sh publish dist/asaasinator[.exe] with shell and model catalog embedded.




- Hit List lists every user app as a box on one page sharing one shell theme.
- Sandboxed by default generated and imported apps mount in an opaque-origin iframe with postMessage RPC.
- Private browser tab docked WebView with JavaScript cookies and logins.
- App URIs asaasinator://appname.faketld resolved through Photino custom-scheme handler and local SQLite registry.
- Storefront browse data sources templates prebuilt apps and models from the PHP backend.
- Storage SQLite apps settings fetch history plus DuckDB analytics. API keys and tokens go to OS credential vault never plain files.
- Plugins AssemblyLoadContext loading of ILLMProvider DLLs. plugins/allowed.json is required without one no DLL is loaded.
- Resilience retry with exponential backoff/jitter and Retry-After support on all provider and data calls.


