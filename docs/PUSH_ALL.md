# `push-all.sh` — one-command GitLab push

Push **everything** to GitLab in one step. No agent required.

## Usage

```bash
./push-all.sh                 # push main + source + dist + OS ISO; rebuild ISO
./push-all.sh --skip-iso      # skip slow ISO rebuild
SKIP_ISO=1 ./push-all.sh      # same via env
GITLAB_USER=th3.sniff ./push-all.sh   # default already th3.sniff
GLAB_HOST=https://gitlab.com ./push-all.sh
REMOTE_MAIN=gitlab ./push-all.sh      # default 'gitlab' remote for main repo
```

On Windows run from **Git Bash** (`"C:\Program Files\Git\bin\bash.exe" -lc "cd /d/Projects/_AI/aSaasinator && ./push-all.sh"`).

## What it does (in order)

1. `git add -A`, commit pending work, `git push gitlab main` for **aSaasinator**.
2. `git archive HEAD` → strip generated artifacts (`bin/`, `obj/`, `dist/`, `dist-os/`, `*.iso`, `*.zip`, `*.exe`, `*.dll`, `*.pdb`, `node_modules/`, `PoC_Level2/build|venv|tools`, `os/build`, `.opencode`, `.git`) → push `th3.sniff/asaasinator-source` `main`. **Clean source, no generated artifacts.**
3. `build-single.sh linux-x64` + `build-single.bat win-x64`; stage `asaasinator`, `asaasinator.exe`, `ship.json`, `run.sh`/`run.bat`, `install.sh`/`install.bat`, `install-mac.sh`, `uninstall.sh`/`uninstall.bat`, `native-probe.sh`, system apps, `README.md`, `assets/asaasinator-192.png` → push `th3.sniff/asaasinator-release` `main`. **Software artifacts.**
4. (unless `--skip-iso`) `wsl.exe -d Debian -- ./os/build.sh debian` → `dist-os/asaasinator-aios-1.0.0-amd64.iso`; push (Git LFS `*.iso`) + run scripts → `th3.sniff/asaasinator-os` `main`. **OS image.**

## Requirements

`git`, `dotnet` (8+), `unzip`, `wsl.exe` + Docker for ISO. `cmd.exe` for Windows `.bat`. Git LFS for `*.iso`. **No repo visibility change.** **No app feature/branding change.** **Does not touch OS prebuilt ISO build for `aSaaSinator` app beyond rebuilding it.** (Alpine target untouched.)

## Notes

- `push-all.sh` commits "Sync before push-all" if working tree dirty. It does NOT rewrite license files.
- `.gitlab-ci.yml` still does CI builds; this script is for local one-shot publishing.
- GitHub `origin` suspended; targets `gitlab`.
