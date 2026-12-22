#!/usr/bin/env bash
# Read-only native runtime probe for aSaaSinator on Linux.
#
# It loads the same native libraries the app needs with IMMEDIATE symbol
# resolution (dlopen RTLD_NOW) before any window opens or app data is written.
# Package names are repair hints only - the decision is made by the loader.

# Libraries the shipped Photino/WebKitGTK build needs at runtime.
AIOS_NATIVE_LIBS="libwebkit2gtk-4.1.so.0 libgtk-3.so.0 libnotify.so.4"

# The GTK library above is packaged under different names across releases:
# Debian 13 (and current Ubuntu) ship libgtk-3-0t64 and libgtk-3-0 has no
# candidate, while older releases ship libgtk-3-0. Pick the name apt can
# actually install here (a real candidate, not just a cache entry).
aios_gtk_package() {
  if command -v apt-cache >/dev/null 2>&1; then
    local pkg cand
    for pkg in libgtk-3-0t64 libgtk-3-0; do
      cand="$(apt-cache policy "$pkg" 2>/dev/null | awk '/Candidate:/{print $2; exit}')"
      if [ -n "$cand" ] && [ "$cand" != "(none)" ]; then
        echo "$pkg"
        return 0
      fi
    done
  fi
  # No apt database to ask (non-Debian): name the Debian 13 package; the
  # install command will fail loudly elsewhere instead of guessing silently.
  echo "libgtk-3-0t64"
}
AIOS_GTK_PACKAGE="$(aios_gtk_package)"
AIOS_APT_PACKAGES="libwebkit2gtk-4.1-0 ${AIOS_GTK_PACKAGE} libnotify4"
AIOS_REPAIR_HINT="sudo apt-get install -y ${AIOS_APT_PACKAGES}"

# Load-check one library file. Python ctypes RTLD_NOW is the primary check;
# ldd (part of glibc) is the fallback so a minimal desktop without python3
# is still verified by the loader rather than waved through.
aios_probe_one() {
  local lib="$1" path="${2:-}"
  local target="${path:-$lib}"
  if command -v python3 >/dev/null 2>&1; then
    python3 - "$target" <<'PY'
import ctypes, os, sys
path = sys.argv[1]
try:
    ctypes.CDLL(path, mode=os.RTLD_NOW | os.RTLD_LOCAL)
except OSError as exc:
    print(f"[ERROR] loader could not use {path}: {exc}", file=sys.stderr)
    sys.exit(1)
PY
    return $?
  fi
  if command -v ldd >/dev/null 2>&1; then
    local out
    out="$(ldd "$target" 2>&1)" || return 1
    case "$out" in
      *"not found"*)
        echo "[ERROR] loader could not resolve dependencies of $target: $out" >&2
        return 1
        ;;
    esac
    return 0
  fi
  echo "[ERROR] neither python3 nor ldd is available to load-check $lib." >&2
  return 1
}

# Returns 0 when every library loads, 1 otherwise. On failure prints the real
# loader error for each library that could not be used.
probe_native() {
  local failed=0
  # ldconfig lives in /usr/sbin, which is often not on an ordinary user's
  # PATH (SSH shells and some desktop terminals). Find it by full path too;
  # when it cannot be found at all, fall back to asking the loader by soname.
  local ldconfig_bin=""
  if command -v ldconfig >/dev/null 2>&1; then
    ldconfig_bin="$(command -v ldconfig)"
  elif [ -x /usr/sbin/ldconfig ]; then
    ldconfig_bin="/usr/sbin/ldconfig"
  fi
  local lib path
  for lib in $AIOS_NATIVE_LIBS; do
    path=""
    if [ -n "$ldconfig_bin" ]; then
      path="$($ldconfig_bin -p 2>/dev/null | awk -v want="$lib" '$1 == want { print $NF; exit }')"
    fi
    if [ -z "$path" ]; then
      # No cache path (or no ldconfig): let the loader resolve the soname
      # itself. A missing library still fails here with the loader's error.
      if command -v python3 >/dev/null 2>&1 || command -v ldd >/dev/null 2>&1; then
        aios_probe_one "$lib" "" || failed=1
        continue
      fi
      echo "[ERROR] missing native library: $lib" >&2
      failed=1
      continue
    fi
    if ! aios_probe_one "$lib" "$path"; then
      failed=1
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

# Run as a script (not sourced) for manual checks: probe and report.
if [ "${BASH_SOURCE[0]:-}" = "$0" ]; then
  probe_native && probe_display
fi
