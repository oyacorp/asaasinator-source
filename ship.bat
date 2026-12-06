@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

set "LAUNCH=shell"
set "RID="
set "ALL=0"

:parse
if "%~1"=="" goto parsed
if /I "%~1"=="--launch" (set "LAUNCH=%~2" & shift & shift & goto parse)
set "arg=%~1"
if /I "!arg:~0,9!"=="--launch=" (set "LAUNCH=!arg:~9!" & shift & goto parse)
if /I "%~1"=="--all" (set "ALL=1" & shift & goto parse)
if /I "%~1"=="-h" goto usage
if /I "%~1"=="--help" goto usage
if not defined RID (set "RID=%~1" & shift & goto parse)
echo [ERROR] unexpected argument: %~1
exit /b 1

:parsed
if "%LAUNCH%"=="shell" goto launchok
if "%LAUNCH%"=="devbrowser" goto launchok
if "%LAUNCH%"=="assistant" goto launchok
echo [ERROR] --launch must be shell or devbrowser >&2
exit /b 1
:launchok

if "%ALL%"=="1" (
  for %%R in (win-x64 linux-x64 linux-arm64 osx-arm64 osx-x64) do (
    echo [ship-all] %%R
    call "%~dp0ship.bat" --launch=%LAUNCH% %%R
    if errorlevel 1 exit /b 1
  )
  echo [OK] All artifacts built under dist\
  exit /b 0
)

if "%RID%"=="" (
  set "RID=win-x64"
  if "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "RID=win-arm64"
)

for /f "tokens=2 delims==" %%a in ('findstr /B "<Version>" AppHost.csproj') do set "VERSION=%%a"
set "VERSION=%VERSION:</Version>=%"
if "%VERSION%"=="" set "VERSION=1.0.0"

echo [ship] publishing %RID% with defaultLaunch=%LAUNCH%
call "%~dp0build-single.bat" %RID%
if errorlevel 1 exit /b 1

echo {"defaultLaunch":"%LAUNCH%","appControlsTheme":"on"} > "dist\ship.json"

set "STAGE=dist\ship-stage-%RID%-%LAUNCH%"
if exist "%STAGE%" rmdir /S /Q "%STAGE%"
mkdir "%STAGE%"
if exist "dist\asaasinator-%RID%.exe" copy /Y "dist\asaasinator-%RID%.exe" "%STAGE%\asaasinator.exe" >nul
if exist "dist\asaasinator-%RID%" copy /Y "dist\asaasinator-%RID%" "%STAGE%\asaasinator" >nul
copy /Y "dist\ship.json" "%STAGE%\ship.json" >nul
if exist "scripts\dist-run.bat" copy /Y "scripts\dist-run.bat" "%STAGE%\run.bat" >nul
if exist "scripts\dist-run.sh" copy /Y "scripts\dist-run.sh" "%STAGE%\run.sh" >nul
if exist "scripts\dist-install.sh" copy /Y "scripts\dist-install.sh" "%STAGE%\install.sh" >nul
if exist "scripts\dist-uninstall.sh" copy /Y "scripts\dist-uninstall.sh" "%STAGE%\uninstall.sh" >nul

set "ZIP=dist\asaasinator-%VERSION%-%RID%-%LAUNCH%.zip"
if exist "%ZIP%" del /Q "%ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%STAGE%\*' -DestinationPath '%ZIP%' -Force"
if errorlevel 1 exit /b 1
rmdir /S /Q "%STAGE%" 2>nul

echo.
echo [OK] %ZIP%
echo      Contains the single-file binary + ship.json + dist run/install helpers.
exit /b 0

:usage
echo Usage: ship.bat [--launch=shell^|devbrowser] [--all] [RID]
exit /b 0
