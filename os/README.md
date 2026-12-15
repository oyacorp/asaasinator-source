# AI/OS bootable flavors

For the short, exact-command build guide (including why a container runtime is required), see **[OS_BUILD.md](../OS_BUILD.md)** at the repository root. This file describes the layout and internals.

This folder builds bootable ISO images that start aSaaSinator fullscreen in a minimal kiosk session. The product name is **aSaaSinator**; the OS logo says **AI/OS** and running text uses **AIOS**. There is deliberately **no Ollama** in the base image and **no secrets or API keys** are baked in.

Two flavors are defined:

| Flavor | Base | Builder | Primary |
| --- | --- | --- | --- |
| `alpine` | Alpine Linux | `mkimage` profile + apkovl | yes |
| `debian` | Debian stable | `live-build` config + hooks | no |

## Layout

- `flavors/<flavor>/flavor.env` — the only file you need to edit for branding: `FLAVOR_ID`, `FLAVOR_NAME`, `FLAVOR_VERSION`, `BASE_DISTRO`, `BASE_RELEASE`, `ARCH`, `BOOT_SPLASH_TEXT`, `ACCENT_HEX`, `WALLPAPER`, `DEFAULT_LAUNCH` (`shell` or `devbrowser`) and `HOSTNAME`.
- `common/overlay/**/*.tmpl` — shared kiosk session, autologin, `os-release`, issue, motd, GRUB theme, wallpaper and branding hooks. Templates are rendered with `envsubst`. Non-template files under `common/overlay/` (the default wallpaper JPG, the Openbox autostart) are copied into the image verbatim.
- `alpine/` — Dockerfile, mkimage profile and apkovl assembly.
- `debian/` — Dockerfile, live-build config and chroot hooks.
- `scripts/brand.sh` — re-applies branding after a base upgrade (idempotent).
- `scripts/autorelease.sh` — CI base-release watcher and release publisher.

## Build

Requirements on the host: `bash`, `gettext-base` (`envsubst`) and either Docker or Podman.

```bash
# From the repository root: publish the software binary first.
./build-single.sh linux-x64

# Then build an ISO (uses the published dist/asaasinator).
./os/build.sh alpine
./os/build.sh debian
```

Output: `dist-os/<FLAVOR_ID>-<FLAVOR_VERSION>-<ARCH>.iso`. Changing only `flavor.env` and rebuilding changes the name, accent, splash, hostname and default launch target.

## Boot in QEMU

```bash
qemu-system-x86_64 -m 2048 -cdrom dist-os/alpine-1.0.0-x86_64.iso -boot d
```

The serial console emits `AIOS_HIT_LIST_READY` once the Hit List is up; the autorelease smoke test checks that marker.

## Re-branding after an upgrade

```bash
./os/scripts/brand.sh alpine                 # writes /etc/os-release, issue, motd, hostname, GRUB, wallpaper, accent
./os/scripts/brand.sh alpine --dry-run       # print what would change
./os/scripts/brand.sh alpine --root=/mnt/root # useful for testing a chroot
```

Hooks are installed in the image: Alpine runs `/etc/local.d/aios-brand.start` at boot, Debian runs the `DPkg::Post-Invoke` entry in `/etc/apt/apt.conf.d/99aios-brand`.

## Autorelease

`.github/workflows/autorelease.yml` runs daily and on manual dispatch. `os/scripts/autorelease.sh` compares `BASE_RELEASE` with the latest Alpine stable release and Debian stable point release. A newer base bumps `BASE_RELEASE` and patches `FLAVOR_VERSION`, builds the ISO, runs the headless QEMU smoke test, computes sha256 and creates a GitHub release. A failed smoke test opens an issue instead of releasing. `GH_TOKEN` comes from GitHub Actions; nothing is stored in the repo.

```bash
./os/scripts/autorelease.sh --dry-run
# For an offline check, set ASAASINATOR_LATEST_ALPINE / ASAASINATOR_LATEST_DEBIAN
# to a fake version and re-run with --dry-run.
```
