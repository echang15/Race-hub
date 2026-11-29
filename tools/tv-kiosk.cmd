@echo off
rem ---------------------------------------------------------------------------
rem  Race Hub - open the TV page full screen on the laptop connected to your TV.
rem  Usage:  tv-kiosk.cmd 192.168.1.20        (the sim PC's address)
rem          tv-kiosk.cmd 192.168.1.20 8899   (optional port)
rem  To exit kiosk mode press Alt+F4.
rem ---------------------------------------------------------------------------
setlocal
set "SIMPC=%~1"
set "PORT=%~2"
if "%PORT%"=="" set "PORT=8899"
if "%SIMPC%"=="" set /p "SIMPC=Sim PC address (shown in SimHub > Race Hub, e.g. 192.168.1.20): "
set "URL=http://%SIMPC%:%PORT%/tv"

set "CHROME=%ProgramFiles%\Google\Chrome\Application\chrome.exe"
if not exist "%CHROME%" set "CHROME=%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"
if not exist "%CHROME%" set "CHROME=%LocalAppData%\Google\Chrome\Application\chrome.exe"

if exist "%CHROME%" (
  start "" "%CHROME%" --kiosk --autoplay-policy=no-user-gesture-required --disable-session-crashed-bubble --user-data-dir="%LocalAppData%\RaceHubKiosk" "%URL%"
) else (
  start "" msedge --kiosk "%URL%" --edge-kiosk-type=fullscreen --autoplay-policy=no-user-gesture-required --no-first-run
)
endlocal
