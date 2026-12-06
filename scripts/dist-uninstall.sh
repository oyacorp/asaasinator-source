#!/usr/bin/env bash
set -euo pipefail
DEST="${HOME}/.local/opt/asaasinator"
[ "$(uname -s)" = "Darwin" ] && DEST="${HOME}/Applications/asaasinator"
BIN="${HOME}/.local/bin/asaasinator"
APPS="${HOME}/.local/share/applications"

rm -f "$BIN"
rm -rf "$DEST"
rm -f "$APPS/asaasinator.desktop"
if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database "$APPS" 2>/dev/null || true; fi
echo "[OK] Uninstalled aSaaSinator from the user profile."
echo "Remove %LOCALAPPDATA%/aSaaSinator or ~/.local/share/aSaaSinator manually if you want to delete saved data."
