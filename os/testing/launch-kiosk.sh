#!/bin/sh
# Launch the shell in the VM exactly as the OS image would (kiosk mode).
cd /home/debian/asa-qa || exit 1
pkill -9 -f asaasinator 2>/dev/null
sleep 2
AUTH=$(ls /run/user/1000/.mutter-Xwaylandauth.* 2>/dev/null | head -1)
DISPLAY=:0 XAUTHORITY="$AUTH" GDK_BACKEND=x11 \
  HOME=/home/debian/asa-profile XDG_DATA_HOME=/home/debian/asa-profile/.local/share \
  DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus XDG_RUNTIME_DIR=/run/user/1000 \
  ASAASINATOR_OS_SHELL=1 ASAASINATOR_BROKER="${ASAASINATOR_BROKER:-0}" \
  ./asaasinator >> /home/debian/asa-qa/kiosk.log 2>&1 &
sleep 8
pgrep -af asaasinator | head -1
