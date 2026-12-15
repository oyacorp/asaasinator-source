# OS testing without an ISO rebuild

The official image is built from two layers (`./os/build.sh debian base`, then
`./os/build.sh debian shell`). For fast iteration we run the shell layer on a
plain Debian VM that already has the base packages.

## One-time VM setup (documented, already done on this machine)

- VirtualBox VM: `Debian_13_VBG_LinuxVMImages.COM` (Debian 13, user `debian`/`debian`,
  Guest Additions installed).
- Install the base packages in the VM (same list as `os/debian/config/package-lists/aios.list.chroot`):

```sh
sudo apt-get update
sudo apt-get install -y libwebkit2gtk-4.1-0 libgtk-3-0 libnotify4 xserver-xorg xserver-xorg-video-vesa \
  xserver-xorg-video-fbdev libgl1-mesa-dri xauth openbox xterm wmctrl feh scrot xclip xdotool \
  libsecret-tools alsa-utils fonts-dejavu-core fonts-noto-core fonts-noto-color-emoji
```

- Stage the app folder once: `/home/debian/asa-qa/` with the binary, `system-apps/*.asaapp`,
  `launch-kiosk.sh` and the profile `/home/debian/asa-profile/`.

## The fast loop

```powershell
./os/testing/deploy-shell.ps1 -Build     # rebuild linux-x64, copy into the VM, relaunch
```

Roughly a minute end to end: `dotnet publish` plus the guest copy. No ISO work.
Run it twice in a row - that is the iteration proof (see the task log).

The VM behaves like the OS image because the launcher sets
`ASAASINATOR_OS_SHELL=1`, which turns on fullscreen/frameless, the floating dock
and floating windows exactly as `/etc/aios/flavor.env` does on the real image.

## What still needs the real ISO

Boot menu/splash, GRUB, the live-boot initramfs, installer entries, and any
package-level change (the base layer). Those are verified once at the end from
both layers together.
