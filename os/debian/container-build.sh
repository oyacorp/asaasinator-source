#!/usr/bin/env bash
# Runs inside the aSaaSinator AI/OS builder container. Uses live-build to produce the ISO.
set -euo pipefail

: "${FLAVOR_ID:?}" "${FLAVOR_VERSION:?}" "${ARCH:?}"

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

lb config \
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
cp -R "$WORK/overlay/." config/includes.chroot/
mkdir -p config/hooks/live
if [ -d /src/os/debian/hooks ]; then
  cp /src/os/debian/hooks/* config/hooks/live/
fi

lb build

# shellcheck disable=SC2086
cp live-image-*.iso "$OUT/$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
