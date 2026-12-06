#!/usr/bin/env bash
# Launch the PoC image in QEMU for interactive testing.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

QEMU="$HERE/tools/qemu/qemu-system-x86_64.exe"
[ -x "$QEMU" ] || QEMU="$(command -v qemu-system-x86_64)"

exec "$QEMU" \
  -m 4096 \
  -smp 2 \
  -display sdl \
  -serial stdio \
  -monitor none \
  -cdrom "$HERE/dist/asaasinator-PoC-Level2.iso" \
  -boot d
