#!/usr/bin/env bash
# Regenerate the PNG frame sequence that the boot animation player uses.
#
# The canonical source is the animated boot.gif. feh can only render the first
# frame of a GIF, so the ISO ships frames extracted from it instead. ffmpeg is
# needed on the build machine only; the running kiosk just needs feh.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

DIR="common/overlay/usr/share/aios/boot-anim"
GIF="$DIR/boot.gif"
[ -f "$GIF" ] || { echo "[ERROR] missing $GIF" >&2; exit 1; }
command -v ffmpeg >/dev/null 2>&1 || { echo "[ERROR] ffmpeg not found" >&2; exit 1; }

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
ffmpeg -hide_banner -loglevel error -y -i "$GIF" -vsync 0 -pix_fmt pal8 \
  "$tmp/frame-%02d.png"

# The first frame doubles as the resting poster when no poster was supplied.
if [ ! -f "$DIR/poster.jpg" ] && [ -f "$tmp/frame-01.png" ]; then
  ffmpeg -hide_banner -loglevel error -y -i "$tmp/frame-01.png" -q:v 3 \
    "$DIR/poster.jpg"
fi

rm -f "$DIR"/frame-*.png
cp "$tmp"/frame-*.png "$DIR"/
echo "[OK] $(find "$DIR" -name 'frame-*.png' | wc -l) frames extracted from $GIF"
