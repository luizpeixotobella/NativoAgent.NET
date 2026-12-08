#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$base=Join-Path $env:ProgramFiles 'NativoAgent'
$config=Join-Path $env:ProgramData 'NativoAgent\service.env'
Write-Host 'NativoAgent Repair: retains conversations, settings, models and workspace.' -ForegroundColor Cyan
if(-not (Test-Path $config)){throw 'Configuration is missing. Use Install/Upgrade; no data was deleted.'}
$service=Get-Service -Name NativoAgentRelay -ErrorAction SilentlyContinue
if(-not $service){throw 'Relay service not registered. Use Install/Upgrade; no data was deleted.'}
$details=& sc.exe qc NativoAgentRelay
$bin=($details | Select-String 'BINARY_PATH_NAME').Line
if(-not $bin){throw 'Unable to read service executable path.'}
Write-Host $bin
Write-Host 'Ensuring automatic service startup and recovery settings...'
& sc.exe config NativoAgentRelay start= auto | Out-Null
if($LASTEXITCODE -ne 0){throw 'Unable to configure service startup.'}
& sc.exe failure NativoAgentRelay reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
if($service.Status -eq 'Running'){
  $choice=Read-Host 'Restart Relay service to re-read configuration? [y/N]'
  if($choice -match '^(y|yes)$'){Restart-Service NativoAgentRelay -Force}
}else{Start-Service NativoAgentRelay}
try{Invoke-RestMethod 'http://127.0.0.1:6060/api/health' -TimeoutSec 3 | Format-List}
catch{Write-Warning 'Health endpoint unavailable. Check Windows Event Viewer; you may run Install/Upgrade for a new binary.'}
$worker=Join-Path $base 'current-worker.txt'
if(Test-Path $worker){
  $binary=[IO.File]::ReadAllText($worker).Trim()
  if(Test-Path $binary){Write-Host 'Worker binary is present.'}
  else{Write-Warning 'Worker binary missing; use Install/Upgrade.'}
}
Get-ScheduledTask -TaskName 'NativoAgent Worker (Desktop)' -ErrorAction SilentlyContinue | Select-Object TaskName,State | Format-Table -AutoSize
Write-Host 'Repair checks completed. No user data was removed.' -ForegroundColor Green
