#!/bin/sh
# Sandbox end-to-end check for the Debian test VM (Linux + bubblewrap).
#
#   1. Host-file isolation with the same mount shape as
#      PrivilegedSandbox.BuildArguments: a file outside the allowlist must be
#      unreachable, the app's own dir must stay readable.
#   2. A privileged app PACKAGE (fixture) is seeded, launched under bwrap by
#      the shell binary, appends valid AND malformed records; only the valid
#      ones may reach Mine.
#
# Usage (in the VM): sh sandbox-e2e.sh [/path/to/asaasinator] [/path/to/probe.asaapp]
set -e
BIN="${1:-/home/debian/asa-qa/asaasinator}"
FIXTURE="${2:-/home/debian/sandbox-probe.asaapp}"
export DISPLAY="${DISPLAY:-:0}"
if [ -z "$XAUTHORITY" ]; then
  XAUTHORITY=$(ls /run/user/1000/.mutter-Xwaylandauth.* 2>/dev/null | head -1)
  export XAUTHORITY
fi
export HOME=/home/debian/asa-profile
export XDG_DATA_HOME="$HOME/.local/share"

if ! command -v bwrap >/dev/null 2>&1; then
  echo "bwrap is not installed (sudo apt-get install -y bubblewrap)" >&2
  exit 2
fi

echo "== 1. host-file isolation =="
ROOT=/tmp/asa-demo
rm -rf "$ROOT"
mkdir -p "$ROOT/app" "$ROOT/queue" "$ROOT/secret"
echo top-secret > "$ROOT/secret/host-only.txt"
echo mine > "$ROOT/app/own.txt"

run_sandboxed() {
  bwrap --unshare-all --die-with-parent --new-session \
    --proc /proc --dev /dev --tmpfs /tmp \
    --ro-bind /usr /usr \
    --symlink usr/bin /bin --symlink usr/sbin /sbin \
    --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
    --ro-bind-try /etc/ld.so.cache /etc/ld.so.cache \
    --ro-bind "$ROOT/app" "$ROOT/app" \
    --bind "$ROOT/queue" "$ROOT/queue" \
    --chdir "$ROOT/app" -- "$@"
}

echo "-- outside the allowlist (must fail) --"
if run_sandboxed /bin/cat "$ROOT/secret/host-only.txt" 2>&1; then
  echo "ISOLATION FAILED: host file was readable" >&2
  exit 1
fi
echo "-- inside the app dir (must print mine) --"
test "$(run_sandboxed /bin/cat "$ROOT/app/own.txt")" = "mine"

echo "== 2. privileged app package -> worker -> one-way queue -> Mine =="
SYSTEM_APPS="$(dirname "$BIN")/system-apps"
mkdir -p "$SYSTEM_APPS"
cp "$FIXTURE" "$SYSTEM_APPS/sandbox-probe.asaapp"
"$BIN" --sandbox-launch sandbox-probe
echo "exit=$?"

echo "== 3. Mine rows in the profile database =="
python3 - <<'EOF'
import sqlite3, os
db = os.path.join(os.environ["XDG_DATA_HOME"], "asaasinator", "asa-store.sqlite")
c = sqlite3.connect(db)
for row in c.execute("SELECT offer_id, label FROM asa_mine WHERE offer_id LIKE 'sandbox-probe%' ORDER BY offer_id"):
    print("mine:", row[0], "·", row[1])
EOF
