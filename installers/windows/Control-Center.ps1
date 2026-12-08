#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$base=$PSScriptRoot
function IsAdmin {
  $p=[Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
  return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
function RunAdmin([string]$script) {
  if(IsAdmin){ & $script; return }
  Write-Host 'This action requires Administrator approval.'
  $arg='-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $script + '"'
  $proc=Start-Process -FilePath 'powershell.exe' -ArgumentList $arg -Verb RunAs -Wait -PassThru
  if($proc.ExitCode -ne 0){Write-Warning "Action exited with code $($proc.ExitCode)"}
}
while($true){
  Write-Host "`n====== NATIVOAGENT.NET CONTROL CENTER ======" -ForegroundColor Cyan
  Write-Host '[1] Install / upgrade Relay + CLI (guided provider and Ghost setup)'
  Write-Host '[2] Install / configure desktop Worker (interactive at sign-in)'
  Write-Host '[3] Build / install / pair Android APK'
  Write-Host '[4] Repair installation (keep personal data)'
  Write-Host '[5] Uninstall (choose whether to retain data)'
  Write-Host '[6] Show service and worker status'
  Write-Host '[7] Configure scoped Agent Mode (file edits and builds)'
  Write-Host '[0] Exit'
  $choice=(Read-Host 'Choose').Trim()
  try{
    switch($choice){
      '1' {RunAdmin (Join-Path $base 'Install-Windows.ps1')}
      '2' {RunAdmin (Join-Path $base 'Setup-Worker.ps1')}
      '3' {RunAdmin (Join-Path $base 'Build-Android.ps1')}
      '4' {RunAdmin (Join-Path $base 'Repair-Windows.ps1')}
      '5' {RunAdmin (Join-Path $base 'Uninstall-Windows.ps1')}
      '6' {
        Get-Service -Name NativoAgentRelay -ErrorAction SilentlyContinue | Format-Table -AutoSize
        Get-ScheduledTask -TaskName 'NativoAgent Worker (Desktop)' -ErrorAction SilentlyContinue | Select-Object TaskName,State | Format-Table -AutoSize
        try {Invoke-RestMethod 'http://127.0.0.1:6060/api/health' -TimeoutSec 3 | Format-List}
        catch{Write-Warning 'Local relay did not respond to health check.'}
      }
      '7' {RunAdmin (Join-Path $base 'Configure-Agent-Mode.ps1')}
      '0' {return}
      default {Write-Host 'Unknown selection.'}
    }
  }catch{Write-Warning $_.Exception.Message}
  if($choice -ne '0'){Read-Host 'Press Enter to return to the menu' | Out-Null}
}
