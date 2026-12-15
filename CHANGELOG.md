# Changelog

## Unreleased (aSaaSinator AI/OS)

- **Open Banking integration**: generic host OAuth2 service (authorization-code + PKCE, loopback callback with manual-paste fallback, refresh, secrets only in CredentialStore) plus financial adapters (shared XS2A + offline sandbox + 15 provider configs from the Bank of Israel list), sync/normalization to one financial model, and `oauth*`/`fintech*` bridge messages that never expose tokens. Sandbox/demo only by default; live requires FISP + QWAC/QSEAL configuration. New **Expense Tracker** base package (RTL wizard, transactions, monthly + counterparty summaries) in the roster and seed catalog.

- **Per-instance auto-refresh**: each app instance owns its refresh timer and state. Mounting or focusing another app no longer clears the timer, ticks render into their own app in the background, and closing an app stops only its own timer. The manual refresh button no longer counts as an auto-refresh.
- **Workspace restore places windows correctly**: saved floating-window positions are applied at open time instead of losing the race against the taskbar's first render.
- **Feed grants resolve by name AND app**: publish/read pick the calling app's grant when several active grants share a feed name.
- **Semantic-search embedding cache is host-side** (settings store, SHA-256 description hash, invalidated on manifest change, cleared by the privacy wipe) instead of the app's own KV store.
- **Backend client wired (roadmap 21/22)**: plugin feed + local-DLL publish with host-verified sha256, app star ratings on prebuilt-app cards, and cloud collections in the Workspaces layer. Verified against a localhost stub; re-verify against the real `asaasinator-backend` once it is pushed.
- **Real privacy policy and terms** replace the shipping draft in `docs/LEGAL_PRIVACY.md`.
- **AppImage assistant package** (`scripts/build-appimage.sh`) verified; like the deb/rpm it uses the system WebKit2GTK 4.1 instead of bundling WebKit.

- **Full rebranding to aSaaSinator AI/OS**: no upstream distro branding anywhere a user can see; `/etc/os-release` + `/usr/lib/os-release` `NAME=aSaaSinator AI/OS`, `ID=aios`, `ID_LIKE=debian`, `HOME_URL`; `/etc/issue`,`/etc/issue.net`,`/etc/motd`,`/etc/lsb-release`,`/etc/hostname`=aSaaSinator; GRUB/isolinux menu + ISO volume label `aSaaSinator AI/OS`; ISO `dist-os/asaasinator-aios-1.0.0-amd64.iso`; hostname `aSaaSinator`; PS1 `[aSaaSinator ...]`; About `aSaaSinator`; window title `aSaaSinator`. `ID_LIKE=debian`, upstream package/repo URLs, license attribution, kernel version kept (see `REBRANDING_PLAN.md`).
- **Default kiosk user `sicarii`**; login-screen `.asaapp`; `aios-identity.service`.
- **aSaaSinator AI/OS default flavor**: Debian-13 base default (was Alpine); `FLAVOR_NAME=aSaaSinator AI/OS`.
- **systemd for Debian**: `aios-kiosk.service`, `aios-bootsound.service`, `aios-identity.service`; boot animation + wind sound on aSaaSinator AI/OS; `scrot`,`xclip`,`xdotool` shipped.
- **OS package endpoints real**: screenshot `scrot`, clipboard `xclip`, `xdotool type`; no stubs.
- **Standalone dist**: no `AppHost.csproj` refs in dist; install/uninstall; WebView2 message box; `--smoke`; truly embedded; `docs/PLATFORMS.md`.
- **`push-all.sh`**: one-command GitLab push for main + source + dist + os (`docs/PUSH_ALL.md`).
- **preseed** + `os/build-vdi.sh` + `os/build-vhdx.ps1` (+ ISO still default).
- **Workspace restore** test + QA.

## 1.4.0 (OS windowing)

- Multi-app runtime: up to 12 live app instances, each in its own container; switching never reloads an app.
- OS-style taskbar with per-app close, Home button and clock; Ctrl/Alt+Tab app switcher with MRU order and live hover peek.
- Multitasking modes: full-screen tabs (default) and draggable, resizable in-page floating windows with persisted positions.
- Dev-mode experiments gate: windowing is always on in the phone/OS shell and opt-in in the workbench, with an experimental warning badge.
- Android host gained Theme Studio, `defaultLaunch` and clean unsupported replies for dev-filesystem messages.
- AGPL-3.0 licensing, Hit List home, phone/dev shell modes and bootable AI/OS Alpine + Debian flavors are included in this line.

## 1.3.0 (live demo)

- Added live demo sources and prebuilt apps for Yahoo Finance (AAPL), Google News, Steam upcoming PC games, Linus Tech Tips and Veritasium via public endpoints/YouTube RSS — no API keys.
- Exported five importable `.asaapp` examples and documented verified endpoints in `docs/LIVE_DEMO.md`.

## 1.2.0 (single-file build)

- `build-single.bat` / `build-single.sh` publish a self-contained single binary to `dist/`.
- Shell HTML and model catalog are embedded as resources, so `dist/` needs no `wwwroot/` or `config/` folders.

## 1.1.0 (verify-first feature pass)

- Local Ollama adapter with installed-model detection, no downloads and an offline fixture.
- Opt-in app refresh: host disclosure, 15s minimum, bounded retries/backoff, pause, last-updated/error and new-data badge.
- App-to-app named feeds with dual permission, declared-field filtering and revocation.
- Privacy dashboard with provider labels only and confirmed, scoped per-app wipe.
- Guided 3-step creation wizard with local fixture path and pre-run host preview.
- `.asaapp` v2 metadata with inert install preview and credential-redacted exports.
- Generated and imported apps now default to the opaque-origin sandboxed iframe.

## 1.0.0

Initial shipping-candidate build.

### Added

- Photino.NET desktop shell with bidirectional JSON IPC.
- 10 free-tier + 5 paid LLM models, plus OpenCode, OpenRouter, NVIDIA and an offline random test builder.
- Streaming generation progress, retries with backoff/jitter, and strict raw-JSON manifest parsing.
- JSON API / HTML DOM / HTML regex data pipeline executed in C# (CORS-free).
- SQLite app registry/settings/history and DuckDB analytics.
- OS credential vault for API keys, JWTs and session headers.
- Six themes with a browser-like default and a global navbar launcher.
- Three-tab shell: Workbench, catalog, and a simplified browser with hidden Advanced options.
- `asaasinator://name.faketld` app URIs, seeded storefront, five shipped `.asaapp` examples and import/export.
- Stripe/PayPal adapters (environment-configured), signed publisher-key validation, update check.
- Windows/Linux run/install scripts, xUnit suite, `qa.ps1` HTML reports, full documentation.

### Notes

- Backend endpoints, real payment credentials, webhook verification and server-side name reservation remain shipping tasks — see [ROADMAP.md](docs/ROADMAP.md).
