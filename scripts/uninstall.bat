@echo off
setlocal
set  DEST=%USERPROFILE%\.local\opt\asaasinator
set BINPATH=%USERPROFILE%\.local\bin\asaasinator

if exist %BINPATH% del %BINPATH%
if exist %DEST% rmdir /S /Q %DEST%

echo [OK] Uninstalled aSaaSinator from the user profile.
echo Remove %LOCALAPPDATA%\aSaaSinator manually if you want to delete saved data.

