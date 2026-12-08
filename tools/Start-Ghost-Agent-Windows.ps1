# Optional launcher. Never overwrites Ghost files, model weights or existing servers.
# Run in a normal PowerShell (no elevation); close the existing localhost:8080 Ghost first.
$ErrorActionPreference = 'Stop'
$server = 'D:\GhostJI\runtime\llama-server.exe'
$model = 'D:\GhostJI\models\Qwen3-4B.gguf'
if (-not (Test-Path -LiteralPath $server) -or -not (Test-Path -LiteralPath $model)) {
    throw 'Ghost JI server/model missing. Set $server and $model to YOUR existing Ghost installation.'
}
$portInUse = Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue
if ($portInUse) { throw 'Port 8080 is in use. Stop the current Ghost server gracefully before launching this one.' }
Set-Location (Split-Path $server)
& $server -m $model -ngl 8 -c 8192 -np 1 --jinja --host 127.0.0.1 --port 8080
