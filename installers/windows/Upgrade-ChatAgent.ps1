# v1.3.5 agent execution preview: publish both Relay + Worker before touching the running installation.
# Service settings, conversations, Ghost model files and tokens are not replaced.
#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$source = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$serviceName = 'NativoAgentRelay'
$admin = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run as administrator.' }
$svc = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"
if (-not $svc) { throw 'NativoAgentRelay service not found. Install the full package first.' }
$oldPath = $svc.PathName
$root = Join-Path $env:ProgramFiles 'NativoAgent'
$pointer = Join-Path $root 'current-worker.txt'
$oldWorker = if (Test-Path $pointer) { [IO.File]::ReadAllText($pointer) } else { '' }
$wasRunning = (Get-Service $serviceName).Status -eq 'Running'
$release = Join-Path $root ('releases\v135-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$server = Join-Path $release 'server'
$worker = Join-Path $release 'worker'
New-Item -Path $server, $worker -ItemType Directory -Force | Out-Null
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
Write-Host 'Publishing Relay v1.3.5 and Worker v1.3.5 without touching the running service...' -ForegroundColor Cyan
& $dotnet publish (Join-Path $source 'src\NativoRelay.Server\NativoRelay.Server.csproj') -c Release -r win-x64 --self-contained true -o $server
if ($LASTEXITCODE -ne 0) { throw 'Relay publish failed. Old service was not touched.' }
& $dotnet publish (Join-Path $source 'src\NativoRelay.Worker\NativoRelay.Worker.csproj') -c Release -r win-x64 --self-contained true -o $worker
if ($LASTEXITCODE -ne 0) { throw 'Worker publish failed. Old service was not touched.' }
$newServer = Join-Path $server 'NativoRelay.Server.exe'
$newWorker = Join-Path $worker 'NativoRelay.Worker.exe'
if (-not (Test-Path $newServer) -or -not (Test-Path $newWorker)) { throw 'Missing published executables. Old service untouched.' }
[IO.File]::WriteAllText((Join-Path $release 'previous-server-path.txt'), $oldPath)
[IO.File]::WriteAllText((Join-Path $release 'previous-worker-path.txt'), $oldWorker)
$switched = $false
try {
    if ($wasRunning) {
        Stop-Service $serviceName -ErrorAction Stop
        (Get-Service $serviceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(35))
    }
    & sc.exe config $serviceName binPath= ('"' + $newServer + '"') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Could not switch Relay service executable.' }
    $switched = $true
    [IO.File]::WriteAllText($pointer, $newWorker, [Text.UTF8Encoding]::new($false))
    Start-Service $serviceName
    (Get-Service $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(35))
    $healthy = $false
    for ($i=0; $i -lt 12; $i++) {
        try {
            $result = Invoke-RestMethod 'http://127.0.0.1:6060/api/health' -TimeoutSec 4
            if ($result.status -eq 'ok' -and $result.version -like '1.3.5-native-agent-preview') { $healthy = $true; break }
        } catch {}
        Start-Sleep -Seconds 2
    }
    if (-not $healthy) { throw 'Relay v1.3.5 did not pass the health check.' }
    Write-Host 'v1.3.5 Relay and Worker binaries installed successfully.' -ForegroundColor Green
    Write-Host 'Close any old Worker window and reopen the Worker shortcut to use the v1.3.5 worker.'
    Write-Host 'Existing agent configuration is preserved. No need to reinstall Android for this update.'
    Write-Host "Rollback information was saved in $release"
} catch {
    Write-Warning "Upgrade failed: $($_.Exception.Message)"
    if ($switched) {
        try {
            Stop-Service $serviceName -ErrorAction SilentlyContinue
            & sc.exe config $serviceName binPath= $oldPath | Out-Host
            if ($LASTEXITCODE -ne 0) { throw 'Restoring old service path failed.' }
            if ($oldWorker) { [IO.File]::WriteAllText($pointer, $oldWorker, [Text.UTF8Encoding]::new($false)) }
            if ($wasRunning) { Start-Service $serviceName }
            Write-Host 'Original Relay/Worker pointers restored.'
        } catch { Write-Warning "Manual rollback may be required. Previous path: $oldPath" }
    }
    throw
}


