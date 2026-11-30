# aSaaSinator

A modular "AI-OS" desktop shell built with **C# / .NET 8 + Photino.NET**. It asks one of 15 cloud LLMs for a micro-app manifest (HTML + CSS + JS + a data strategy), executes every network request natively in C# (CORS-free), and mounts the result without reloading the shell.

**Linux requirements:** Photino 4.0's native binary needs **glibc 2.38+** and **GLIBCXX_3.4.31+**, so use **Ubuntu 24.04+, Fedora 39+ or Debian 13+**, plus WebKit2GTK 4.1. `install.sh` checks both versions before publishing and prints an actionable error on older distributions.

**Boot a built ISO:** `run_os.bat debian` uses QEMU by default. Windows also supports `run_os.bat debian --vbox`, `--vbox-headless` and `--hyperv` (Hyper-V needs elevation); `os/run.sh debian --vbox` works on Linux. The VM paths create a VM named `aios-<flavor>-<version>` with 2 GB RAM, 2 CPUs and the ISO attached as a DVD.

**Local LLM benchmark:** a portable Ollama runtime is installed in `ollama/` with models in `ollama-models/` (both gitignored). Start it with `ollama\ollama.exe serve`; run `powershell -File scripts/benchmark-llm.ps1 -Runs 3` to regenerate `docs/llm-benchmark.html`. BYOK keys are read from `OPENROUTER_API_KEY` / `GOOGLE_API_KEY` and are never stored in the repo.

## Shell modes

The shell boots into **Hit List**, a phone-style home screen: your saved apps as large icons, a `Ctrl K` Spotlight-style omnibox (describe an app to build it, or type a name to open it), apps open full-screen under a thin top bar (back / refresh / edit), and a single gear opens Settings (model + API key, theme, accent, language, updates). **Developer mode** keeps the full workbench (tabs, sidebar, catalog, browser) one switch away: `Ctrl Shift D`, the `</> DEV` pill on the home screen, the `Hit List` pill in dev mode, or the switch in Settings. Nothing was removed - both modes share the same live state, and a mounted app keeps running across the switch. The mode persists in `localStorage`.

**Theme Studio** (gear → Theme, or the workbench's Appearance panel) lets you make and edit themes. Built-in themes are read-only; use **Duplicate** to start from any of them. Custom themes are validated and saved by the native host into local storage.

## Shipping

Package the app as **software** (not an OS) with a chosen first launch target:

```bash
./ship.sh --launch=shell        # zip opens on the Hit List (default)
./ship.sh --launch=devbrowser   # zip opens on the full workbench
ship.bat --launch=devbrowser    # Windows equivalent
```

The scripts run the existing single-file publish, write `ship.json` next to the binary with the chosen `defaultLaunch`, and produce `dist/asaasinator-<version>-<rid>-<launch>.zip`. Delete `ship.json` to fall back to `shell`. An optional second argument sets the RID (e.g. `./ship.sh --launch=shell linux-arm64`). The same choice is available in Settings → **Start in**; once you pick it there, your choice beats a shipped default. A `--launch=...` flag or `ASAASINATOR_LAUNCH` environment variable overrides both for that run. A mode you already saved with Ctrl+Shift+D always wins after first run.

## Highlights

- **Seeded storefront** — 19 data sources, 3 templates and 21 prebuilt apps (one paid) work without the backend.
- **Import / export** — apps ship as `.asaapp` JSON packages; 25 ready-to-import examples are in `examples/`.
- **Saved workspaces** — the Workspaces pill saves/opens `.asaworkspace` files containing your apps, web tabs, theme, home screen and floating-window positions; autosave is optional.
- **Offline test builder** — the `🧪 Test / random builder` model generates a random seeded micro-app with no API key or network.
- **Extra provider entries** — OpenCode (local), a second OpenRouter free slot, and NVIDIA NIM, all capable of building manifests, not just chat.
- **Global navbar launcher + language switcher** — type an `http(s)` address to open the web tab; type anything else to open a saved app by name. English/Hebrew (RTL) switch is always visible next to the brand.

- **Six polished themes** — default is a calm, browser-like light UI (pill omnibox, Chrome-style tabs), plus Light, Midnight, Aurora, Nord and Cyberpunk.
- **21 catalog entries** — 15 curated (10 free + 5 paid) plus 3 extra, 2 test and 1 local Ollama entry, through three generic adapters (`openai-chat`, `anthropic-messages`, `gemini-generate`). Anthropic does not stream in this build.
- **Streaming generation** with live token progress in the sidebar.
- **Single-file build** — `build-single.bat` / `build-single.sh` publish a self-contained `dist/asaasinator[.exe]` with the shell and model catalog embedded.
- **Hit List** — the home page listing every user app as a box on one page, sharing one shell theme; only the logo, title and data source differ.
- **Sandboxed by default** — generated and imported apps both mount in an opaque-origin iframe with `postMessage` RPC; Shadow DOM remains available only as an explicit trusted-local mode.
- **Private browser tab** — a real docked WebView with JavaScript, cookies and logins. Logins persist in `%LOCALAPPDATA%\asaasinator\browser-profile` until **Advanced → Clear saved logins**; tab choice and address text are the only other persisted browser UI values. A consent-based **session bridge** lets authenticated C# fetches reuse a header you paste in.
- **App URIs** — `asaasinator://appname.faketld`, resolved through Photino's custom-scheme handler and a local SQLite registry. Shipping requires a publisher key: with `ASA_PUBLISHER_SECRET` set, signed `asa_…` keys are validated locally; otherwise publishing stays disabled with an explicit message.
- **Storefront** — browse known data sources, templates, prebuilt apps and models from the PHP backend. Stripe/PayPal adapters are placeholders until their env keys are set; with keys they create real Checkout Sessions/Orders. Webhook verification and server-side name reservation remain open.
- **Storage** — SQLite (apps, settings, fetch history) + DuckDB (analytics). API keys and tokens go to the OS credential vault, never plain files.
- **Plugins** — collectible `AssemblyLoadContext` loading of `ILLMProvider` DLLs. An explicit `plugins/allowed.json` is **required**; without one no DLL is loaded.
- **Resilience** — retry with exponential backoff/jitter and `Retry-After` support on all provider and data calls.

## Quick start

```powershell
cd D:\Projects\_AI\aSaaSinator
dotnet build
dotnet run
```

See [docs/HOW_TO_RUN.md](docs/HOW_TO_RUN.md) for prerequisites, configuration, and the full workflow.

## Try an example

Ready-made apps live in [`examples/`](examples/). Import one and you have a working app in under a minute:

1. Press `Ctrl Shift D` for Developer mode.
2. Under **Save as app URI**, press **Import .asaapp** and pick a file from `examples/`, for example `iss-tracker.asaapp` (live space station map) or `focus-timer.asaapp` (no network).
3. Confirm the install preview. The app appears on your Hit List.

Want to write your own? [`examples/starter/`](examples/starter/) has a hello-world app and a template to copy and edit.

## Documentation

| Document | Contents |
| --- | --- |
| [TEST_REPORT.md](docs/TEST_REPORT.md) | Full test evidence: unit/QA, QEMU + VirtualBox E2E, check-by-check kiosk results, failures and fixes |
| [llm-benchmark.html](docs/llm-benchmark.html) | Ollama vs BYOK timing/CPU/RAM report; generate with `scripts/benchmark-llm.ps1` |
| [OS_BUILD.md](OS_BUILD.md) | Build the bootable AI/OS ISO (Alpine + Debian), branding, QEMU boot, why containers are needed |
| [HOW_TO_RUN.md](docs/HOW_TO_RUN.md) | Install, run, configure, use each tab, troubleshooting |
| [FULL_DOCS.md](docs/FULL_DOCS.md) | Architecture, services, IPC protocol, schemas, security model |
| [BACKEND_CONTRACT.md](docs/BACKEND_CONTRACT.md) | Endpoints the PHP backend must expose (this repo does not edit the backend) |
| [ROADMAP.md](docs/ROADMAP.md) | What is done, what is next, and in what order |
| [FUTURE_CONSIDERATIONS.md](docs/FUTURE_CONSIDERATIONS.md) | Open decisions, risks and longer-term ideas |
| [LIVE_DEMO.md](docs/LIVE_DEMO.md) | Live Yahoo/Google News/Steam/YouTube demo sources, verified endpoints and example packages |
| [OLLAMA.md](docs/OLLAMA.md) | Optional local Ollama generation, model detection and storage prerequisites |
| [I18N.md](docs/I18N.md) | Languages (English, Hebrew/RTL), switcher and how to add more |
| [tutorial/tutorial.html](docs/tutorial/tutorial.html) | Narrated, animated walkthrough: first app + one login path |
| [tutorial/hello-world/hello-world.mp4](docs/tutorial/hello-world/hello-world.mp4) | 51-second narrated MP4: build a Hello World app, save it as an app URI |
| [VIDEO_SCRIPT.md](docs/VIDEO_SCRIPT.md) | Voiceover script / storyboard for a recorded MP4 |

## Tests & QA

```bash
dotnet test AppHost.Tests/AppHost.Tests.csproj
powershell -File qa.ps1
```

`qa.ps1` runs the full product flow (build, 111 xUnit tests including an end-to-end generate → save → resolve → fetch → storefront → payments pass, catalog checks, script checks, GUI smoke) and writes a styled HTML report to `docs/qa-report.html`. The checked-in report records **IPC hostReady observed** as a WARN because the WebView bridge message was not captured in that GUI session.

See also `docs/qa-first-app-report.html` — a fresh-user walkthrough of generating, saving and reopening a first app, including the one-click "Try a test app (no key)" path.

## Repository layout

```
AppHost.csproj              project + NuGet dependencies
Program.cs                  Photino host + IPC router
Models/                     AppManifest, catalog/app/payment models
Services/                   LLM, data, storage, browser, registry, payments, plugins
config/llm-catalog.json     10 free + 5 paid model definitions
wwwroot/index.html          shell UI (tabs, store, browser, mount engine)
AppHost.Tests/              xUnit tests
docs/                       full documentation
```

> **Scope boundary:** all changes for this project live under `D:\Projects\_AI\aSaaSinator`. The Shinena/VerbaMaster PHP backend is not modified here; `docs/BACKEND_CONTRACT.md` is the hand-off specification for whoever owns it.

## Branding

The user-facing product name is **aSaaSinator** everywhere: branding, marketing, window title and user-facing messages. Code-level names are lowercase `asaasinator`: the C# namespace, the `asaasinator://` URI scheme, environment variables remain uppercase (`ASAASINATOR_*`), installed binary and data directories. The real GitHub repository path keeps its original casing (`sniffis-commits/aSaasinator`) because that is the actual URL. The OS identity is the **AI/OS** lockup; running text uses **AIOS**. The canonical values live in `android/shared/branding.json` and are copied into desktop builds as an asset. `PoC_Level2/` remains an explicit TinyCore experiment, so "PoC Level 2" is intentionally kept in that track's boot menu and docs.

**Repo-link gating:** `config/site.json` has `SHOW_REPO_LINK=false` in this checkout. In that mode `config/repo.json` is excluded from published output, the Repository link and Report issue button are removed from the shell DOM, and OS/PoC images strip `HOME_URL` from `os-release`. Set `SHOW_REPO_LINK=true` and rebuild to show them. The update checker still uses its configured repo id (`sniffis-commits/aSaasinator` by default) regardless of this flag.

## License

aSaaSinator is licensed under the **GNU Affero General Public License v3.0 or later (AGPL-3.0-or-later)**. The full license text is in [`LICENSE`](LICENSE).


