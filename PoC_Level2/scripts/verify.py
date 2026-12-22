#!/usr/bin/env python3
"""Boot the PoC ISO headless in QEMU and verify the kiosk flow via serial console."""
import os
import re
import subprocess
import sys
import time

qemu, iso = sys.argv[1], sys.argv[2]
serial = os.path.join(os.path.dirname(iso), 'verify-serial.log')
log_path = os.environ.get('VERIFY_LOG', os.path.join(os.path.dirname(iso), 'verify.log'))
try:
    os.remove(serial)
except OSError:
    pass

cmd = [qemu, '-m', '4096', '-smp', '2', '-display', 'none',
       '-serial', 'file:' + serial, '-monitor', 'none', '-cdrom', iso, '-boot', 'd']
print('booting:', ' '.join(cmd), flush=True)
proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                        text=True, errors='replace')
deadline = time.time() + 180
log = ''
while time.time() < deadline and proc.poll() is None:
    try:
        with open(serial, 'r', errors='replace') as handle:
            log = handle.read()
    except OSError:
        pass
    if 'ASAASINATOR_LAUNCHED' in log and 'appResolved' in log:
        break
    time.sleep(1)
if proc.poll() is None:
    proc.terminate()
    try:
        proc.wait(timeout=10)
    except subprocess.TimeoutExpired:
        proc.kill()
try:
    with open(serial, 'r', errors='replace') as handle:
        log = handle.read()
except OSError:
    pass

with open(log_path, 'w') as handle:
    handle.write(log)

checks = {
    'boot marker': 'ASAASINATOR_BOOT_OK' in log,
    'example apps': bool(re.search(r'APPS=([1-9]\d*)', log)),
    'shell launched': 'ASAASINATOR_LAUNCHED' in log,
    'host ready': 'hostReady' in log,
    'app mounted': 'appResolved' in log and 'Weather Now' in log,
}
for name, ok in checks.items():
    print(('PASS ' if ok else 'FAIL ') + name)
for line in log.splitlines():
    if any(marker in line for marker in ('ASAASINATOR_', 'APPS=', 'appResolved', 'hostReady',
                                         'Kernel panic', 'Failed to execute', 'Fatal', 'error')):
        print('LOG:', line[:400])
print('serial log:', serial)
sys.exit(0 if all(checks.values()) else 1)
