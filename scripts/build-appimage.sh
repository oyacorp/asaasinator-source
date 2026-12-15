#!/usr/bin/env bash
# Build an AppImage floating-assistant package for aSaaSinator (Linux x86_64).
# Run on Linux (or WSL): ./scripts/build-appimage.sh
# Like the deb/rpm packages, the AppImage does NOT bundle WebKit: the app needs
# the system WebKit2GTK 4.1 runtime (see install.sh). Bundling WebKit would add
# ~100 MB and still miss distro-specific gstreamer pieces, so it is left to the
# system package manager, matching the other Linux packages.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

VERSION="${VERSION:-1.0.0}"
BIN="${BIN:-dist/asaasinator}"
LINUXDEPLOY="${LINUXDEPLOY:-/tmp/linuxdeploy-x86_64.AppImage}"

[ -f "$BIN" ] || { echo "[ERROR] missing $BIN - run ./build-single.sh linux-x64 first" >&2; exit 1; }

# linuxdeploy runs its own AppImage via extraction (no FUSE needed).
if [ ! -x "$LINUXDEPLOY" ]; then
  echo "[build] downloading linuxdeploy"
  curl -fsSL -o "$LINUXDEPLOY" \
    https://github.com/linuxdeploy/linuxdeploy/releases/download/continuous/linuxdeploy-x86_64.AppImage
  chmod +x "$LINUXDEPLOY"
fi
LDROOT="$(mktemp -d /tmp/linuxdeploy-root.XXXXXX)"
( cd "$LDROOT" && "$LINUXDEPLOY" --appimage-extract >/dev/null 2>&1 )
[ -x "$LDROOT/squashfs-root/AppRun" ] || { echo "[ERROR] linuxdeploy extraction failed" >&2; exit 1; }

STAGE="$(mktemp -d /tmp/asaasinator-appimage.XXXXXX)/AppDir"
mkdir -p "$STAGE/usr/bin" "$STAGE/usr/share/applications" "$STAGE/usr/share/icons/hicolor/192x192/apps"
install -m 0755 "$BIN" "$STAGE/usr/bin/asaasinator-assistant"
if [ -f assets/asaasinator-192.png ]; then
  install -m 0644 assets/asaasinator-192.png "$STAGE/usr/share/icons/hicolor/192x192/apps/asaasinator.png"
fi

cat > "$STAGE/usr/share/applications/asaasinator-assistant.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=aSaaSinator Assistant
Comment=Floating assistant: manage native apps alongside aSaaSinator
Exec=asaasinator-assistant --assistant
Icon=asaasinator
Categories=Utility;
Terminal=false
EOF

# linuxdeploy walks PATH; unreadable entries crash it. Prune them, and keep HOME writable.
CLEANPATH="$(printf '%s' "$PATH" | tr ':' '\n' | while read -r d; do [ -r "$d" ] && [ -x "$d" ] && printf '%s\n' "$d"; done | paste -sd:)"
export PATH="$LDROOT/squashfs-root/usr/bin:$CLEANPATH"
export HOME="${AIOS_APPIMAGE_HOME:-$(mktemp -d /tmp/asaasinator-ldhome.XXXXXX)}"
export LDAI_OUTPUT="asaasinator-assistant-${VERSION}-x86_64.AppImage"

( cd "$(dirname "$STAGE")" && \
  "$LDROOT/squashfs-root/AppRun" --appdir AppDir \
    -e AppDir/usr/bin/asaasinator-assistant \
    -d AppDir/usr/share/applications/asaasinator-assistant.desktop \
    -i AppDir/usr/share/icons/hicolor/192x192/apps/asaasinator.png \
    --output appimage )

mkdir -p dist
mv "$(dirname "$STAGE")/$LDAI_OUTPUT" "dist/$LDAI_OUTPUT"
echo "[OK] dist/$LDAI_OUTPUT"
echo "     Requires the system WebKit2GTK 4.1 runtime, same as the raw binary (see install.sh)."
