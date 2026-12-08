@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0installers\windows\Enable-NativeWorker.ps1"
pause
endlocal
