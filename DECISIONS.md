# Decisions

## App privilege: shell-level only (security invariant)

Only the shell holds privileges. No application below the shell is ever privileged — not per-app, not temporarily, not "just this once". Privileged work runs in a separate process the shell spawns and walls off (bwrap), never in the app's own process.

Apps return results to the shell over a one-way, data-only channel: append-only JSON records of what they measured/marked. The shell validates the schema and discards everything else. There is no return channel into the app. If a response is ever needed, it is a small read-only API.

This is a deliberate security invariant, not a missing feature. AI agents: do not add app-level privilege or privileged app APIs "for convenience". Any change requires an explicit owner decision recorded in this file.

## 2026-12-16

- **Privileged manifests request by name, never by path.** A package may declare
  the sandboxed tier with entries from the fixed shell-approved allowlist
  (`display`, `fonts`, `locale`); the shell resolves them to concrete read-only
  mounts. Manifests can never name filesystem paths, widen the list, or request
  root/pkexec - the shell rejects the package with a clear error.
- **Generation timeout is hardware-aware with a user override.** Local models run
  on the CPU, so one fixed budget is wrong for both a 2-core VM and a fast
  workstation. `GenerationBudget` maps cores/RAM to a baseline (900 s on weak
  hardware, 450 s mid, 240 s fast), raises the default to 1.5× the longest recent
  build measured on this machine, and clamps to 60–3600 s. An explicit Settings
  value (0 = Auto) always wins. The provider enforces the budget on loopback
  calls only; the build progress line shows the remaining budget.
- **`dataSource.url` accepts a string or an array of strings.**
  `DataSourceUrlConverter` stores arrays as the canonical compact JSON list;
  `ManifestParser.Normalize` keeps the whole list for `JSON_MULTI` (which already
  parses it) and the first entry for single-URL types. Local models frequently
  emit a list for what is conceptually one field, and rejecting an otherwise
  valid manifest over that shape hid real capability behind a type error.
  Non-string entries are still rejected.

## 2026-12-15

- **ISO published.** `asaasinator-aios-1.0.0-amd64.iso`, 770,703,360 bytes,
  sha256 `28721b06de73897660c31db826c0ae7886b22c6ef1550d17b3b11a62c9b4fef3`,
  torrent infohash `b85f31feea3bfb0f4e019f8a043135bfc93ee90e`.
  `asaasinator-os` README updated to match.
- **Two-layer OS build adopted.** `./os/build.sh <flavor> base` caches the Debian
  chroot; `shell` swaps the app + overlay and repacks. The build tree is kept
  between runs (`--clean` discards it).
- **Fast VM test loop adopted.** `os/testing/deploy-shell.ps1` deploys the shell
  layer into the Debian test VM in about a minute; no ISO rebuild while
  iterating on the shell.
- **Visual checklist (Stage 2) done in the Debian test VM + browser.** The VM
  framebuffer is capturable (`VBoxManage screenshotpng`) and the guest is driven
  with xdotool clicks, so every item was verified on the real screen: fullscreen
  frameless, floating dock at zero apps, Workspaces/Settings/BYOK live in the
  dock, tray click opens Settings with values matching `ip link`, native xterm
  merges into the taskbar (focus/close), floating min/max/close/resize/drag,
  three-app multitasking, Discovery/Insiders render. Fixes shipped: host now
  sends `flavor` in hostReady (the OS floating default never engaged without it),
  floating is forced on the shell flavor, stage ghost behind floating windows
  removed, floating windows coexist on activation, `activeId()` uses focus
  recency in floating mode, peek disabled in floating mode, and window positions
  key by stable app identity so they persist across reopen.
- **Terminal keyboard in the GNOME-Wayland test VM does not reach WebView text
  fields** (synthetic XTEST and hardware keys both lost; native X11 typing works).
  Browser-level test with the real shell JS proves the input path
  (`$ echo ...` -> output `[exit 0]`). The OS image is Xorg/Openbox, where the
  same path is expected to work; re-verify there at the ISO session.
- **Ninja emoji fine.** The VM's `fonts-noto-color-emoji` is 2.051 (not 2.042);
  `fc-list :charset=1f977` resolves to Noto Color Emoji and the tile badges render
  as real ninja glyphs. No icon swap needed.
- **GUI broker real adapter done (Stage 3).** `LinuxGuiAdapter` (wmctrl/xdotool/
  xwininfo, `import -window` preferred for capture with scrot fallback) and
  `WindowsGuiAdapter` (real list/bounds/focus/input; capture/a11y honestly
  denied). `GuiBrokerHostService` keeps the broker off unless
  `ASAASINATOR_BROKER=1`, serializes launch (idempotent under duplicate
  messages), and the Settings picker (shell-only IPC; apps cannot reach broker
  types) drives Start/Launch/Grant/Capture/Click-centre/Stop. Milestone proven
  in the VM: broker-launched xterm appears in the taskbar, picker capture returns
  a real PNG preview, Stop closes it cleanly; `--broker-selftest` passes on the
  real desktop. Note: the VM's Photino bridge duplicated clicks in early tests
  (concurrent launches); host serialization + picker pending-guard make duplicates
  harmless. scrot root-grabs come back black under GNOME-Wayland (test VM only);
  `import -window` returns real pixels there and scrot works on the Xorg image.
- **Stage 4 infrastructure.** Backend verified locally (php built-in server,
  smoke 21/21 after fixing the smoke script's collection-id parsing; Stripe and
  PayPal webhooks deny when unconfigured, and the fake-credential PayPal path
  correctly rejects after a failed OAuth token exchange). Production deployment
  and live PayPal verification still need owner-held server + credentials
  (`PAYPAL_CLIENT_ID/SECRET/WEBHOOK_ID`, sandbox or live) — no credentials exist
  in the repo.
- **Open Banking port (from clearsite-renewal, read-only reference).** Verified upstream first: lint 0 errors/132 files, feature QA 31/31 after documented seeding (in a Temp copy; reference repo untouched), HTTP QA 21/52 with login/session-cascade failures matching the suite's own documented environment limitation. Ported faithfully in two layers: generic OAuth2 service (`Services/OAuth`, PKCE, loopback callback + paste fallback, secrets only in CredentialStore, no bank concepts — enforced by scan test) and financial adapters (`Services/Fintech`, XS2A + offline sandbox + 15 provider configs, sync/normalization identical to the reference). Sandbox is the default; live stays behind `FINTECH_*` env + QWAC/QSEAL config (FISP license required, out of scope). One deliberate deviation from the written plan's expectation: sandbox fixture directions follow the reference normalizer exactly (electricity +148.50 = credit, mobile −89.90 = debit), not the plan's assumed labels. New Expense Tracker base package (roster #18 + seed catalog) verified end-to-end in the VM shell (shadow mount): sandbox connect → consent valid → 2 transactions → monthly totals. Note: in the GNOME-Wayland test VM, sandboxed-iframe app scripts do not execute (all apps affected); shadow mount works — recheck iframe execution on the Xorg ISO.
- **Protected data-source permissions.** Classification lives in a maintainer-reviewed registry shipped with the host (`Services/Protected/ProtectedRegistry.cs`): known public read-only fetch hosts stay ordinary; credentialed connectors (bank/card/payment/sandbox kinds), destructive operations, writes/disclosure and unknown sources are protected by default, and users can mark additional hosts protected (stored host-side, shown in Mine → Insiders). Classification inspects trusted metadata only (provider kind/scopes, fetch host, operation effect) and never fetches content; no app, website or model input can downgrade a class or grant access. Enforcement (`ProtectedAccessService`) is per (app, source, operation, scopes) in SQLite (`protected_grants`), identity always derived from host context (`callerAppId` injected by the shell for `oauth*`/`fintech*`, `appId` for `fetch`), independent of the bridge allowlist. Protected calls without a covering grant raise a host approval prompt naming app + source/account + action/scopes (`protectedApprovalRequest`/`protectedApprovalDecision`, shell-only, 3-minute deny-by-default timeout); scope expansion or a new source/connection re-prompts, and cached transaction reads are gated the same way. Revocation is one row flip — immediate on the next check, per app, without touching the underlying OAuth/consent connection. Offline banking demo is the first protected connector. Covered by `AppHost.Tests/ProtectedAccessTests.cs` (11 tests through the real service paths) and verified live in the VM shell: startup read prompt → Deny; sync prompt → Allow; follow-on read prompted separately → Allow; disconnect prompted → Deny (connection intact); Mine revoke of the read grant → sync still ran on its own grant while read re-prompted. One VM deploy during verification silently failed to copy while guest control was down (script prints "done" regardless); binary size comparison exposed it — always verify the deployed size/process start after deploy.
- **App-generation progress + real cancellation.** The Ollama adapter gained a streaming path (`stream: true`, NDJSON `response` chunks only — any thinking/reasoning fields are dropped) because the non-streaming call gave the UI nothing until completion; `LlmService.GenerateByModelAsync` now also reports phases (`sending`/`waiting`/`receiving`/`validating`) so progress exists even when the streaming preference keeps raw deltas hidden. Cancellation is keyed by bridge requestId in `Program.cs` (`_generateCts`, `generateCancel`) and threaded into the provider HTTP call; the shell guards late events by requestId + build sequence so a cancelled run cannot overwrite the next build's status. Slow local (loopback) generations get a bounded 200s budget matched to the shell's generation wait, surfaced as `LlmTimeoutException` → `generateResult.errorKind:"timeout"`, distinct from cancellation, invalid manifests and provider errors; cloud timeouts unchanged, no provider switching or automatic downloads. Two bugs found while verifying in the VM: (1) `llmProgress` shares the generate requestId, so the shell's pending-request waiter resolved the generate promise on the first progress event and instantly "failed" every streamed build in the UI while the host succeeded — progress messages now bypass waiter resolution; (2) `generate()` referenced phone-scope variables (`mode`, `STAGE`) that do not exist in its outer scope, throwing only on the cancel path — the stage close now goes through an `asaGenCancelled` event handled in the phone scope. The stage overlay's 15s auto-hide is suppressed while a build is active. Verified live in the VM against a fake slow Ollama server (6s/14s/10s chunk delays) in both the workbench and the phone stage: waiting → receiving with quiet durations, overlay visible at 29s, stage and workbench cancel, and a clean subsequent build. Note: in the OS-shell flavor the stage is only used in tabs layout (floating is forced there), so stage-overlay verification used the software flavor in the same VM.
- **Nonblocking builds as host-owned jobs.** `generate` no longer runs inline in the message handler: `BuildJobService` owns each build by the shell's requestId on a bounded channel (8 waiting + 1 running, single worker), so a slow local model cannot stall navigation, other apps or settings (dispatch was already per-message concurrent; the job model makes build lifetime view-independent). The worker holds no lock across the provider call (locks only guard brief snapshot/buffer updates), validation happens inside `GenerateByModelAsync` before the job's publish point, and failed/cancelled jobs never expose a manifest — nothing reaches the registry from them. Cancellation is per-job (queued jobs are marked cancelled before ever reaching the provider; running jobs abort their own request only). Dispose (host quit) marks queued jobs cancelled under the same lock the worker checks before starting a job, then cancels running ones — a shutdown race where a queued job briefly entered the provider was found by test and fixed by that ordering. Shell side: leaving the stage/workbench view mid-build prompts Continue in background / Cancel build / Stay (closing = stay, job untouched); backgrounded builds move to a `bgGen` record with a persistent one-line chip (`genBgChip`) that shows live phase/elapsed/quiet and turns into “Build ready / failed” on completion; reopening reattaches by job id (`generateAttach`, same build sequence so the pending completion still lands, adoption via `generateJobs` after a page reload) — never a second build. Verified in the VM against the fake slow Ollama server: prompt on stage-back, Stay keeps the build, Continue in background + chip while using Expense Tracker, background finish → chip “Build ready” → tap reattaches and mounts, and window-close quit mid-build exits cleanly with no publish from the interrupted job.
- **OS shell lifecycle regression (root causes).** Reproduced and traced in the VM (OS flavor floating + software flavor tabs, Expense Tracker vs Screenshot/Archive with scroll state): (1) the stage back button labeled “Hit List” reopened the configured home-screen app or focused the most-recent background instance, and only reached the list when no instance was background — with two apps open it always switched instead of going home (reproduced as an “Opening Expense Tracker…” spinner from the Expense stage itself). It now always closes the stage to the Hit List; `bootHome` home-screen behavior is unchanged. (2) No flavor-based hiding existed for `#stageHome`/`#shellFab`; the shell now tags `body.flavor-shell` from `hostReady.flavor` and hides both redundant buttons in the OS flavor, retaining taskbar Home — which in floating mode previously only closed the (already closed) stage, so it now minimizes all windows to reveal home. (3) Blank/stuck reopen: hover-peek restyle saves/restores the container’s raw `cssText`; focusing a peeked app (taskbar click or switcher commit) left the saved pre-peek `display:none` to be restored over the focused instance, switcher commit/Escape never ended peeks, and taskbar chips are recreated on render so the `mouseleave` ending a peek can be swallowed — stranding the peek frame/container (reproduced live: frame stuck over the focused app). Peeks now end on any focus change, commit and close, and restore never re-hides the most recently focused instance; `activeId()` in tabs mode is the most recently focused *visible* instance instead of first-visible. (4) `activateInstance` changed visibility without placing the container, so focusing from the taskbar in the Workbench could leave the instance parked in the hidden stage mount (blank pane); focus now calls `placeInstance`. (5) A synchronous mount throw left a zombie instance/chip over a blank container; `open()` now removes it and returns null so the shell reports the error and stays responsive (verified live with a broken-JS generated app: error status shown, navigation/home still work). Distinct generated apps do not share identity (dedupe is by app URI from `appId`, as before); no state was lost in the reproductions — the faults were visibility/placement, not in-memory state.
- **Lifecycle follow-up verifications.** (1) The unverified “stageHome pill inert” item from the lifecycle pass was a test-harness measurement error: taps at x≈1065 landed in the gap left of the pill (true center ≈1102 at 1280px wide; neighboring refresh/profile/edit buttons masked the offset). Native tooltip appears only at the true center, a physical click there goes home, and the accordion of handlers (`stageHome` ≡ `stageBack` proceed) is sound — no product change needed; regression test pins the wiring. (2) Switcher-peek interrupts verified live in tabs mode: peek started (taskbar-chip hover), then switcher commit (Ctrl release) and Escape both ended the peek with the focused app fully visible and no stranded frame. Synthesizing `mouseenter` on switcher tiles via xdotool warps did not fire in this VM (chip hover does), so tile-hover *start* remains code-verified only (same `showPeek` entry as the proven chip path); all ends (mouseleave, focus, commit, Escape) are live-verified.
- **Peek disabled: no reliable live-pixel capture in the current WebKit stack.** The hover peek must show the actual running app, never a re-mounted or re-executed copy. There is no DOM rasterization API in the WebKitGTK/Photino bridge. The transform approach (scale the live container with CSS — real pixels, no remount, no JS re-execution) was implemented with a ~260px chip-anchored thumbnail default and the classic large overlay as the `peekStyle` Settings option, but in the project's WebKit stack the transformed container never paints: peek frames render at the right place/size (both presentations, after fixing an opaque frame background that also covered content) yet the app content stays blank through waits and forced reflows, with DRI2/GL errors in the host log. An html2canvas-style re-render was rejected for the same reason it would fail here: foreignObject rasterization is unreliable in WebKitGTK and cannot faithfully capture sandboxed-iframe apps. Per the standing rule — disable rather than ship blank or duplicate mounts — `showPeek` is now gated off (`PEEK_AVAILABLE=false`); the thumbnail/overlay presentation code and settings remain for re-enable. Cleanup invariants are unchanged and were live-verified before disabling (ends on mouseleave, focus, switcher commit and Escape; restore never re-hides the focused app; no stranded frames). Re-enable condition: demonstrate a peek whose content actually paints in the target WebKit build (e.g. working GL/compositing verified in the VM), then flip `PEEK_AVAILABLE`.
- **Installed images verified end to end (VDI).** The installer ISO path had four
  defects, all fixed: `build.sh` now passes `AIOS_WITH_INSTALLER` into the
  container; a single `--debian-installer` flag (a hardcoded `false` used to win);
  binary/installer stamp invalidation on mode flips and chroot recopies; and
  install boot entries (live-build layout is `/install/...`, not
  `/install.amd/...`) defaulting to unattended preseed boot. Two install-time
  stalls were found and fixed: the installer needs a serial port present (now
  logged by `build-vdi.sh`), and grub defaults moved from the conffile
  `/etc/default/grub` to a `grub.d/99-aios.cfg` drop-in (the modified conffile
  triggered a ucf prompt mid-install); preseed also force-confdefs dpkg prompts
  and powers off at finish. `build-vdi.sh` now detaches the disk before
  unregistering (previously `--delete` destroyed the installed VDI). Result:
  unattended install to VDI completes (exit 0) and the installed system boots
  straight to the kiosk shell. The VHDX script is syntax-verified but could not
  run here — Hyper-V needs admin rights this shell does not have.
