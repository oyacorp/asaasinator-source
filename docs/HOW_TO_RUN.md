# How to run aSaaSinator AI/OS

## 1. Prerequisites

- **.NET 8 SDK** (build works with newer SDKs targeting `net8.0`). Verify: `dotnet --version`.
- **WebView2** on Windows (Photino uses the OS WebView). macOS uses WebKit, Linux uses WebKit2GTK 4.1.
- **Linux glibc:** Photino 4.0's native binary requires **glibc 2.38+** and **GLIBCXX_3.4.31+**. Use **Ubuntu 24.04+, Fedora 39+ or Debian 13+**. `install.sh` refuses older systems with a clear message before publishing.
- Optional: the **Shinena/VerbaMaster PHP backend** at `http://localhost:8080` for storefront and publishing. The shell works without it — the catalog falls back to the local `config/llm-catalog.json` and an empty storefront.

## 2. Build and launch

```powershell
cd D:\Projects\_AI\aSaaSinator
dotnet build
dotnet run
```

Or run the built executable directly:

```
D:\Projects\_AI\aSaaSinator\bin\Debug\net8.0\AppHost.exe
```

You can also launch with an app URI:

```
AppHost.exe asaasinator://my-cool-app.faketld
```

`wwwroot/**` and `config/**` are copied to the output folder by the project file.

## 3. First-run workflow

1. The shell opens on the **Hit List** (phone mode). The host sends `hostReady`; the model dropdown fills with 21 catalog entries. Press `Ctrl+Shift D` or the `</> DEV` pill for the Developer workbench.
2. Choose a **model**. Free-tier models still need an API key from that provider. The note under the dropdown shows provider, context size and caveats.
3. Paste the **API key**. It is stored in the OS credential vault (Windows Credential Manager / macOS Keychain / libsecret). On Linux/macOS without libsecret, an AES-GCM encrypted file under the data directory is used; memory-only is a last resort and shows a one-time Settings warning.
4. Write a prompt, e.g. *"A card grid of the newest Hacker News stories with a search box"*. Press **Generate** or `Ctrl+Enter`.
5. The model returns a manifest. It is validated, mounted, and the declared data source is fetched by C#. Data appears via the generated `renderData` hook.
6. Optionally type a name in **Save as app URI** and press **Save**. It becomes `asaasinator://name.faketld` and appears in the local app list.

## 3a. Language / שפה

The **EN / עברית** switch is in the top navbar next to the brand. Choose **עברית** to switch the whole shell to Hebrew with a right-to-left layout, including status messages. The choice is remembered between launches. See [I18N.md](I18N.md) to add more languages.

## 3b. Global navbar (launcher)

The top bar is the main launcher:

- Type an **http(s) address** and press **Enter** (or **Open**) → switches to the **🌐 Browser** tab and navigates there.
- Type a **saved app name** (or `asaasinator://name.faketld`) → resolves it from the local registry and mounts it in the **Workbench**. Saved names are offered as autocomplete suggestions.
- The hint on the right reminds you of the rule: `http(s) → WEB TAB · ANYTHING ELSE → SAVED APP`.

## 3c. Test a build with no API key

Select **🧪 Test / random builder** in the model dropdown, write any prompt and press **Generate**. It uses a local offline provider that picks a seeded prebuilt app, gives it a name derived from your prompt, and randomizes the theme. You can exercise the full generate → mount → C# fetch → render pipeline with no key or network.

## 3d. Seeded catalog

The **App Store / Catalog** tab is pre-seeded with:

- **Data sources**: CoinGecko, Hacker News, Open-Meteo, REST Countries, httpbin IP, Yahoo Finance, Google News, Steam upcoming games, LTT videos, Veritasium videos, silver/gold futures, USD/ILS, and multi-quote feeds
- **Templates**: Data table, Metric cards, Searchable list
- **Prebuilt apps**: Crypto Pulse, HN Reader, Weather Now, Country Explorer, paid **Crypto Pulse Pro**, live Stock Watch, Tech News, PC Game Releases, LTT Videos, Veritasium Videos, plus calculation apps: Silver/Gold שווה פרוטה, Gold/Silver ratio, BTC in silver grams and USD→ILS+VAT, and the Instinct AI apps CryptoPulse, QuakeWatch and WeatherLens (see [LIVE_DEMO.md](LIVE_DEMO.md))

If the PHP backend is online, its catalog entries are appended to these seeds.

Additional model entries: **OpenCode (local serve)** — point its base URL at your instance; **OpenRouter · Qwen3 235B (free)**; **NVIDIA NIM · Llama 3.3 70B**. They use the same manifest-generation pipeline, not plain chat.

## 3e. Import / export an app

Use **Export .asaapp** to download the currently mounted app as a portable JSON package (`asaasinator-app`, version 1). Use **Import .asaapp** to pick such a file; it is validated and added to your saved apps with an `asaasinator://` URI.

25 ready-to-import `.asaapp` files live in `examples/` (including `crypto-pulse`, `hn-reader`, `weather-now`, `country-explorer` and `crypto-pulse-pro`). Import one to see a fully built app, then modify the prompt and regenerate your own.

## 4. Developer-mode views

### Workbench
Prompt, model, key, save/publish, theme switcher, mount mode, streaming toggle, and the app workspace.

### HIT LIST tab
The home page showing every shipped and saved app as a box. All boxes share the same shell theme — only the logo, title, tier and data-source host differ. Use **Run app** to open a box as a full app, or **Source ↗** to inspect its data source in the browser tab.

- **Mount mode: Sandboxed iframe (default)** — all generated and imported apps run here. The app runs in an iframe with `sandbox="allow-scripts"` (opaque origin) and talks to the host via `postMessage`. It cannot reach the shell DOM, cookies or `window.external`.
- **Mount mode: Shadow DOM** — explicit opt-in for trusted local code only. CSS is isolated in a shadow root; JS still runs via `new Function('ctx', …)` in the shell realm and is **not** a security boundary.

### App Store / Catalog
Press **Reload catalog** (or open the tab) to fetch:

- LLM models (from the local catalog)
- Known data sources, templates and prebuilt apps (from the backend)
- Your locally saved apps

Free/paid badges are shown. Stripe/PayPal adapters are placeholders until their env keys are set; with keys they create real Checkout Sessions/Orders.

### 🌐 Browser
A real WebView view docked under the tab with back/forward/reload, an address bar and a **Go** button. JavaScript, cookies and logins work. The child window warning chrome says **WIPED ON EXIT**, but logins actually persist in the private profile until cleared — see below.

**Normal users only need the address bar.** Logins are remembered for you in a private aSaaSinator profile at `%LOCALAPPDATA%\asaasinator\browser-profile`, so you do not have to sign in again next launch. Clearing logins is an app job: open **⚙ Advanced options** and press **Clear saved logins**.

Advanced options are hidden by default. They contain:
- a session bridge for authenticated C# fetches (header values go to the OS credential vault)
- the read-only C# proxy Reader mode (fetches a page in C#, strips scripts, renders in an in-shell iframe — no logins/JS)
- the "clear saved logins" action

Two plain UI values are also persisted in SQLite: which tab you last used and the address-bar text. No page content is stored or exported. **Use the session bridge only for sites you own or are authorized to access.**

**Use current URL as data source** copies the address into the Workbench prompt.

## 5. Backend setup (optional)

Start the backend from `D:\Projects\_AI\Shinena` with `run_backend.bat`, then set **Backend URL** in the Workbench to `http://localhost:8080` and press **Connect**. The endpoints the backend must implement are listed in [BACKEND_CONTRACT.md](BACKEND_CONTRACT.md). This project deliberately does not modify that repository.

## 6. Configuration reference

Settings are persisted in SQLite (`%LOCALAPPDATA%\asaasinator\asa-store.sqlite`) except secrets:

| Key | Default | Meaning |
| --- | --- | --- |
| `theme` | `browser` | `browser`, `light`, `midnight`, `aurora`, `nord`, `cyberpunk` |
| `provider` | `openai` | Legacy provider hint |
| `model` | first catalog entry | Last selected model id |
| `backendUrl` | `http://localhost:8080` | PHP backend base URL |
| `mountMode` | `iframe` | `iframe` (sandboxed, default) or `shadow` (trusted local opt-in) |
| `streaming` | `true` | Stream model tokens to the UI |
| `defaultLaunch` | `shell` | First launch target: `shell` (Hit List) or `devbrowser` |
| `devFsAccess` | `false` | Experimental dev-mode filesystem access; opt-in in Settings, never on by default |

**Repo-link gating:** `config/site.json` has `SHOW_REPO_LINK=false` in this checkout. In that mode `config/repo.json` is excluded from published output, the Repository link and Report issue button are removed from the shell DOM, and OS/PoC images strip `HOME_URL` from `os-release`. Set `SHOW_REPO_LINK=true` and rebuild to show them. The update checker still uses its configured repo id regardless of this flag.

Secrets in OS credential store: `aSaaSinator:backend.jwt`, and API keys when you add vault storage in the UI.

## 7. Files created at runtime

| Path | Purpose |
| --- | --- |
| `%LOCALAPPDATA%\asaasinator\asa-store.sqlite` | Apps, settings, fetch history |
| `%LOCALAPPDATA%\asaasinator\asa-analytics.duckdb` | DuckDB analytics |
| `%LOCALAPPDATA%\asaasinator\browser-profile` | Persistent private browser profile (cleared by Advanced → Clear saved logins) |
| `<app dir>\plugins\` | Optional provider DLLs + **required** `allowed.json` (no allow-list means no plugins load) |

## 8. Install & run scripts

| Script | Platform | What it does |
| --- | --- | --- |
| `run.bat` | Windows | Builds and launches from source; forwards any args (e.g. an app URI) |
| `install.bat` | Windows | Publishes Release to `%LOCALAPPDATA%\asaasinator\app`, registers `asaasinator://`, creates a Start Menu shortcut, checks WebView2 |
| `run.sh` | Linux/macOS | Builds and launches from source |
| `install.sh` | Linux | Publishes, creates `~/.local/bin/aSaaSinator`, a `.desktop` entry and protocol handler; checks WebKit2GTK packages (`--yes` attempts auto-install) |
| `build-single.bat` | Windows | Self-contained single-file publish to `dist\asaasinator.exe` |
| `build-single.sh` | Linux/macOS | Self-contained single-file publish to `dist/asaasinator` |
| `ship.bat` | Windows | Publish + `ship.json` + `dist/asaasinator-<version>-<rid>-<launch>.zip` |
| `ship.sh` | Linux/macOS | Publish + `ship.json` + `dist/asaasinator-<version>-<rid>-<launch>.zip` |
| `qa.ps1` | Windows | Full QA pass; writes `docs/qa-report.html` |

The single-file scripts embed the shell HTML and model catalog as managed resources, so `dist/` contains only the executable — no `wwwroot/` or `config/` folders are needed next to it. On first run the OS WebView (WebView2 / WebKit) must still be present.

Windows `.bat` scripts try PATH → `%USERPROFILE%\.dotnet\tools\dotnet.exe` → `%ProgramFiles%\dotnet\dotnet.exe`. Bash scripts require `dotnet` on PATH.

For the bootable OS/kiosk image (Alpine or Debian), see **[OS_BUILD.md](../OS_BUILD.md)** for exact build, branding and QEMU commands, and for why Docker/Podman are needed.

### Shipping a software release

`./ship.sh --launch=shell` (or `ship.bat --launch=shell`) publishes the single-file binary, writes `dist/ship.json` with `{"defaultLaunch":"shell","appControlsTheme":"on"}` and zips the binary plus that file as `dist/asaasinator-<version>-<rid>-<launch>.zip`. Use `--launch=devbrowser` to open the full workbench on first run instead. An optional RID argument selects the target runtime.

At startup the host resolves the first mode in this order: `--launch=...` flag → `ASAASINATOR_LAUNCH` env var → your **Settings → Start in** choice → `ship.json` → `shell`. Anything you saved with Ctrl+Shift+D wins afterwards, so shipping defaults never override a mode you already picked. Deleting `ship.json` makes an unconfigured package fall back to the Hit List. The same control is in Settings → **Start in** (Hit List / Developer browser) in both modes.

## 9. Troubleshooting

- **"No native host detected"** in the console — you opened `wwwroot/index.html` directly in a browser. It must be loaded by Photino.
- **Model returns prose instead of JSON** — the system prompt enforces raw JSON; the parser also strips markdown fences. If a model keeps failing, try a different one.
- **Selectors return zero rows** — HTML_DOM uses a CSS→XPath translator supporting a practical subset. Check the `xpath` field in the fetch result; raw XPath starting with `//` or `./` passes through.
- **Browser tab appears blank** — the child window is docked at the placeholder rectangle. If your OS puts native windows behind the parent, click the browser tab again to re-show it.
- **DuckDB disabled message** — the native library could not load for your platform; analytics is optional and the rest of the app still works.
- **dotnet not found** — install .NET 8+ or ensure `dotnet` is on PATH; Windows scripts also try the user-level shim and Program Files fallback.


## Floating assistant mode

Run the desktop app as a floating assistant instead of a full window:

```bash
./asaasinator --assistant            # compact, always-on-top window
./asaasinator --launch=assistant     # same, via the launch target
```

The normal desktop stays in place; aSaaSinator sits on top as a small assistant window with the Hit List, the Ctrl K omnibox and the app catalog. Use it for quick app generation while you work in other programs.

## Publishing everything

Run `./push-all.sh` (see `docs/PUSH_ALL.md`) to push main + clean source + dist + OS image to GitLab. `./push-all.sh --skip-iso` skips ISO rebuild.
