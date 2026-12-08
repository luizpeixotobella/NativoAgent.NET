#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$path = Join-Path $env:LOCALAPPDATA 'NativoAgent\worker.env'
if (!(Test-Path -LiteralPath $path)) { throw "Worker configuration missing in this user profile. Run the Worker setup first." }
Write-Host 'Native mode runs commands with the signed-in user permissions, outside the project folder too.' -ForegroundColor Yellow
Write-Host 'Only enable on your private, authenticated Relay/Worker. The AI can change files and execute programs without per-command prompts.' -ForegroundColor Yellow
$answer = Read-Host 'Enable native shell without per-command confirmation? Type YES'
if ($answer -ne 'YES') { Write-Host 'No changes made.'; exit }
$lines = [IO.File]::ReadAllLines($path) | Where-Object { $_ -notmatch '^NATIVO_REMOTE_(SHELL|APPROVAL)=' }
$lines = @($lines) + @('NATIVO_REMOTE_SHELL=on', 'NATIVO_REMOTE_APPROVAL=off')
$temp = $path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
$backup = $temp + '.bak'
$replaced = $false
try {
    [IO.File]::WriteAllBytes($temp, [byte[]]@())
    Set-Acl -LiteralPath $temp -AclObject (Get-Acl -LiteralPath $path)
    [IO.File]::WriteAllLines($temp, [string[]]$lines, [Text.UTF8Encoding]::new($false))
    [IO.File]::Replace($temp, $path, $backup)
    $replaced = $true
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    if ($replaced -and (Test-Path -LiteralPath $backup)) {
        Remove-Item -LiteralPath $backup -Force
    }
}
Write-Host 'Native mode enabled. Stop the old Worker with Ctrl+C and reopen its shortcut.' -ForegroundColor Green

