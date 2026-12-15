# Build a Hyper-V VHDX disk image with AI/OS pre-installed.
# Usage: ./build-vhdx.ps1 [ISO_PATH] [OUTPUT_VHDX]
param(
  [string]$ISO = "../dist-os/asaasinator-aios-1.0.0-amd64.iso",
  [string]$VHDX = "../dist-os/asaasinator-aios-1.0.0-amd64.vhdx",
  [int]$MemoryMB = 2048,
  [int]$CPUs = 2,
  [int]$DiskGB = 20
)

$ErrorActionPreference = "Stop"

$vmName = "aios-debian-build-$([guid]::NewGuid().ToString('N'))"

if (-not (Test-Path $ISO)) {
  Write-Error "ISO not found: $ISO"
  exit 1
}
# O3: live-only ISO has no installer; an unattended install would hang forever.
if (-not (Select-String -Path $ISO -Pattern "Install aSaaSinator" -SimpleMatch -Quiet -ErrorAction SilentlyContinue)) {
  Write-Error "$ISO is a live-only image (no Debian installer). Build one with AIOS_WITH_INSTALLER=1 ./os/build.sh debian"
  exit 1
}

Write-Host "[vhdx] Creating VM: $vmName"

# Create VHDX disk
New-VHD -Path $VHDX -SizeBytes ($DiskGB * 1GB) -Dynamic | Out-Null

# Create VM
New-VM -Name $vmName -MemoryStartupBytes "${MemoryMB}MB" -Generation 1 -VHDPath $VHDX | Out-Null
Set-VMProcessor -VMName $vmName -Count $CPUs | Out-Null

# Attach ISO as DVD
Add-VMDvdDrive -VMName $vmName | Out-Null
Set-VMDvdDrive -VMName $vmName -Path $ISO | Out-Null

# O4: boot from the DVD explicitly
$vmdvd = Get-VMDvdDrive -VMName $vmName
Set-VMFirmware -VMName $vmName -FirstBootDevice $vmdvd

Write-Host "[vhdx] Starting VM for unattended install (preseed)..."
Start-VM -Name $vmName

Write-Host "[vhdx] Waiting for installation to complete (VM will shut down)..."
while ($true) {
  $vm = Get-VM -Name $vmName
  if ($vm.State -ne 'Running') {
    Write-Host "[vhdx] VM state: $($vm.State) (installation complete)"
    break
  }
  Start-Sleep -Seconds 15
}

Write-Host "[vhdx] Removing VM..."
Stop-VM -Name $vmName -TurnOff -ErrorAction SilentlyContinue | Out-Null
Remove-VM -Name $vmName -Force | Out-Null

Write-Host "[vhdx] Done: $VHDX"
