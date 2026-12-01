@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

call :resolve_dotnet
if "%DOTNET%"=="" (
  echo [ERROR] .NET SDK 8+ was not found.
  echo Install it from https://dotnet.microsoft.com/download/dotnet/8.0
  exit /b 1
)

echo [asaasinator] Using: %DOTNET%
"%DOTNET%" --version

set "INSTALLDIR=%LOCALAPPDATA%\asaasinator\app"
echo [1/4] Publishing to %INSTALLDIR%
"%DOTNET%" publish AppHost.csproj -c Release -r win-x64 --self-contained false -o "%INSTALLDIR%"
if errorlevel 1 exit /b 1

echo [2/4] Checking WebView2 runtime
reg query "HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" >nul 2>nul
if errorlevel 1 (
  reg query "HKCU\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" >nul 2>nul
)
if errorlevel 1 echo [WARN] WebView2 not detected. Install the Evergreen runtime: https://developer.microsoft.com/microsoft-edge/webview2/

echo [3/4] Registering asaasinator:// protocol (current user)
set "APP=%INSTALLDIR%\AppHost.exe"
reg add "HKCU\Software\Classes\asaasinator" /ve /d "URL:asaasinator App" /f >nul
reg add "HKCU\Software\Classes\asaasinator" /v "URL Protocol" /d "" /f >nul
reg add "HKCU\Software\Classes\asaasinator\shell\open\command" /ve /d "\"%APP%\" \"%%1\"" /f >nul
if errorlevel 1 echo [WARN] Protocol registration failed; launch with run.bat instead.

echo [4/4] Creating Start Menu shortcut
powershell -NoProfile -Command "$p=Join-Path ([Environment]::GetFolderPath('Programs')) 'asaasinator.lnk'; $s=(New-Object -ComObject WScript.Shell).CreateShortcut($p); $s.TargetPath='%APP%'; $s.WorkingDirectory='%INSTALLDIR%'; $s.Save()"
if errorlevel 1 echo [WARN] Shortcut creation failed.

echo.
echo [OK] Installed. Launch with: run.bat
echo     App URI example:  asaasinator://weather-now.faketld
exit /b 0

:resolve_dotnet
set "DOTNET="
for /f "tokens=*" %%i in ('where dotnet 2^>nul') do (
  set "DOTNET=%%i"
  goto :found
)
if exist "%USERPROFILE%\.dotnet\tools\dotnet.exe" set "DOTNET=%USERPROFILE%\.dotnet\tools\dotnet.exe"
if "%DOTNET%"=="" if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
:found
exit /b 0
