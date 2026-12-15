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
INSTALLER_ARG=""
if [ "${AIOS_WITH_INSTALLER:-0}" = "1" ]; then
  INSTALLER_ARG="--debian-installer live"
fi
# A shell-only rebuild reuses the base layer: no config regeneration.
if [ "$MODE" != "shell" ]; then
# shellcheck disable=SC2086
lb config \
  $INSTALLER_ARG \
  --distribution "$DEBIAN_SUITE" \
  --architectures "$ARCH" \
  --binary-images iso-hybrid \
  --debian-installer false \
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
