# Decisions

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
