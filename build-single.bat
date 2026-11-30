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
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -p:PublishTrimmed=false ^
  -o "dist\stage-%RID%"
if errorlevel 1 exit /b 1

if not exist dist mkdir dist
copy /Y "dist\stage-%RID%\AppHost.exe" "dist\asaasinator.exe" >nul
if errorlevel 1 exit /b 1
rmdir /S /Q "dist\stage-%RID%" 2>nul

echo.
echo [OK] dist\asaasinator.exe
echo      Copy this one file anywhere and run it. Runtime, WebView native libs,
echo      the shell HTML and the model catalog are embedded.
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
