@echo off
cd /d "%~dp0"
pwsh -NoProfile -File scripts\build\Build.ps1 -Portable -Test
if errorlevel 1 pause
