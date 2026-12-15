#!/usr/bin/env bash
# Read-only native runtime probe for aSaaSinator on Linux.
#
# It loads the same native libraries the app needs with IMMEDIATE symbol
# resolution (dlopen RTLD_NOW) before any window opens or app data is written.
# Package names are repair hints only - the decision is made by the loader.

# Libraries the shipped Photino/WebKitGTK build needs at runtime.
AIOS_NATIVE_LIBS="libwebkit2gtk-4.1.so.0 libgtk-3.so.0 libnotify.so.4"
# Repair hints (never the source of truth).
AIOS_REPAIR_HINT="sudo apt-get install -y libwebkit2gtk-4.1-0 libgtk-3-0 libnotify4"

# Returns 0 when every library loads, 1 otherwise. On failure prints the real
# loader error for each library that could not be used.
probe_native() {
  local failed=0
  if ! command -v ldconfig >/dev/null 2>&1; then
    echo "[WARN] ldconfig not found; cannot probe native libraries here." >&2
    return 0
  fi
  local lib path
  for lib in $AIOS_NATIVE_LIBS; do
    path="$(ldconfig -p 2>/dev/null | awk -v want="$lib" '$1 == want { print $NF; exit }')"
    if [ -z "$path" ]; then
      echo "[ERROR] missing native library: $lib" >&2
      failed=1
      continue
    fi
    if command -v python3 >/dev/null 2>&1; then
      if ! python3 - "$path" <<'PY'
import ctypes, os, sys
path = sys.argv[1]
try:
    ctypes.CDLL(path, mode=os.RTLD_NOW | os.RTLD_LOCAL)
except OSError as exc:
    print(f"[ERROR] loader could not use {path}: {exc}", file=sys.stderr)
    sys.exit(1)
PY
      then
        failed=1
      fi
    fi
  done
  if [ "$failed" -ne 0 ]; then
    echo "[HINT] If a library is missing, try: $AIOS_REPAIR_HINT" >&2
    return 1
  fi
  return 0
}

# A present library stack does not mean a usable session: check the display
# separately so the two failures are never confused.
probe_display() {
  if [ -z "${DISPLAY:-}" ] && [ -z "${WAYLAND_DISPLAY:-}" ]; then
    echo "[ERROR] No display: the native libraries are present, but neither DISPLAY (X11) nor WAYLAND_DISPLAY (Wayland) is set. Start a desktop session or set DISPLAY=:0." >&2
    return 1
  fi
  return 0
}
