#!/usr/bin/env bash
# CI entry point: rebuild a flavor ISO when its base release moves, smoke-test
# it headlessly and publish a GitHub release. Never stores secrets in the repo.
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

for tool in python3 curl gh timeout qemu-system-x86_64; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "[ERROR] required tool not found: $tool" >&2
    exit 1
  fi
done

latest_release() {
  local distro="$1" url payload
  if [ "$distro" = alpine ]; then
    url="https://alpinelinux.org/releases.json"
    payload="$(curl -fsSL "$url")"
    printf '%s' "$payload" | python3 -c '
import json, sys
data = json.load(sys.stdin)
versions = [r["version"] for r in data.get("releases", []) if r.get("version")]
versions = [v for v in versions if all(p.isdigit() for p in v.split("."))]
print(max(versions, key=lambda s: [int(x) for x in s.split(".")]))'
  else
    url="https://deb.debian.org/debian/dists/stable/Release"
    payload="$(curl -fsSL "$url")"
    printf '%s' "$payload" | python3 -c '
import sys
for line in sys.stdin:
    if line.startswith("Version:"):
        print(line.split(":", 1)[1].strip())
        break'
  fi
}

is_newer() {
  python3 - "$1" "$2" <<'PY'
import sys
def key(v):
    return [int(p) for p in v.split(".") if p.isdigit()]
sys.exit(0 if key(sys.argv[2]) > key(sys.argv[1]) else 1)
PY
}

bump_patch() {
  python3 - "$1" <<'PY'
import re, sys
path = sys.argv[1]
text = open(path, encoding="utf-8").read()
match = re.search(r"^FLAVOR_VERSION=([0-9]+\.[0-9]+\.[0-9]+)", text, re.M)
major, minor, patch = (int(x) for x in match.group(1).split("."))
new = f"{major}.{minor}.{patch + 1}"
text = re.sub(r"^FLAVOR_VERSION=[0-9]+\.[0-9]+\.[0-9]+", "FLAVOR_VERSION=" + new,
              text, count=1, flags=re.M)
open(path, "w", encoding="utf-8").write(text)
print(new)
PY
}

for flavor in alpine debian; do
  env_file="flavors/$flavor/flavor.env"
  # shellcheck disable=SC1090
  . "$env_file"

  override_var="ASAASINATOR_LATEST_$(printf '%s' "$flavor" | tr '[:lower:]' '[:upper:]')"
  override="${!override_var:-}"
  if [ -n "$override" ]; then
    latest="$override"
  else
    if [ "$DRY_RUN" = "1" ]; then
      echo "[dry-run] checking latest $flavor base release over the network"
    fi
    latest="$(latest_release "$BASE_DISTRO")"
  fi

  if ! is_newer "$BASE_RELEASE" "$latest"; then
    echo "$flavor: up to date ($BASE_RELEASE)"
    continue
  fi

  echo "$flavor: base $BASE_RELEASE -> $latest"
  if [ "$DRY_RUN" = "1" ]; then
    echo "[dry-run] bump FLAVOR_VERSION and BASE_RELEASE in $env_file"
    echo "[dry-run] ./build.sh $flavor"
    echo "[dry-run] QEMU headless boot smoke test (marker AIOS_HIT_LIST_READY)"
    echo "[dry-run] sha256 + gh release create aios-$flavor-<version>"
    continue
  fi

  new_version="$(bump_patch "$env_file")"
  python3 - "$env_file" "$latest" <<'PY'
import re, sys
path, latest = sys.argv[1:]
text = open(path, encoding="utf-8").read()
text = re.sub(r"^BASE_RELEASE=.*$", "BASE_RELEASE=" + latest, text, count=1, flags=re.M)
open(path, "w", encoding="utf-8").write(text)
PY
  # shellcheck disable=SC1090
  . "$env_file"

  ./build.sh "$flavor"
  iso="dist-os/$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
  serial="dist-os/$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.serial.log"
  smoke=0
  timeout 120 qemu-system-x86_64 -m 2048 -display none -serial "file:$serial" \
    -monitor none -cdrom "$iso" -boot d || smoke=$?
  if [ "$smoke" -ne 0 ] || ! grep -q 'AIOS_HIT_LIST_READY' "$serial" 2>/dev/null; then
    gh issue create --title "AI/OS $flavor smoke test failed ($FLAVOR_VERSION)" \
      --body "The headless QEMU boot check for $iso did not reach the Hit List marker. Serial log attached in CI artifacts." || true
    echo "[ERROR] smoke test failed; opened an issue instead of releasing" >&2
    continue
  fi

  sha256sum "$iso" > "$iso.sha256"
  gh release create "aios-$flavor-$FLAVOR_VERSION" "$iso" "$iso.sha256" \
    --title "AI/OS $flavor $FLAVOR_VERSION (base $latest)" \
    --notes "Bootable AI/OS $flavor ISO. Built from base $latest; smoke-tested to Hit List."
done
