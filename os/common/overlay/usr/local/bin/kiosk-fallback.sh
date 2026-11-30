#!/bin/sh
# Run the kiosk session; if it exits or crashes, show why on tty1 and leave a
# usable shell instead of respawning silently into a black screen.
/usr/local/bin/kiosk-session.sh || true
{
  echo ""
  echo "=== AI/OS kiosk exited; last 50 lines of /var/log/kiosk.log ==="
  tail -n 50 /var/log/kiosk.log 2>/dev/null || echo "(no kiosk log)"
  echo "=== dropping to shell on tty1 ==="
} 2>&1 | tee /dev/tty1 /dev/ttyS0 > /dev/null 2>&1 || true
exec /bin/sh -i < /dev/tty1 > /dev/tty1 2>&1
