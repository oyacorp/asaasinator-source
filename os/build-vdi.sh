#!/usr/bin/env bash
# Build a VirtualBox VDI disk image with AI/OS pre-installed.
# Usage: ./build-vdi.sh [ISO_PATH] [OUTPUT_VDI]
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")"

ISO="${1:-../dist-os/asaasinator-aios-1.0.0-amd64.iso}"
VDI="${2:-../dist-os/asaasinator-aios-1.0.0-amd64.vdi}"
VM_NAME="aios-debian-build-$$"
MEMORY_MB=2048
CPUS=2
DISK_GB=20

if [ ! -f "$ISO" ]; then
  echo "[ERROR] ISO not found: $ISO" >&2
  exit 1
fi
# O3: this ISO is a live image with no installer, so an unattended install to the
# VDI can never finish. Fail fast with an explanation instead of hanging forever.
if command -v grep >/dev/null 2>&1 && ! grep -a -q "Install aSaaSinator" "$ISO"; then
  echo "[ERROR] $ISO is a live-only image (no Debian installer)." >&2
  echo "        Build an installer ISO first: AIOS_WITH_INSTALLER=1 ./os/build.sh debian" >&2
  exit 1
fi

VBOX="$(command -v VBoxManage || echo '')"
if [ -z "$VBOX" ]; then
  echo "[ERROR] VBoxManage not found. Install VirtualBox." >&2
  exit 1
fi

echo "[vdi] Creating VM: $VM_NAME"
"$VBOX" createvm --name "$VM_NAME" --ostype Debian_64 --register
"$VBOX" modifyvm "$VM_NAME" --memory "$MEMORY_MB" --cpus "$CPUS" --vram 16 \
  --graphicscontroller vboxvga --boot1 dvd --boot2 disk --boot3 none --boot4 none
"$VBOX" createmedium disk --filename "$VDI" --size $((DISK_GB * 1024))
"$VBOX" storagectl "$VM_NAME" --name IDE --add ide --controller PIIX4
"$VBOX" storageattach "$VM_NAME" --storagectl IDE --port 0 --device 0 --type dvddrive --medium "$ISO"
"$VBOX" storageattach "$VM_NAME" --storagectl IDE --port 1 --device 0 --type hdd --medium "$VDI"
# The install entry boots with a serial console; without a UART the installer
# stalls invisibly. Log serial to a file next to the VDI for diagnosis.
SERIAL_LOG="$(cygpath -w "$(dirname "$VDI")/vdi-install-serial.log" 2>/dev/null || echo "$(dirname "$VDI")/vdi-install-serial.log")"
"$VBOX" modifyvm "$VM_NAME" --uart1 0x3f8 4 --uartmode1 file "$SERIAL_LOG"

echo "[vdi] Starting VM for unattended install (preseed)..."
"$VBOX" startvm "$VM_NAME" --type headless

echo "[vdi] Waiting for installation to complete (VM will shut down)..."
while true; do
  STATE=$("$VBOX" showvminfo "$VM_NAME" --machinereadable | grep '^VMState=' | cut -d= -f2 | tr -d '"')
  if [ "$STATE" != "running" ]; then
    echo "[vdi] VM state: $STATE (installation complete)"
    break
  fi
  sleep 15
done

echo "[vdi] Detaching ISO and disk (keep the VDI file)..."
"$VBOX" storageattach "$VM_NAME" --storagectl IDE --port 0 --device 0 --type dvddrive --medium none || true
"$VBOX" storageattach "$VM_NAME" --storagectl IDE --port 1 --device 0 --type hdd --medium none || true

echo "[vdi] Unregistering VM (without deleting the VDI)..."
"$VBOX" unregistervm "$VM_NAME" || true

echo "[vdi] Compacting VDI..."
"$VBOX" modifymedium "$VDI" --compact

echo "[vdi] Done: $VDI"
