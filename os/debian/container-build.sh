#!/usr/bin/env bash
# Runs inside the aSaaSinator AI/OS builder container. Uses live-build to produce the ISO.
set -euo pipefail

: "${FLAVOR_ID:?}" "${FLAVOR_VERSION:?}" "${ARCH:?}"
MODE="${MODE:-all}"   # base | shell | all

WORK=/work
OUT=/out
mkdir -p "$WORK/lb"
cd "$WORK/lb"

# BASE_RELEASE is the upstream point release used for compatibility;
# live-build needs the matching codename. Pin it instead of following "stable".
case "$BASE_RELEASE" in
  12*) DEBIAN_SUITE=bookworm ;;
  13*) DEBIAN_SUITE=trixie ;;
  *)   DEBIAN_SUITE="$BASE_RELEASE" ;;
esac

# O3: installer-enabled ISO for VDI/VHDX installs (off by default).
INSTALLER_MODE="none"
if [ "${AIOS_WITH_INSTALLER:-0}" = "1" ]; then
  INSTALLER_MODE="live"
fi
# A shell-only rebuild reuses the base layer: no config regeneration.
if [ "$MODE" != "shell" ]; then
# shellcheck disable=SC2086
lb config \
  --debian-installer "$INSTALLER_MODE" \
  --distribution "$DEBIAN_SUITE" \
  --architectures "$ARCH" \
  --binary-images iso-hybrid \
  --apt-recommends false \
  --iso-volume "aSaaSinator AI/OS" \
  --iso-publisher "aSaaSinator" \
  --iso-application "aSaaSinator AI/OS" \
  --bootappend-live "boot=live components loglevel=7 console=tty0 console=ttyS0,115200 aios.hitlist"

if [ -d /src/os/debian/config ]; then
  cp -R /src/os/debian/config/. config/
fi
# A CRLF checkout makes apt look for "package\r" - strip CR from package lists.
find config/package-lists -type f -exec sed -i 's/\r$//' {} \; 2>/dev/null || true
cp -R "$WORK/overlay/." config/includes.chroot/
mkdir -p config/hooks/live
if [ -d /src/os/debian/hooks ]; then
  cp /src/os/debian/hooks/* config/hooks/live/
fi

# O2: the preseed late_command copies from /cdrom/aios - stage that payload on
# the ISO so an install actually contains the shell, kiosk units and apps.
mkdir -p config/includes.binary/aios
cp /work/overlay/usr/local/bin/asaasinator config/includes.binary/aios/ 2>/dev/null || true
cp -R /work/overlay/usr/local/bin/assets config/includes.binary/aios/assets 2>/dev/null || true
mkdir -p config/includes.binary/aios/system-apps
for pkg in /src/system-apps/*/*.asaapp; do
  [ -f "$pkg" ] && cp "$pkg" config/includes.binary/aios/system-apps/
done
cp -R /work/overlay/etc/systemd/system config/includes.binary/aios/systemd 2>/dev/null || true
cp -R /work/overlay/etc/xdg/openbox config/includes.binary/aios/openbox 2>/dev/null || true
cp -R /work/overlay/usr/local/bin config/includes.binary/aios/usr-local-bin 2>/dev/null || true
cp /work/overlay/usr/share/backgrounds/aios-wallpaper.jpg config/includes.binary/aios/ 2>/dev/null || true
cp /work/overlay/usr/share/bootsound/wind.wav config/includes.binary/aios/ 2>/dev/null || true
if [ -f /src/os/preseed/preseed.cfg ]; then
  cp /src/os/preseed/preseed.cfg config/includes.binary/preseed.cfg
fi

# Installer mode is a config-level switch: when it flips, cached binary/installer
# stamps from the other mode must not be reused (lb build would otherwise skip
# straight to an ISO of the previous kind).
INSTALLER_MODE_FILE="$WORK/.installer-mode"
PREV_INSTALLER_MODE="$(cat "$INSTALLER_MODE_FILE" 2>/dev/null || echo none)"
if [ "$INSTALLER_MODE" != "$PREV_INSTALLER_MODE" ]; then
  echo "[build] installer mode $PREV_INSTALLER_MODE -> $INSTALLER_MODE: clearing binary/installer stages"
  rm -rf binary installer .build/binary* .build/installer* 2>/dev/null || true
  echo "$INSTALLER_MODE" > "$INSTALLER_MODE_FILE"
fi

if [ "$INSTALLER_MODE" = "live" ]; then
  # Bootloader includes changed: force those binary stages (and the ISO repack)
  # to rerun instead of reusing stamps from a previous config.
  rm -rf .build/binary_grub* .build/binary_syslinux .build/binary_includes .build/binary_iso .build/binary_checksums .build/binary_bootloader_splash .build/binary_chroot .build/binary_rootfs 2>/dev/null || true
  # Default-boot the installer (unattended via preseed) on installer ISOs; the
  # live entries stay selectable. Our custom bootloader files shadow the ones
  # live-build generates, so the install entries are appended here explicitly.
  GRUB_CFG="config/includes.binary/boot/grub/grub.cfg"
  if [ -f "$GRUB_CFG" ]; then
    printf '\nmenuentry "Install aSaaSinator AI/OS" --hotkey=i {\n\tlinux\t/install/vmlinuz auto=true preseed/file=/cdrom/preseed.cfg priority=critical console=tty0 console=ttyS0,115200\n\tinitrd\t/install/initrd.gz\n}\nset default=3\n' >> "$GRUB_CFG"
  fi
  ISO_CFG="config/includes.binary/isolinux/live.cfg"
  if [ -f "$ISO_CFG" ]; then
    sed -i 's/\r$//; s/menu default//' "$ISO_CFG"
    printf '\nlabel install\n\tmenu label ^Install aSaaSinator AI/OS\n\tmenu default\n\tlinux /install/vmlinuz\n\tinitrd /install/initrd.gz\n\tappend auto=true preseed/file=/cdrom/preseed.cfg priority=critical console=tty0 console=ttyS0,115200\n' >> "$ISO_CFG"
  fi
fi
fi

if [ "$MODE" = "base" ]; then
  echo "[build] base layer: bootstrap + chroot only"
  lb bootstrap
  lb chroot
  echo "[build] base layer ready"
  exit 0
fi

if [ "$MODE" = "shell" ]; then
  if [ ! -d chroot ]; then
    echo "[ERROR] no base chroot found; run: ./build.sh debian base" >&2
    exit 1
  fi
  echo "[build] shell layer: swapping the app + overlay into the base chroot"
  cp -R "$WORK/overlay/." chroot/
  chmod +x chroot/usr/local/bin/asaasinator 2>/dev/null || true
  for f in chroot/usr/local/bin/kiosk-session.sh chroot/usr/local/bin/kiosk-fallback.sh chroot/usr/local/bin/aios-boot-anim chroot/usr/local/bin/aios-identity chroot/usr/local/bin/aios-brand chroot/usr/local/bin/aios-bootsound; do
    [ -f "$f" ] && chmod +x "$f"
  done
  find chroot/etc/systemd/system -name '*.service' -exec chmod 644 {} \; 2>/dev/null || true
  lb binary
else
  lb build
fi

# shellcheck disable=SC2086
cp live-image-*.iso "$OUT/asaasinator-$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
