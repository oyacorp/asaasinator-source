@echo off
setlocal EnableDelayedExpansion
cd /d  %~dp0

set DEST=%USERPROFILE%\.local\opt\asaasinator
set BINPATH=%USERPROFILE%\.local\bin\asaasinator

if not exist %DEST% mkdir %DEST%
if not exist %USERPROFILE%\.local\bin mkdir %USERPROFILE%\.local\bin

if exist asaasinator.exe (
  copy /Y asaasinator.exe %DEST%\asaasinator.exe
) else if exist asaasinator-win-x64.exe (
  copy /Y asaasinator-win-x64.exe %DEST%\asaasinator.exe
) else (
  echo [ERROR] Shipped binary not found.
  exit /b 1
)

copy /Y ship.json %DEST%\ship.json 2>nul

mklink %BINPATH% %DEST%\asaasinator.exe 2>nul || (
  echo [WARNING] Could not create symlink. Run %DEST%\asaasinator.exe directly.
)

if exist assets\asaasinator-192.png (
  mkdir %DEST%\assets 2>nul
  copy /Y assets\asaasinator-192.png %DEST%\assets\asaasinator-192.png
)

if exist system-apps (
  mkdir %DEST%\system-apps 2>nul
  copy /Y system-apps\*.asaapp %DEST%\system-apps\ >nul
)

echo [OK] Installed to %DEST%
echo Run: %BINPATH%
echo Uninstall with: uninstall.bat

