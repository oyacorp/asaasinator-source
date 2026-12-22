#!/usr/bin/env bash
# Install the shipped aSaaSinator binary into the user profile (Linux/macOS).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

BIN="./asaasinator"
if [ ! -f "$BIN" ]; then
  echo "[ERROR] Shipped binary not found: $BIN (run this from the unzipped download folder)." >&2
  exit 1
fi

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
  # The probe helper must ship beside the installer. Without it we cannot tell
  # a usable GTK/WebKit stack from a missing one, so refuse rather than
  # installing a launcher that fails on first launch (or, worse, claims OK).
  if [ ! -f ./native-probe.sh ]; then
    echo "[ERROR] native-probe.sh is missing from this package. Re-download a complete package, then run install.sh again." >&2
    exit 1
  fi
  # shellcheck disable=SC1091
  . ./native-probe.sh
  if ! probe_native; then
    echo "aSaaSinator needs GTK/WebKit runtime libraries that are currently unusable (see the loader errors above)." >&2
    if command -v apt-get >/dev/null 2>&1 && command -v sudo >/dev/null 2>&1; then
      ans=""
      read -r -p "Install them now with sudo (${AIOS_APT_PACKAGES})? [y/N] " ans || ans=""
      if [ "$ans" = "y" ] || [ "$ans" = "Y" ]; then
        # Refresh lists, but do not abort on update failure alone: one broken
        # source line (e.g. a stale cdrom: entry) fails the whole update even
        # when the online repositories and cached lists are usable. The
        # install below plus the reprobe after it decide success.
        if ! sudo apt-get update; then
          echo "[WARN] 'sudo apt-get update' reported errors (see above); trying the install with the current package lists anyway." >&2
        fi
        if ! sudo apt-get install -y $AIOS_APT_PACKAGES; then
          echo "[ERROR] The runtime packages could not be installed. Next step: run this yourself and fix any apt error it prints:" >&2
          echo "  $AIOS_REPAIR_HINT" >&2
          echo "Then rerun ./install.sh. No launcher was created." >&2
          exit 1
        fi
        # Never claim success on apt's word alone: load-check again.
        if ! probe_native; then
          echo "[ERROR] Packages were installed, but the native probe still fails (see above). Not creating a launcher." >&2
          echo "Next step: $AIOS_REPAIR_HINT" >&2
          exit 1
        fi
        echo "[OK] Native runtime probe passes after install."
      else
        echo "[ERROR] Not installed. Install the runtime first, then rerun install.sh:" >&2
        echo "  $AIOS_REPAIR_HINT" >&2
        echo "No launcher was created." >&2
        exit 1
      fi
    else
      echo "[ERROR] Missing runtime libraries and no apt/sudo to offer a remedy. Next step:" >&2
      echo "  $AIOS_REPAIR_HINT" >&2
      echo "Then rerun ./install.sh. No launcher was created." >&2
      exit 1
    fi
  fi
  # A missing display is not a missing library; report it separately. Files
  # still install user-locally (a later desktop login can launch the app),
  # but this shell cannot start a window right now.
  if ! probe_display; then
    echo "[WARN] Installed for this user, but this shell has no graphical session to launch into yet." >&2
  fi
fi

# Rerunning is safe: files are overwritten in place, the single desktop
# shortcut is rewritten (never duplicated), and the user profile/data
# directory (~/.local/share/asaasinator) is never touched here.
mkdir -p "$DEST" "$APPS" "${HOME}/.local/bin"
cp "$BIN" "$DEST/asaasinator"
chmod +x "$DEST/asaasinator"
ln -sf "$DEST/asaasinator" "$BINPATH"

# First-launch choice travels with the installed binary (default: Hit List).
if [ -f "./ship.json" ]; then
  cp "./ship.json" "$DEST/ship.json"
fi

# Copy the icon next to the binary if it ships in the dist folder, before
# writing the desktop entry that references it.
ICON_PATH="application-x-executable"
if [ -f "./assets/asaasinator-192.png" ]; then
  mkdir -p "$DEST/assets"
  cp "./assets/asaasinator-192.png" "$DEST/assets/asaasinator-192.png"
  ICON_PATH="$DEST/assets/asaasinator-192.png"
fi

# Base system apps: the runtime registers them from this folder on first launch.
if [ -d "./system-apps" ]; then
  mkdir -p "$DEST/system-apps"
  cp ./system-apps/*.asaapp "$DEST/system-apps/" 2>/dev/null || true
  staged="$(find "$DEST/system-apps" -maxdepth 1 -name '*.asaapp' 2>/dev/null | wc -l)"
  if [ "$staged" -eq 0 ]; then
    echo "[WARN] No bundled system apps were found in ./system-apps; the Hit List will start empty." >&2
  else
    echo "[OK] Bundled $staged system app(s) installed."
  fi
else
  echo "[WARN] This package has no system-apps folder; the Hit List will start empty." >&2
fi

cat > "$APPS/asaasinator.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=aSaaSinator
Comment=Modular AI-OS micro-app runtime
Exec=$BINPATH %u
Icon=$ICON_PATH
Terminal=false
Categories=Development;Utility;
MimeType=x-scheme-handler/asaasinator;
EOF
chmod +x "$APPS/asaasinator.desktop"
if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database "$APPS" 2>/dev/null || true; fi
if command -v xdg-mime >/dev/null 2>&1; then xdg-mime default asaasinator.desktop x-scheme-handler/asaasinator 2>/dev/null || true; fi

echo "[OK] Installed to $DEST"
case ":$PATH:" in
  *":$HOME/.local/bin:"*)
    echo "Run: asaasinator"
    ;;
  *)
    echo "Run: $BINPATH"
    echo "Tip: ~/.local/bin is not on PATH in this shell. To run 'asaasinator' by name, add it once:"
    echo "  echo 'export PATH=\"\$HOME/.local/bin:\$PATH\"' >> ~/.profile"
    ;;
esac
echo "Uninstall with: ./uninstall.sh"
