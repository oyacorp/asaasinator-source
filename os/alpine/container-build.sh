#!/usr/bin/env bash
# Runs inside the Alpine builder container. Builds a bootable ISO with
# mkinitfs + xorriso (mkimage is not published in the Alpine repositories).
set -euo pipefail

: "${FLAVOR_ID:?}" "${FLAVOR_VERSION:?}" "${BASE_RELEASE:?}" "${ARCH:?}"

WORK=/work
OUT=/out
ROOTFS="$WORK/rootfs"
ISODIR="$WORK/isodir"
ISO="$OUT/$FLAVOR_ID-$FLAVOR_VERSION-$ARCH.iso"

rm -rf "$ROOTFS" "$ISODIR"
mkdir -p "$ROOTFS/etc/apk" "$ISODIR/boot/isolinux"

REPO="https://dl-cdn.alpinelinux.org/alpine/v${BASE_RELEASE}"
printf '%s/main\n%s/community\n' "$REPO" "$REPO" > "$ROOTFS/etc/apk/repositories"

apk --root "$ROOTFS" --arch x86_64 --no-cache --initdb --allow-untrusted add \
  alpine-base linux-lts mkinitfs bash gtk+3.0 webkit2gtk-4.1 \
  xorg-server xf86-video-fbdev xvfb openbox xdotool alsa-utils gcompat mesa-dri-gallium \
  cage seatd foot wayland libinput libnotify libc6-compat

# Overlay: branding, kiosk session, autologin and the published binary.
cp -R "$WORK/overlay/." "$ROOTFS/"

# Kiosk user (Alpine base has no tc account).
chroot "$ROOTFS" adduser -D -s /bin/sh tc 2>/dev/null || true
chroot "$ROOTFS" addgroup tc wheel 2>/dev/null || true
# Wayland kiosk: seatd owns /dev input/DRM access; the kiosk user needs all
# of these groups before cage can open a seat.
for group in seat video input render; do
  chroot "$ROOTFS" addgroup -S "$group" 2>/dev/null || true
  chroot "$ROOTFS" addgroup tc "$group" 2>/dev/null || true
done

chroot "$ROOTFS" rc-update add seatd default 2>/dev/null || true
chroot "$ROOTFS" rc-update add aios-bootsound boot 2>/dev/null || true

# Alpine's initramfs uses a diskless root: nlplug-findfs looks for an
# *.apkovl.tar.gz on the boot media and unpacks it into a tmpfs sysroot.
# Without one it reports "Mounting boot media: failed" and drops to a shell.
# Firmware blobs (1.1 GB) are not needed by the emulated hardware, and the
# kernel/initramfs in /boot are already on the ISO. Excluding both keeps the
# unpacked apkovl inside the default tmpfs sysroot (half of VM memory).
tar -C "$ROOTFS" -czf "$ISODIR/aios.apkovl.tar.gz" \
  --exclude='./lib/firmware' --exclude='./boot' .

KVER="$(ls "$ROOTFS/lib/modules" | head -n 1)"
mkinitfs -b "$ROOTFS" -C gzip -o "$ISODIR/boot/corepure64.gz" "$KVER"

if [ -f "$ROOTFS/boot/vmlinuz64" ]; then
  cp "$ROOTFS/boot/vmlinuz64" "$ISODIR/boot/vmlinuz64"
else
  cp "$ROOTFS/boot/vmlinuz-lts" "$ISODIR/boot/vmlinuz64"
fi

cat > "$ISODIR/boot/isolinux/isolinux.cfg" <<'CFG'
SERIAL 0 115200
DEFAULT aios
PROMPT 0
TIMEOUT 30
ONTIMEOUT aios
LABEL aios
MENU LABEL AI/OS
KERNEL /boot/vmlinuz64
INITRD /boot/corepure64.gz
APPEND loglevel=7 console=tty0 console=ttyS0,115200 init=/sbin/init
CFG
cp /usr/share/syslinux/isolinux.bin "$ISODIR/boot/isolinux/isolinux.bin"
# ISOLINUX needs its .c32 modules next to isolinux.bin (ldlinux.c32, menu.c32, ...).
cp /usr/share/syslinux/*.c32 "$ISODIR/boot/isolinux/"

# Rock Ridge keeps the apkovl/kernel filenames case-sensitive for Linux's
# iso9660 driver (nlplug-findfs globs for *.apkovl.tar.gz).
xorriso -as mkisofs -iso-level 3 -rock -o "$ISO" \
  -b boot/isolinux/isolinux.bin -c boot/isolinux/boot.cat \
  -no-emul-boot -boot-load-size 4 -boot-info-table "$ISODIR"

echo "[OK] $ISO"
