# Changelog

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
