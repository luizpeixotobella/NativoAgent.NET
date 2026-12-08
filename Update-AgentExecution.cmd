@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0installers\windows\Upgrade-AgentExecution.ps1"
if errorlevel 1 (
  echo Upgrade failed. Existing data should still be preserved. Check error output.
) else (
  echo Agent Execution update completed.
)
pause
endlocal
