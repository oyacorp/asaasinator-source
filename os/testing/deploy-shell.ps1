# Deploy the freshly built shell layer into the test VM and relaunch it.
#
# This is the fast iteration loop: no ISO rebuild. The VM has the base-layer
# packages installed once (see README.md), this script only swaps the shell.
#
#   ./os/testing/deploy-shell.ps1              # deploy the current dist/asaasinator
#   ./os/testing/deploy-shell.ps1 -Build       # rebuild the Linux binary first
param(
  [string]$VmName = "Debian_13_VBG_LinuxVMImages.COM",
  [string]$GuestUser = "debian",
  [string]$GuestPassword = "debian",
  [switch]$Build,
  [switch]$NoLaunch
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$vbox = "C:\Program Files\Oracle\VirtualBox\VBoxManage.exe"
if (-not (Test-Path $vbox)) { throw "VBoxManage not found at $vbox" }
$binary = Join-Path $root "dist\asaasinator"
if ($Build -or -not (Test-Path $binary)) {
  & "C:\Program Files\Git\bin\bash.exe" -lc "cd /d/Projects/_AI/aSaasinator && ./build-single.sh linux-x64"
  if ($LASTEXITCODE -ne 0) { throw "build-single.sh failed" }
}
function Guest([string[]]$args2) { & $vbox guestcontrol $VmName @args2 }
function GuestRun([string]$command) {
  Guest @("run", "--exe", "/bin/sh", "--username", $GuestUser, "--password", $GuestPassword, "--wait-stdout", "--", "-c", $command)
}
Write-Host "[deploy] stopping the running shell"
GuestRun "pkill -9 -f asaasinator; sleep 2; echo stopped" | Out-Null
Write-Host "[deploy] copying the launcher"
Guest @("copyto", "--username", $GuestUser, "--password", $GuestPassword,
  (Join-Path $PSScriptRoot "launch-kiosk.sh"), "/home/$GuestUser/launch-kiosk.sh") | Out-Null
Write-Host "[deploy] copying the binary + app roster"
Guest @("copyto", "--username", $GuestUser, "--password", $GuestPassword, $binary, "/home/$GuestUser/asa-qa/asaasinator") | Out-Null
foreach ($app in (Get-ChildItem (Join-Path $root "system-apps") -Directory | Where-Object { Test-Path (Join-Path $_.FullName ($_.Name + ".asaapp")) })) {
  Guest @("copyto", "--username", $GuestUser, "--password", $GuestPassword,
    (Join-Path $app.FullName ($app.Name + ".asaapp")),
    "/home/$GuestUser/asa-qa/system-apps/$($app.Name).asaapp") | Out-Null
}
if (-not $NoLaunch) {
  Write-Host "[deploy] relaunching the kiosk shell (fullscreen, frameless)"
  GuestRun "chmod +x /home/debian/asa-qa/asaasinator /home/debian/launch-kiosk.sh; sh /home/debian/launch-kiosk.sh" | Out-Null
}
Write-Host "[deploy] done"
