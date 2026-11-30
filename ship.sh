#!/usr/bin/env bash
# Package the single-file app as SOFTWARE with a chosen first launch target.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

usage() {
  echo "Usage: ./ship.sh [--launch=shell|devbrowser] [RID]" >&2
  echo "  --launch   first launch target (default: shell / Hit List)" >&2
  echo "  RID        optional .NET runtime id (default: detected host arch)" >&2
}

LAUNCH="shell"
RID=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --launch=*) LAUNCH="${1#--launch=}"; shift ;;
    --launch) LAUNCH="${2:-}"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) if [ -n "$RID" ]; then echo "[ERROR] unexpected argument: $1" >&2; usage; exit 1; fi
       RID="$1"; shift ;;
  esac
done

case "$LAUNCH" in
  shell|devbrowser) ;;
  *) echo "[ERROR] --launch must be shell or devbrowser (got: $LAUNCH)" >&2; exit 1 ;;
esac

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
cp dist/asaasinator "$STAGE/asaasinator"
cp dist/ship.json "$STAGE/ship.json"
ZIP="dist/asaasinator-$VERSION-$RID-$LAUNCH.zip"
rm -f "$ZIP"
ZIP_ABS="$(pwd)/$ZIP"
if command -v zip >/dev/null 2>&1; then
  (cd "$STAGE" && zip -q -j "$ZIP_ABS" asaasinator ship.json)
elif command -v python3 >/dev/null 2>&1 || command -v python >/dev/null 2>&1; then
  PY="$(command -v python3 || command -v python)"
  (cd "$STAGE" && "$PY" -m zipfile -c "$ZIP_ABS" asaasinator ship.json)
else
  echo "[ERROR] neither zip nor python is available to create the archive" >&2
  exit 1
fi
rm -rf "$STAGE"

echo
echo "[OK] $ZIP"
echo "     Contains asaasinator + ship.json (defaultLaunch=$LAUNCH)."
echo "     Delete ship.json next to the binary to fall back to shell."
