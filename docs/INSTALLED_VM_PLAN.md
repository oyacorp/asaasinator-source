# Installed (non-live) VM images — plan only

**Status: planned. Nothing in this document is implemented.** Both current AI/OS flavors ship **live** images: Alpine boots a diskless `apkovl` in tmpfs, and Debian boots a live-build `iso-hybrid`. This plan describes how to produce a second, **installed** artifact per flavor that can be copied to a virtual disk and booted repeatedly, with persistent state.

## Goals and non-goals

- **Goal:** `dist-os/<flavor>-<version>-<arch>-installed.{raw,qcow2}` for `alpine` and `debian`, booting straight into the Hit List kiosk session under QEMU/VirtualBox/other hypervisors, with changes surviving reboot.
- **Goal:** reuse the existing rendered overlay, branding, kiosk session, boot animation, boot sound, app binary and repo-link gating — no second source of truth.
- **Goal:** keep the live ISOs unchanged; installed images are an additional build target, not a replacement.
- **Non-goal (for now):** a graphical installer, disk encryption, cloud-init, UEFI-only images, automatic migration of live state, or a hosted image registry.

## Shared build changes (plan)

1. `os/build.sh` gains an explicit target, e.g. `./os/build.sh <flavor> --target live|installed|both` (default `live` so today's behavior is unchanged). The existing staging directory already renders all `*.tmpl` files, copies binary assets, strips `HOME_URL` when `SHOW_REPO_LINK=false`, copies flavor overlays, publishes `dist/asaasinator`, writes `ship.json` with `appControlsTheme=off`, and starts the container. Reuse that stage verbatim for both targets.
2. Pass `AIOS_TARGET=installed` into the container; each flavor's `container-build.sh` branches to its disk-image routine instead of its ISO routine. Existing `/work` native-ext4 staging and `--privileged` container run are prerequisites for loop devices and remain in place.
3. Output naming: `<FLAVOR_ID>-<FLAVOR_VERSION>-<ARCH>-installed.raw` plus an optional `qemu-img convert -O qcow2` companion. Keep ISO names as they are.
4. Shared first-boot layout: `/usr/local/bin/asaasinator`, `/usr/local/bin/ship.json`, `/usr/local/bin/kiosk-session.sh`, `/usr/share/aios/...`, `/etc/aios/flavor.env`, the `tc` kiosk user, and the same enabled services (`aios-kiosk` / equivalent, plus `aios-bootsound` on Alpine). All come from the already-rendered overlay.
5. Document the update path: replace `/usr/local/bin/asaasinator` and re-run the flavor's package upgrade (`apk upgrade` / `apt upgrade`); no in-guest self-updater in phase 1.

## Alpine installed image

**Approach (recommended):** build inside the existing Alpine builder container with `alpine-make-vm-image` if available in the pinned `BASE_RELEASE`; otherwise do it explicitly, since `mkimage` is famously absent from the Alpine repositories (the reason the live build uses `mkinitfs` + `xorriso`):

1. Create a sparse raw file (plan 2–4 GiB), `losetup` it, `sfdisk` a single bootable MBR partition, `mkfs.ext4`, mount at `/mnt/install`.
2. `apk --root /mnt/install --arch x86_64 --initdb add alpine-base linux-lts bash gtk+3.0 webkit2gtk-4.1 xvfb openbox xdotool alsa-utils syslinux` — the same package set as the live build plus a bootloader.
3. `cp -R /work/overlay/. /mnt/install/`, create the `tc` user, enable OpenRC services (`aios-kiosk`, `aios-bootsound`, dbus, local), write `/etc/apk/repositories` for post-boot upgrades.
4. Install Syslinux (`syslinux-install_update -i -a -m`) and write an `APPEND` line with `console=ttyS0,115200`, matching the live ISO. Optional phase-4 follow-up: GRUB + an EFI system partition for UEFI VMs.
5. `umount`, detach the loop device, optionally `qemu-img convert -O qcow2`.

**Why not the current apkovl tooling:** the live build deliberately packs everything into `aios.apkovl.tar.gz` for a tmpfs root; an installed image needs a real ext4 root with writable `/etc`, `/home` and app data instead.

## Debian installed image

**Approach (recommended):** reuse the same builder container and `debootstrap` rather than live-build, because `live-build --binary-images iso-hybrid` always produces a live filesystem:

1. Create the raw/qcow2 file, loop-partition it (single ext4 root; optional separate ESP in phase 4), mount at `/mnt/install`.
2. `debootstrap --arch amd64 stable /mnt/install <mirror>` then `chroot` and install `linux-image-amd64`, `grub-pc`, `systemd`, `dbus`, `xvfb`, `openbox`, `xdotool`, `alsa-utils`, `libwebkit2gtk-4.1-0`, `libgtk-3-0` — the same runtime packages the live image needs.
3. `cp -R /work/overlay/. /mnt/install/`, create the `tc` user, enable `aios-kiosk.service` (already added for the live image) and the boot-time hooks, set the serial console in `/etc/default/grub`, and run `update-grub` / `grub-install /dev/loopX`.
4. Configure apt sources for post-boot upgrades; optionally enable SSH only as an explicitly documented, disabled-by-default phase-4 feature.
5. Unmount and convert to qcow2.

**Alternative to evaluate in the spike:** `vmdb2` (Debian's official VM-image builder) could replace steps 1–4 with a YAML recipe, but only if it is available in the pinned stable release inside the container. Do not add a second build system unless it removes more code than it adds.

## Phases and acceptance criteria

| Phase | Scope | Acceptance |
| --- | --- | --- |
| 1. Research spike | Prove loop devices and `losetup`/`sfdisk`/`grub-install` work inside the privileged builder container (including WSL native-ext4 staging). Confirm `alpine-make-vm-image` / `vmdb2` availability. Decide BIOS-only vs UEFI and record the exact package lists. | Findings doc with working commands per flavor, a list of unavailable packages, and a chosen approach. No shipped artifact. |
| 2. Alpine installed MVP | Implement the `--target installed` path and Alpine disk-image build; boot it in QEMU. | Image boots to a login-less kiosk session, serial log contains `AIOS_HIT_LIST_READY`, branding/os-release correct, boot animation and wind sound work, `/etc` and app data survive a reboot. Live ISO still builds. |
| 3. Debian installed MVP | Same for Debian using debootstrap (or `vmdb2` if chosen). | Same acceptance as phase 2, plus `apt upgrade` works and the kiosk service starts after a normal systemd boot. |
| 4. Polish / VM UX | UEFI/ESP option, disk resize on first boot, keyboard/locale/timezone choices, optional SSH, `run_os.bat` / `os/run.sh` options to boot an installed image with an existing disk (not `-cdrom`), and image size reduction. | Both flavors boot under at least two hypervisors (QEMU + one other), first-boot questions are documented or scripted, and installed-image size is recorded. |
| 5. Release QA | Add installed-image E2E to `os/smoke-qemu.ps1` / a sibling script and to the pre-alpha checklist. | Fresh boot → marker; reboot → marker with app data intact; no repo URL in output when `SHOW_REPO_LINK=false`; docs and ROADMAP updated. |

## Risks and open questions

- **Container capabilities:** loop devices and bootloader installs need the already-used `--privileged` mode; on some CI hosts this is unavailable. Fallback is a VM-based builder.
- **WSL drvfs:** the existing native-ext4 staging fix is mandatory for installed builds; do not regress it.
- **Bootloader choice:** BIOS/MBR is simplest and matches current QEMU smoke tests; UEFI support adds an ESP and different GRUB/Syslinux setup. Decide in phase 1.
- **Persistence boundary:** app data lives under the `tc` user's data dir; decide exactly which files are wiped by Privacy → Wipe and which survive a flavor upgrade.
- **Writable install dir:** installed images make `/usr/local/bin` writable by root, which reinforces the existing **required** plugin allow-list; keep plugins fail-closed.
- **Image size:** installed roots will be larger than the live ISOs; set a target (plan 1.5–2.5 GiB raw) and measure before promising a number.
- **Updates:** no self-updater in phase 1; document the manual package + binary replacement flow to avoid stale security fixes.
- **Autologin / kiosk security:** keep the kiosk account unprivileged; do not enable passwordless root or SSH by default.

## Documentation to update when implemented

- `OS_BUILD.md` — new output names, `--target` flag, installed-image boot command.
- `README.md` / `docs/HOW_TO_RUN.md` — installed image vs live ISO comparison and update path.
- `docs/ROADMAP.md` — mark the installed-image item shipped.
- `docs/qa-report.html` — add installed-image E2E rows.
