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
    echo "[ERROR] aSaaSinator needs glibc 2.38+ (found $GLIBC). Use Ubuntu 24.04+, Fedora 39+ or Debian 13+." >&2
    exit 1
  fi
  MISSING=()
  check_pkg() { command -v dpkg-query >/dev/null 2>&1 && dpkg-query -W -f='${Status}' "$1" 2>/dev/null | grep -q "install ok installed" || MISSING+=("$1"); }
  for pkg in libwebkit2gtk-4.1-0 libgtk-3-0; do check_pkg "$pkg"; done
  if [ "${#MISSING[@]}" -gt 0 ]; then
    echo "Missing native packages: ${MISSING[*]}"
    read -r -p "Install them now with sudo? [y/N] " ans
    if [ "$ans" = "y" ] || [ "$ans" = "Y" ]; then
      sudo apt-get update && sudo apt-get install -y "${MISSING[@]}"
    else
      echo "Install them first, then rerun install.sh." >&2
      exit 1
    fi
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

echo "[OK] Installed to $DEST"
echo "Run: asaasinator"
echo "Uninstall with: ./uninstall.sh"
