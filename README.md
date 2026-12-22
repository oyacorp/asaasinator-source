# aSaaSinator AI/OS

A modular **AI-OS** desktop shell built with **C# / .NET 8 + Photino.NET**. The product name is **aSaaSinator AI/OS** (short form **aSaaSinator**); no upstream distro branding. It asks one of 15 cloud LLMs for a micro-app manifest (HTML + CSS + JS + a data strategy), executes every network request natively in C# (CORS-free), and mounts the result without reloading the shell.

---

## Related repositories

- [Desktop app downloads](https://gitlab.com/th3.sniff/asaasinator-release): Desktop app downloads and installers.
- [AI/OS image](https://gitlab.com/th3.sniff/asaasinator-os): Bootable Debian AI/OS image and torrent.

## Standalone Distribution

Standalone **software** download from the `asaasinator-release` GitLab project. **Not an operating system image;** it is a single-file desktop app for Windows and Linux. **Not self-contained** — requires the system WebView/WebKit runtime.

### Per-Platform Requirements

| Platform | Required Runtime | Installation |
|----------|-----------------|--------------|
| **Linux (x86_64 / arm64)** | glibc 2.38+ (Debian 13+, Ubuntu 24.04+, Fedora 39+), GLIBCXX 3.4.31+, WebKit2GTK 4.1 (`libwebkit2gtk-4.1-0`, `webkit2gtk4.1`, `webkit2gtk-4.1`) | `./install.sh` installs missing deps |
| **Windows (x64 / arm64)** | Microsoft Edge WebView2 (Evergreen) | <https://developer.microsoft.com/microsoft-edge/webview2/>; message box if missing |

### One-Line Install

- **Linux**: `bash ./install.sh`
- **Windows**: unzip, run `asaasinator.exe`

---

## aSaaSinator AI/OS (bootable image)

A Debian-13-based kiosk OS that boots straight into the fullscreen shell as `aSaaSinator AI/OS`. Xorg + Openbox only (no Wayland/cage/seatd). Default kiosk user **`sicarii`**, hostname `aSaaSinator`, `/etc/os-release` `NAME=aSaaSinator AI/OS`, ISO `dist-os/asaasinator-aios-1.0.0-amd64.iso`, ISO volume label `aSaaSinator AI/OS`. No upstream distro branding anywhere a user can see (license attribution preserved; `ID_LIKE=debian` + upstream package/repo URLs kept for compatibility; kernel version string cannot be renamed without rebuilding a custom kernel). 15 first-party + login-screen `.asaapp` system apps under `/usr/share/aios/system-apps/`. Login screen (shell-style `.asaapp`, no native GUI). See **OS_BUILD.md**.

Build ISO default **QEMU**; VirtualBox/Hyper-V opt-in. See `os/run.sh`, `os/run.bat`, `os/run-vm.ps1`, `run_os.bat`. **QEMU audio**: `-audiodev pa,id=snd -device intel-hda -device hda-duplex,audiodev=snd` (Windows: `dsound`). Boot splash `aSaaSinator AI/OS`; boot animation + wind sound on aSaaSinator AI/OS.

---

## Shell Modes

Boots into **Hit List** home screen; **Ctrl K** omnibox; **Developer mode** `Ctrl Shift D`. Persists in `localStorage`. See docs.

---

## Shipping

```bash
./ship.sh --launch=shell        # zip opens on Hit List (default)
./ship.sh --launch=devbrowser   # full workbench
ship.bat --launch=devbrowser    # Windows
```

Produces `dist/asaasinator-<version>-<rid>-<launch>.zip`. Delete `ship.json` to fall back to `shell`. `--launch=...` / `ASAASINATOR_LAUNCH` overrides. See **docs/PLATFORMS.md**.

---

## Pushing Everything to GitLab: `push-all.sh`

One command pushes main + clean source + software dist + OS image:

```bash
./push-all.sh                 # push everything; rebuild aSaaSinator AI/OS ISO
./push-all.sh --skip-iso      # push everything; skip slow ISO rebuild
SKIP_ISO=1 ./push-all.sh
GITLAB_USER=th3.sniff ./push-all.sh
```

It will:
1. commit pending changes + push `asaasinator` to `gitlab/main`;
2. re-export clean source (no generated artifacts) → `asaasinator-source`;
3. rebuild single-file binaries + stage `ship.json`, `run.sh`/`run.bat`, `install.sh`/`install.bat`, `install-mac.sh`, `uninstall.sh`/`uninstall.bat`, `native-probe.sh`, system apps, README, icon → `asaasinator-release`;
4. rebuild `dist-os/asaasinator-aios-1.0.0-amd64.iso` (WSL2+Docker) + push (Git LFS) → `asaasinator-os`.

Repos: `th3.sniff/asaasinator`, `th3.sniff/asaasinator-source`, `th3.sniff/asaasinator-release`, `th3.sniff/asaasinator-os`. Uses `git`, `dotnet`, `unzip`, `wsl.exe`/Docker for ISO. On Windows run from Git Bash. **Repo visibility unchanged.** See **docs/PUSH_ALL.md**. (GitHub `origin` is suspended; this targets `gitlab`.)

---

## Highlights

- Seeded storefront; `.asaapp` import/export; saved `.asaworkspace`; offline random builder; sandboxed iframe `postMessage` RPC; private browser tab; `asaasinator://` URIs; SQLite + DuckDB; OS-credential keys; `AssemblyLoadContext` plugins; retry with backoff.
- 16 `.asaapp` system apps incl. login-screen on OS.
- All OS access via `sysCall` → `SystemAppService`; no second mechanism.
- Linux system apps: `scrot`, `xclip`, `xdotool`.
- **Floating assistant** (Windows/Linux/macOS desktop): `./asaasinator --assistant` opens a compact always-on-top window over your normal desktop - the first software-version deliverable of native app management. It never replaces your OS shell.
