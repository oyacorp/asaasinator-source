#!/bin/sh
# PoC Level 2 kiosk boot. Runs after Tiny Core init, as root, from the RAM rootfs.
echo "ASAASINATOR_BOOT_OK" > /dev/console

export HOME=/home/tc
export USER=tc
export DISPLAY=:0

# Offline llama.cpp service (baked model, no network at runtime).
if [ -x /opt/llama/llama-server ]; then
  LD_LIBRARY_PATH=/opt/llama${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH} \
    /opt/llama/llama-server -m /opt/llama/model.gguf --host 127.0.0.1 --port 11434 -c 2048 \
    > /dev/console 2>&1 &
  echo "LLAMA_SERVICE_STARTED" > /dev/console
fi

# Start X with no desktop environment and no window manager.
if command -v Xorg >/dev/null 2>&1; then
  Xorg :0 -config /etc/X11/xorg.conf -nolisten tcp > /dev/console 2>&1 &
elif command -v Xfbdev >/dev/null 2>&1; then
  Xfbdev :0 -nolisten tcp -screen 0 1024x768x24 > /dev/console 2>&1 &
elif command -v Xvesa >/dev/null 2>&1; then
  Xvesa :0 -nolisten tcp -screen 1024x768x24 > /dev/console 2>&1 &
fi

for i in 1 2 3 4 5 6 7 8 9 10; do
  [ -S /tmp/.X11-unix/X0 ] && break
  sleep 1
done

APPS=$(cat /opt/asaasinator/examples/*.asaapp 2>/dev/null | grep -c '"appId"' 2>/dev/null || echo 0)
echo "APPS=$APPS" > /dev/console

# Kiosk launch: one app, fullscreen, no WM chrome or escape path.
/opt/asaasinator/bin/asaasinator asaasinator://weather-now.faketld > /dev/console 2>&1 &
echo "ASAASINATOR_LAUNCHED" > /dev/console
