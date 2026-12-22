#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

BIN="./asaasinator"
if [ ! -f "$BIN" ]; then
  echo "[ERROR] Shipped binary not found: $BIN" >&2
  exit 1
fi

version_ge() { [ "$(printf '%s\n%s\n' "$2" "$1" | sort -V | head -n1)" = "$2" ]; }

if [ "$(uname -s)" = "Linux" ]; then
  GLIBC="$(getconf GNU_LIBC_VERSION 2>/dev/null | awk '{print $2}' || true)"
  if [ -n "$GLIBC" ] && ! version_ge "$GLIBC" 2.38; then
    echo "[ERROR] aSaaSinator needs glibc 2.38+ (found $GLIBC). Ubuntu 22.04 (glibc 2.35) is not supported; use Ubuntu 24.04+, Fedora 39+ or Debian 13+." >&2
    exit 1
  fi
  # Load the real native libraries (RTLD_NOW) before opening a window. The
  # helper ships with every complete package; without it, refuse instead of
  # launching blind and dying inside the window loader.
  if [ ! -f ./native-probe.sh ]; then
    echo "[ERROR] native-probe.sh is missing from this package. Re-download a complete package, or run ./install.sh from it first." >&2
    exit 1
  fi
  # shellcheck disable=SC1091
  . ./native-probe.sh
  probe_native || exit 1
  probe_display || exit 1
fi

exec "$BIN" "$@"
