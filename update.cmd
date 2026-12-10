@echo off
rem Double-click me: installs the newest XIVChatHub-source zip from Downloads, then commits and pushes.
set "MSG="
set /p MSG=What changed? (press Enter to skip):
if "%MSG%"=="" set "MSG=Update XIVChatHub"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0update.ps1" "%MSG%"
echo.
pause
