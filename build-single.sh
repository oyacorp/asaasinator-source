#!/usr/bin/env bash
# Produce a single self-contained binary at dist/asaasinator.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "[ERROR] .NET SDK 8+ not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0" >&2
  exit 1
fi

if [[ $# -gt 0 ]]; then
  RID="$1"
else
  case "$(uname -m)" in
    x86_64|amd64) RID=linux-x64 ;;
    aarch64|arm64) RID=linux-arm64 ;;
    *) echo "[ERROR] Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
  esac
  if [[ "$(uname -s)" == "Darwin" ]]; then
    case "$(uname -m)" in
      arm64|aarch64) RID=osx-arm64 ;;
      x86_64) RID=osx-x64 ;;
    esac
  fi
fi

STAGE="dist/stage-$RID"
rm -rf "$STAGE"
echo "[build] single-file publish for $RID"

dotnet publish AppHost.csproj -c Release -r "$RID" --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -p:PublishTrimmed=false \
  -o "$STAGE"

mkdir -p dist
cp "$STAGE/AppHost" dist/asaasinator
chmod +x dist/asaasinator
rm -rf "$STAGE"

echo
echo "[OK] dist/asaasinator"
echo "     Single-file binary: the .NET runtime, shell HTML and model catalog are embedded."
echo "     The OS WebView/WebKit runtime is still required (see docs/PLATFORMS.md)."
