@echo off
setlocal EnableDelayedExpansion
set "HERE=%~dp0"
set "BIN=%HERE%asaasinator.exe"
if not exist "%BIN%" set "BIN=%HERE%asaasinator"
if not exist "%BIN%" (
  echo [ERROR] Shipped binary not found. >&2
  exit /b 1
)
"%BIN%" %*
exit /b %ERRORLEVEL%
