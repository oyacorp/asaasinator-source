#!/usr/bin/env bash
# Build a .deb floating-assistant package for aSaaSinator (Linux).
# Run on Linux (or WSL): ./scripts/build-deb.sh
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

VERSION="${VERSION:-1.0.0}"
ARCH="${ARCH:-amd64}"
BIN="${BIN:-dist/asaasinator}"
PKG="asaasinator-assistant"

[ -f "$BIN" ] || { echo "[ERROR] missing $BIN - run ./build-single.sh linux-x64 first" >&2; exit 1; }
command -v dpkg-deb >/dev/null 2>&1 || { echo "[ERROR] dpkg-deb not found" >&2; exit 1; }

# dpkg-deb requires sane control-dir permissions; drvfs mounts are 777, so
# stage on the native filesystem when needed.
STAGE="${AIOS_DEB_STAGE:-/tmp}/$PKG-stage"
rm -rf "$STAGE"
mkdir -p "$STAGE/DEBIAN" "$STAGE/usr/bin" "$STAGE/usr/share/applications" \
         "$STAGE/usr/share/icons/hicolor/192x192/apps"

install -m 0755 "$BIN" "$STAGE/usr/bin/asaasinator-assistant"

if [ -f assets/asaasinator-192.png ]; then
  install -m 0644 assets/asaasinator-192.png "$STAGE/usr/share/icons/hicolor/192x192/apps/asaasinator.png"
fi

cat > "$STAGE/usr/share/applications/asaasinator-assistant.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=aSaaSinator Assistant
Comment=Floating assistant for aSaaSinator apps - never replaces your desktop
Exec=asaasinator-assistant --assistant
Icon=asaasinator
Terminal=false
Categories=Utility;Development;
EOF

cat > "$STAGE/DEBIAN/control" <<EOF
Package: $PKG
Version: $VERSION
Section: utils
Priority: optional
Architecture: $ARCH
Depends: libwebkit2gtk-4.1-0, libgtk-3-0, libnotify4
Maintainer: aSaaSinator contributors <noreply@asaasinator.pages.dev>
Homepage: https://asaasinator.oyacorp.com/
Description: aSaaSinator AI/OS floating assistant
 A compact, always-on-top assistant window that lists and manages native
 windows without replacing the desktop, panel or taskbar.
EOF

OUT="dist/${PKG}_${VERSION}_${ARCH}.deb"
dpkg-deb --build --root-owner-group "$STAGE" "$OUT" >/dev/null
echo "[OK] $OUT"
