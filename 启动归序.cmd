@echo off
cd /d "%~dp0"
if not exist "output\app\Orderly.exe" (
  echo Build Orderly first.
  pause
  exit /b 1
)
set "ORDERLY_HOME=%~dp0.dev\data\app"
if exist ".dev\tools\dotnet\dotnet.exe" set "DOTNET_ROOT=%~dp0.dev\tools\dotnet"
start "" "output\app\Orderly.exe"
