@echo off
setlocal
cd /d "%~dp0"
echo Ghost Smart Context preview - backing up your existing NativoAgent installation is recommended.
echo Run this updater from an Administrator command prompt (right-click this CMD, Run as administrator).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0installers\windows\Upgrade-GhostSmartContext.ps1"
if errorlevel 1 (
    echo Update did not complete. Review the error above; previous chat data was not intentionally modified.
) else (
    echo Ghost Smart Context update completed.
)
pause
