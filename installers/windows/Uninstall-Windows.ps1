#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Join-Path $env:ProgramFiles 'NativoAgent'
$data=Join-Path $env:ProgramData 'NativoAgent'
Write-Host 'NativoAgent Uninstaller' -ForegroundColor Cyan
Write-Host 'Relay service, interactive Worker task, installed releases and desktop shortcuts can be removed.'
Write-Host 'Tailscale and personal workspaces outside managed folders will NOT be touched.'
$confirm=Read-Host 'Type UNINSTALL to proceed (otherwise cancel)'
if($confirm -cne 'UNINSTALL'){Write-Host 'Cancelled.';return}
$task=Get-ScheduledTask -TaskName 'NativoAgent Worker (Desktop)' -ErrorAction SilentlyContinue
if($task){
    if($task.State -eq 'Running') {Stop-ScheduledTask -TaskName 'NativoAgent Worker (Desktop)' -ErrorAction SilentlyContinue}
    Unregister-ScheduledTask -TaskName 'NativoAgent Worker (Desktop)' -Confirm:$false
}
$service=Get-Service -Name NativoAgentRelay -ErrorAction SilentlyContinue
if($service){
    if($service.Status -ne 'Stopped'){
        Stop-Service NativoAgentRelay -Force
        $service.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))
    }
    & sc.exe delete NativoAgentRelay | Out-Host
    if($LASTEXITCODE -ne 0){throw 'Could not remove Windows service.'}
}
$local=Join-Path $env:LOCALAPPDATA 'NativoAgent'
$workerLauncher=Join-Path $local 'Worker-Windows.ps1'
if(Test-Path $workerLauncher){Remove-Item $workerLauncher -Force}
foreach($link in @('NativoAgent Chat.url','NativoAgent Worker.lnk')){
    $p=Join-Path (Join-Path $env:PUBLIC 'Desktop') $link
    if(Test-Path $p){Remove-Item $p -Force}
}
if(Test-Path $root){Remove-Item $root -Recurse -Force}
Write-Host 'Program binaries and startup entries removed.' -ForegroundColor Green
Write-Host 'Private data includes chat history, workspace, credentials and model files.'
$purge=Read-Host 'Type DELETE-DATA to delete managed private data (press Enter to preserve)'
if($purge -ceq 'DELETE-DATA'){
  if(Test-Path $data){Remove-Item $data -Recurse -Force}
  if(Test-Path (Join-Path $local 'worker.env')){Remove-Item (Join-Path $local 'worker.env') -Force}
  Write-Host 'Managed private data deleted. External/custom workspaces preserved.' -ForegroundColor Yellow
}else{
  Write-Host "Data preserved at $data" -ForegroundColor Green
  Write-Host "Worker settings preserved in $local"
}
Write-Host 'Tailscale Serve settings were not changed. Review them separately if you no longer use this relay.'
