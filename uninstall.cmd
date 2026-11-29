@echo off
rem Double-click to remove Race Hub from SimHub (close SimHub first).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Uninstall
echo.
pause
