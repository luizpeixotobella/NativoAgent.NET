#Requires -Version 5.1
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Ask([string]$question, [string]$default='') {
    $answer = Read-Host "$question [$default]";
    if ([string]::IsNullOrWhiteSpace($answer)) { return $default }
    return $answer.Trim()
}
function Yes([string]$question, [bool]$default=$true) {
    $text = if ($default) {'Y/n'} else {'y/N'}
    $result = Read-Host "$question [$text]"
    if (-not $result) { return $default }
    return ($result.ToLowerInvariant() -in @('y','yes'))
}
function PrivateFile([string]$file) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls.exe $file /inheritance:r /grant:r "*${sid}:F" '*S-1-5-18:F' '*S-1-5-32-544:F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not protect $file" }
}
function ReadConfig([string]$file) {
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($file)) {
        if (-not $line -or $line.StartsWith('#')) { continue }
        $index = $line.IndexOf('=')
        if ($index -gt 0) { $values[$line.Substring(0,$index)] = $line.Substring($index+1) }
    }
    return $values
}
$root = Join-Path $env:ProgramFiles 'NativoAgent'
$data = Join-Path $env:ProgramData 'NativoAgent'
$conf = Join-Path $data 'service.env'
if (-not (Test-Path $conf)) { throw 'Install the Relay first using Control Center.' }
$values = ReadConfig $conf
if (-not $values.ContainsKey('NATIVO_RELAY_WORKER_TOKEN')) { throw 'Relay worker token missing. Repair the installation.' }
$binaryPointer = Join-Path $root 'current-worker.txt'
if (-not (Test-Path $binaryPointer)) { throw 'Worker was not published. Run the full installer to publish it.' }
$exe = [IO.File]::ReadAllText($binaryPointer).Trim()
if (-not (Test-Path $exe)) { throw 'Worker binary is missing; run Install/Upgrade.' }
Write-Host 'NativoAgent Worker installation' -ForegroundColor Cyan
Write-Host 'This worker runs ONLY in your signed-in Windows desktop session.'
Write-Host 'Local approvals need a visible PowerShell window. Do not run it as LocalSystem.'
Write-Host 'Close any old manually started Worker using the same device name before starting this one.'
$projectDir = Ask 'Projects directory for projects.list' (Join-Path $env:USERPROFILE 'Projects')
$deviceDefault = ($env:COMPUTERNAME.ToLowerInvariant() -replace '[^a-z0-9_-]', '-')
if ($deviceDefault.Length -gt 48) { $deviceDefault = $deviceDefault.Substring(0,48) }
$device = Ask 'Worker device name' $deviceDefault
if ($device -notmatch '^[a-zA-Z0-9_-]{1,48}$') { throw 'Invalid device name.' }
$shellEnabled = Yes 'Allow the remote agent to request PowerShell commands? (local confirmation still required)' $false
$approval = 'on'
$allow = ''
if ($shellEnabled) {
    Write-Host 'Remote shell is powerful. Every command will require approval on this PC.' -ForegroundColor Yellow
    $allow = Ask 'Allowed persistent executable names, semicolon-separated (or blank)' ''
}
$shellMode = if($shellEnabled) {'on'} else {'off'}
$settings = [ordered]@{
  NATIVO_RELAY_URL = 'http://127.0.0.1:6060'
  NATIVO_RELAY_WORKER_TOKEN = $values['NATIVO_RELAY_WORKER_TOKEN']
  NATIVO_RELAY_DEVICE = $device
  NATIVO_PROJECTS_DIR = $projectDir
  NATIVO_REMOTE_SHELL = $shellMode
  NATIVO_REMOTE_APPROVAL = $approval
  NATIVO_BG_ALLOWLIST = $allow
}
$local = Join-Path $env:LOCALAPPDATA 'NativoAgent'
New-Item -ItemType Directory -Force -Path $local | Out-Null
$workerConf = Join-Path $local 'worker.env'
$lines = @('# NativoAgent Worker - private local configuration')
foreach ($key in $settings.Keys) {
  $value = [string]$settings[$key]
  if ($value.Contains("`r") -or $value.Contains("`n")) { throw "Newline not allowed in $key" }
  $lines += "$key=$value"
}
$temporary = "$workerConf.tmp"
[IO.File]::WriteAllLines($temporary, $lines, ([System.Text.UTF8Encoding]::new($false)))
PrivateFile $temporary
Move-Item $temporary $workerConf -Force
PrivateFile $workerConf
$launcherDest = Join-Path $local 'Worker-Windows.ps1'
Copy-Item (Join-Path $PSScriptRoot 'Worker-Windows.ps1') $launcherDest -Force
$taskName = 'NativoAgent Worker (Desktop)'
if (Yes 'Start worker automatically when you sign in to Windows?' $true) {
    $account = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $launcherDest + '"')
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
    $principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
    $settingsTask = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settingsTask -Force | Out-Null
    Write-Host 'Worker will launch at sign-in, in the interactive desktop session.' -ForegroundColor Green
    if (Yes 'Start worker now? (a visible window opens)' $true) {
        Start-Process powershell.exe -ArgumentList ('-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $launcherDest + '"')
    }
} else {
    $old = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($old) { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false }
    Write-Host 'Worker configured. Launch with NativoAgent Worker shortcut when needed.'
}
$shortcut = Join-Path $env:PUBLIC 'Desktop\NativoAgent Worker.lnk'
$wsh = New-Object -ComObject WScript.Shell
$link = $wsh.CreateShortcut($shortcut)
$link.TargetPath = 'powershell.exe'
$link.Arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $launcherDest + '"'
$link.WorkingDirectory = $local
$link.Save()
if (Yes 'Download Chromium browser for the desktop Worker now? (optional, large download)' $false) {
    $source = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    $bootstrap = Join-Path $source 'tools\NativoAgent.BrowserBootstrap\NativoAgent.BrowserBootstrap.csproj'
    & dotnet run --project $bootstrap --configuration Release
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Chromium installation failed. Other Worker features can still run.' }
}
Write-Host 'Worker setup complete.' -ForegroundColor Green
