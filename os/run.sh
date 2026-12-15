#!/usr/bin/env bash
# Boot the default AI/OS flavor (or a named flavor) in QEMU.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/.." && pwd)"

DRY=0
FLAVOR=""
VM=""
for arg in "$@"; do
  case "$arg" in
    --dry-run) DRY=1 ;;
    --vbox) VM=vbox ;;
    -h|--help) echo "Usage: ./run.sh [alpine|debian] [--dry-run] [--vbox]"; exit 0 ;;
    *) if [ -n "$FLAVOR" ]; then echo "[ERROR] unexpected argument: $arg" >&2; exit 1; fi; FLAVOR="$arg" ;;
  esac
done

if [ -z "$FLAVOR" ]; then
  # shellcheck disable=SC1091
  . "$HERE/flavors/default.env"
  FLAVOR="$FLAVOR_ID"
fi
ENV_FILE="$HERE/flavors/$FLAVOR/flavor.env"
[ -f "$ENV_FILE" ] || { echo "[ERROR] unknown flavor: $FLAVOR" >&2; exit 1; }
# shellcheck disable=SC1090
. "$ENV_FILE"

ISO="$ROOT/dist-os/asaasinator-$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"
if [ ! -f "$ISO" ]; then
  echo "[ERROR] $ISO is missing. Build it first: ./os/build.sh $FLAVOR" >&2
  exit 1
fi

if [ "$VM" = "vbox" ]; then
  VBM="$(command -v VBoxManage || true)"
  [ -n "$VBM" ] || { echo "[ERROR] VBoxManage not found" >&2; exit 1; }
  VMNAME="aios-$FLAVOR_ID-$FLAVOR_VERSION"
  if ! "$VBM" showvminfo "$VMNAME" >/dev/null 2>&1; then
    set -x
    "$VBM" createvm --name "$VMNAME" --ostype Debian_64 --register
    "$VBM" modifyvm "$VMNAME" --memory 2048 --cpus 2 --graphicscontroller vboxvga --vram 16 \
      --boot1 dvd --boot2 none --boot3 none --boot4 none
    "$VBM" storagectl "$VMNAME" --name IDE --add ide --controller PIIX4
    set +x
  fi
  set -x
  "$VBM" storageattach "$VMNAME" --storagectl IDE --port 0 --device 0 --type dvddrive --medium "$ISO"
  "$VBM" startvm "$VMNAME"
  set +x
  exit 0
fi

QEMU="$(command -v qemu-system-x86_64 || true)"
if [ -z "$QEMU" ] && [ -x "$ROOT/PoC_Level2/tools/qemu/qemu-system-x86_64.exe" ]; then
  QEMU="$ROOT/PoC_Level2/tools/qemu/qemu-system-x86_64.exe"
fi
[ -n "$QEMU" ] || { echo "[ERROR] qemu-system-x86_64 not found" >&2; exit 1; }

# audio: PulseAudio on Linux. Adjust -audiodev if you need jack/oss/alsa.
if [ -z "${AIOS_QEMU_AUDIO:-}" ]; then
  if [ "$(uname -s)" = "Darwin" ]; then AIOS_QEMU_AUDIO='coreaudio,id=snd'; else AIOS_QEMU_AUDIO='pa,id=snd'; fi
fi
# O10: AIOS_QEMU_AUDIO=none disables audio devices (headless hosts without a sound server).
AUDIO_ARGS=(-audiodev "$AIOS_QEMU_AUDIO" -device intel-hda -device hda-duplex,audiodev=snd)
[ "$AIOS_QEMU_AUDIO" = "none" ] && AUDIO_ARGS=()
CMD=("$QEMU" -m 2048 -smp 2 -display sdl -device virtio-vga -usb -device usb-tablet "${AUDIO_ARGS[@]}" -cdrom "$ISO" -boot d)
echo "[boot] ${CMD[*]}"
if [ "$DRY" -eq 1 ]; then exit 0; fi
exec "${CMD[@]}"
