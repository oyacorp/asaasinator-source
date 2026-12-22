#!/usr/bin/env bash
# Build a bootable AI/OS ISO for one flavor, inside a container.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

usage() {
  echo "Usage: ./build.sh <alpine|debian> [base|shell|all] [--clean]" >&2
  echo "  base   build the base image layer only (packages + system config)" >&2
  echo "  shell  swap in the app + overlay layer and repack (needs a base)" >&2
  echo "  all    build the complete ISO (default)" >&2
  echo "  --clean  discard the cached build tree first" >&2
}

FLAVOR=""
MODE="all"
CLEAN=0
for arg in "$@"; do
  case "$arg" in
    base|shell|all) MODE="$arg" ;;
    iso) MODE="all" ;;
    --clean) CLEAN=1 ;;
    -h|--help) usage; exit 0 ;;
    *)
      if [ -n "$FLAVOR" ]; then echo "[ERROR] unexpected argument: $arg" >&2; usage; exit 1; fi
      FLAVOR="$arg" ;;
  esac
done
if [ -z "$FLAVOR" ]; then usage; exit 0; fi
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
ISO="$OUT/asaasinator-$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
STAGE="build/$FLAVOR_ID-$FLAVOR_VERSION"
# WSL drvfs mounts (/mnt/<letter>) cannot do the device nodes / bind mounts
# debootstrap needs, so keep the build tree on a native ext4 path there.
case "$PWD" in
  /mnt/[a-zA-Z]/*) STAGE="$HOME/aios-build/$FLAVOR_ID-$FLAVOR_VERSION" ;;
esac
case "$STAGE" in
  /*) STAGE_HOST="$STAGE" ;;
  *) STAGE_HOST="$(pwd)/$STAGE" ;;
esac
# The stage is reused on purpose: the base layer lives here so a shell-only
# rebuild does not pay for Debian again. --clean discards it.
if [ "$CLEAN" = "1" ]; then rm -rf "$STAGE"; fi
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
# HOME_URL is always set to aSaaSinator (never a distro).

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
chmod +x "$STAGE/overlay/usr/local/bin/aios-identity" 2>/dev/null || true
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
# The base roster is the single list of first-party apps every product ships.
while IFS= read -r app; do
  app="${app%$'\r'}"
  case "$app" in ''|'#'*) continue ;; esac
  cp "../system-apps/$app/$app.asaapp" "$STAGE/overlay/usr/share/aios/system-apps/$app.asaapp"
done < ../system-apps/roster.txt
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
  -e MODE="$MODE" \
  -e AIOS_WITH_INSTALLER="${AIOS_WITH_INSTALLER:-0}" \
  -e AIOS_INSTALLER_VMTEST="${AIOS_INSTALLER_VMTEST:-0}" \
  "$IMAGE" "/src/os/$FLAVOR/container-build.sh"

if [ "$MODE" = "base" ]; then
  echo "[OK] base layer ready (run: ./build.sh $FLAVOR shell)"
  exit 0
fi
[ -f "$ISO" ] || { echo "[ERROR] container did not produce $ISO" >&2; exit 1; }
echo "[OK] $ISO"
