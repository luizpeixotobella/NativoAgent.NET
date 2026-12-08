# Explicit per-device and per-project consent. Does NOT modify Ghost, SolOS or any project files.
#Requires -Version 5.1
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
function Put([string]$file, [string]$key, [string]$value) {
    if ($value.Contains("`r") -or $value.Contains("`n")) { throw 'Multiline config values are forbidden.' }
    $text = [IO.File]::ReadAllText($file)
    $pattern = '(?m)^' + [regex]::Escape($key) + '=.*$'
    $line = $key + '=' + $value
    if ([regex]::IsMatch($text, $pattern)) { $text = [regex]::Replace($text, $pattern, $line) }
    else { $text += "`r`n$line`r`n" }
    $tmp = $file + '.tmp'
    [IO.File]::WriteAllText($tmp, $text, [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $tmp -Destination $file -Force
}
function Read-Setting([string]$file,[string]$key) {
    foreach ($line in [IO.File]::ReadAllLines($file)) {
        if ($line.StartsWith($key + '=')) { return $line.Substring($key.Length+1) }
    }
    return ''
}
$principal=[Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this setup as administrator.' }
$serverFile=Join-Path $env:ProgramData 'NativoAgent\service.env'
$workerFile=Join-Path $env:LOCALAPPDATA 'NativoAgent\worker.env'
if (!(Test-Path $serverFile) -or !(Test-Path $workerFile)) { throw 'Install Relay and desktop Worker before configuring Agent Mode.' }
$device=Read-Setting $workerFile 'NATIVO_RELAY_DEVICE'
if ($device -notmatch '^[a-zA-Z0-9_-]{1,48}$') { throw 'Invalid or missing Worker device ID.' }
Write-Host "Configuring explicit agent tools for Worker: $device" -ForegroundColor Cyan
Write-Host 'Choose ONLY the specific source-code folder, not your entire OpenClaw home or drive.' -ForegroundColor Yellow
$root=(Read-Host 'Absolute source project directory').Trim().Trim('"')
if (-not [IO.Path]::IsPathRooted($root) -or -not (Test-Path -LiteralPath $root -PathType Container)) {
    throw 'Enter an existing absolute source-code directory.'
}
$root=(Resolve-Path -LiteralPath $root).Path
$confirm=(Read-Host "Allow the agent to inspect files in $root ? [type YES]").Trim()
if ($confirm -ne 'YES') { Write-Host 'No changes made.'; exit 0 }
$write=((Read-Host 'Allow source file edits with backups? [type YES to enable]').Trim() -eq 'YES')
$build=((Read-Host 'Allow project build/test commands? They can execute project scripts. [type YES to enable]').Trim() -eq 'YES')
Copy-Item $serverFile ($serverFile + '.agent-v12-backup') -Force
Copy-Item $workerFile ($workerFile + '.agent-v12-backup') -Force
Put $workerFile 'NATIVO_AGENT_PROJECT_ROOT' $root
Put $serverFile 'NATIVO_AGENT_DEVICE' $device
Put $serverFile 'NATIVO_AGENT_MODE' 'on'
Put $serverFile 'NATIVO_AGENT_ALLOW_WRITE' $(if($write){'on'}else{'off'})
Put $serverFile 'NATIVO_AGENT_ALLOW_BUILD' $(if($build){'on'}else{'off'})
Put $serverFile 'NATIVO_AGENT_MAX_CALLS' '8'
# Preserve the original restricted ACLs after our atomic replacement.
$adminSid='*S-1-5-32-544:F'
$systemSid='*S-1-5-18:F'
& icacls.exe $serverFile /inheritance:r /grant:r $adminSid $systemSid | Out-Null
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
& icacls.exe $workerFile /inheritance:r /grant:r "*${sid}:F" $adminSid $systemSid | Out-Null
Restart-Service NativoAgentRelay
Write-Host 'Agent Mode configured. Restart the desktop Worker to load the new root.' -ForegroundColor Green
Write-Host 'In the Android chat, start a message with /agent to authorize one task.'
Write-Host 'Normal messages remain chat-only. Build tools are not sandboxed.'
