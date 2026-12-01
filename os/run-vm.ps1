param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('vbox','hyperv')]
    [string]$Backend,
    [Parameter(Mandatory=$true)]
    [string]$Iso,
    [string]$VmName = 'aios-vm',
    [switch]$Headless,
    [switch]$DryRun
)
$ErrorActionPreference = 'Continue'
if (-not (Test-Path $Iso)) { throw "ISO not found: $Iso" }
Write-Host "[vm] backend=$Backend iso=$Iso name=$VmName"
function Invoke-Step { param([string]$Label,[scriptblock]$Action)
  if ($DryRun) { Write-Host "[dry] $Label"; return }
  Write-Host "[vm] $Label"; & $Action
  if (($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) -or -not $?) { throw "$Label failed" }
}
if ($Backend -eq 'vbox') {
  $vbox = 'VBoxManage'
  foreach ($p in @("${env:ProgramFiles}\Oracle\VirtualBox\VBoxManage.exe","${env:ProgramFiles(x86)}\Oracle\VirtualBox\VBoxManage.exe")) { if (Test-Path $p) { $vbox = $p; break } }
  $cmd = Get-Command VBoxManage -ErrorAction SilentlyContinue
  if ($vbox -eq 'VBoxManage' -and $cmd) { $vbox = $cmd.Source }
  $null = & $vbox showvminfo $VmName --machinereadable 2>&1
  if ($LASTEXITCODE -ne 0) {
    Invoke-Step "createvm $VmName" { & $vbox createvm --name $VmName --ostype Debian_64 --register }
    Invoke-Step "modifyvm $VmName" { & $vbox modifyvm $VmName --memory 2048 --cpus 2 --graphicscontroller vboxvga --vram 16 --boot1 dvd --boot2 none --boot3 none --boot4 none }
    Invoke-Step "storagectl IDE" { & $vbox storagectl $VmName --name IDE --add ide --controller PIIX4 }
  }
  Invoke-Step "attach ISO" { & $vbox storageattach $VmName --storagectl IDE --port 0 --device 0 --type dvddrive --medium $Iso }
  if ($Headless) { Invoke-Step "startvm $VmName headless" { & $vbox startvm $VmName --type headless } }
  else { Invoke-Step "startvm $VmName" { & $vbox startvm $VmName } }
  Write-Host "[vm] VirtualBox VM '$VmName' started."
  exit 0
}
try { $null = Get-VMHost -ErrorAction Stop } catch { throw "Hyper-V management unavailable: $($_.Exception.Message). Run this session elevated / enable Hyper-V." }
$vm = Get-VM -Name $VmName -ErrorAction SilentlyContinue
if (-not $vm) {
  Invoke-Step "New-VM $VmName" { New-VM -Name $VmName -MemoryStartupBytes 2GB -Generation 1 -BootDevice CD -NoVHD | Out-Null; Set-VMProcessor -VMName $VmName -Count 2; Add-VMDvdDrive -VMName $VmName -Path $Iso }
} else { Invoke-Step "Set-VMDvdDrive $VmName" { Set-VMDvdDrive -VMName $VmName -Path $Iso } }
Invoke-Step "Start-VM $VmName" { Start-VM -Name $VmName }
Write-Host "[vm] Hyper-V VM '$VmName' started."
