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
    echo "[ERROR] aSaaSinator needs glibc 2.38+ (found $GLIBC). Use Ubuntu 24.04+, Fedora 39+ or Debian 13+." >&2
    exit 1
  fi
  MISSING=()
  check_pkg() { command -v dpkg-query >/dev/null 2>&1 && dpkg-query -W -f='${Status}' "$1" 2>/dev/null | grep -q "install ok installed" || MISSING+=("$1"); }
  for pkg in libwebkit2gtk-4.1-0 libgtk-3-0; do check_pkg "$pkg"; done
  if [ "${#MISSING[@]}" -gt 0 ]; then
    echo "[ERROR] Missing native packages: ${MISSING[*]}" >&2
    echo "Install with: sudo apt-get install -y ${MISSING[*]}" >&2
    exit 1
  fi
fi

exec "$BIN" "$@"
