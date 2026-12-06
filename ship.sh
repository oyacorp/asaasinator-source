#!/usr/bin/env bash
# Package the single-file app as SOFTWARE with a chosen first launch target.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

usage() {
  echo "Usage: ./ship.sh [--launch=shell|devbrowser] [--all] [RID]" >&2
  echo "  --launch   first launch target: shell | devbrowser | assistant" >&2
  echo "  --all      build every supported RID" >&2
  echo "  RID        optional .NET runtime id (default: detected host arch)" >&2
}

LAUNCH="shell"
RID=""
ALL=0
while [ "$#" -gt 0 ]; do
  case "$1" in
    --launch=*) LAUNCH="${1#--launch=}"; shift ;;
    --launch) LAUNCH="${2:-}"; shift 2 ;;
    --all) ALL=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) if [ -n "$RID" ]; then echo "[ERROR] unexpected argument: $1" >&2; usage; exit 1; fi
       RID="$1"; shift ;;
  esac
done

case "$LAUNCH" in
  shell|devbrowser|assistant) ;;
  *) echo "[ERROR] --launch must be shell or devbrowser (got: $LAUNCH)" >&2; exit 1 ;;
esac

if [ "$ALL" -eq 1 ]; then
  for rid in linux-x64 linux-arm64 win-x64 osx-arm64 osx-x64; do
    echo "[ship-all] $rid"
    ./ship.sh --launch="$LAUNCH" "$rid"
  done
  echo "[OK] All artifacts built under dist/"
  exit 0
fi

if [ -z "$RID" ]; then
  case "$(uname -m)" in
    x86_64|amd64) RID=linux-x64 ;;
    aarch64|arm64) RID=linux-arm64 ;;
    *) echo "[ERROR] Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
  esac
  if [ "$(uname -s)" = "Darwin" ]; then
    case "$(uname -m)" in
      arm64|aarch64) RID=osx-arm64 ;;
      x86_64) RID=osx-x64 ;;
    esac
  fi
fi

VERSION=""
while IFS= read -r line; do
  case "$line" in
    *"<Version>"*)
      VERSION="${line#*<Version>}"
      VERSION="${VERSION%%</Version>*}"
      break
      ;;
  esac
done < AppHost.csproj
[ -n "$VERSION" ] || VERSION="1.0.0"

echo "[ship] publishing $RID with defaultLaunch=$LAUNCH"
bash ./build-single.sh "$RID"

printf '{\n  "defaultLaunch": "%s",\n  "appControlsTheme": "on"\n}\n' "$LAUNCH" > dist/ship.json

STAGE="dist/ship-stage-$RID-$LAUNCH"
rm -rf "$STAGE"
mkdir -p "$STAGE"
cp dist/asaasinator "$STAGE/asaasinator" 2>/dev/null || cp "dist/asaasinator.exe" "$STAGE/asaasinator.exe" 2>/dev/null || true
cp dist/ship.json "$STAGE/ship.json"
# dist-only run/install helpers
cp scripts/dist-run.sh "$STAGE/run.sh" 2>/dev/null || true
cp scripts/dist-run.bat "$STAGE/run.bat" 2>/dev/null || true
cp scripts/dist-install.sh "$STAGE/install.sh" 2>/dev/null || true
cp scripts/dist-uninstall.sh "$STAGE/uninstall.sh" 2>/dev/null || true
chmod +x "$STAGE/run.sh" "$STAGE/install.sh" "$STAGE/uninstall.sh" 2>/dev/null || true

ZIP="dist/asaasinator-$VERSION-$RID-$LAUNCH.zip"
rm -f "$ZIP"
ZIP_ABS="$(pwd)/$ZIP"
if command -v zip >/dev/null 2>&1; then
  (cd "$STAGE" && zip -q -j "$ZIP_ABS" ./*)
elif command -v python3 >/dev/null 2>&1 || command -v python >/dev/null 2>&1; then
  PY="$(command -v python3 || command -v python)"
  (cd "$STAGE" && "$PY" -m zipfile -c "$ZIP_ABS" *)
else
  echo "[ERROR] neither zip nor python is available to create the archive" >&2
  exit 1
fi
rm -rf "$STAGE"

echo
echo "[OK] $ZIP"
echo "     Contains the single-file binary + ship.json + dist run/install helpers."
echo "     Delete ship.json next to the binary to fall back to shell."
