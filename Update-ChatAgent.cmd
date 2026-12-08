@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0installers\windows\Upgrade-ChatAgent.ps1"
if errorlevel 1 (
 echo v1.3.5 update failed. Existing service should remain intact; inspect the log.
) else (
 echo v1.3.5 Relay and Worker installed. Android app unchanged.
 echo Run Enable-NativeWorker.cmd once as the signed-in Worker user, then restart the Worker.
)
pause
endlocal


