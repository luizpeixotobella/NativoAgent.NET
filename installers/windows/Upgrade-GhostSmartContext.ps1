# Upgrade ONLY the installed Relay Server. Chat, tokens, worker and Ghost files stay intact.
# Requires an existing NativoAgentRelay Windows service and the .NET 10 SDK.
# Inspect the script before running unsigned preview source.
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Administrator access is required to change the Windows service.'
    exit 1
}
$serviceName = 'NativoAgentRelay'
$svc = Get-CimInstance Win32_Service -Filter "Name='$serviceName'"
if (-not $svc) { throw 'NativoAgentRelay not installed. Use the full Control Center installer first.' }
$oldCommand = $svc.PathName
if ([string]::IsNullOrWhiteSpace($oldCommand)) { throw 'Cannot determine previous service executable path.' }
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$release = Join-Path (Join-Path $env:ProgramFiles 'NativoAgent\releases') (Get-Date -Format 'yyyyMMdd-HHmmss')
$publishDir = Join-Path $release 'server'
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host 'Publishing new Relay release while existing service remains untouched...'
& $dotnet publish (Join-Path $project 'src\NativoRelay.Server\NativoRelay.Server.csproj') `
    -c Release -r win-x64 --self-contained true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Publish failed. Old service and chat data were not changed.' }
$newBinary = Join-Path $publishDir 'NativoRelay.Server.exe'
if (-not (Test-Path $newBinary)) { throw 'New Relay binary was not produced. Old service untouched.' }

$switched = $false
try {
    Write-Host 'Backing up the existing service executable configuration...'
    $backup = Join-Path $release 'previous-service-path.txt'
    Set-Content -LiteralPath $backup -Value $oldCommand -Encoding UTF8
    $running = (Get-Service $serviceName).Status -eq 'Running'
    if ($running) {
        Stop-Service -Name $serviceName -ErrorAction Stop
        (Get-Service $serviceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    & sc.exe config $serviceName binPath= "`"$newBinary`"" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Windows refused the new service path.' }
    $switched = $true
    Start-Service -Name $serviceName
    (Get-Service $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
    $healthy = $false
    for ($attempt=0; $attempt -lt 12; $attempt++) {
        try {
            $result = Invoke-RestMethod 'http://127.0.0.1:6060/api/health' -TimeoutSec 4
            if ($result.status -eq 'ok') { $healthy = $true; break }
        } catch { Start-Sleep -Seconds 2 }
    }
    if (-not $healthy) { throw 'New Relay failed health verification.' }
    Write-Host 'Ghost Smart Context installed. Existing phone token and chat files were preserved.' -ForegroundColor Green
    Write-Host 'No Android app reinstall is required for basic chat streaming.'
    Write-Host "Previous service command saved in: $backup"
}
catch {
    Write-Warning "Upgrade failed: $($_.Exception.Message)"
    if ($switched) {
        Write-Host 'Trying to restore the previous Relay executable path...'
        try {
            Stop-Service -Name $serviceName -ErrorAction SilentlyContinue
            & sc.exe config $serviceName binPath= $oldCommand | Out-Host
            if ($LASTEXITCODE -ne 0) { throw 'Rollback service config failed.' }
            if ($running) { Start-Service -Name $serviceName }
            Write-Host 'Previous service configuration restored.'
        } catch { Write-Warning "Automatic rollback failed. Previous command: $oldCommand" }
    }
    throw
}
