#!/usr/bin/env bash
# CI entry point for the AI/OS Debian release. The workflow builds the Linux
# x64 app first; this script builds the checked-in Debian flavor ISO, runs the
# headless QEMU boot check, then publishes only the ISO and its SHA-256
# checksum to this repository's GitHub Releases. It never checks for newer
# distro versions, never bumps versions and never overwrites an existing tag.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

DRY_RUN=0
while [ "$#" -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1; shift ;;
    -h|--help) echo "Usage: ./scripts/autorelease.sh [--dry-run]" >&2; exit 0 ;;
    *) echo "[ERROR] unexpected argument: $1" >&2; exit 1 ;;
  esac
done

for tool in python3 gh qemu-system-x86_64 sha256sum; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "[ERROR] required tool not found: $tool" >&2
    exit 1
  fi
done

# Checked-in Debian configuration only; no version bumping here.
FLAVOR=debian
ENV_FILE="flavors/$FLAVOR/flavor.env"
# shellcheck disable=SC1090
. "$ENV_FILE"
TAG="aios-debian-$FLAVOR_VERSION"
# build.sh (run from os/) writes its ISO to ../dist-os, i.e. <repo>/dist-os.
ISO="../dist-os/asaasinator-$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
SERIAL="${ISO%.iso}.serial.log"
SHA_FILE="$ISO.sha256"
BOOT_TIMEOUT="${AIOS_BOOT_TIMEOUT_SECONDS:-600}"

if [ "$DRY_RUN" = "1" ]; then
  echo "[dry-run] ./build.sh $FLAVOR"
  echo "[dry-run] headless QEMU boot check (marker AIOS_HIT_LIST_READY)"
  echo "[dry-run] sha256 + gh release create $TAG with $(basename "$ISO") and $(basename "$SHA_FILE")"
  exit 0
fi

if [ ! -f ../dist/asaasinator ]; then
  echo "[ERROR] missing ../dist/asaasinator; build the Linux x64 app first: ./build-single.sh linux-x64" >&2
  exit 1
fi

./build.sh "$FLAVOR"
[ -f "$ISO" ] || { echo "[ERROR] build did not produce $ISO" >&2; exit 1; }

echo "[smoke] headless QEMU boot check for $ISO"
smoke_tmp="$(mktemp -d)"
trap 'rm -rf "$smoke_tmp"' EXIT
MONITOR="$smoke_tmp/qemu-monitor.sock"
rm -f "$SERIAL" "$MONITOR"

dismiss_login_window() {
  [ -S "$MONITOR" ] || return 0
  python3 - "$MONITOR" <<'PY' || true
import socket, sys, time
path = sys.argv[1]
try:
    sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    sock.settimeout(5)
    sock.connect(path)
    time.sleep(0.2)
    # Openbox maps Alt-F4 to closing the focused login window. kiosk-session
    # treats that clean exit as login and launches the Hit List shell.
    sock.sendall(b"sendkey alt-f4\n")
    time.sleep(0.3)
    sock.close()
except OSError:
    pass
PY
}

QEMU_ACCEL=(-accel tcg,thread=multi)
if [ -r /dev/kvm ] && [ -w /dev/kvm ]; then
  QEMU_ACCEL=(-accel kvm)
fi
qemu-system-x86_64 -m 2048 -smp 2 "${QEMU_ACCEL[@]}" -display none \
  -serial "file:$SERIAL" -monitor "unix:$MONITOR,server,nowait" \
  -cdrom "$ISO" -boot d >/dev/null 2>&1 &
qemu_pid=$!
ready=0
login_attempt=0
deadline=$((SECONDS + BOOT_TIMEOUT))
while kill -0 "$qemu_pid" 2>/dev/null && [ "$SECONDS" -lt "$deadline" ]; do
  if grep -q 'AIOS_HIT_LIST_READY' "$SERIAL" 2>/dev/null; then
    ready=1
    break
  fi
  # The kiosk stops at its login window before launching the Hit List shell.
  # Dismiss that window through the QEMU monitor so the session continues.
  # Retry periodically: WebKit can take a while to map the window.
  if grep -q 'AIOS: starting login screen' "$SERIAL" 2>/dev/null &&
     ! grep -q 'AIOS: login successful' "$SERIAL" 2>/dev/null; then
    if [ "$login_attempt" -eq 0 ] || [ $((SECONDS - login_attempt)) -ge 10 ]; then
      dismiss_login_window
      login_attempt=$SECONDS
    fi
  fi
  sleep 2
done
kill "$qemu_pid" 2>/dev/null || true
wait "$qemu_pid" 2>/dev/null || true
rm -f "$MONITOR"
if [ "$ready" -ne 1 ] && ! grep -q 'AIOS_HIT_LIST_READY' "$SERIAL" 2>/dev/null; then
  echo "[ERROR] smoke test failed: $ISO did not reach the Hit List marker (AIOS_HIT_LIST_READY)" >&2
  tail -n 20 "$SERIAL" >&2 2>/dev/null || true
  exit 1
fi
echo "[smoke] AIOS_HIT_LIST_READY observed"

ISO_DIR="$(dirname "$ISO")"
( cd "$ISO_DIR" && sha256sum "$(basename "$ISO")" ) > "$SHA_FILE"
LOCAL_HASH="$(awk 'NR==1 {print $1}' "$SHA_FILE")"
ISO_NAME="$(basename "$ISO")"
SHA_NAME="$(basename "$SHA_FILE")"

REPO="${GITHUB_REPOSITORY:-}"
if [ -z "$REPO" ]; then
  REPO="$(gh repo view --json nameWithOwner --jq .nameWithOwner)"
fi

# Distinguish "no release yet" from "tag already exists".
release_json=""
if ! release_json="$(gh api "repos/$REPO/releases/tags/$TAG" 2>/dev/null)"; then
  release_json=""
  if gh api "repos/$REPO/git/ref/tags/$TAG" >/dev/null 2>&1; then
    echo "[ERROR] tag $TAG already exists without a matching release; refusing to overwrite" >&2
    exit 1
  fi
fi

if [ -n "$release_json" ]; then
  mapfile -t asset_names < <(printf '%s' "$release_json" | python3 -c '
import json, sys
sys.stdout.reconfigure(newline="\n")
data = json.load(sys.stdin)
for asset in data.get("assets", []):
    name = (asset.get("name") or "").strip()
    if name:
        print(name)
')
  has_iso=0
  has_sha=0
  for name in "${asset_names[@]}"; do
    [ "$name" = "$ISO_NAME" ] && has_iso=1
    [ "$name" = "$SHA_NAME" ] && has_sha=1
  done
  if [ "${#asset_names[@]}" -ne 2 ] || [ "$has_iso" -ne 1 ] || [ "$has_sha" -ne 1 ]; then
    echo "[ERROR] tag $TAG already exists with different or missing assets; refusing to overwrite" >&2
    exit 1
  fi

  tmp="$smoke_tmp/release"
  mkdir -p "$tmp"
  if ! gh release download "$TAG" --repo "$REPO" --pattern "$SHA_NAME" --dir "$tmp" >/dev/null 2>&1; then
    echo "[ERROR] could not read the published checksum for tag $TAG; refusing to overwrite" >&2
    exit 1
  fi
  iso_digest="$(printf '%s' "$release_json" | python3 -c '
import json, sys
sys.stdout.reconfigure(newline="\n")
data = json.load(sys.stdin)
for asset in data.get("assets", []):
    if (asset.get("name") or "").strip() == sys.argv[1]:
        print((asset.get("digest") or "").strip().lower())
' "$ISO_NAME")"

  if [ -z "$iso_digest" ]; then
    # Older releases may not expose an asset digest; hash the published ISO.
    if ! gh release download "$TAG" --repo "$REPO" --pattern "$ISO_NAME" --dir "$tmp" >/dev/null 2>&1; then
      echo "[ERROR] could not read the published ISO for tag $TAG; refusing to overwrite" >&2
      exit 1
    fi
    iso_digest="sha256:$(sha256sum "$tmp/$ISO_NAME" | awk '{print $1}')"
  fi

  if ! cmp -s "$SHA_FILE" "$tmp/$SHA_NAME" || [ "$iso_digest" != "sha256:$LOCAL_HASH" ]; then
    echo "[ERROR] tag $TAG already exists with different files; refusing to overwrite" >&2
    exit 1
  fi
  echo "[release] $TAG already contains identical $ISO_NAME and $SHA_NAME; leaving them alone"
  exit 0
fi

gh release create "$TAG" "$ISO" "$SHA_FILE" \
  --repo "$REPO" \
  --title "AI/OS Debian $FLAVOR_VERSION" \
  --notes "Bootable Debian AI/OS ISO (base Debian $BASE_RELEASE), smoke-tested to the Hit List marker."
echo "[release] published $TAG ($ISO_NAME, $SHA_NAME)"
