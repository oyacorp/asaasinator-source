# aSaaSinator AI/OS - Full documentation

## 1. Architecture

```
Photino native window (shell: wwwroot/index.html)
        │  window.external.sendMessage / receiveMessage (JSON strings)
        ▼
Program.cs — IPC router (async, never blocks native callback thread)
        │
        ├── LlmService ── LlmCatalog (15 models) ── adapters
        │                    ├── OpenAiCompatibleProvider  (openai-chat)
        │                    ├── CatalogAnthropicProvider  (anthropic-messages)
        │                    └── GeminiProvider            (gemini-generate)
        ├── DataService ── HttpClient + HtmlAgilityPack + Regex
        │                    └── SessionBridge (opt-in auth headers)
        ├── SqliteStorage ── apps / settings / fetch events
        ├── DuckDbAnalytics ── historical aggregations
        ├── AppRegistry ── asaasinator:// scheme + local registry
        ├── BackendClient ── PHP backend (optional, degrades offline)
        ├── PaymentService ── Stripe / PayPal placeholders
        ├── PluginLoader ── collectible AssemblyLoadContext
        └── BrowserService ── child PhotinoWindow (ephemeral WebView)
```

The shell is a single HTML file. Generated apps never reload it; they are mounted into either a shadow root or an iframe.

The top **navbar** is a unified launcher: `http(s)://…` switches to the ephemeral browser tab and navigates; any other input is normalized as an app name (`asaasinator://name.faketld` is accepted) and sent through `appOpen` to the local registry. Saved app names populate a `<datalist>` for autocomplete.

**Themes:** six CSS-variable themes ship in `wwwroot/index.html` — `browser` (default, Chrome/Edge-inspired light chrome with a pill-shaped omnibox), `light`, `midnight`, `aurora`, `nord` and `cyberpunk`. The default is deliberately browser-like rather than dark. Theme choice is persisted in SQLite, and a manifest can request a theme on generation.

## 2. LLM catalog

`config/llm-catalog.json` defines each model:

```json
{
  "id": "groq-llama-33",
  "label": "Groq · Llama 3.3 70B",
  "provider": "groq",
  "tier": "free",
  "protocol": "openai-chat",
  "baseUrl": "https://api.groq.com/openai/v1",
  "model": "llama-3.3-70b-versatile",
  "keyRequired": true,
  "contextK": 128,
  "supportsResponseFormat": true,
  "supportsStreaming": true,
  "note": "Very fast inference; free rate limits apply."
}
```

Adding a model is a JSON edit. Adding a provider family is one adapter class in `Services/GenericProviders.cs`. The original `OpenAiProvider` and `AnthropicProvider` remain as reference implementations behind the legacy `GenerateAsync(provider, …)` path.

**Free tier means an API key is still required.** Some entries have caveats: Cloudflare needs an account id substituted in `baseUrl`; OpenRouter free slots rotate; GitHub Models needs a PAT with `models:read`.

Three `tier: "extra"` entries (OpenCode local, an additional OpenRouter free slot, NVIDIA NIM) and one `tier: "test"` entry (`test-random`) are also in the catalog. They appear in the dropdown via the `all` field but are excluded from the curated free/paid counts. `local-random` maps to `RandomLlmProvider`, which calls `SeedCatalog.RandomManifest` — a no-key, no-network generator that makes the full pipeline testable offline.

`SeedCatalog` also supplies the default storefront (data sources, templates, prebuilt apps). `BackendClient.GetStorefrontAsync` starts from these seeds and appends backend results, so the catalog is never empty.

### System prompt

`LlmService.SystemPrompt` is sent as the system message to every provider. It requires a single raw JSON object matching `AppManifest`, scopes CSS under `#app-root`, defines the `ctx` contract (`container`, `appId`, `theme`, `fetchData()`, `log()`, `escape()`, `storage`), tells the generating model that apps receive the theme's CSS variables and may use or override them, and forbids network calls from generated JS. The same text lives in `shared/prompts/system-prompt.txt` for Android. `ManifestParser` strips markdown fences, extracts the JSON object, normalizes ids/themes/data-source types, and wraps HTML in `#app-root` if necessary.

### Streaming and retries

`GenerateByModelAsync` accepts an `onDelta` callback and an `onPhase` callback. The host emits `llmProgress` IPC events tied to the build's requestId with real phases — `sending`, `waiting` (no output yet), `receiving` (first chunk arrived), `validating` (manifest validation running) — plus `elapsedMs`; raw deltas ride along only when the streaming preference is on. OpenAI-compatible providers request `stream: true`, read SSE chunks, and append `choices[0].delta.content`. The local Ollama adapter streams NDJSON (`stream: true`, forwarding only `response` text — reasoning/thinking fields are never forwarded) and applies a bounded budget for loopback endpoints (`GenerationBudget`): an explicit “Generation timeout” setting wins, otherwise it is hardware-aware (CPU count/RAM baseline, raised by measured build durations on this machine). Sampling follows the same pattern (`GenerationSampling`): “Model sampling” is Auto by default (weak hardware gets temperature 0.4 / repeat_penalty 1.3, stronger tiers omit the fields), with manual presets overriding it. Expiry raises `LlmTimeoutException`, reported as `errorKind:"timeout"` and kept distinct from cancellation (`generateCancel` aborts the provider call for that build request), an invalid generated app (`errorKind:"invalid"`), and provider errors (`errorKind:"provider"`). Cloud providers keep their existing HttpClient timeouts. Non-streaming providers return a complete response.

`RetryHelper` retries transient HTTP failures (5xx, 429, timeouts) with exponential backoff + jitter and honors `Retry-After`. Authentication errors (401/400) are not retried.

## 3. Data pipeline

`DataService.FetchAsync(DataSourceSpec)` supports:

| Type | Behavior |
| --- | --- |
| `JSON_API` | GET → parse with `System.Text.Json` → return a cloned `JsonElement` |
| `HTML_DOM` | GET → HtmlAgilityPack → CSS-selector→XPath → array of `{tag,id,classes,text,html,attributes}` |
| `HTML_REGEX` | GET → .NET regex with named groups → `{pattern,count,matches:[{index,value,groups}]}` |
| `NONE` | Returns `{message}`; no network call |

Safety limits: 8 MB response cap, 300 DOM nodes, 300 regex matches, 3-second regex timeout, http/https only. All calls use prepared `HttpClient` requests and retry transient failures. A `SessionGrant` from the browser tab adds the chosen header to requests for that domain and its subdomains.

### CSS selector → XPath

HtmlAgilityPack has no CSS engine and the `HtmlAgilityPack.CssSelectors` package only ships a .NET Framework 4.5 assembly, so `CssSelectorTranslator` maps common CSS to XPath 1.0:

- `#id` → `[@id='id']`
- `.class` → `contains(concat(' ', normalize-space(@class), ' '), ' class ')`
- `[attr]`, `[attr=value]`, `^=`, `$=`, `*=`, `!=`
- descendant ` ` → `//`, child `>` → `/`, `+` → `following-sibling::*[1]/self::`, `~` → `following-sibling::`
- comma-separated selector lists
- `:first-child`, `:last-child`, `:nth-child(n|odd|even)`, `:first-of-type`, `:last-of-type`, `:nth-of-type(n)`, `:contains()`, `:not()`, `:is()`, `:where()`, `:matches()`, `:empty`, `:link`, `:checked`, `:disabled`

Anything beginning with `//` or `./` passes through as raw XPath. Gaps include `:has()`, `::before`/`::after`, attribute flags (`i`, `s`) and case-insensitive matching. The generated `xpath` is returned in every DOM fetch result so failures are diagnosable.

## 4. Mounting generated apps

### Shadow DOM mode

1. Create host div; attach open shadow root.
2. Inject base CSS + scoped manifest CSS as `<style>`.
3. Sanitize manifest HTML with a `<template>`: remove `<script>`, `<base>`, `<meta>`, stylesheets, `on*` attributes and `javascript:` URLs.
4. Execute `ui.js` via `new Function('ctx', …)`; collect the optional hooks `mount`, `renderData`, `onError`, `onHostMessage`.
5. Fetch data through C# and call `renderData(data, ctx)`.

### Sandboxed iframe mode

The app becomes a standalone `srcdoc` document inside `<iframe sandbox="allow-scripts">`. No `allow-same-origin`, so it has an opaque origin and cannot touch the shell DOM, cookies, localStorage or `window.external`. An injected bridge exposes the same `ctx` contract; `fetchData()` and `ctx.post()` become `postMessage` RPC calls that the parent routes through the normal IPC path. `render` and `renderError` messages call the app's hooks.

**`ctx.container` in both modes.** In iframe mode `ctx.container` is the `#app-root` element itself. In Shadow DOM mode it is the shadow root that contains `#app-root`. Both of these work in either mode: `ctx.container.querySelector('.items')` (anything inside the app) and `ctx.container.querySelector('#app-root')`. The iframe bridge makes that second call return the root itself, so code written for Shadow DOM mode keeps working. Pre-2026-11-28 packages that used the bare form crashed in iframe mode; the shell now covers it.

**Theme variables.** The shell injects the active theme's CSS variables into the iframe's `:root`: `--bg`, `--bg-grad`, `--panel`, `--panel-2`, `--border`, `--text`, `--muted`, `--accent`, `--accent-soft`, `--accent-2`, `--ok`, `--warn`, `--err`, `--radius`, `--shadow`, `--font`, `--mono`. They update when the user switches theme. The shell does not style the app with them: an app can use `var(--text)` and friends, or ignore them and set its own colors. Which one is the generating model's choice, and the system prompt says so. In Shadow DOM mode the variables are inherited from the shell.

**App theme scoping.** A manifest's `theme` no longer restyles the whole desktop by default. With `appControlsTheme` off (the OS/Android-shell default) the theme is applied only to that instance: as CSS variables on the Shadow DOM host, or as a `theme` bridge message into the standalone iframe document. With it on (the software default) the original document-wide behavior is restored. Apps cannot change this setting through the bridge.

**Storage.** `localStorage` is not available in the iframe (opaque origin). Use `ctx.storage.get(key)`, `ctx.storage.set(key, value)` and `ctx.storage.remove(key)`. All return Promises and values are strings (`JSON.stringify` objects). They go through the bridge messages `storageGet`, `storageSet`, `storageRemove`, keyed by `appId`, and persist in the `asa_app_kv` SQLite table. Limits: key 128 chars, value 256 KB, 500 keys per app. Two apps with the same `appId` share keys.

**Shadow DOM is not a security boundary** — generated JS shares the shell realm. Use iframe mode for anything downloaded from a server or another user.

## 4b. OS windowing (taskbar, switcher, floating windows)

`window.appInstances` replaces the old single-mount model. `open(manifest, opts)` creates a dedicated container for each app (iframe or Shadow DOM, same as before), so up to **12** instances stay alive in the background; `focus(id)` only changes visibility, never remounts. `list()` returns MRU-ordered metadata and `activeId()` reports the focused app. Document events `asaAppInstancesChanged` and `asaAppInstanceFocus` are the integration points for the rest of the shell. Opening a 13th instance asks to evict the least-recently-used one. Messages from background iframes are routed back to the instance that sent them, so a timer in a hidden app keeps running.

The **taskbar** shows one button per live instance (Home on the left, clock on the right, per-app close). In phone/OS mode it is always visible when at least one app is open. In the dev workbench it is hidden unless **Settings → Shell experiments** is on; enabling it shows a persistent `EXPERIMENTAL` badge. The same gate controls the app switcher and floating windows in dev mode.

**Multitasking presentation** comes from the `windowMode` setting: `tabs` (default) renders the focused app full-screen; `floating` gives each instance an in-page draggable/resizable frame with minimize, maximize and close. Positions persist as `winpos:<instanceId>` settings. Everything is HTML/CSS/JS inside `wwwroot/index.html` — no native windows, so the kiosk image (which has no window manager) behaves the same. Build and brand that image with the exact commands in [OS_BUILD.md](../OS_BUILD.md).

**Switcher:** Ctrl+Tab / Ctrl+Shift+Tab cycle the MRU list; Alt+Tab / Alt+Shift+Tab do the same where the OS lets the key reach the page (Windows keeps Alt+Tab for itself, so Ctrl+Tab is the portable shortcut). Releasing Ctrl/Alt commits focus. Hovering a taskbar button or switcher tile is designed to show a **live** preview of the actual running app (the existing container temporarily scaled — never cloned, reparented, remounted or re-executed), as a ~260px thumbnail anchored just above the hovered chip/tile by default, with Settings → “Hover preview” restoring the classic large center overlay (`peekStyle`). **Currently disabled** (`PEEK_AVAILABLE=false`): in the current WebKit stack the transformed live container does not paint (verified in the test VM — frames render, content stays blank), and there is no DOM rasterization API in the bridge, so shipping peeks would mean blank previews; see DECISIONS.md for the re-enable condition. The cleanup contract (ends on mouseleave, focus changes, switcher commit and close; restore never re-hides the most recently focused instance) is implemented and live-verified for when capture works.

**Lifecycle rules:** focusing an instance also places its container on the current surface (`placeInstance` in `activateInstance`), so a taskbar click can never focus a container parked in a hidden mount. In tabs mode `activeId()` is the most recently focused *visible* instance. A failed mount removes its instance (no zombie chip over a blank container). The stage’s “Hit List” back button always goes to the Hit List (the configured home-screen app still opens at startup via `bootHome`); in the OS flavor (`flavor:"shell"`, body class `flavor-shell`) the redundant stage/fab Hit List buttons are hidden and the taskbar Home button is the single home action — in floating mode it minimizes all windows to reveal the Hit List.

### Saved workspaces (.asaworkspace)

The **Workspaces** pill opens an in-page launcher (no native file dialog) listing named workspace files. A workspace is validated JSON (`format:"asaasinator-workspace"`, `version:1`) holding app URIs, web tabs, `windowMode`, `homeScreen`, theme, per-window positions and an autosave flag. Opening one reopens every app through `appInstances.open`, navigates web entries through `browserNavigate`, and restores the shell settings. **Save current** includes running instances plus all saved apps; **Autosave** writes the current workspace after changes when enabled. Desktop stores workspaces in the settings store, Android in dedicated prefs; both expose the same IPC messages in `shared/BRIDGE_API.md`.

## 5. Ephemeral browser

`BrowserService` creates a child `PhotinoWindow(parent: mainWindow)` with a warning title, a private persistent `--user-data-dir` under `%LOCALAPPDATA%\asaasinator\browser-profile`, and in-memory back/forward history. The shell tab supplies an address bar and a placeholder rectangle; `browserShow` positions the child window over that rectangle, `browserHide` minimizes it. The tab uses a calm light-blue rounded shape and plain-language banner.

The normal browser pane shows only the address bar and two quick actions. Session configuration and Reader mode are hidden behind **⚙ Advanced options**. Logins are deliberately remembered between launches (the app's job); the Advanced menu can delete the profile via `browserClearSession`.

Session header values are stored in the OS credential vault by `SessionBridge`, with the domain list in SQLite. Two non-sensitive UI values also persist: `activeTab` and `browserLastUrl`. No page content is stored.

The **session bridge** exists because Photino does not expose WebView cookie jars to C#. It is opt-in and domain-scoped; header values persist in the OS credential vault and the domain list in SQLite.

The **Reader mode** is the second browser implementation: `DataService.FetchBrowserPageAsync` downloads the page, removes `<script>` elements, injects a `<base href>` and returns HTML for an in-shell `<iframe sandbox="">`. It is deterministic and works on every site but has no JavaScript, cookies or logins. The UI switches between the docked WebView and the reader with the **Reader mode** and **Go** buttons.

## 6. App registry and URIs

`Publishing.NormalizeName` lowercases, strips `.faketld`, and validates `[a-z0-9-]{2,48}`. `asaasinator://name.faketld` is registered with Photino via `RegisterCustomSchemeHandler`; the handler returns an informational page (not app code). The shell resolves URIs through the `appOpen` IPC message and mounts the manifest in the Workbench. Launching the exe with a URI opens that app at startup.

With `ASA_PUBLISHER_SECRET` set, `Publishing.ValidatePublisherKey` validates signed `asa_…` keys locally; otherwise publishing stays disabled with an explicit message.

## 6b. Import / export packages

`AppPackageService` writes a plain JSON `.asaapp` package:

```json
{ "format": "asaasinator-app", "version": 1, "exportedAt": "…",
  "name": "weather-now", "tier": "free", "manifest": { …AppManifest… } }
```

`Export` refuses invalid manifests; `Import` validates format, version, name and the full manifest before saving through `AppRegistry`. The UI downloads exports via a Blob and reads imports with `FileReader`. The Import button lives in the sidebar of Developer mode (`Ctrl Shift D`); the Hit List home has no import control. Imported packages always mount in the sandboxed iframe. Five prebuilt packages live in `examples/`.

## 7. Payments and entitlements

`IPaymentProvider` has `CreateCheckoutAsync`, `VerifyWebhookAsync` and `GetEntitlementAsync`. `StripePaymentProvider` and `PayPalPaymentProvider` are placeholders until their env keys are set; with keys they create real Checkout Sessions/Orders. Webhook signature verification remains open. `BackendClient.CheckoutAsync` calls the backend's placeholder endpoint so the UI flow is exercisable. Free/paid tier is metadata on catalog items only.

## 8. Storage

- **SQLite** (`IStorageEngine`): `asa_apps`, `asa_settings`, `asa_fetch_events`. Used for transactional state and durable preferences.
- **App key/value storage** (`AppKvStore`, same SQLite file): `asa_app_kv (app_id, key, value, updated_at)`. Backs `ctx.storage` for generated apps.
- **DuckDB** (`DuckDbAnalytics`): `fetch_events` table with `TopSources`, `TopHosts`, `ModelUsage` aggregations. Best-effort; failures disable analytics only.
- **CredentialStore**: OS credential vault for secrets; in-memory fallback.

## 9. Plugins

Drop a DLL into `<app dir>/plugins/`. `PluginLoader` uses a collectible `AssemblyLoadContext` to find `ILLMProvider` implementations. `plugins/allowed.json` is required: no allow-list means no DLL is loaded. Constructors taking `HttpClient` are preferred, then parameterless. Registered instances appear as `plugin:<TypeName>` model ids.

## 10. IPC reference

All messages are JSON strings with `type` and `requestId`. JS → C# uses `window.external.sendMessage`; C# → JS invokes `window.external.receiveMessage`.

| JS → C# type | Payload | C# → JS reply |
| --- | --- | --- |
| `ready` | client, version | `hostReady`, `models`, `appList` |
| `generate` | prompt, apiKey, modelId, streaming | `llmProgress`*, `generateResult` |
| `generateCancel` | requestId (omit for the most recent active build) | – (job answers `generateResult` cancelled) |
| `generateAttach` | jobId | `generateJobState` (job snapshot; reattach by id) |
| `generateJobs` | – | `generateJobList` (active + recent jobs) |
| `fetch` | dataSource, modelId, appId | `fetchResult` |
| `models` | – | `models` |
| `storefront` | – | `storefront` |
| `backendLogin` | email, password | `backendLoginResult` |
| `appSave` | manifest, name, tier | `appSaved` |
| `appList` | – | `appList` |
| `appOpen` | uri | `appResolved` |
| `appDelete` | name | `appDeleted`, `appList` |
| `appPublish` | name, publisherKey | `publishResult` |
| `appExport` | manifest, name, tier | `appExportResult` (json, fileName) |
| `appImport` | json | `appImported` |
| `payments` / `checkout` | appId, provider, priceCents | `payments` / `checkoutResult` |
| `entitlements` | – | `entitlements` |
| `settingsGet` / `settingsSet` | key, value | `settings` |
| `browserShow` / `browserHide` | x, y, width, height | `browserState` |
| `browserNavigate` / `Back` / `Forward` / `Reload` | url | `browserState` |
| `browserClose` | – | – |
| `browserSession` / `browserSessionClear` | domain, headerName, headerValue | `browserSession` |
| `plugins` / `analytics` | – | `plugins` / `analytics` |
| `storageGet` / `storageSet` / `storageRemove` | appId, key, value (set only) | `storageResult` |
| `setTheme` | theme | – |
| `ping` | – | `pong` |
| `oauthProviders` / `oauthConnections` | – | `oauthProviders` / `oauthConnections` (no tokens) |
| `oauthConnect` | providerCode, displayName | `oauthConnectResult` (opens system browser) |
| `oauthDisconnect` / `oauthCallback` | connectionId / code+state | `oauthDisconnectResult` / `oauthCallbackResult` |
| `fintechProviders` / `fintechConnections` | – | `fintechProviders` / `fintechConnections` (consent status, no tokens) |
| `fintechConnect` | providerCode, displayName | `fintechConnectResult` |
| `fintechSync` | connectionId, from?, to? | `fintechSyncResult` |
| `fintechTransactions` | connectionId?, limit? | `fintechTransactions` |
| `fintechRevoke` | connectionId | `fintechRevokeResult` |
| `protectedApprovalDecision` | approvalId, approved | – (shell UI only; answers a host approval prompt) |
| `protectedRevoke` | grantId | `protectedResult` {success} |
| `protectedSourceAdd` / `protectedSourceRemove` | host | `protectedResult` {success} |

`llmProgress` is emitted repeatedly during streaming generation. It carries the build job's `requestId`, `phase` (`sending`/`waiting`/`receiving`/`validating`), `elapsedMs`, the job's `timeoutMs` and remaining budget (`remainingMs`), and — only when the streaming preference is on — raw `delta` text. The shell renders one status line per view (phone stage and workbench) from these real events plus a local clock/quiet ticker, counting the remaining time budget down; output and diagnostics sit behind a collapsed “Show build output” toggle and render as text. Progress events never resolve the pending `generate` request. `generateResult` reports `errorKind` (`timeout`/`cancelled`/`invalid`/`provider`/`queue_full`/`error`) so a bounded local timeout is distinct from a stall (quiet duration in the status line), a cancellation, or an invalid app.

Builds are host-owned jobs (`Services/BuildJobService.cs`): `generate` enqueues onto a bounded worker queue (8 waiting + 1 running, async I/O, no locks held across model calls) and returns immediately, so navigation, other apps and settings stay responsive behind a slow model. A job stages its manifest privately and publishes only after validation; failed/cancelled jobs publish nothing. Leaving the build view mid-build prompts “Continue in background” / “Cancel build” (closing the prompt stays put); a backgrounded job keeps its one-line status on a shell chip, finishes independently, and reopens via `generateAttach` on the same job/output — never a duplicate build. Host quit cancels active and queued jobs cleanly with no partial registry entries.

Protected data sources: the host registry (`Services/Protected`) classifies
capabilities from trusted metadata only (provider kind/scopes, fetch host,
operation effect). Known public read-only hosts stay ordinary; credentialed
connectors, writes/disclosure, destructive ops and unknown sources are
protected by default, plus any hosts the user marks protected in Mine.
Protected calls need a per-(app, source, operation, scopes) grant approved
in the host prompt (`protectedApprovalRequest` → shell modal →
`protectedApprovalDecision`); identity is host-derived (`callerAppId`
injected by the shell), cached reads are gated too, and revoking a grant in
Mine takes effect immediately without disconnecting the source for other
apps. See `shared/BRIDGE_API.md` (“Protected data sources”).

## 11. Manifest schema

```json
{
  "appId": "unique-slug-id",
  "appName": "Display Name",
  "theme": "browser | light | midnight | aurora | nord | cyberpunk",
  "dataSource": {
    "type": "JSON_API | HTML_DOM | HTML_REGEX | NONE",
    "url": "https://example.com/data",
    "selectorOrRegex": "#target-table tr | regexp-pattern"
  },
  "ui": {
    "html": "<div id='app-root'>…</div>",
    "css": "#app-root { … }",
    "js": "function renderData(data, ctx) { … }"
  }
}
```

Generated JS may define `mount(ctx)`, `renderData(data, ctx)`, `onError(error, ctx)` and `onHostMessage(msg, ctx)`. `ctx.fetchData()` re-fetches through C#. `ctx.storage` persists string values per app (section 4). Apps receive the theme's CSS variables and may use or override them.

## 12. Security summary

| Risk | Mitigation |
| --- | --- |
| CORS | All network I/O in C# |
| CSS escape from generated app | Shadow root or iframe; `:root/body/html` rewritten to `:host` |
| Script injection | HTML sanitized; JS via `new Function`, never global `eval` |
| Malicious remote app | Sandboxed iframe with opaque origin |
| Secret leakage | OS credential vault; never in SQLite or logs |
| Untrusted plugins | required `allowed.json` allow-list |
| Browser session persistence | Private profile at `%LOCALAPPDATA%\asaasinator\browser-profile` until cleared; tab choice + address-bar text also remembered |
| SSRF | http/https only, size limits, timeouts |
| Protected data sources | Maintainer-reviewed registry classification (unknown/private/write/disclosure protected by default); host approval prompt; per-app/connection/operation grants incl. cached reads; immediate per-grant revocation in Mine |

## First-party system apps (AI/OS)

The Debian AI/OS image ships first-party apps in our own `.asaapp` format under `/usr/share/aios/apps/` (general) and `/usr/share/aios/system-apps/` (system). They are installed on first boot and never overwrite user apps.

The package wrapper adds two fields **outside** `AppManifest`: `privilege` (`0` sandboxed, `1` workspace, `2` system) and `system: true`. The strict manifest schema is unchanged. A ninja badge marks built-in apps in the Hit List, and the host refuses to delete `system` apps unless the process is elevated.

OS access goes only through the existing `sysCall` bridge; `SystemAppService` enforces the declared privilege and confines file paths to the app data directory. No native GUI toolkits are used.

| App | Privilege | Bridge operations |
| --- | --- | --- |
| Files | 1 | fileList/Read/Write/Move/Delete |
| Terminal | 2 | termExec |
| Task manager | 2 | procList/procKill |
| Browser | 1 | browserOpen (dedupes to the shell's built-in tab) |
| Image viewer / Media player / PDF viewer | 1 | imageOpen / mediaPlay·Stop / pdfOpen |
| System settings | 2 | displaySet, languageSet (Hebrew/RTL) |
| Screenshot / Disk & backup | 2 | screenShot / diskInfo, backupCreate·Restore |
| App manager | 2 | appList, appInstall (shows privilege warning), appRemove |
| Lock screen | 2 | lockScreen (password-gated) |
| Archive / Clipboard / On-screen keyboard | 1 | archiveZip·Unzip / clipboardList / typeText |

Already shipped general apps (not rebuilt): clock, notepad, calculator, converter.


## 99. Branding

Product name: **aSaaSinator AI/OS** (short **aSaaSinator**). No upstream distro branding; see `REBRANDING_PLAN.md`. One-command GitLab push: `push-all.sh` (`docs/PUSH_ALL.md`).
