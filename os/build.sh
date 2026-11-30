#!/usr/bin/env bash
# Build a bootable AI/OS ISO for one flavor, inside a container.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

usage() {
  echo "Usage: ./build.sh <alpine|debian>" >&2
  echo "  Builds dist-os/<FLAVOR_ID>-<FLAVOR_VERSION>-<ARCH>.iso" >&2
}

FLAVOR="${1:-}"
if [ -z "$FLAVOR" ] || [ "$FLAVOR" = "-h" ] || [ "$FLAVOR" = "--help" ]; then usage; exit 0; fi
ENV_FILE="flavors/$FLAVOR/flavor.env"
if [ ! -f "$ENV_FILE" ]; then echo "[ERROR] unknown flavor: $FLAVOR" >&2; usage; exit 1; fi

# shellcheck disable=SC1090
. "$ENV_FILE"
: "${FLAVOR_ID:?missing FLAVOR_ID}"
: "${FLAVOR_VERSION:?missing FLAVOR_VERSION}"
: "${ARCH:?missing ARCH}"
: "${BASE_RELEASE:?missing BASE_RELEASE}"
: "${DEFAULT_LAUNCH:?missing DEFAULT_LAUNCH}"
case "$DEFAULT_LAUNCH" in shell|devbrowser) ;; *) echo "[ERROR] DEFAULT_LAUNCH must be shell or devbrowser" >&2; exit 1 ;; esac
export FLAVOR_ID FLAVOR_NAME FLAVOR_VERSION BASE_DISTRO BASE_RELEASE ARCH \
  BOOT_SPLASH_TEXT ACCENT_HEX WALLPAPER DEFAULT_LAUNCH HOSTNAME

if ! command -v envsubst >/dev/null 2>&1; then
  echo "[ERROR] envsubst not found (install gettext-base)." >&2
  exit 1
fi
CONTAINER="$(command -v podman || command -v docker || true)"
if [ -z "$CONTAINER" ]; then
  echo "[ERROR] neither podman nor docker was found." >&2
  exit 1
fi

OUT="../dist-os"
mkdir -p "$OUT"
ISO="$OUT/$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
STAGE="build/$FLAVOR_ID-$FLAVOR_VERSION"
# WSL drvfs mounts (/mnt/<letter>) cannot do the device nodes / bind mounts
# debootstrap needs, so keep the build tree on a native ext4 path there.
case "$PWD" in
  /mnt/[a-zA-Z]/*) STAGE="$HOME/aios-build/$FLAVOR_ID-$FLAVOR_VERSION-$$" ;;
esac
case "$STAGE" in
  /*) STAGE_HOST="$STAGE" ;;
  *) STAGE_HOST="$(pwd)/$STAGE" ;;
esac
rm -rf "$STAGE"
mkdir -p "$STAGE/overlay"

# Render every shared template into the overlay, preserving its relative path.
while IFS= read -r template; do
  relative="${template#common/overlay/}"
  target="$STAGE/overlay/${relative%.tmpl}"
  mkdir -p "$(dirname "$target")"
  # Only substitute branding variables; leave shell variables in scripts alone.
  envsubst '${FLAVOR_ID} ${FLAVOR_NAME} ${FLAVOR_VERSION} ${BASE_DISTRO} ${BASE_RELEASE} ${ARCH} ${BOOT_SPLASH_TEXT} ${ACCENT_HEX} ${WALLPAPER} ${DEFAULT_LAUNCH} ${HOSTNAME}' < "$template" > "$target"
done < <(find common/overlay -type f -name '*.tmpl' | sort)

# The FOSS flag decides whether the image advertises the source repository.
if ! grep -q '"SHOW_REPO_LINK"[[:space:]]*:[[:space:]]*true' ../config/site.json; then
  sed -i '/^HOME_URL=/d' "$STAGE/overlay/etc/os-release"
fi

# Copy non-template overlay files verbatim (binary assets like the default
# wallpaper, and files that must keep their runtime variables intact).
while IFS= read -r asset; do
  relative="${asset#common/overlay/}"
  target="$STAGE/overlay/$relative"
  mkdir -p "$(dirname "$target")"
  cp "$asset" "$target"
done < <(find common/overlay -type f ! -name '*.tmpl' | sort)

# The GRUB theme shows the same wallpaper; theme image paths are relative to
# the theme directory, so it gets its own copy.
if [ -f "$STAGE/overlay/usr/share/backgrounds/aios-wallpaper.jpg" ]; then
  mkdir -p "$STAGE/overlay/usr/share/grub/themes/aios"
  cp "$STAGE/overlay/usr/share/backgrounds/aios-wallpaper.jpg" \
    "$STAGE/overlay/usr/share/grub/themes/aios/aios-wallpaper.jpg"
fi

# Flavor-specific files (inittab / getty override / hooks) are plain files.
if [ -d "flavors/$FLAVOR/overlay" ]; then
  cp -R "flavors/$FLAVOR/overlay/." "$STAGE/overlay/"
fi
mkdir -p "$STAGE/overlay/etc/aios"
cp "$ENV_FILE" "$STAGE/overlay/etc/aios/flavor.env"
cp scripts/brand.sh "$STAGE/overlay/usr/local/bin/aios-brand"
chmod +x "$STAGE/overlay/usr/local/bin/kiosk-session.sh" 2>/dev/null || true
chmod +x "$STAGE/overlay/usr/local/bin/kiosk-fallback.sh" 2>/dev/null || true
chmod +x "$STAGE/overlay/usr/local/bin/aios-boot-anim" 2>/dev/null || true
chmod +x "$STAGE/overlay/usr/local/bin/aios-brand" 2>/dev/null || true
chmod +x "$STAGE/overlay/etc/local.d/aios-brand.start" 2>/dev/null || true

# The app binary always comes from the existing software publish.
BIN="../dist/asaasinator"
if [ "$FLAVOR" = "alpine" ]; then
  # Alpine is musl-based; the default binary is glibc-linked and crashes there.
  BIN="../dist/asaasinator-musl"
  if [ ! -f "$BIN" ]; then
    echo "[ERROR] missing $BIN; publish AppHost.csproj -r linux-musl-x64" >&2
    exit 1
  fi
fi
if [ ! -f "$BIN" ]; then
  echo "[build] no published binary; running ../build-single.sh"
  (cd .. && ./build-single.sh)
fi
cp "$BIN" "$STAGE/overlay/usr/local/bin/asaasinator"
chmod +x "$STAGE/overlay/usr/local/bin/asaasinator"
# First-party offline apps in the native .asaapp format.
mkdir -p "$STAGE/overlay/usr/share/aios/apps"
for app in calculator notepad clock converter; do
  cp "../examples/$app.asaapp" "$STAGE/overlay/usr/share/aios/apps/$app.asaapp"
done
mkdir -p "$STAGE/overlay/usr/share/aios/system-apps"
for app in file-manager terminal task-manager browser image-viewer media-player pdf-viewer system-settings screenshot app-manager disk-backup lock-screen archive clipboard on-screen-keyboard; do
  cp "../system-apps/$app/$app.asaapp" "$STAGE/overlay/usr/share/aios/system-apps/$app.asaapp"
done
# The kiosk binary lives in /usr/local/bin; ship its icon next to it so
# AppContext.BaseDirectory/assets resolves inside the image too.
mkdir -p "$STAGE/overlay/usr/local/bin/assets"
cp ../assets/asaasinator-192.png "$STAGE/overlay/usr/local/bin/assets/asaasinator-192.png"
cp "$STAGE/overlay/usr/share/backgrounds/aios-wallpaper.jpg" \
  "$STAGE/overlay/usr/local/bin/assets/aios-wallpaper.jpg"
# The OS/kiosk flavor keeps the shell theme: apps may not restyle the desktop.
printf '{\n  "defaultLaunch": "%s",\n  "appControlsTheme": "off"\n}\n' "$DEFAULT_LAUNCH" \
  > "$STAGE/overlay/usr/local/bin/ship.json"

IMAGE="aios-$FLAVOR-builder"
if ! "$CONTAINER" image inspect "$IMAGE" >/dev/null 2>&1; then
  echo "[build] creating builder image $IMAGE"
  "$CONTAINER" build -t "$IMAGE" "$FLAVOR"
fi

echo "[build] building $ISO (work=$STAGE_HOST)"
"$CONTAINER" run --rm --privileged \
  -v "$(pwd)/..:/src:ro" \
  -v "$STAGE_HOST:/work" \
  -v "$(cd "$OUT" && pwd):/out" \
  -e FLAVOR_ID="$FLAVOR_ID" \
  -e FLAVOR_VERSION="$FLAVOR_VERSION" \
  -e BASE_RELEASE="$BASE_RELEASE" \
  -e ARCH="$ARCH" \
  -e DEFAULT_LAUNCH="$DEFAULT_LAUNCH" \
  "$IMAGE" "/src/os/$FLAVOR/container-build.sh"

[ -f "$ISO" ] || { echo "[ERROR] container did not produce $ISO" >&2; exit 1; }
echo "[OK] $ISO"
