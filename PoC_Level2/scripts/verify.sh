#!/usr/bin/env bash
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
QEMU="${1:-$HERE/tools/qemu/qemu-system-x86_64.exe}"
ISO="${2:-$HERE/dist/asaasinator-PoC-Level2.iso}"
PYTHON="${PYTHON:-python3}"
command -v "$PYTHON" >/dev/null || PYTHON="python"
if [ ! -x "$QEMU" ]; then QEMU="$(command -v qemu-system-x86_64)"; fi
export VERIFY_LOG="$HERE/build/verify.log"
"$PYTHON" "$HERE/scripts/verify.py" "$QEMU" "$ISO"
