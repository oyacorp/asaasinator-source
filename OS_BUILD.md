# OS_BUILD — build the aSaaSinator AI/OS kiosk image

This is the quick, complete guide to building the bootable **AI/OS** image. The image boots straight into aSaaSinator's **Hit List** (or the dev workbench if you choose that default). **aSaaSinator AI/OS** (no upstream distro branding; `ID_LIKE=debian` + upstream package/repo URLs kept for compatibility; kernel version can't be renamed without a custom kernel). Two flavors remain in-tree: **aSaaSinator AI/OS (Debian-13 base, GUI target, default)** and **Alpine** (console/secondary, paused; musl GUI segfaults). One source tree, one set of branding files, one build command per flavor.

All commands start at the repository root.

## 1. What you need

| Tool | Why |
| --- | --- |
| `bash` | runs the build scripts |
| `dotnet` 8+ SDK | publishes the aSaaSinator single-file binary embedded in the ISO |
| `gettext-base` (`envsubst`) | renders branding into the kiosk templates |
| **Docker or Podman** | provides the correct Linux distro build environment |
| `qemu-system-x86_64` (optional) | boots the ISO to check it locally |

On Windows, use **Git Bash**. `build-single.sh` and `os/build.sh` are Bash scripts. The Android APK builds are separate; see `android/README.md`.

### Why Docker or Podman are required

An ISO is not built with Windows tools. It needs a real Linux environment with the target distribution's own packaging tools:

- **aSaaSinator AI/OS (Debian-13 base):** `live-build`, `debootstrap`, `xorriso`, GRUB/isolinux.
- **Alpine (secondary/paused):** `mkimage`, `apk`, `syslinux`, `xorriso`, `squashfs-tools`.

Those tools use chroot, mount namespaces, Unix permissions, symlinks and distro-specific package repositories. They only run correctly on Linux, typically as root, and would otherwise have to be installed directly on your computer. A container gives an isolated, reproducible build environment: `os/build.sh` builds a small image from `os/alpine/Dockerfile` or `os/debian/Dockerfile`, mounts the repo read-only plus the output directory, and runs the flavor's `container-build.sh` inside it. Nothing is installed on your host.

**Podman** is a rootless alternative to Docker — no daemon, better isolation, often preferred on developer machines. Some `live-build`/`mkimage` steps need elevated privileges or user namespaces, so a rootful container or `--privileged` may be needed depending on host configuration. GitHub Actions uses Docker.

> Building requires Docker or Podman. On Windows, run from Git Bash with **Docker Desktop**; building the ISO from a `/mnt/<drive>` path needs a native Linux path for debootstrap, so on Windows it is typically run inside **WSL2 + Docker** (e.g. `wsl.exe -d Debian -- ./os/build.sh debian`). `push-all.sh` automates this.

## 2. Publish the app binary

Both flavors embed the same self-contained binary produced by the existing software build:

```bash
./build-single.sh linux-x64
```

Output: `dist/asaasinator`. `os/build.sh` will run this for you if the file is missing.

## 3. Build an ISO

```bash
./os/build.sh debian    # aSaaSinator AI/OS (Debian-13 base, default)
./os/build.sh alpine   # Alpine secondary
```

Output files:

```
dist-os/asaasinator-aios-1.0.0-amd64.iso          # aSaaSinator AI/OS (Debian-13 base)
dist-os/alpine-1.0.0-x86_64.iso        # Alpine secondary
```

If the builder image does not exist yet, `os/build.sh` builds it from `os/<flavor>/Dockerfile` on first use. Subsequent builds reuse it.

What happens inside `os/build.sh`:

1. loads `os/flavors/<flavor>/flavor.env`;
2. renders `os/common/overlay/**/*.tmpl` with `envsubst`;
3. copies the flavor overlay (autologin, package hooks) and the published binary into a staging overlay;
4. builds or reuses the container image;
5. runs the flavor's in-container builder (`mkimage` for Alpine, `live-build` for the aSaaSinator AI/OS Debian-13 base);
6. writes `dist-os/asaasinator-<FLAVOR_ID>-<FLAVOR_VERSION>-<ARCH>.iso` (aSaaSinator AI/OS → `asaasinator-aios-1.0.0-amd64.iso`).

The image also writes `ship.json` next to the binary with `appControlsTheme:"off"`, so an app cannot restyle the kiosk desktop. `DEFAULT_LAUNCH` from `flavor.env` selects the first mode. No Ollama, no API keys and no secrets are baked into the image.

## 4. Boot it

```bash
qemu-system-x86_64 -m 2048 \
  -cdrom dist-os/asaasinator-aios-1.0.0-amd64.iso -boot d
```

Same command with your ISO filename. In the OS build you get autologin and a fullscreen kiosk session with:

- taskbar, app switcher and badges always on;
- phone-style Hit List home;
- Ctrl+K omnibox for building/opening apps.

The serial console emits `AIOS_HIT_LIST_READY` once the shell is up; that is what the headless release smoke test checks.

## 5. Branding

The only file to edit per flavor is:

```
os/flavors/debian/flavor.env    # aSaaSinator AI/OS (default)
os/flavors/alpine/flavor.env    # secondary
```

Available fields: `FLAVOR_ID`, `FLAVOR_NAME`, `FLAVOR_VERSION`, `BASE_DISTRO`, `BASE_RELEASE`, `ARCH`, `BOOT_SPLASH_TEXT`, `ACCENT_HEX`, `WALLPAPER`, `DEFAULT_LAUNCH` (`shell` or `devbrowser`) and `HOSTNAME`.

Change a value, rebuild, and the new name, accent, splash, hostname and default launch target appear in the ISO. aSaaSinator AI/OS sets `FLAVOR_NAME=aSaaSinator AI/OS`, `BOOT_SPLASH_TEXT=aSaaSinator AI/OS`, `ID=aios`, `HOSTNAME=aSaaSinator`, `ID_LIKE=debian`, kiosk user `sicarii`. `DEFAULT_LAUNCH=devbrowser` boots into the full workbench instead of the Hit List.

The default desktop background is `os/common/overlay/usr/share/backgrounds/aios-wallpaper.jpg` (the ninja arctic-GPU scene, 1920×1080). It is installed at each flavor's `WALLPAPER` path, set as the root background by the Openbox autostart, and shown by the GRUB boot theme. The original generated SVG stays installed as `/usr/share/backgrounds/aios-wallpaper-fallback.svg`. Replace the JPG to change the wallpaper everywhere.

### Boot animation

A short animated hero loop plays while the kiosk session starts. The source is the animated `usr/share/aios/boot-anim/boot.gif` (copied from `asaasinator-boot.gif` at the repo root). feh only renders the first frame of a GIF, so the player uses a PNG-8 frame sequence extracted from it; `os/common/overlay/usr/share/aios/boot-anim/` holds those 30 frames plus `poster.jpg`. After swapping the GIF, regenerate the frames with `./os/scripts/make-boot-frames.sh` (needs ffmpeg on the build machine only). It is deliberately light for weak machines: 30 frames at 480x270 (~1.6 MB total), played forward at 10 fps, looped twice, no reverse ping-pong. The player is `os/common/overlay/usr/local/bin/aios-boot-anim`, launched from the kiosk session; feh (already installed by both flavors) does the playback, so there is no new runtime package and no Plymouth. When feh or the frames are missing the player exits silently, and the still `usr/share/aios/boot-anim/poster.jpg` carries the branding as the resting background.

Boot sound plays `/usr/share/bootsound/wind.wav` with `aplay` alongside the animation. **aSaaSinator AI/OS (Debian-13)** enables `aios-bootsound.service` (systemd; `/etc/systemd/system/aios-bootsound.service`). Alpine uses OpenRC `os/common/overlay/etc/init.d/aios-bootsound`. Silent on any audio failure.

What each boot stage can show:

| Stage | Mechanism | Animation? |
| --- | --- | --- |
| BIOS boot menu (isolinux/syslinux) | aSaaSinator AI/OS custom `isolinux.cfg` + `menu.cfg` | No - still image only |
| UEFI / installed GRUB menu | `os/debian/config/includes.binary/boot/grub/*` + `os/common/overlay/usr/share/grub/themes/aios` | No - aSaaSinator AI/OS title + still wallpaper |
| Kernel + initramfs (`quiet splash` on the cmdline) | nothing today - neither image ships Plymouth | No; if Plymouth is added later it can take the same PNG frame sequence as a theme |
| Kiosk session start (X + Openbox) | `aios-boot-anim` via feh | **Yes** - frames extracted from `boot.gif` |

The hero loop source is `asaasinator-boot.gif` at the repo root (480x270, 10 fps, 3 s); export a copy separately if the site needs it — nothing is checked into `landing/`. Boot uses the frames in `usr/share/aios/boot-anim/`; isolinux and GRUB still show a still image because neither can animate a GIF, and feh can only render its first frame.

To re-apply branding after a base-system update, without rebuilding the ISO:

```bash
./os/scripts/brand.sh debian                  # on the running system
./os/scripts/brand.sh debian --dry-run        # print changes without writing
./os/scripts/brand.sh debian --root=/mnt/root # target a mounted chroot
```

`brand.sh` is idempotent: running it twice leaves identical files. It logs to `/var/log/asaasinator-brand.log`. aSaaSinator AI/OS hooks via `/etc/apt/apt.conf.d/99aios-brand`; `/usr/local/bin/aios-brand`.

## 6. Automated releases

`.github/workflows/autorelease.yml` runs daily and on manual dispatch. `os/scripts/autorelease.sh` compares each `BASE_RELEASE` with the latest Alpine stable release and Debian stable point release. On a change it bumps `BASE_RELEASE` and patches `FLAVOR_VERSION`, builds the ISO, runs the headless QEMU smoke test, computes sha256 and creates a GitHub release. A failed smoke test opens an issue instead of releasing. `GH_TOKEN` comes from GitHub Actions; nothing is stored in the repo.

Preview locally:

```bash
./os/scripts/autorelease.sh --dry-run
# offline check with a fake base version:
ASAASINATOR_LATEST_ALPINE=3.99 ./os/scripts/autorelease.sh --dry-run
```

## 7. Boot an already-built image

From the repo root, `os/run.sh` (Linux/macOS) or `os\run.bat` (Windows) boots the **default flavor** in QEMU. The default is `debian` (aSaaSinator AI/OS) in `os/flavors/default.env`; pass a flavor name to override it, and `--dry-run` prints the command without starting QEMU.

```bash
./os/run.sh                 # debian / aSaaSinator AI/OS
./os/run.sh debian          # explicit flavor
./os/run.sh --dry-run
```

On Windows, use `os\run.bat debian` (or the repo-root convenience wrapper `run_os.bat debian`, which forwards all arguments to it):

```bat
run_os.bat debian
run_os.bat alpine --dry-run
```

The scripts use the bundled QEMU from `PoC_Level2/tools/qemu/` when present, otherwise `qemu-system-x86_64` from `PATH`. The ISO must already exist in `dist-os/`.

Windows `run_os.bat` / `os\run.bat` also accept `--vbox`, `--vbox-headless` and `--hyperv`. These create (once) and start a VM named `aios-<flavor>-<version>` with 2 GB RAM, 2 CPUs and the ISO attached as a DVD; `os/run-vm.ps1` contains the VirtualBox/Hyper-V commands. Hyper-V requires an elevated session. `os/run.sh` accepts `--vbox` on Linux.


## 8. OS tracks

`os/` is the maintained aSaaSinator AI/OS image line: **aSaaSinator AI/OS (Debian-13 base, `live-build`, default, GUI target)** + Alpine secondary. Flavors in `os/flavors/<flavor>/flavor.env`. Currently produce **live** images; installed VDI/VHDX/VDI variants via `os/build-vdi.sh` + `os/build-vhdx.ps1` + `os/preseed/preseed.cfg`. See `docs/PUSH_ALL.md`. A non-live, installable VM image variant for both flavors is planned (not implemented) in [INSTALLED_VM_PLAN.md](docs/INSTALLED_VM_PLAN.md).

`PoC_Level2/` is the earlier TinyCorePure64 kiosk experiment. It now uses the same idea: `PoC_Level2/flavor.env` holds `FLAVOR_NAME`, `BOOT_SPLASH_TEXT`, `ACCENT_HEX`, `HOSTNAME` and `WALLPAPER`, and `PoC_Level2/scripts/brand.py` renders one set of templates into `os-release`, `issue`, `motd`, the isolinux boot menu and the kiosk boot profile. Its default wallpaper is the same Arctic GPU image used by the Alpine and Debian flavors (`os/common/overlay/usr/share/backgrounds/aios-wallpaper.jpg`). Rebuild the PoC with `cd PoC_Level2 && ./build.sh`; it remains an experiment, not a second product line.

## 9. Related files

- `os/README.md` — architecture and layout of the `os/` folder.
- `docs/PUSH_ALL.md` — `push-all.sh` one-command GitLab push.
- `REBRANDING_PLAN.md` — brand rename map + limits.
- `docs/PLATFORMS.md` — supported platforms + smoke testing.
- `docs/FULL_DOCS.md` §4b — how the in-page windowing works.
- `docs/HOW_TO_RUN.md` — software builds and daily usage.
- `CHANGELOG.md` — release history.

## Two-layer builds: base and shell

The image is built from two layers so iterating on the shell never rebuilds Debian:

```bash
./os/build.sh debian base     # Debian + packages + system config -> cached chroot
./os/build.sh debian shell    # swap app binary + overlay into the cached chroot, repack -> ISO
./os/build.sh debian          # all: base + shell in one run (what a release uses)
./os/build.sh debian --clean  # discard the cached tree first
```

- **Base layer** (`base`): package lists, hooks, system configuration, fonts. Changes rarely.
  `lb bootstrap` + `lb chroot` only, no ISO.
- **Shell layer** (`shell`): the published `dist/asaasinator` binary, `system-apps/*.asaapp`,
  kiosk scripts, openbox config, systemd units. It is copied straight into the prepared chroot
  and only `lb binary` runs, so a shell change costs minutes, not a full Debian rebuild.
- The build tree (`os/build/<flavor>` or `~/aios-build/<flavor>` under WSL) is kept between runs;
  `--clean` starts over.

For testing the shell without any ISO work see [os/testing/README.md](os/testing/README.md):
`./os/testing/deploy-shell.ps1 -Build` deploys the shell layer into the Debian test VM.
