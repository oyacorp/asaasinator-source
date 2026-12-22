#!/usr/bin/env bash
# push-all.sh — push everything to GitLab in one command.
#   ./push-all.sh [--skip-iso]
set -euo pipefail
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
GITLAB_USER="${GITLAB_USER:-th3.sniff}"
GLAB_HOST="${GLAB_HOST:-https://gitlab.com}"
REMOTE_MAIN="${REMOTE_MAIN:-gitlab}"
SKIP_ISO="${SKIP_ISO:-0}"
[ "${1:-}" = "--skip-iso" ] && SKIP_ISO=1

log(){ printf '\033[1;36m[push-all]\033[0m %s\n' "$*"; }
need(){ command -v "$1" >/dev/null 2>&1 || { echo "[ERROR] missing tool: $1" >&2; exit 1; }; }

resolve_git(){
  if command -v git >/dev/null 2>&1; then echo git; return; fi
  for p in "/c/Program Files/Git/cmd/git.exe" "/c/Program Files/Git/bin/git.exe"; do [ -x "$p" ] && { echo "$p"; return; }; done
  echo git
}
GIT="$(resolve_git)"

SRC_URL="$GLAB_HOST/$GITLAB_USER/asaasinator-source.git"
DIST_URL="$GLAB_HOST/$GITLAB_USER/asaasinator-release.git"
OS_URL="$GLAB_HOST/$GITLAB_USER/asaasinator-os.git"

need "$GIT"; need dotnet
cd "$REPO_ROOT"
TMP="${TMPDIR:-/tmp}/aSaaSinator-push-all-$$"
mkdir -p "$TMP"; trap 'rm -rf "$TMP"' EXIT

log "push main repo -> $REMOTE_MAIN/main"
"$GIT" add -A || true
if ! "$GIT" diff --cached --quiet; then "$GIT" commit -m "Sync before push-all"; fi
"$GIT" push "$REMOTE_MAIN" main

log "re-export clean source -> asaasinator-source"
SRC_TMP="$TMP/source"; mkdir -p "$SRC_TMP"
"$GIT" archive --format=zip --output="$TMP/source.zip" HEAD
if command -v unzip >/dev/null 2>&1; then unzip -q "$TMP/source.zip" -d "$SRC_TMP"; else
  python3 -c "import zipfile,sys; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])" "$TMP/source.zip" "$SRC_TMP"
fi
rm -f "$TMP/source.zip"
( cd "$SRC_TMP"
  rm -rf bin obj dist dist-os .git node_modules PoC_Level2/build PoC_Level2/venv PoC_Level2/tools os/build .opencode
  find . \( -name '*.dll' -o -name '*.exe' -o -name '*.iso' -o -name '*.zip' -o -name '*.pdb' \) -delete 2>/dev/null || true
)
( cd "$SRC_TMP"
  "$GIT" init -q; "$GIT" add -A; "$GIT" commit -q -m "Update clean source import"; "$GIT" branch -M main
  "$GIT" remote add origin "$SRC_URL" 2>/dev/null || true
  "$GIT" pull origin main --allow-unrelated-histories -X ours 2>/dev/null || true
  "$GIT" add -A; "$GIT" commit -q -m "Update clean source import" 2>/dev/null || true
  "$GIT" push -u origin main )

log "rebuild binaries + stage dist -> asaasinator-release"
DIST="$REPO_ROOT/dist"; mkdir -p "$DIST"
bash "$REPO_ROOT/build-single.sh" linux-x64
if command -v cmd.exe >/dev/null 2>&1; then
  cmd.exe /c "$REPO_ROOT\\build-single.bat win-x64"
else
  dotnet publish "$REPO_ROOT/AppHost.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeContentInSingleFile=true -p:PublishTrimmed=false -o "$TMP/win" >/dev/null
  cp "$TMP/win/AppHost.exe" "$DIST/asaasinator-win-x64.exe" 2>/dev/null || true
fi
DIST_TMP="$TMP/dist"; mkdir -p "$DIST_TMP/assets"
[ -f "$DIST/asaasinator" ] && cp "$DIST/asaasinator" "$DIST_TMP/asaasinator" || true
if [ -f "$DIST/asaasinator-win-x64.exe" ]; then cp "$DIST/asaasinator-win-x64.exe" "$DIST_TMP/asaasinator.exe";
elif [ -f "$DIST/asaasinator.exe" ]; then cp "$DIST/asaasinator.exe" "$DIST_TMP/asaasinator.exe"; fi
# The public download always opens on the Hit List. Never inherit a stale
# dist/ship.json written by an earlier --launch=devbrowser run.
printf '{\n  "defaultLaunch": "shell",\n  "appControlsTheme": "on"\n}\n' > "$DIST_TMP/ship.json"
cp "$REPO_ROOT/scripts/dist-run.sh" "$DIST_TMP/run.sh"
cp "$REPO_ROOT/scripts/dist-run.bat" "$DIST_TMP/run.bat"
cp "$REPO_ROOT/scripts/dist-install.sh" "$DIST_TMP/install.sh"
cp "$REPO_ROOT/scripts/dist-uninstall.sh" "$DIST_TMP/uninstall.sh"
cp "$REPO_ROOT/scripts/native-probe.sh" "$DIST_TMP/native-probe.sh"
cp "$REPO_ROOT/scripts/install.bat" "$DIST_TMP/install.bat"
cp "$REPO_ROOT/install-mac.sh" "$DIST_TMP/install-mac.sh"
cp "$REPO_ROOT/scripts/uninstall.bat" "$DIST_TMP/uninstall.bat"
chmod +x "$DIST_TMP/run.sh" "$DIST_TMP/install.sh" "$DIST_TMP/install-mac.sh" "$DIST_TMP/uninstall.sh" "$DIST_TMP/native-probe.sh" 2>/dev/null || true
cp "$REPO_ROOT/README.md" "$DIST_TMP/README.md" 2>/dev/null || true
cp "$REPO_ROOT/assets/asaasinator-192.png" "$DIST_TMP/assets/asaasinator-192.png" 2>/dev/null || true
cp "$REPO_ROOT/assets/asaasinator-192.png" "$DIST_TMP/asaasinator-192.png" 2>/dev/null || true
# Base system apps travel with the download (same roster staging as ship.sh),
# so a fresh install's Hit List is populated without any import step.
mkdir -p "$DIST_TMP/system-apps"
EXPECTED_APPS=0
while IFS= read -r app; do
  app="${app%$'\r'}"
  case "$app" in ''|'#'*) continue ;; esac
  EXPECTED_APPS=$((EXPECTED_APPS + 1))
  cp "$REPO_ROOT/system-apps/$app/$app.asaapp" "$DIST_TMP/system-apps/$app.asaapp"
done < "$REPO_ROOT/system-apps/roster.txt"
STAGED_APPS=$(find "$DIST_TMP/system-apps" -maxdepth 1 -name '*.asaapp' | wc -l)
if [ "$STAGED_APPS" -ne "$EXPECTED_APPS" ]; then
  echo "[ERROR] staged $STAGED_APPS of $EXPECTED_APPS system apps for asaasinator-release" >&2
  exit 1
fi
log "staged $STAGED_APPS system apps + native-probe.sh for asaasinator-release"
( cd "$DIST_TMP"
  "$GIT" init -q; "$GIT" add -A; "$GIT" commit -q -m "Update software distribution artifacts"; "$GIT" branch -M main
  "$GIT" remote add origin "$DIST_URL" 2>/dev/null || true
  "$GIT" pull origin main --allow-unrelated-histories -X ours 2>/dev/null || true
  "$GIT" add -A; "$GIT" commit -q -m "Update software distribution artifacts" 2>/dev/null || true
  "$GIT" push -u origin main )

if [ "$SKIP_ISO" != "1" ]; then
  log "rebuild aSaaSinator AI/OS ISO -> asaasinator-os"
  OS_TMP="$TMP/os"; mkdir -p "$OS_TMP"
  ISO="$REPO_ROOT/dist-os/asaasinator-aios-1.0.0-amd64.iso"
  if command -v wsl.exe >/dev/null 2>&1; then
    wsl.exe -d Debian -- bash -c "cd '$REPO_ROOT/os' && ./build.sh debian" || echo "[warn] ISO rebuild failed; reusing existing ISO" >&2
  fi
  [ -f "$ISO" ] || { echo "[ERROR] ISO not found" >&2; exit 1; }
  cp "$ISO" "$OS_TMP/asaasinator-aios-1.0.0-amd64.iso"
  cp "$REPO_ROOT/os/run.sh" "$OS_TMP/run.sh"
  cp "$REPO_ROOT/os/run.bat" "$OS_TMP/os-run.bat" 2>/dev/null || true
  cp "$REPO_ROOT/os/run-vm.ps1" "$OS_TMP/run-vm.ps1" 2>/dev/null || true
  cp "$REPO_ROOT/run_os.bat" "$OS_TMP/run_os.bat" 2>/dev/null || true
  printf '# aSaaSinator AI/OS distribution\n' > "$OS_TMP/README.md"
  ( cd "$OS_TMP"
    "$GIT" init -q; "$GIT" lfs track '*.iso' 2>/dev/null || true; "$GIT" add -A; "$GIT" commit -q -m "Update aSaaSinator AI/OS ISO"; "$GIT" branch -M main
    "$GIT" remote add origin "$OS_URL" 2>/dev/null || true
    "$GIT" pull origin main --allow-unrelated-histories -X ours 2>/dev/null || true
    "$GIT" add -A; "$GIT" commit -q -m "Update aSaaSinator AI/OS ISO" 2>/dev/null || true
    "$GIT" push -u origin main )
else
  log "skipping ISO rebuild (--skip-iso)"
fi

log "done."
