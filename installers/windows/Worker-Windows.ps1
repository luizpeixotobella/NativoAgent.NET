# Starts the interactive user-session worker. No service account / admin rights needed.
#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$envPath = Join-Path $env:LOCALAPPDATA 'NativoAgent\worker.env'
$binaryPath = Join-Path $env:ProgramFiles 'NativoAgent\current-worker.txt'
if (-not (Test-Path $envPath)) { throw 'Worker configuration missing. Run the NativoAgent Control Center.' }
if (-not (Test-Path $binaryPath)) { throw 'Worker executable location missing. Reinstall or repair.' }
$worker = [IO.File]::ReadAllText($binaryPath).Trim()
if (-not (Test-Path $worker)) { throw "Worker executable missing: $worker" }
foreach ($line in [IO.File]::ReadAllLines($envPath)) {
    if (-not $line -or $line.StartsWith('#')) { continue }
    $index = $line.IndexOf('=')
    if ($index -le 0) { continue }
    $key = $line.Substring(0,$index)
    $value = $line.Substring($index+1)
    if ($key -notmatch '^NATIVO_[A-Z0-9_]+$') { continue }
    [Environment]::SetEnvironmentVariable($key, $value, 'Process')
}
Write-Host 'NativoAgent Worker - interactive desktop session' -ForegroundColor Cyan
Write-Host 'The worker stays on this computer and connects to the local private relay.'
Write-Host 'Keep this window open for local approvals; Ctrl+C stops the worker.'
# Start one instance only. Task Scheduler handles restart on next sign-in.
& $worker
if ($LASTEXITCODE -ne 0) { Write-Warning "Worker exited with code $LASTEXITCODE" }
