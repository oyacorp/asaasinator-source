@echo off
setlocal EnableDelayedExpansion
set "ROOT=%~dp0.."
set "HERE=%~dp0"

set "FLAVOR="
set "DRY=0"
set "VM="
:parse
if "%~1"=="" goto parsed
if /I "%~1"=="--dry-run" set "DRY=1" & shift & goto parse
if /I "%~1"=="--vbox" set "VM=vbox" & shift & goto parse
if /I "%~1"=="--vbox-headless" set "VM=vbox-headless" & shift & goto parse
if /I "%~1"=="--hyperv" set "VM=hyperv" & shift & goto parse
if /I "%~1"=="-h" goto usage
if /I "%~1"=="--help" goto usage
if not defined FLAVOR set "FLAVOR=%~1" & shift & goto parse
echo [ERROR] unexpected argument: %~1
exit /b 1

:parsed
if not defined FLAVOR (
  for /f "tokens=2 delims==" %%a in ('findstr /B "FLAVOR_ID=" "%HERE%flavors\default.env"') do set "FLAVOR=%%a"
)
if not exist "%HERE%flavors\%FLAVOR%\flavor.env" (
  echo [ERROR] unknown flavor: %FLAVOR%
  exit /b 1
)
for /f "tokens=2 delims==" %%a in ('findstr /B "FLAVOR_ID=" "%HERE%flavors\%FLAVOR%\flavor.env"') do set "FID=%%a"
for /f "tokens=2 delims==" %%a in ('findstr /B "FLAVOR_VERSION=" "%HERE%flavors\%FLAVOR%\flavor.env"') do set "FVER=%%a"
for /f "tokens=2 delims==" %%a in ('findstr /B "ARCH=" "%HERE%flavors\%FLAVOR%\flavor.env"') do set "ARCH=%%a"

set "ISO=%ROOT%\dist-os\asaasinator-%FID%-%FVER%-%ARCH%.iso"
if not exist "%ISO%" (
  echo [ERROR] %ISO% is missing. Build it first from Git Bash: ./os/build.sh %FLAVOR%
  exit /b 1
)

if defined VM goto vm_boot

set "QEMU=qemu-system-x86_64"
if exist "%ROOT%\PoC_Level2\tools\qemu\qemu-system-x86_64.exe" set "QEMU=%ROOT%\PoC_Level2\tools\qemu\qemu-system-x86_64.exe"

echo [boot] "%QEMU%" -m 2048 -smp 2 -display sdl -device virtio-vga -usb -device usb-tablet -audiodev dsound,id=snd -device intel-hda -device hda-duplex,audiodev=snd -cdrom "%ISO%" -boot d
if "%DRY%"=="1" exit /b 0
"%QEMU%" -m 2048 -smp 2 -display sdl -device virtio-vga -usb -device usb-tablet -audiodev dsound,id=snd -device intel-hda -device hda-duplex,audiodev=snd -cdrom "%ISO%" -boot d
exit /b %ERRORLEVEL%

:vm_boot
set "BACKEND=%VM%"
set "HEADLESS="
if /I "%VM%"=="vbox-headless" (set "BACKEND=vbox" & set "HEADLESS=-Headless")
set "VMNAME=aios-%FID%-%FVER%"
echo [vm] powershell -File "%HERE%run-vm.ps1" -Backend %BACKEND% -Iso "%ISO%" -VmName "%VMNAME%" %HEADLESS%
if "%DRY%"=="1" exit /b 0
powershell -NoProfile -ExecutionPolicy Bypass -File "%HERE%run-vm.ps1" -Backend %BACKEND% -Iso "%ISO%" -VmName "%VMNAME%" %HEADLESS%
exit /b %ERRORLEVEL%

:usage
echo Usage: os\run.bat [alpine^|debian] [--dry-run] [--vbox] [--vbox-headless] [--hyperv]
exit /b 0
