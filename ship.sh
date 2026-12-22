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
cp scripts/native-probe.sh "$STAGE/native-probe.sh"
cp scripts/dist-run.sh "$STAGE/run.sh"
cp scripts/dist-run.bat "$STAGE/run.bat"
cp scripts/dist-install.sh "$STAGE/install.sh"
cp scripts/dist-uninstall.sh "$STAGE/uninstall.sh"
cp scripts/install.bat "$STAGE/install.bat" 2>/dev/null || true
cp scripts/uninstall.bat "$STAGE/uninstall.bat" 2>/dev/null || true
chmod +x "$STAGE/run.sh" "$STAGE/install.sh" "$STAGE/uninstall.sh" "$STAGE/native-probe.sh" 2>/dev/null || true
# Desktop/window icon (install.sh's .desktop entry and the window icon both
# resolve assets/asaasinator-192.png next to the installed binary).
mkdir -p "$STAGE/assets"
cp assets/asaasinator-192.png "$STAGE/assets/asaasinator-192.png"
for required in asaasinator ship.json native-probe.sh install.sh run.sh assets/asaasinator-192.png; do
  if [ ! -f "$STAGE/$required" ] && [ ! -f "$STAGE/asaasinator.exe" ]; then
    echo "[ERROR] required package file missing from stage: $required" >&2
    exit 1
  fi
done
if [ ! -f "$STAGE/native-probe.sh" ] || [ ! -f "$STAGE/install.sh" ] || [ ! -f "$STAGE/assets/asaasinator-192.png" ]; then
  echo "[ERROR] incomplete stage (probe/installer/icon) - refusing to zip a broken download" >&2
  exit 1
fi
# Base system apps travel with the build so a fresh install needs no import.
mkdir -p "$STAGE/system-apps"
EXPECTED_APPS=0
while IFS= read -r app; do
  app="${app%$'\r'}"
  case "$app" in ''|'#'*) continue ;; esac
  EXPECTED_APPS=$((EXPECTED_APPS + 1))
  cp "system-apps/$app/$app.asaapp" "$STAGE/system-apps/$app.asaapp"
done < system-apps/roster.txt
STAGED_APPS=$(ls "$STAGE/system-apps" | wc -l)
if [ "$STAGED_APPS" -ne "$EXPECTED_APPS" ]; then
  echo "[ERROR] staged $STAGED_APPS of $EXPECTED_APPS system apps" >&2
  exit 1
fi

ZIP="dist/asaasinator-$VERSION-$RID-$LAUNCH.zip"
rm -f "$ZIP"
ZIP_ABS="$(pwd)/$ZIP"
PY="$(command -v python3 || command -v python || true)"
# AIOS_ZIP_TOOL=zip|python forces a path (both are verified in CI/QA).
ZIP_TOOL="${AIOS_ZIP_TOOL:-auto}"
if [ "$ZIP_TOOL" = "auto" ]; then
  if command -v zip >/dev/null 2>&1; then ZIP_TOOL=zip; else ZIP_TOOL=python; fi
fi
if [ "$ZIP_TOOL" = "zip" ] && command -v zip >/dev/null 2>&1; then
  # Recursive, relative paths. Never -j: it flattens system-apps/ to the root.
  (cd "$STAGE" && zip -q -r "$ZIP_ABS" .)
elif [ "$ZIP_TOOL" = "python" ] && [ -n "$PY" ]; then
  (cd "$STAGE" && "$PY" -c "import os,sys,zipfile
z=zipfile.ZipFile(sys.argv[1],'w',zipfile.ZIP_DEFLATED)
for d,_,fs in os.walk('.'):
    for f in fs:
        path=os.path.join(d,f)
        z.write(path,os.path.relpath(path,'.'))
z.close()" "$ZIP_ABS")
else
  echo "[ERROR] neither zip nor python is available to create the archive" >&2
  exit 1
fi

# The archive must contain every roster bundle under system-apps/.
if [ -n "$PY" ]; then
  ARCHIVED=$("$PY" -c "import sys,zipfile
print(sum(1 for n in zipfile.ZipFile(sys.argv[1]).namelist() if n.startswith('system-apps/') and n.endswith('.asaapp')))" "$ZIP_ABS")
  for required in game-plan.asaapp system-settings.asaapp; do
    "$PY" -c "import sys,zipfile
sys.exit(0 if 'system-apps/'+sys.argv[2] in zipfile.ZipFile(sys.argv[1]).namelist() else 1)" "$ZIP_ABS" "$required" || {
      echo "[ERROR] $required is missing from $ZIP" >&2
      exit 1
    }
  done
else
  ARCHIVED=$(unzip -Z1 "$ZIP" 2>/dev/null | grep -c '^system-apps/.*\.asaapp$' || true)
fi
if [ "$ARCHIVED" -ne "$EXPECTED_APPS" ]; then
  echo "[ERROR] archive contains $ARCHIVED of $EXPECTED_APPS system apps" >&2
  exit 1
fi
echo "[packaging] $ARCHIVED/$EXPECTED_APPS system apps in $ZIP"
rm -rf "$STAGE"

echo
echo "[OK] $ZIP"
echo "     Contains the single-file binary + ship.json + dist run/install helpers."
echo "     Delete ship.json next to the binary to fall back to shell."
