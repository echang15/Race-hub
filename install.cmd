@echo off
rem Double-click to build Race Hub and install it into SimHub (close SimHub first).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
echo.
pause
