#!/usr/bin/env bash
# Re-apply AI/OS branding after a base-system update. Idempotent.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

# When the tool is installed in an image (/usr/local/bin/aios-brand), its
# source template tree is not present: the build already rendered the branding
# into the overlay. Exit quietly so callers such as apt's DPkg::Post-Invoke do
# not fail the build.
if [ ! -d "common/overlay" ]; then
  exit 0
fi

usage() {
  echo "Usage: ./scripts/brand.sh <flavor> [--dry-run] [--root=/path]" >&2
}

DRY_RUN=0
ROOT="/"
FLAVOR=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1; shift ;;
    --root=*) ROOT="${1#--root=}"; shift ;;
    --root) ROOT="${2:-/}"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) if [ -n "$FLAVOR" ]; then echo "[ERROR] unexpected argument: $1" >&2; exit 1; fi
       FLAVOR="$1"; shift ;;
  esac
done

if [ -z "$FLAVOR" ] && [ -r "${ROOT#/}/etc/aios/flavor" ]; then
  # shellcheck disable=SC2034
  FLAVOR="$(cat "${ROOT}/etc/aios/flavor")"
fi
[ -n "$FLAVOR" ] || { usage; exit 1; }
ENV_FILE="flavors/$FLAVOR/flavor.env"
[ -f "$ENV_FILE" ] || { echo "[ERROR] unknown flavor: $FLAVOR" >&2; exit 1; }
# shellcheck disable=SC1090
. "$ENV_FILE"
export FLAVOR_ID FLAVOR_NAME FLAVOR_VERSION BASE_DISTRO BASE_RELEASE ARCH \
  BOOT_SPLASH_TEXT ACCENT_HEX WALLPAPER DEFAULT_LAUNCH HOSTNAME

if ! command -v envsubst >/dev/null 2>&1; then
  echo "[ERROR] envsubst not found (install gettext-base)." >&2
  exit 1
fi

LOG_DIR="${ROOT%/}/var/log"
LOG="$LOG_DIR/asaasinator-brand.log"
log() {
  if [ "$DRY_RUN" = "1" ]; then echo "[dry-run] $*" >&2; return; fi
  mkdir -p "$LOG_DIR"
  printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >> "$LOG"
}

TMP="${TMPDIR:-/tmp}/aios-brand-$$"
mkdir -p "$TMP"
trap 'rm -rf "$TMP"' EXIT

# relative template -> destination inside the target root
apply() {
  local template="$1" destination="$2" rendered target
  rendered="$TMP/${destination#/}"
  mkdir -p "$(dirname "$rendered")"
  envsubst < "common/overlay/$template" > "$rendered"
  target="$ROOT${destination}"
  if [ -f "$target" ] && [ "$(cat "$rendered")" = "$(cat "$target")" ]; then
    log "unchanged $destination"
    return
  fi
  log "update $destination"
  if [ "$DRY_RUN" = "0" ]; then
    mkdir -p "$(dirname "$target")"
    cp "$rendered" "$target"
  fi
}

apply etc/os-release.tmpl /etc/os-release
apply usr/lib/os-release.tmpl /usr/lib/os-release
apply etc/issue.tmpl /etc/issue
apply etc/motd.tmpl /etc/motd
apply etc/hostname.tmpl /etc/hostname
apply etc/default/grub.tmpl /etc/default/grub
apply etc/aios/accent.tmpl /etc/aios/accent
apply etc/aios/flavor.tmpl /etc/aios/flavor
apply etc/profile.d/aios-kiosk.sh.tmpl /etc/profile.d/aios-kiosk.sh
apply etc/local.d/aios-brand.start.tmpl /etc/local.d/aios-brand.start
apply etc/apt/apt.conf.d/99aios-brand.tmpl /etc/apt/apt.conf.d/99aios-brand
# Binary assets ship verbatim, with the same idempotent compare as apply().
copy_asset() {
  local source="$1" destination="$2" target
  target="$ROOT${destination}"
  if [ ! -f "common/overlay/$source" ]; then
    log "skip $destination (asset common/overlay/$source not in tree)"
    return
  fi
  if [ -f "$target" ] && cmp -s "common/overlay/$source" "$target"; then
    log "unchanged $destination"
    return
  fi
  log "update $destination"
  if [ "$DRY_RUN" = "0" ]; then
    mkdir -p "$(dirname "$target")"
    cp "common/overlay/$source" "$target"
  fi
}

apply usr/share/grub/themes/aios/theme.txt.tmpl /usr/share/grub/themes/aios/theme.txt
copy_asset usr/share/backgrounds/aios-wallpaper.jpg "$WALLPAPER"
copy_asset usr/share/backgrounds/aios-wallpaper.jpg /usr/share/grub/themes/aios/aios-wallpaper.jpg
# Boot animation assets (source GIF, extracted frames + still poster) ship verbatim too.
for boot_asset in common/overlay/usr/share/aios/boot-anim/*; do
  [ -f "$boot_asset" ] || continue
  copy_asset "usr/share/aios/boot-anim/${boot_asset##*/}" "/usr/share/aios/boot-anim/${boot_asset##*/}"
done
# The original SVG stays installed as the fallback background.
apply usr/share/backgrounds/wallpaper.svg.tmpl /usr/share/backgrounds/aios-wallpaper-fallback.svg

if [ "$DRY_RUN" = "0" ]; then
  chmod +x "$ROOT/etc/local.d/aios-brand.start" 2>/dev/null || true
fi
log "branding applied for $FLAVOR ($FLAVOR_NAME ${FLAVOR_VERSION})"
