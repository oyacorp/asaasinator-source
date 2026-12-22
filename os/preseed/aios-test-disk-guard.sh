#!/bin/sh
# Guard for the VM-only unattended install entry.
#
# It refuses unless this machine has exactly ONE hard disk, that disk is the
# expected disposable VirtualBox test disk (20 GiB, VBOX HARDDISK), and no
# other block device could be a target. On refusal nothing is written.
#
# On success it also generates a one-time random password for the test
# account, prints it as AIOS-TEST-PASSWORD (console + serial), and hands it to
# debconf so the unattended preseed never ships a reusable credential.

refuse() {
  echo
  echo "=============================================================="
  echo "AIOS VM-TEST INSTALL REFUSED: $*"
  echo "No disk was touched. Powering off."
  echo "=============================================================="
  sleep 6
  poweroff -f
}

disks=""
for dev in /sys/block/sd* /sys/block/vd*; do
  [ -e "$dev" ] || continue
  name=$(basename "$dev")
  case "$name" in sd*|vd*) ;; *) continue ;; esac
  removable=$(cat "$dev/removable" 2>/dev/null || echo 0)
  [ "$removable" = "1" ] && continue
  disks="$disks $name"
done
set -- $disks
[ "$#" -eq 1 ] || refuse "expected exactly one disk, found:$disks"

disk="$1"
sectors=$(cat "/sys/block/$disk/size" 2>/dev/null || echo 0)
[ "$sectors" = "41943040" ] || refuse "disk $disk is not the expected 20 GiB test disk (size=$sectors sectors)"

model=$(cat "/sys/block/$disk/device/model" 2>/dev/null | tr -s ' ' | sed 's/ *$//')
case "$model" in
  *VBOX*) ;;
  *) refuse "disk $disk model '$model' is not a VirtualBox virtual disk" ;;
esac

pass=$(tr -dc 'a-z0-9' < /dev/urandom | head -c 16)
debconf-set-selections <<EOF
passwd passwd/user-password password $pass
passwd passwd/user-password-again password $pass
EOF
msg="AIOS-TEST-PASSWORD: $pass (user sicarii, disposable VM only)"
echo "$msg"
echo "$msg" > /dev/tty1 2>/dev/null || true
echo "$msg" > /dev/ttyS0 2>/dev/null || true
echo "AIOS VM-TEST: using disposable disk /dev/$disk ($model, $sectors sectors)"
