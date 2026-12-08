@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0installers\windows\Configure-Agent-Mode.ps1"
if errorlevel 1 echo Agent configuration failed. Check output.
pause
endlocal
