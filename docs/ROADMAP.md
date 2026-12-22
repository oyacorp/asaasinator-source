# Roadmap

## Shipped (this build)

| Area | Status |
| --- | --- |
| Photino host + bidirectional JSON IPC | ✅ |
| 10 free-tier + 5 paid models, 3 protocol adapters | ✅ |
| Extra OpenCode / OpenRouter / NVIDIA builder entries + offline random test builder | ✅ |
| Strict manifest system prompt, fence stripping, normalization, validation | ✅ |
| Streaming progress (`llmProgress`) for OpenAI-compatible providers | ✅ |
| Retry with backoff/jitter and `Retry-After` | ✅ |
| JSON / DOM / regex data pipeline with CSS→XPath translator | ✅ |
| SQLite app store + settings + fetch history + version history | ✅ |
| DuckDB analytics with top sources/hosts/models | ✅ |
| OS credential vault for secrets + signed publisher keys | ✅ |
| Shadow DOM mount + sandboxed iframe mount with `postMessage` RPC | ✅ |
| Imported/store apps forced into sandboxed iframe | ✅ |
| Six CSS-variable themes + custom accent picker | ✅ |
| Language switcher in main window: English + Hebrew with RTL layout | ✅ |
| Global navbar launcher (http(s) → web tab, name → saved app) | ✅ |
| Seeded storefront + offline random test builder + catalog search/health checks | ✅ |
| `.asaapp` import/export + five shipped example apps | ✅ |
| Simplified browser UI: hidden Advanced menu, remembered private logins, default-mode setting | ✅ |
| `asaasinator://name.faketld` custom scheme + local registry | ✅ |
| Stripe/PayPal environment-configured adapters | ✅ |
| Collectible-assembly plugin loading with SHA256 allow-list | ✅ |
| xUnit tests (23) + full-flow test + `qa.ps1` HTML report | ✅ |
| Windows/Linux/macOS run + install scripts, CI workflow | ✅ |
| Full documentation set (how-to-run, full docs, backend contract, support, legal/privacy, security audit, changelog) | ✅ |
| Generic OAuth2 host service (PKCE, loopback callback, CredentialStore secrets) + `oauth*` bridge | ✅ |
| Open Banking layer: XS2A/sandbox adapters, sync + normalization, `fintech*` bridge (sandbox default; live behind FISP/QWAC config) | ✅ |
| Protected data-source permissions: maintainer-reviewed capability registry, host approval prompt, per-app/connection/operation grants (incl. cached reads), Mine grants + immediate revocation, user-marked protected hosts | ✅ |
| App-generation progress: streamed Ollama output, real phase status line in shell + workbench (elapsed/quiet, no invented progress), collapsed build output, per-build cancellation propagated to the provider, bounded local timeout distinct from stall/cancel/invalid | ✅ |
| Nonblocking builds: host-owned build jobs on a bounded worker queue, staged publish after validation only, leave-view prompt (continue in background / cancel / stay), background status chip + reattach by job id, clean quit cancellation | ✅ |
| OS shell lifecycle: Hit List back always goes home, OS-flavor redundant Hit List buttons hidden (taskbar Home retained + minimize-all in floating), focus places the instance, peek cleanup on focus/commit/close, failed mounts leave no zombie instance | ✅ |
| Expense Tracker base package (roster + seed catalog) | ✅ |

## Added in this pass (verify-first hardening)

| Feature | Status |
| --- | --- |
| Ollama local adapter, model detection, guided setup with explicit on-request pull, offline fixture | ✅ |
| Opt-in refresh with disclosure, bounds, pause, backoff, last-updated/error/new-data states | ✅ |
| App-to-app named feeds with dual permission, field filtering and revocation | ✅ |
| Privacy dashboard, provider labels only, confirmed per-app wipe | ✅ |
| Guided 3-step creation wizard with local fixture path and pre-run host preview | ✅ |
| `.asaapp` v2 metadata, inert package preview and redacted exports | ✅ |
| Sandboxed iframe default for generated and imported code + boundary tests | ✅ |
| Single-file self-contained publish scripts into `dist/` | ✅ |
| Live demo sources/apps: Yahoo, Google News, Steam, LTT and Veritasium | ✅ |
| Hit List: home page listing all apps as uniformly themed boxes with logos/titles | ✅ |
| Calculation apps: silver/gold per gram, שווה פרוטה, VAT, buy fee, gold/silver ratio, BTC in silver | ✅ |
| JSON_MULTI data source + Instinct AI apps (CryptoPulse, QuakeWatch, WeatherLens) | ✅ |

## Shipping readiness — progress

### P0 — blocking a public release

| # | Task | Status |
| --- | --- | --- |
| 1 | Implement the backend contract in [BACKEND_CONTRACT.md](BACKEND_CONTRACT.md) | ⛔ Backend-owned — not modified in this repo. Client degrades to local seeds. |
| 2 | Decide and enforce the browser default | ✅ Full WebView is default; Reader selectable in Advanced via `browserDefaultMode`. |
| 3 | Real publisher licensing | ✅ HMAC-signed keys with `ASA_PUBLISHER_SECRET`; ⛔ server-side name reservation still needs backend. |
| 4 | Payments for real | ✅ Stripe Checkout Sessions and PayPal Orders adapters, driven by env vars; ⛔ webhook signature verification still open. |
| 5 | Imported/store apps in sandboxed iframe | ✅ Forced opaque-origin iframe by default. |
| 6 | Legal & privacy pass | ✅ Real policy in [LEGAL_PRIVACY.md](LEGAL_PRIVACY.md): local-first, no telemetry, optional backend, no company details. |
| 7 | Release packaging + signing + auto-update | ⚠ Publish scripts + version resource + update check exist; ⛔ code signing/MSIX/notarization still manual. |
| 8 | CI pipeline | ✅ `.github/workflows/ci.yml` runs build/test/QA on Windows and build/test/script checks on Linux. |
| 9 | Secret hygiene audit | ✅ `qa.ps1` scans tracked files; [SECURITY_AUDIT.md](SECURITY_AUDIT.md). ⛔ enable repo secret scanning (manual). |
| 10 | Support surface | ✅ CHANGELOG, SUPPORT.md, issue templates, in-app report/update/diagnostics actions. |

### P1 — should ship, but can follow a soft launch

| # | Task | Status |
| --- | --- | --- |
| 11 | Surface DuckDB analytics in a Usage panel | ✅ |
| 12 | App version history, rollback and diff viewer | ✅ History + restore + line diff viewer (± button per stored version). |
| 13 | Storefront search/filter | ✅ |
| 14 | Data-source health checks | ✅ HEAD check button on source cards. |
| 15 | Automatic session capture from WebView2 cookies | ⛔ Verified Photino.NET 4.0.16 exposes no cookie or script-execution API (`WebMessage` only), so the webview cannot be asked directly; this needs an upstream Photino change. Manual session bridge remains in Advanced. |
| 16 | Full CSS selector support | ✅ `:nth-of-type`, `:first-of-type`, `:last-of-type`, `:is`, `:where`, `:has()` (descendant and `> child` forms). |
| 17 | OS protocol registration for all platforms | ✅ Windows registry + Linux `.desktop`; macOS is not a target (use a VM if needed). |
| 18 | Opt-in diagnostics | ✅ Diagnostics checkbox + redacted "Copy diagnostics" action. |

### P2 — growth / later

| # | Task | Status |
| --- | --- | --- |
| 19 | Multi-app workspace | ✅ Shipped — per-instance runtime, taskbar, Ctrl/Alt+Tab switcher, live peek, tabs/floating modes. |
| 20 | Semantic search over saved apps | ✅ Local Ollama embeddings (`nomic-embed-text`), cosine ranking, keyword fallback; host-side embedding cache invalidated on manifest change. |
| 21 | Plugin marketplace with signed assemblies | 🟡 Backend feed shipped in the new `asaasinator-backend` (snifframework): `/api/plugins` GET feed + POST publish (sha256 required). ✅ Client wired: feed + local-DLL publish with host-verified sha256 in the Backend panel, verified against a localhost stub; re-verify against the real backend once it is pushed. SHA256 allow-list stays in `plugins/allowed.json`. |
| 22 | App ratings, reviews, collections | 🟡 Backend shipped in the new `asaasinator-backend` (snifframework): `/api/ratings` and `/api/collections` with auth; 21/21 API smoke checks pass. ✅ Client wired: star ratings on prebuilt-app cards and cloud collections in the Workspaces layer, verified against a localhost stub; re-verify against the real backend once it is pushed. |
| 23 | Theme editor / custom theme import | ✅ Theme Studio: read-only built-ins, Duplicate, validation and native persistence; accent picker included. |
| 24 | Offline/edge model support | ✅ Local Ollama adapter (detection, guided setup, explicit on-request pull), offline fixture provider and the offline random test builder. |
| 25 | OS windowing pack (taskbar, switcher, floating windows, dev experiments gate) | ✅ Shipped; experiments gate is opt-in in software mode and always on in the phone/OS shell. Layout (tabs/floating) is now selectable directly in OS Settings → App windows. |
| 26 | Native App Management | ✅ Assistant window (`--assistant`) + native window enumeration and focus/minimize/close via `INativeWindowManager` (Win32 `EnumWindows`; Linux EWMH `wmctrl`), exposed in Settings → Native apps. Packaging for Linux is track 27. |
| 27 | Linux assistant mode | 🟡 `deb`, `rpm` and `AppImage` (`scripts/build-appimage.sh`) floating-assistant packages build and were verified. The AppImage follows the other packages: system WebKit2GTK 4.1 required, not bundled (~100 MB + gstreamer mismatch). |
| 28 | Installed (non-live) VM images for Alpine + Debian | 📋 Planned — see [INSTALLED_VM_PLAN.md](INSTALLED_VM_PLAN.md). Not implemented. |
| 29 | Alpine GUI | 🚫 Won't do — the musl .NET/WebKit runtime segfaults after startup. Alpine stays a console/secondary flavor; Debian is the GUI target. |
| 30 | Source selection in app generation | 📋 Planned — let the builder pick data sources manually from Mine/Insiders and the Discovery catalog, then select autonomously. Scoped separately after per-version app provenance. |

## Native App Management (planned)

**Goal.** Let the shell list and manage **native apps running on the host**, not only `.asaapp` packages, and display them inside aSaaSinator. The OS taskbar is **never replaced**.

**Platform strategy.**
- **Windows:** start only as a floating assistant — a floating bar or window that lists and manages native apps. No taskbar replacement. Deeper integration is a later decision, and only if still wanted.
- **Linux (any distro):** also offer **assistant mode** as an installable package (`deb`, `rpm`, `AppImage`) for users who want only the app, without replacing their desktop session. It is the same floating assistant as Windows and shares its code. The user's existing desktop, panel and taskbar stay in place.
- **Linux / Alpine OS image:** full shell mode. The shell is the session UI and owns its own taskbar/dock; Alpine must support this too. This remains an OS-image option, not the default desktop install.

**Mode switch.** The two modes are explicit install/run choices, not a runtime toggle in the OS image:

| Mode | Package / target | UI | When to use |
| --- | --- | --- | --- |
| **Assistant mode** | Windows installer; Linux `deb`/`rpm`/`AppImage` | Floating bar/window listing and managing native apps; aSaaSinator apps open inside the shell; no taskbar/session replacement | Daily desktop use, alongside the user's normal OS desktop |
| **Full shell mode** | Alpine / AI/OS image (and other OS images later) | aSaaSinator is the session UI with its own taskbar/dock; native apps join Hit List apps | Kiosk, appliance or dedicated aSaaSinator OS session |

The shared floating-assistant UI and `INativeWindowManager` implementations are used in both modes; only the host session integration differs.

**Scope to document before implementation.**
1. Window enumeration: Windows via Win32/UI Automation (`EnumWindows`, title, icon, process); Linux via the window manager — X11 EWMH `_NET_CLIENT_LIST`, or Wayland `wlr-foreign-toplevel` / compositor protocol.
2. UI: running native apps alongside Hit List apps, with icon and title; click to focus or restore, minimize and close.
3. Launching native apps from the Ctrl+K launcher — `.desktop` files on Linux, Start Menu entries on Windows.
4. One `INativeWindowManager` interface in C# with Windows and Linux implementations, shared UI code.
5. Risks and open questions: Wayland limits, permissions, multi-monitor, polling vs events.

### Phases and acceptance criteria

| Phase | Scope | Acceptance |
| --- | --- | --- |
| 1. Research spike | Prototype enumeration only. Confirm Win32/UIA access to titles, icons and process ids; confirm X11 EWMH and Wayland foreign-toplevel availability; sample desktop-entry and Start Menu discovery; document permission and multi-monitor constraints. | A short findings doc records the working APIs per platform, the Wayland gaps, and a recommended polling/event strategy. No product UI ships. |
| 2. Floating assistant (Windows + Linux desktop) | Floating bar/window listing native windows with icon + title, focus/restore, minimize and close. Windows: Start Menu launch from Ctrl+K and Win32/UIA manager. Linux: `.desktop` launch and EWMH/Wayland manager. Shared UI code and `INativeWindowManager` implementations; package as Windows installer and Linux `deb`/`rpm`/`AppImage`. | On both Windows and a normal Linux desktop, the assistant lists running apps and the three actions work; Ctrl+K launches a native app; the user's existing taskbar/panel/desktop remains untouched; no session replacement. |
| 3. Linux / Alpine full shell MVP | Full shell mode integration: native apps appear next to Hit List apps, shell taskbar/dock manages them, `.desktop` launch from Ctrl+K, Linux `INativeWindowManager` using EWMH where available. | On X11 and on the Alpine kiosk image, native windows are listed and focus/minimize/close work from the shell taskbar; `.desktop` apps open from Ctrl+K; the shell session owns the dock; assistant-mode packages still work unchanged. |
| 4. Polish | Wayland compositor protocol fallback, multi-monitor handling, event-driven updates instead of polling where possible, icon/title edge cases, opt-in gating for software builds. | Wayland limitations are either supported or explicitly documented; multi-monitor focus is correct; UI stays theme-aware and RTL-safe; software builds keep the feature opt-in. |

## Linux assistant mode (planned)

This is a separate addendum to Native App Management. It is **planning only** at PoC level: no packaging or assistant behaviour exists yet.

**Goal.** On any Linux distro, offer aSaaSinator as an installable package that runs as a **floating assistant only** — for users who want just the app, not a full shell session. The assistant shares its UI and `INativeWindowManager` code with the Windows floating assistant. It never replaces the user's desktop, panel or taskbar. The **full shell session stays an Alpine / OS-image option**, not the default desktop install.

**Mode switch.** These are explicit install/run choices, not a runtime toggle inside the OS image:

| Mode | Target | What runs | User keeps |
| --- | --- | --- | --- |
| **Assistant mode** | Windows installer; Linux `deb` / `rpm` / `AppImage` | Floating bar or window listing and managing native apps; aSaaSinator apps open in shell windows | Their normal desktop session, panel and taskbar |
| **Full shell mode** | Alpine / AI/OS image | aSaaSinator is the session UI with its own taskbar/dock; native apps join Hit List apps | A dedicated kiosk/appliance session only |

**Packaging per format (planned):**

| Format | Target | Plan |
| --- | --- | --- |
| `deb` | Debian, Ubuntu and derivatives | Installs `/usr/bin/asaasinator-assistant`, application icon, `.desktop` launcher and an optional autostart entry; declares X11/Wayland and audio dependencies. |
| `rpm` | Fedora, RHEL, openSUSE | Same payload and launcher path, with distro-appropriate dependency names and no system-service default. |
| `AppImage` | Any distribution with FUSE | Portable single file, no root install, bundles required libraries; optionally integrated via `.desktop` when run once. |

**Acceptance criteria (planning targets, not yet implemented):**
1. Each package format installs, launches and uninstalls cleanly on a representative distro without changing the default session, panel or taskbar.
2. Assistant mode starts only the floating assistant and uses the shared Windows/Linux floating-assistant code; native apps are listed with icon and title and can be focused/restored, minimized and closed.
3. Ctrl+K launches native apps from `.desktop` entries; no full shell session or session-level taskbar is installed.
4. The Alpine / AI/OS full-shell image continues to build and boot unchanged; assistant packages do not replace it.
5. UI stays theme-aware and RTL-safe in both modes; audio/window-manager failures degrade silently.

## Remaining work summary

1. Backend endpoints, name reservation, entitlements (other repo).
2. Webhook signature verification for Stripe/PayPal.
3. Code signing / packaging per platform and repo secret-scanning settings.
4. Real privacy policy URL and provider ToS review.
5. WebView2 cookie capture, `:has()` selector, visual diff viewer, vector search, plugin feed, ratings, offline models. Theme Studio is shipped.
6. Native App Management (planned only): host window enumeration and management; shared floating assistant for Windows and Linux desktop packages; separate full-shell session for Alpine/OS images.
7. Linux assistant mode (planned only): `deb` / `rpm` / `AppImage` floating-assistant packages, sharing code with Windows; full shell session remains an Alpine/OS-image option.
8. Installed (non-live) VM images (planned only): persistent disk images for Alpine and Debian alongside the existing live ISOs; see [INSTALLED_VM_PLAN.md](INSTALLED_VM_PLAN.md).

## Definition of done for future changes

- `dotnet build` → zero warnings, zero errors
- `dotnet test AppHost.Tests/AppHost.Tests.csproj` → green
- `powershell -File qa.ps1` → PASS, report regenerated in `docs/qa-report.html`
- Smoke-launch `AppHost.exe` and confirm `hostReady` in the console
- If UI changed: re-run the fresh-user journey and update `docs/qa-first-app-report.html`
- Update the relevant doc in `docs/` and commit
