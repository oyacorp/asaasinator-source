# aSaaSinator test report — 2026-11-29

This document records the tests run during the pre-alpha hardening and OS bring-up cycle. It is evidence-based: pass means the command/screenshot/log below was observed. No result is inferred from a build succeeding.

Host: Windows 11, `THESNIFF-XTREME`. Repo: `D:\Projects\_AI\aSaasinator`. QEMU: bundled `PoC_Level2\tools\qemu\qemu-system-x86_64.exe` 11.1.0. VirtualBox: 7.2.22. WSL distro: Debian (used as the Linux build host).

## 1. Software / desktop flavor

| Test | Command | Result | Evidence |
| --- | --- | --- | --- |
| Build | `dotnet build AppHost.csproj` | **PASS** — 0 warnings, 0 errors | console output |
| Unit + flow tests | `dotnet test AppHost.Tests/AppHost.Tests.csproj` | **PASS** — 111/111 | `docs/qa-report.html` |
| Full QA | `powershell -File qa.ps1` | **PASS** — 9 pass / 0 fail / 1 warn | `docs/qa-report.html` |
| The 1 WARN | GUI smoke | *IPC hostReady observed* — bridge message not captured in that session | `qa-report.html` |
| Inline JS syntax | `new Function(body)` on both inline scripts | **PASS** — 2 scripts, 0 errors | local check |
| Real app launch | `dotnet bin/Debug/net8.0/AppHost.dll`, 15 s | **PASS** — window created, shell found, 21 models, 0 plugins, clean stderr | console |
| Browser UI/UX | in-app browser: home, Settings, themes, RTL, omnibox, dev workbench, workspaces | **PASS** — 0 console errors | screenshots |
| Lighthouse | accessibility / best practices | **1.00 / 1.00** | browser tool |
| Chromium trace | reload trace, 2518 ms | **0 long tasks**, 233 RunTask events, max 11.7 ms | browser tool |
| CPU profile | Settings → theme → dev-mode switch | idle-dominated; hottest app fn `syncSettings` ≈1.6 ms | browser tool |

## 2. QEMU process diagnosis (host side, before the guest)

Launched with `-serial file:serial.log -d guest_errors,unimp -D qemu.log -no-reboot -no-shutdown`. 22 s per variant.

| Variant | QEMU process | serial.log | qemu.log / stderr |
| --- | --- | --- | --- |
| `sdl + virtio-vga + usb-tablet` | alive | ISOLINUX menu + autoboot | empty / empty |
| `gtk + virtio-vga + usb-tablet` | alive | same | empty / empty |
| `sdl + -vga std` | alive | same | empty / empty |
| `sdl + virtio-vga + -accel tcg` | alive | same | empty / empty |
| `sdl + virtio-vga`, no USB tablet | alive | same | empty / empty |
| `-nographic -serial mon:stdio` | alive | SeaBIOS → iPXE → ISOLINUX menu | console captured |

**Conclusion:** QEMU does not close or crash in any configuration; no `guest_errors`/`unimp` entries. The black screen was guest-side.

## 3. Ordered OS kiosk checks (guest)

Run as root unless noted. Evidence is in VM serial logs and framebuffer dumps.

| Check | Command / action | First result | Fix applied | Final result |
| --- | --- | --- | --- | --- |
| Step 0 — tools | `command -v cage`, `command -v foot` | **FAIL** — exit 127 | installed `cage seatd foot wayland` | **PASS** |
| Step 0 — cage foot | `cage -d -- foot` from tty1 as kiosk user | **FAIL** — libseat logind backend, no seat | steps 1–3 below | see step 6 |
| 1 — graphics | `ls -l /dev/dri`, `dmesg \| grep -i drm`, `lsmod` | **FAIL** — only `card0`, bochs VGA | `virtio_gpu` in initramfs + `-device virtio-vga` in all launchers | **PASS** — `card0`, `renderD128`, `virtio_gpu`, `fbcon: virtio_gpudrmfb` |
| 2 — Mesa | `apk info -e …`, `ls` libs | **PASS** — gallium/EGL/GBM, `swrast_dri.so` | set `WLR_RENDERER=pixman`, `WLR_RENDERER_ALLOW_SOFTWARE=1` | PASS |
| 3 — seatd/groups | `rc-service seatd status`, `ls -l /run/seatd.sock`, `id tc` | **FAIL** — stopped, no socket, only `wheel` | `rc-update add seatd default`, groups `seat video input render` | **PASS** — started, socket root:seat, groups present |
| 4 — input | `ls /dev/input`, `libinput list-devices` | **FAIL** — no `/dev/input`, libinput missing | installed `libinput`, `-usb -device usb-tablet` in launchers | PASS (input nodes present in guest dmesg) |
| 5 — XDG runtime | `ls -ld /run/user/1000` | **FAIL** — missing | `install -d -o tc -g tc -m 0700 /run/user/1000` in kiosk script | **PASS** |
| 6 — plain cage foot | `cage -d -- foot` as `tc` | **FAIL** — `libinput initialization failed, no input devices` | error's own hint: `WLR_LIBINPUT_NO_DEVICES=1` | cage starts; foot warns about Wayland features |
| 7 — autologin/start | tty1 kiosk + kernel cmdline | `nomodeset` absent | `loglevel=7`, `console=tty0 console=ttyS0`, Openbox rule, auto-restart loop | **PASS** — app is the only fullscreen client |
| 8 — app under cage/X | icon / native libs | **FAIL** — `SetIconFile` aborted | optional icon + PNG shipped; `libnotify4`/`libnotify` installed | **PASS on Debian**; Alpine app segfaults (see 4) |
| 9 — final | framebuffer | — | — | **Debian PASS**, Alpine FAIL |

### Guest failure evidence (verbatim, key lines)

Icon abort (fixed):
```
System.ArgumentException: Icon file: /usr/local/bin/assets/asaasinator.ico does not exist.
   at Photino.NET.PhotinoWindow.SetIconFile(String iconFile)
   at asaasinator.Program.Main(String[] args)
Aborted
```

Missing native dependency (fixed):
```
Unable to load shared library 'Photino.Native' or one of its dependencies.
libnotify.so.4: cannot open shared object file: No such file or directory
```

Alpine remaining blocker (stopped, not worked around):
```
[128.718367] asaasinator[1471]: segfault at 8416d6 ip 00000000008416d6
sp 00007ffcc68b4f08 error 14 likely on CPU 1 (core 1, socket 0)
[128.718367] Code: Unable to access opcode bytes at 0x8416ac.
```

## 4. Image-level E2E

| Test | Command | Result | Evidence |
| --- | --- | --- | --- |
| Debian ISO build | `wsl.exe -d Debian -- bash os/build.sh debian` | **PASS** | `[OK] ../dist-os/debian-1.0.0-amd64.iso` |
| Alpine ISO build | same with `alpine` | **PASS** (console image) | `[OK] ../dist-os/alpine-1.0.0-x86_64.iso` |
| Debian QEMU smoke | `os/smoke-qemu.ps1 -Flavor debian -TimeoutSec 240` | **PASS** — `booted=True hitListReady=True`, `AIOS_HIT_LIST_READY` | `dist-os/debian-smoke-serial.log` |
| Alpine QEMU smoke | same with `-Flavor alpine` | marker PASS but GUI FAIL (respawn/segfault) | `dist-os/alpine-smoke-serial.log` |
| Debian framebuffer | QEMU monitor `screendump` | **PASS** — fullscreen Hit List, wallpaper behind controls | `debian-final-wp.png` (session artifacts) |
| VirtualBox boot | temp VM, VBoxVGA, BIOS DVD, headless, `screenshotpng` | **PASS** — fullscreen Hit List, no title bar/desktop | `aios-vbox.png` |
| Hyper-V | `Get-VMHost`, `Get-VMSwitch` | **BLOCKED** — "You do not have the required permission" | host permission, not an image failure |
| Windows VM launchers | `run_os.bat debian --vbox-headless` | **PASS** — VBox VM created/started; screenshot shows fullscreen Hit List | `runos-vbox.png`; `--hyperv` dry-run prints command, live run blocked by permissions |

Resources observed in guest: 2 CPUs (`smpboot: Total of 2 processors activated`), ~1.9 GB RAM (`Memory: 1969584K`), `virtio-vga` detected, `virtio_gpu` initialized with `-virgl` → software rendering. Low-resource WebKit flags applied: `WEBKIT_DISABLE_COMPOSITING_MODE=1`, `WEBKIT_DISABLE_DMABUF_RENDERER=1`.

## 5. Binary / asset integrity

| Test | Result |
| --- | --- |
| Wallpaper hash vs original commit `f4be04f` and attached zip | old HEAD `c751954d…` = corrupt; restored `5fc1ce60…` = clean |
| Clean assets restored | `aios-wallpaper.jpg`, `boot.gif`, `poster.jpg`, 30 `frame-*.png` from `home-assets.zip` |
| `.gitattributes` | `*.png`, `*.jpg`, `*.gif`, `*.ico` = binary; `*.sh`, `*.tmpl`, `*.env` = LF text |
| Debian base pin | `BASE_RELEASE=13.0` → `--distribution trixie`; `stable` removed |
| Stale binary check | ISO had shipped `dist/asaasinator` older than the shell CSS fix; rebuilt before final ISO |

## 6. Audit / security / performance (earlier in this cycle)

| Area | Result |
| --- | --- |
| 111 unit/flow tests incl. P0/P1/P2 regressions | PASS |
| Security sweep | IPC allow-list hardened, plugin loading fail-closed, credential file owner-only at creation, SQL injection parameterized, iframe sandbox verified |
| Logic review | version history, slugging, appSave validation, feed object payload, privacy KV wipe, retry predicate, provider defaults fixed |
| Performance | no long tasks; hottest UI function ~1.6 ms; one HttpClient per service; fetch caps intact |
| Docs consistency | README/HOW_TO_RUN/FULL_DOCS/ROADMAP/OS_BUILD/SUPPORT/LEGAL_PRIVACY updated; doc links 0 broken |

## 7. Known non-passing items

1. **Alpine GUI** — app segfaults on musl after the icon/libnotify fixes; paused on ROADMAP #29. Alpine remains a console/secondary flavor.
2. **Ctrl+K chip contrast** — light text on light pill in the wallpaper theme; minor cosmetic issue.
3. **Hyper-V** — not testable without elevated permissions.
4. **OS app pack** — terminal/news/mail not yet implemented; awaiting scope decision.
5. **Alpine image size** — now close to Debian; no longer the "small flavor".

## 8. Artifact index

- `docs/qa-report.html` — software QA report.
- `docs/AUDIT_2026-11-29.md` — earlier audit/fix record.
- `dist-os/*.iso`, `dist-os/*-smoke-serial.log` — images + serial evidence.
- Session temp artifacts: QEMU bisection logs (`qemu-diag/`), framebuffer PNGs (`debian-final-wp.png`, `aios-vbox.png`), serial logs.

All source commits through `07d9e5d` are pushed to `gitlab/main`.
