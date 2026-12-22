# Changelog

## Unreleased (aSaaSinator AI/OS)

- **Keyless LLM providers with a live catalog**: Pollinations, Kilo gateway, LLM7 and OVHcloud AI Endpoints are offered in the model picker with no registration and no API key (`shared/catalog/providers.json`, `keyRequired: false`, never opt-in; provider caveats ride along as notes). Model lists are not hardcoded: at startup the host fetches each provider's OpenAI-shaped `/models` endpoint, filters to the usable free/chat models (Kilo ids containing `free`, LLM7 `tier: turbo` chat models, OVH chat models only - TTS/translation/embedding/image filtered out, Pollinations anonymous tier), tags them `tier: free` / `keyRequired: false`, merges them with the static catalog, and pushes the updated list to the picker. The merged list is cached as `keyless-llm-catalog.v1.json` (last-known-good) and the bundled `config/keyless-llm-catalog.json` seed is the offline fallback, so a provider outage degrades per provider to cache then seed and never empties the picker. Keyless calls send no `Authorization` header; Pollinations posts to `{baseUrl}/openai` with an explicit model id.

- **Discovery readability**: catalog and Mine rows were border-only, so the OS wallpaper showed through them and adjacent rows read as overlapping. Rows now use a solid `.store-row` surface, cards and panels use the solid `--panel` token instead of the translucent-capable `--panel-2`, and long labels/URLs wrap instead of overflowing (`overflow-wrap:anywhere`). Verified in a desktop run of the dist build; a guard test fails the build if the border-only row style returns.

- **Local model by default with guided Ollama setup**: Settings → Local model now walks through the whole flow: when the daemon is missing it shows per-OS (Windows/macOS/Linux) install steps with the official installer link or command, waits for the service to come up, then recommends a model from detected hardware (CPU/RAM and GPU/VRAM where detectable) as a clearly-labelled theoretical estimate, with smaller and larger alternatives and their sizes. A completed setup makes the local model the default selection; on first launch with no saved model the local model leads. Every step is cancelable. Cloud keys remain an option.
- **General privileged-app runtime**: any app package may request the sandboxed tier in its manifest (`privilege:{tier:"sandboxed",allowlist:[...]}`), with allowlist entries drawn only from the fixed shell-approved names (`display`, `fonts`, `locale`). The shell resolves them to read-only mounts, launches the app as a separate bwrap'd worker with its own window, and the app's only output is append-only JSON records validated into Mine. Paths, unknown names, duplicates, excess entries and root/pkexec tiers are rejected with clear errors (registry-level tests included). The probe is now a real `.asaapp` fixture seeded through the normal package path.

- **Privileged worker (Tier 2) end to end**: the shell now launches a separate bwrap'd worker process (`--sandbox-worker`) that runs a privileged app in its own Photino window and can only append JSON records to the queue; the shell validates them into Mine. Proven in the Debian VM via `os/testing/sandbox-e2e.sh`: host-file isolation, worker window inside bwrap, 2 valid + 2 malformed records appended, exactly 2 imported, Mine rows present in the profile DB. `--sandbox-launch` is the scripted shell-side launch path. CI installs bubblewrap so the isolation test runs for real on Linux instead of being skipped; a guard test fails the build if any host-only sandbox op reaches the app bridge allowlist or if the sandbox allowlist can be widened to the host root.

- **Privilege stays shell-level only (bwrap sandbox foundation)**: DECISIONS.md now records the security invariant verbatim — no app below the shell is ever privileged; privileged work runs in a separate bwrap'd process, and apps return results only as one-way append-only JSON records. Implemented `PrivilegedSandbox` (minimal mounts: runtime libs read-only, the app's own dir read-only, the queue as the only writable bind, `--unshare-all`, never embedded in the shell window; root helpers only through pkexec) and `PrivilegedAppQueue` (strict schema validation, oversized/unknown/duplicate/malformed records dropped, atomic drain consumed by Mine). Tests cover the mount invariants, the no-privileged-bridge-ops rule, pkexec-only root helpers and queue schema rejection; the Linux bwrap isolation check was also executed for real in the Debian VM (out-of-allowlist file invisible, app dir readable).

- **Hardware-aware sampling for local models**: the Ollama payload now carries `temperature`/`repeat_penalty` when configured. “Model sampling” in Settings (Auto by default) derives from the same hardware profile as the time budget: the weak tier uses the pair proven against qwen2.5-coder:1.5b (0.4 / 1.3), stronger tiers omit the fields so Ollama defaults apply; manual presets (Deterministic/Balanced/Creative) always win. Unit-tested per profile, override and payload.
- **Small-model generation guidance**: the manifest system prompt now spells out JSON_API vs JSON_MULTI data shapes, requires a single-string `url` (stringified list for JSON_MULTI), demands every queried id exist in the HTML, pushes “small but complete, no placeholder markup”, and includes a compact complete few-shot manifest.
- **Configurable, hardware-aware generation timeout**: the fixed 200 s loopback budget is now a Settings preference (“Generation timeout”, Auto by default). Auto is computed from CPU count/RAM and raised by measured build durations from this machine, so slow local models on weak hardware get more time while fast machines keep a tight budget; a manual value always wins. The build progress line (stage and background chip) now counts the remaining budget down. `GenerationBudget` owns the mapping and is unit-tested per hardware profile.
- **Flexible `dataSource.url`**: manifests may now carry `url` as a string or an array of strings (`DataSourceUrlConverter`). Arrays normalize to the canonical string form: the compact JSON list is kept for `JSON_MULTI` (which consumes it), and single-URL types keep the first entry. Garbage (non-string entries, objects, booleans) is still rejected. This unblocks otherwise-valid local-model manifests that were only rejected because a 3B/7B model emitted a list.
- **Hover peek disabled (no live-pixel capture in current WebKit stack)**: a redesigned chip-anchored thumbnail peek was built but verified blank in the test VM’s WebKitGTK (transformed live containers never paint there; no DOM rasterization API exists in the bridge, and an html2canvas-style re-render would be blank for iframe apps). Per the no-blank-previews rule, `showPeek` is gated off (`PEEK_AVAILABLE=false`, rationale and re-enable condition in DECISIONS.md); the thumbnail/overlay presentations and the “Hover preview” setting remain ready to re-enable once capture works. All peek cleanup paths (mouseleave, focus, commit, Escape) were live-verified before disabling.
- **Shell lifecycle live re-verification**: the “inert stageHome pill” from the previous pass turned out to be test-coordinate error (taps landed ~37px left of the pill, in the gap beside it — the handler, placement, and navigation all work; verified by native tooltip at the pill’s true center and a successful physical click). Switcher-peek interrupts were also verified live (commit and Escape both end peeks with no stranded frame); switcher-tile hover itself could not be synthesized via xdotool warps in the test VM, though it shares the verified chip-hover `showPeek` path.
- **OS shell lifecycle fixes**: the stage “Hit List” back button now actually goes to the Hit List instead of reopening the home-screen app or focusing a background instance; in the OS flavor the redundant stage/fab Hit List buttons are hidden (taskbar Home retained, and it now minimizes floating windows to reveal home). Taskbar activation places the selected instance on the current surface (no more blank panes from focusing a container parked in a hidden mount), tabs-mode `activeId()` is the most recently focused visible instance, interrupted hover peeks can no longer strand a frame or re-hide the focused app (cleanup on focus/commit/close), and a failed mount removes its instance instead of leaving a blank zombie chip.
- **Nonblocking app builds**: user-started builds are now host-owned jobs (`BuildJobService`) on a bounded worker queue (8 waiting + 1 running), independent of the shell view — async model I/O, no locks across calls, manifests staged privately and published only after validation, so failed/cancelled builds never overwrite a working app. Leaving a view mid-build prompts “Continue in background” / “Cancel build” (closing the prompt stays put); background builds keep a one-line shell chip, finish independently, and reopen onto the same job via `generateAttach` (no duplicate builds). Host quit cancels active and queued jobs cleanly with no partial publishes. Verified against a slow local-model stub: navigate away and reattach, cancel queued and running jobs, use another app during a build, background finish, and quit mid-build.
- **App-generation progress**: the local Ollama path now streams (NDJSON chunks forwarded as they arrive; reasoning fields never shown) instead of waiting for the whole response. Both the shell stage and the developer workbench show one live status line driven by real host events — sending, waiting for first output, receiving, validating, final result — with elapsed time and a quiet duration when output stalls; no invented percentages or ETAs. The stage loading overlay no longer hides after 15s mid-build, output/diagnostics stay behind a collapsed “Show build output” toggle (respecting the streaming preference) and render as text, and Cancel now aborts the actual provider call for that build (`generateCancel`). Slow local requests get a bounded 200s timeout reported distinctly (`errorKind`) from stalls, cancellation, invalid apps and provider errors. Fixed a latent bug where the first `llmProgress` event resolved the pending generate request, instantly failing streamed builds in the UI. Verified with a fake slow Ollama stream (delayed first chunk, pauses, completion, cancel) in both views.
- **Protected data-source permissions**: a maintainer-reviewed registry shipped with the host classifies capabilities by trusted connector metadata, provider scopes and operation effect — known public read-only sources stay ordinary; private/credentialed data, writes, external disclosure and unknown sources are protected by default, and users can mark additional hosts protected (Mine → Insiders). Protected calls need a host approval naming the app, source/account and requested action/scopes, granted per app + connection + operation (cached reads included, caller identity derived host-side, scope expansion re-prompts). Grants are listed in Mine with immediate per-grant revocation that leaves the underlying connection intact for other apps. Verified offline through the real host request path (deny-by-default, denial re-asks, second app denied, scope expansion, revocation) and live in the VM shell against the offline banking demo.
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

- Local Ollama adapter with installed-model detection, explicit on-request model pull, and an offline fixture.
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
