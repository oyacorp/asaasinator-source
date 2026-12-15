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
"%DOTNET%" build AppHost.csproj -c Debug
if errorlevel 1 exit /b 1

"%DOTNET%" run --project AppHost.csproj -c Debug --no-build -- %*
exit /b %ERRORLEVEL%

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
