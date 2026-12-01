@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"

set "RID=win-x64"
if not "%~1"=="" set "RID=%~1"

call :resolve_dotnet
if "%DOTNET%"=="" (
  echo [ERROR] .NET SDK 8+ was not found.
  exit /b 1
)

echo [build] single-file publish for %RID%
"%DOTNET%" publish AppHost.csproj -c Release -r %RID% --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:IncludeContentInSingleFile=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -p:PublishTrimmed=false ^
  -o "dist\stage-%RID%"
if errorlevel 1 exit /b 1

if not exist dist mkdir dist
if exist "dist\stage-%RID%\AppHost.exe" copy /Y "dist\stage-%RID%\AppHost.exe" "dist\asaasinator-%RID%.exe" >nul
if exist "dist\stage-%RID%\AppHost" copy /Y "dist\stage-%RID%\AppHost" "dist\asaasinator-%RID%" >nul
if errorlevel 1 exit /b 1
rmdir /S /Q "dist\stage-%RID%" 2>nul

echo.
echo [OK] dist\asaasinator-%RID% (plus .exe on Windows)
echo      Single-file binary; WebView runtime is still required on the target OS.
echo      See docs/PLATFORMS.md and install.bat for per-platform requirements.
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
