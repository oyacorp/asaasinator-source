#!/usr/bin/env bash
# Build a bootable TinyCorePure64 PoC image containing the existing asaasinator shell.
# Everything is pinned in config/pins.sh. No existing project files are modified.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"
source "$HERE/config/pins.sh"

BUILD="$HERE/build"
DOWNLOADS="$BUILD/downloads"
ISO_DIR="$BUILD/iso"
ROOTFS="$BUILD/rootfs"
PUBLISH="$BUILD/publish"
DIST="$HERE/dist"
mkdir -p "$DOWNLOADS" "$ISO_DIR" "$ROOTFS" "$PUBLISH" "$DIST"

PYTHON="${PYTHON:-python3}"
command -v "$PYTHON" >/dev/null || PYTHON="python"
FETCH="$PYTHON $HERE/scripts/fetch.py"
CPIO="$PYTHON $HERE/scripts/cpio.py"
DEB_EXTRACT="$PYTHON $HERE/scripts/deb_extract.py"
EXTRACT_TAR="$PYTHON $HERE/scripts/extract_tar.py"
SEED="$PYTHON $HERE/scripts/seed_apps.py"

# --- local Python toolchain (pinned) ---
VENV="$BUILD/venv"
if [ ! -x "$VENV/bin/python" ] && [ ! -x "$VENV/Scripts/python.exe" ]; then
  "$PYTHON" -m venv "$VENV"
fi
PY="$VENV/bin/python"
[ -x "$PY" ] || PY="$VENV/Scripts/python.exe"
ISO_TOOL="$PY $HERE/scripts/iso.py"
$FETCH "$PYCDLIB_WHEEL_URL" "$DOWNLOADS/$PYCDLIB_WHEEL" "$PYCDLIB_WHEEL_SHA256"
"$PY" -m pip install --disable-pip-version-check --no-index "$DOWNLOADS/$PYCDLIB_WHEEL" >/dev/null

# --- QEMU tooling (pinned, only if missing) ---
QEMU_SYS="$(command -v qemu-system-x86_64 || true)"
QEMU_IMG="$(command -v qemu-img || true)"
if [ -x "$HERE/tools/qemu/qemu-system-x86_64.exe" ]; then
  QEMU_SYS="$HERE/tools/qemu/qemu-system-x86_64.exe"
  QEMU_IMG="$HERE/tools/qemu/qemu-img.exe"
fi
if [ -z "$QEMU_SYS" ] || [ -z "$QEMU_IMG" ]; then
  $FETCH "$QEMU_SETUP_URL" "$DOWNLOADS/$QEMU_SETUP_NAME" "$QEMU_SETUP_SHA256"
  if command -v 7z >/dev/null 2>&1; then SEVENZ=7z
  elif [ -x "/c/Program Files/7-Zip/7z.exe" ]; then SEVENZ="/c/Program Files/7-Zip/7z.exe"
  else echo "[ERROR] 7-Zip is required to extract the pinned QEMU installer" >&2; exit 1; fi
  "$SEVENZ" x "$DOWNLOADS/$QEMU_SETUP_NAME" "-o$HERE/tools/qemu" -y >/dev/null
  QEMU_SYS="$HERE/tools/qemu/qemu-system-x86_64.exe"
  QEMU_IMG="$HERE/tools/qemu/qemu-img.exe"
fi

# --- Tiny Core ISO (pinned) ---
ISO="$DOWNLOADS/TinyCorePure64-$TINYCORE_VERSION.iso"
$FETCH "$TINYCORE_ISO_URL" "$ISO" "$TINYCORE_ISO_SHA256"
rm -rf "$ISO_DIR" "$ROOTFS"
$ISO_TOOL extract "$ISO" "$ISO_DIR"
$CPIO unpack "$ISO_DIR/BOOT/COREPURE64.GZ" "$ROOTFS"

# --- publish the existing shell (never copy source) ---
DOTNET="$(command -v dotnet || true)"
[ -n "$DOTNET" ] || { echo "[ERROR] dotnet SDK 8+ not found" >&2; exit 1; }
rm -rf "$PUBLISH"
"$DOTNET" publish "$ROOT/AppHost.csproj" -c Release -r "$PUBLISH_RID" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:DebugType=none \
  -p:RuntimeFrameworkVersion="$DOTNET_RUNTIME_VERSION" -o "$PUBLISH"

mkdir -p "$ROOTFS/opt/asaasinator/bin" "$ROOTFS/opt/asaasinator/examples" \
         "$ROOTFS/opt/llama" "$ROOTFS/home/tc/.local/share/asaasinator"
cp "$PUBLISH/AppHost" "$ROOTFS/opt/asaasinator/bin/asaasinator"
chmod +x "$ROOTFS/opt/asaasinator/bin/asaasinator"

# --- native GTK/WebKit libraries from pinned Debian bookworm debs ---
while IFS=$'\t' read -r url file sha; do
  sha="${sha%$'\r'}"
  [ -n "$file" ] || continue
  $FETCH "$url" "$DOWNLOADS/$(basename "$file")" "$sha"
  $DEB_EXTRACT "$DOWNLOADS/$(basename "$file")" "$ROOTFS"
done < <("$PYTHON" -c 'import json,sys;[print(p["url"],p["file"],p["sha256"],sep="\t") for p in json.load(open(sys.argv[1]))]' "$HERE/$DEB_MANIFEST")

# --- llama.cpp service + small offline model ---
LLAMA_ARCHIVE_PATH="$DOWNLOADS/$LLAMA_ARCHIVE"
$FETCH "$LLAMA_URL" "$LLAMA_ARCHIVE_PATH" "$LLAMA_SHA256"
$EXTRACT_TAR "$LLAMA_ARCHIVE_PATH" "$ROOTFS/opt/llama" 1
MODEL_PATH="$ROOTFS/opt/llama/model.gguf"
$FETCH "$MODEL_URL" "$MODEL_PATH" "$MODEL_SHA256"

# --- preload example apps into the shell store ---
for name in weather-now game-releases crypto-pulse-instinct; do
  cp "$ROOT/examples/$name.asaapp" "$ROOTFS/opt/asaasinator/examples/$name.asaapp"
done
$SEED "$ROOTFS/home/tc/.local/share/asaasinator/asa-store.sqlite" "$ROOTFS/opt/asaasinator/examples"

# --- branded kiosk boot configuration ---
mkdir -p "$BUILD/brand"
$PYTHON "$HERE/scripts/brand.py" "$ROOTFS" "$BUILD/brand"
mkdir -p "$ROOTFS/etc/X11"
cp "$HERE/config/xorg.conf" "$ROOTFS/etc/X11/xorg.conf"

# --- repack rootfs and ISO ---
$CPIO pack "$ROOTFS" "$ISO_DIR/BOOT/COREPURE64.GZ"
"$PYTHON" -c 'import json,sys;json.dump({"/BOOT/COREPURE64.GZ;1":sys.argv[1],"/BOOT/ISOLINUX/ISOLINUX.CFG;1":sys.argv[2]},open(sys.argv[3],"w"))' \
  "$ISO_DIR/BOOT/COREPURE64.GZ" "$BUILD/brand/isolinux.cfg" "$BUILD/mapping.json"
OUT_ISO="$DIST/asaasinator-PoC-Level2.iso"
$ISO_TOOL rebuild "$ISO" "$OUT_ISO" "$BUILD/mapping.json"
rm -f "$DIST/asaasinator-PoC-Level2.qcow2"
"$QEMU_IMG" convert -f raw -O qcow2 "$OUT_ISO" "$DIST/asaasinator-PoC-Level2.qcow2" >/dev/null

echo "[OK] $OUT_ISO"
echo "[OK] $DIST/asaasinator-PoC-Level2.qcow2"

# --- headless boot verification ---
"$HERE/scripts/verify.sh" "$QEMU_SYS" "$OUT_ISO"
