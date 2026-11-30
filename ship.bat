@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

set "LAUNCH=shell"
set "RID=win-x64"
set "RID_SET=0"

:parse
if "%~1"=="" goto parsed
set "ARG=%~1"
if /I "%ARG:~0,9%"=="--launch=" (
  set "LAUNCH=%ARG:~9%"
  shift
  goto parse
)
if /I "%ARG%"=="--launch" (
  set "LAUNCH=%~2"
  shift
  shift
  goto parse
)
if /I "%ARG%"=="-h" goto usage
if /I "%ARG%"=="--help" goto usage
if "%RID_SET%"=="1" (
  echo [ERROR] unexpected argument: %ARG%
  exit /b 1
)
set "RID=%ARG%"
set "RID_SET=1"
shift
goto parse

:parsed
if /I not "%LAUNCH%"=="shell" if /I not "%LAUNCH%"=="devbrowser" (
  echo [ERROR] --launch must be shell or devbrowser ^(got: %LAUNCH%^)
  exit /b 1
)
for /f "tokens=3 delims=<>" %%v in ('findstr /C:"<Version>" AppHost.csproj') do set "VERSION=%%v"
if not defined VERSION set "VERSION=1.0.0"

echo [ship] publishing %RID% with defaultLaunch=%LAUNCH%
call build-single.bat %RID%
if errorlevel 1 exit /b 1

> "dist\ship.json" echo {"defaultLaunch":"%LAUNCH%","appControlsTheme":"on"}

set "STAGE=dist\ship-stage-%RID%-%LAUNCH%"
if exist "%STAGE%" rmdir /S /Q "%STAGE%"
mkdir "%STAGE%"
copy /Y "dist\asaasinator.exe" "%STAGE%\asaasinator.exe" >nul
if errorlevel 1 exit /b 1
copy /Y "dist\ship.json" "%STAGE%\ship.json" >nul
if errorlevel 1 exit /b 1

set "ZIP=dist\asaasinator-%VERSION%-%RID%-%LAUNCH%.zip"
if exist "%ZIP%" del /F /Q "%ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%STAGE%\asaasinator.exe','%STAGE%\ship.json' -DestinationPath '%ZIP%' -Force"
if errorlevel 1 (
  echo [ERROR] could not create %ZIP%
  exit /b 1
)
rmdir /S /Q "%STAGE%"

echo.
echo [OK] %ZIP%
echo      Contains asaasinator.exe + ship.json ^(defaultLaunch=%LAUNCH%^).
echo      Delete ship.json next to the binary to fall back to shell.
exit /b 0

:usage
echo Usage: ship.bat [--launch=shell^|devbrowser] [RID]
exit /b 0
