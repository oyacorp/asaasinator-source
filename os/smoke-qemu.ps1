param(
    [string]$Flavor = "",
    [int]$TimeoutSec = 240
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here

if (-not $Flavor) {
    foreach ($line in Get-Content (Join-Path $here 'flavors\default.env')) {
        if ($line -match '^FLAVOR_ID=(.+)$') { $Flavor = $Matches[1] }
    }
}
$envFile = Join-Path $here "flavors\$Flavor\flavor.env"
if (-not (Test-Path $envFile)) { throw "Unknown flavor: $Flavor" }

$vars = @{}
foreach ($line in Get-Content $envFile) {
    if ($line -match '^([A-Z_]+)=(.*)$') {
        $vars[$Matches[1]] = $Matches[2].Trim('"')
    }
}
$iso = Join-Path $root "dist-os\$($vars['FLAVOR_ID'])-$($vars['FLAVOR_VERSION'])-$($vars['ARCH']).iso"
if (-not (Test-Path $iso)) { throw "Missing ISO: $iso (run os/build.sh $Flavor first)" }

$qemu = 'qemu-system-x86_64'
$bundled = Join-Path $root 'PoC_Level2\tools\qemu\qemu-system-x86_64.exe'
if (Test-Path $bundled) { $qemu = $bundled }
if (-not (Get-Command $qemu -ErrorAction SilentlyContinue) -and -not (Test-Path $qemu)) {
    throw "QEMU not found: $qemu"
}

$serial = Join-Path $root "dist-os\$($vars['FLAVOR_ID'])-smoke-serial.log"
Remove-Item $serial -ErrorAction SilentlyContinue
$arguments = @('-m','2048','-smp','2','-display','sdl','-device','virtio-vga','-usb','-device','usb-tablet','-serial',"file:$serial",'-monitor','none','-cdrom',"$iso",'-boot','d')
Write-Host "[smoke] $Flavor booting $iso"

$process = Start-Process -FilePath $qemu -ArgumentList $arguments -PassThru
$deadline = (Get-Date).AddSeconds($TimeoutSec)
$marker = $false
while ((Get-Date) -lt $deadline -and -not $process.HasExited) {
    if (Test-Path $serial) {
        $content = Get-Content $serial -Raw -ErrorAction SilentlyContinue
        if ($content -match 'AIOS_HIT_LIST_READY') { $marker = $true; break }
    }
    Start-Sleep -Milliseconds 500
}
if (-not $process.HasExited) {
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
}
$content = if (Test-Path $serial) { Get-Content $serial -Raw } else { '' }
$booted = $content -match 'ISOLINUX|SeaBIOS'
$marker = $content -match 'AIOS_HIT_LIST_READY'

# A respawning kiosk session prints the marker repeatedly; that is a crash
# loop, not a successful full load.
$xStarts = ([regex]::Matches($content, 'AIOS: starting Xorg')).Count +
           ([regex]::Matches($content, 'AIOS: starting Xvfb')).Count
$looping = $xStarts -gt 1
if ($looping) { Write-Host "[smoke] kiosk respawn loop detected ($xStarts X starts)" }

$ok = $booted -and $marker -and -not $looping
foreach ($line in ($content -split "`n" | Where-Object { $_ -match 'ISOLINUX|Failed to load|Boot failed|AIOS_|login|Kernel panic|error' } | Select-Object -Last 15)) {
    Write-Host "LOG: $($line.Trim())"
}
Write-Host "[smoke] $Flavor booted=$booted hitListReady=$marker serial=$serial"
if (-not $ok) { throw "$Flavor full-load smoke test FAILED" }
Write-Host "[smoke] $Flavor PASS"
