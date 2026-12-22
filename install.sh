#!/usr/bin/env bash
# Install asaasinator locally on Linux: publish, create a launcher, desktop entry
# and asaasinator:// protocol handler. Nothing is written outside the user profile.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"

AUTO="${1:-}"
DEST="${HOME}/.local/share/asaasinator/app"
BIN="${HOME}/.local/bin"
APPS="${HOME}/.local/share/applications"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "[ERROR] .NET SDK 8+ was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0" >&2
  exit 1
fi

MAJOR="$(dotnet --version | cut -d. -f1)"
if [ "$MAJOR" -lt 8 ]; then
  echo "[ERROR] .NET SDK 8+ is required (found $(dotnet --version))." >&2
  exit 1
fi

version_ge() {
  [ "$(printf '%s\n%s\n' "$2" "$1" | sort -V | head -n1)" = "$2" ]
}

echo "[0/5] Checking native runtime requirements"
GLIBC="$(getconf GNU_LIBC_VERSION 2>/dev/null | awk '{print $2}' || true)"
if [ -z "$GLIBC" ] && command -v ldd >/dev/null 2>&1; then
  GLIBC="$(ldd --version 2>&1 | head -n1 | grep -oE '[0-9]+\.[0-9]+' | tail -n1 || true)"
fi
if [ -n "$GLIBC" ] && ! version_ge "$GLIBC" 2.38; then
  echo "[ERROR] Photino 4.0's native binary needs glibc 2.38+ (found $GLIBC)." >&2
  echo "        Use Ubuntu 24.04+, Fedora 39+ or Debian 13+. See README.md." >&2
  exit 1
fi

if command -v strings >/dev/null 2>&1; then
  for lib in /usr/lib/*/libstdc++.so.6 /usr/lib64/libstdc++.so.6 /lib/*/libstdc++.so.6; do
    [ -f "$lib" ] || continue
    GLIBCXX="$(strings "$lib" | grep -oE 'GLIBCXX_[0-9]+\.[0-9]+\.[0-9]+' | sort -V | tail -n1 | cut -d_ -f2 || true)"
    break
  done
fi
if [ -n "${GLIBCXX:-}" ] && ! version_ge "$GLIBCXX" 3.4.31; then
  echo "[ERROR] Photino 4.0's native binary needs GLIBCXX_3.4.31+ (found $GLIBCXX)." >&2
  echo "        Use Ubuntu 24.04+, Fedora 39+ or Debian 13+. See README.md." >&2
  exit 1
fi

case "$(uname -m)" in
  x86_64|amd64) RID=linux-x64 ;;
  aarch64|arm64) RID=linux-arm64 ;;
  *) echo "[ERROR] Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

echo "[1/5] Publishing ($RID) to $DEST"
dotnet publish AppHost.csproj -c Release -r "$RID" --self-contained false -o "$DEST"

echo "[2/5] Checking WebKit2GTK dependencies"
MISSING=()
check_pkg() {
  if command -v dpkg-query >/dev/null 2>&1; then
    dpkg-query -W -f='${Status}' "$1" 2>/dev/null | grep -q "install ok installed" || MISSING+=("$1")
  elif command -v rpm >/dev/null 2>&1; then
    rpm -q "$1" >/dev/null 2>&1 || MISSING+=("$1")
  fi
}
for pkg in libwebkit2gtk-4.1-0 libgtk-3-0 libx11-xcb1 libxcb-dri3-0 libdrm2 libgbm1; do
  check_pkg "$pkg"
done
if [ "${#MISSING[@]}" -gt 0 ]; then
  echo "[WARN] Missing native packages: ${MISSING[*]}"
  if command -v apt-get >/dev/null 2>&1; then
    echo "       Install with: sudo apt-get install -y ${MISSING[*]}"
  elif command -v dnf >/dev/null 2>&1; then
    echo "       Install with: sudo dnf install webkit2gtk4.1 gtk3 libxcb libdrm mesa-libgbm"
  elif command -v pacman >/dev/null 2>&1; then
    echo "       Install with: sudo pacman -S webkit2gtk gtk3 libxcb libdrm mesa"
  fi
  if [ "$AUTO" = "--yes" ] && command -v sudo >/dev/null 2>&1; then
    echo "[INFO] --yes supplied; attempting installation"
    sudo apt-get update && sudo apt-get install -y "${MISSING[@]}"
  fi
else
  echo "       all present"
fi

echo "[3/5] Creating launcher at $BIN/asaasinator"
mkdir -p "$BIN"
cat > "$BIN/asaasinator" <<EOF
#!/usr/bin/env bash
exec dotnet "$DEST/AppHost.dll" "\$@"
EOF
chmod +x "$BIN/asaasinator"

echo "[4/5] Registering asaasinator:// protocol"
mkdir -p "$APPS"
cat > "$APPS/asaasinator.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=aSaaSinator
Comment=Modular AI-OS micro-app runtime
Exec="$BIN/asaasinator" %u
Icon=$DEST/assets/asaasinator-192.png
Terminal=false
Categories=Development;Utility;
MimeType=x-scheme-handler/asaasinator;
EOF
chmod +x "$APPS/asaasinator.desktop"
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database "$APPS" 2>/dev/null || true
fi
if command -v xdg-mime >/dev/null 2>&1; then
  xdg-mime default asaasinator.desktop x-scheme-handler/asaasinator 2>/dev/null || true
fi

echo "[5/5] Done"
echo "Add $BIN to your PATH if it is not already there, then run: asaasinator"
echo "App URI example: asaasinator://weather-now.faketld"
