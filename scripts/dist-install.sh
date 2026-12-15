#!/usr/bin/env bash
# Install the shipped aSaaSinator binary into the user profile (Linux/macOS).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

BIN="./asaasinator"
if [ "$(uname -s)" = "Darwin" ]; then
  DEST="${HOME}/Applications/asaasinator"
else
  DEST="${HOME}/.local/opt/asaasinator"
fi
BINPATH="${HOME}/.local/bin/asaasinator"
APPS="${HOME}/.local/share/applications"

if [ "$(uname -s)" = "Linux" ]; then
  GLIBC="$(getconf GNU_LIBC_VERSION 2>/dev/null | awk '{print $2}' || true)"
  if [ -n "$GLIBC" ] && ! awk -v a="$GLIBC" -v b=2.38 'BEGIN{split(a,x,".");split(b,y,".");exit !(x[1]>y[1]||(x[1]==y[1]&&x[2]>=y[2]))}'; then
    echo "[ERROR] aSaaSinator needs glibc 2.38+ (found $GLIBC). Ubuntu 22.04 (glibc 2.35) is not supported; use Ubuntu 24.04+, Fedora 39+ or Debian 13+." >&2
    exit 1
  fi
  if [ -f ./native-probe.sh ]; then
    # shellcheck disable=SC1091
    . ./native-probe.sh
    if ! probe_native; then
      read -r -p "Install the runtime packages now with sudo? [y/N] " ans
      if [ "$ans" = "y" ] || [ "$ans" = "Y" ]; then
        sudo apt-get update && sudo apt-get install -y libwebkit2gtk-4.1-0 libgtk-3-0 libnotify4
      else
        echo "Install the runtime first, then rerun install.sh." >&2
        exit 1
      fi
    fi
    # A missing display is not a missing library; report it separately.
    probe_display || true
  fi
fi

mkdir -p "$DEST" "$APPS" "${HOME}/.local/bin"
cp "$BIN" "$DEST/asaasinator"
chmod +x "$DEST/asaasinator"
ln -sf "$DEST/asaasinator" "$BINPATH"

cat > "$APPS/asaasinator.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=aSaaSinator
Comment=Modular AI-OS micro-app runtime
Exec=$BINPATH %u
Icon=$DEST/assets/asaasinator-192.png
Terminal=false
Categories=Development;Utility;
MimeType=x-scheme-handler/asaasinator;
EOF
chmod +x "$APPS/asaasinator.desktop"
if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database "$APPS" 2>/dev/null || true; fi
if command -v xdg-mime >/dev/null 2>&1; then xdg-mime default asaasinator.desktop x-scheme-handler/asaasinator 2>/dev/null || true; fi

# Copy the icon next to the binary if it ships in the dist folder.
if [ -f "./assets/asaasinator-192.png" ]; then
  mkdir -p "$DEST/assets"
  cp "./assets/asaasinator-192.png" "$DEST/assets/asaasinator-192.png"
fi

# Base system apps: the runtime registers them from this folder on first launch.
if [ -d "./system-apps" ]; then
  mkdir -p "$DEST/system-apps"
  cp ./system-apps/*.asaapp "$DEST/system-apps/" 2>/dev/null || true
fi

echo "[OK] Installed to $DEST"
echo "Run: asaasinator"
echo "Uninstall with: ./uninstall.sh"
