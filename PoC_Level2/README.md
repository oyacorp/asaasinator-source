# PoC Level 2 — bootable aSaaSinator kiosk

A reproducible proof-of-concept that remasters **TinyCorePure64 16.2** into a fullscreen, no-desktop kiosk booting straight into the existing aSaaSinator shell.

Everything new lives in this folder. The existing C# project is only consumed via `dotnet publish`; no existing source file is copied or modified. Branding comes from `flavor.env` (see `../OS_BUILD.md`, "Two OS tracks"), rendered by `scripts/brand.py` into the boot menu, kiosk profile, `os-release`, `issue` and `motd`. When `SHOW_REPO_LINK=false`, `brand.py` also strips `HOME_URL` from `os-release`. The default wallpaper is the same Arctic GPU image used by the Alpine and Debian flavors.

## What it does

1. Downloads and verifies every pinned artifact (checksums in `config/pins.sh`, `config/debs.json`).
2. Publishes `../AppHost.csproj` for `linux-x64`, self-contained, .NET 8.0.34 runtime pinned.
3. Extracts the Tiny Core ISO, unpacks `rootfs.gz`, and layers in:
   - the published single-file `aSaaSinator` binary
   - pinned Debian bookworm GTK/WebKit shared libraries needed by Photino
   - pinned llama.cpp server + a pinned TinyLlama GGUF model (offline)
   - three preloaded `.asaapp` examples and a seeded SQLite store
4. Repacks `rootfs.gz`, rebuilds a bootable ISO and converts it to qcow2.
5. Boots the ISO headless in QEMU and verifies the kiosk flow over the serial console.

## Build

From this directory, using Git Bash on Windows (or any POSIX shell with Python 3):

```bash
export PYTHON=/c/Users/SNFDFK/AppData/Local/Programs/Python/Python314/python.exe  # if python3 is unavailable
./build.sh
```

Outputs:

- `dist/asaasinator-PoC-Level2.iso`
- `dist/asaasinator-PoC-Level2.qcow2`
- `build/verify.log` — headless boot verification log

## Test interactively

```bash
./run-qemu.sh
```

This boots the ISO with 4096 MB RAM, SDL display and serial stdio. There is no window manager, taskbar or desktop — only the shell window.

## Headless verification

`build.sh` runs `scripts/verify.sh` automatically. To re-run:

```bash
PYTHON=... ./scripts/verify.sh /path/to/qemu-system-x86_64 dist/asaasinator-PoC-Level2.iso
```

It waits for these serial markers:

- `ASAASINATOR_BOOT_OK`
- `APPS=3` (three preloaded examples)
- `ASAASINATOR_LAUNCHED`
- `hostReady` from the shell
- `appResolved` for the Weather Now startup app

## File map

| Path | Purpose |
| --- | --- |
| `build.sh` | One-shot reproducible build + verify |
| `run-qemu.sh` | Interactive QEMU launcher |
| `config/pins.sh` | All versions, URLs and checksums |
| `config/debs.json` | Pinned Debian library packages with SHA-256 |
| `config/isolinux.cfg` | Kiosk boot entry with serial console |
| `config/bootlocal.sh` | Boots X, llama.cpp service and the shell kiosk |
| `config/xorg.conf` | Framebuffer X config, Zap/zoom disabled |
| `scripts/fetch.py` | Verified downloader |
| `scripts/iso.py` | ISO extract/rebuild preserving boot catalog |
| `scripts/cpio.py` | Tiny Core `rootfs.gz` unpack/pack (newc) |
| `scripts/deb_extract.py` | Extract pinned `.deb` libraries |
| `scripts/extract_tar.py` | Extract llama.cpp without symlink privileges |
| `scripts/seed_apps.py` | Seeds the three example apps into SQLite |
| `scripts/verify.py` / `verify.sh` | Headless QEMU verification |
| `build/`, `dist/`, `tools/` | Generated artifacts (gitignored) |

## Preloaded apps

- `weather-now.asaapp`
- `game-releases.asaapp`
- `crypto-pulse-instinct.asaapp`

The kiosk launches `asaasinator://weather-now.faketld` on first boot, so a real app is mounted immediately.

## Offline guarantee

Runtime needs no network: the model, example apps, shell and all native libraries are baked into `rootfs.gz`. The LLM catalog defaults to local/fixture entries in the kiosk context; cloud providers, if selected, would of course need network.

## Still manual / known limits

- QEMU is extracted from the pinned Windows installer with 7-Zip; on Linux, install QEMU via the distro package manager (the scripts detect `qemu-system-x86_64`).
- The llama.cpp service is started but the shell's Ollama adapter speaks the Ollama REST shape, not llama.cpp's native API; wiring that bridge is future work.
- Kiosk escape hardening is best-effort (no WM, DontZap/DontZoom). A hostile guest with physical/serial access is out of scope.
- The qcow2 is a conversion of the bootable ISO (CD media), not an installed disk with a writable persistent home; Tiny Core runs from RAM.
- Debian bookworm libraries are mixed with Tiny Core's glibc; verified by the boot test, but not a supported distro package setup.

## Pins

- TinyCorePure64: 16.2, SHA-256 `774a47b9…ad6`
- .NET runtime: 8.0.34
- QEMU: 11.1.0
- llama.cpp: b12800
- TinyLlama GGUF: SHA-256 `9fecc3b3…6a0`
- pycdlib: 1.14.0
