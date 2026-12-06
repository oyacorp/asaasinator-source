@echo off
setlocal
rem Convenience wrapper at the repo root. The real OS launcher is os\run.bat.
if "%~1"=="/?" goto usage
if /I "%~1"=="-h" goto usage
if /I "%~1"=="--help" goto usage

call "%~dp0os\run.bat" %*
exit /b %ERRORLEVEL%

:usage
echo Usage: run_os.bat [alpine^|debian] [--dry-run] [--vbox] [--vbox-headless] [--hyperv]
echo.
echo Boots a built AI/OS ISO. Default: QEMU. VM options: VirtualBox / Hyper-V.
echo Examples:
echo   run_os.bat debian
echo   run_os.bat alpine --dry-run
rem   run_os.bat debian --vbox
rem   run_os.bat debian --hyperv
exit /b 0
