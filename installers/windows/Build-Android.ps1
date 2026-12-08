# NativoAgent.NET Android APK wizard - builds a complete, debug-signed APK.
#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Yes([string]$question, [bool]$default=$true) {
    $label = if($default){'Y/n'}else{'y/N'}
    $answer = Read-Host "$question [$label]"
    if(-not $answer){return $default}
    return ($answer.ToLowerInvariant() -in @('y','yes'))
}
function Say([string]$x) { Write-Host "`n== $x ==" -ForegroundColor Cyan }
function Run-Dotnet([string[]]$arguments) {
    & $script:dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet command failed (exit $LASTEXITCODE). Review output above." }
}
function Locate-Jdk {
    $paths = @()
    if($env:JAVA_HOME){$paths += $env:JAVA_HOME}
    $paths += Get-ChildItem "$env:ProgramFiles\Microsoft" -Directory -ErrorAction SilentlyContinue |
        Where-Object {$_.Name -match '^jdk-21'} | ForEach-Object {$_.FullName}
    $paths += Get-ChildItem "$env:ProgramFiles\Eclipse Adoptium" -Directory -ErrorAction SilentlyContinue |
        Where-Object {$_.Name -match '^jdk-21'} | ForEach-Object {$_.FullName}
    $paths += (Join-Path $env:LOCALAPPDATA 'Microsoft\JDK-21')
    return ($paths | Where-Object { Test-Path (Join-Path $_ 'bin\javac.exe') } | Select-Object -First 1)
}
$source = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $source 'apps\NativoAgent.Mobile\NativoAgent.Mobile.csproj'
$dotnet = 'dotnet'
Say 'NativoAgent Mobile - APK Builder'
Write-Host 'Requires .NET 10 MAUI Android, Android SDK and JDK 21.'
Write-Host 'This creates a DEBUG-signed testing APK. It is not a Play Store release.'
if(-not (Yes 'Build the Android application now?')){return}
$sdks = @(& $dotnet --list-sdks)
if(-not ($sdks -match '^10\.')){throw '.NET 10 SDK is required. Run the setup wizard first.'}
$workloads = (& $dotnet workload list | Out-String)
if($workloads -notmatch 'maui-android') {
    if(-not (Yes 'Install .NET MAUI Android workload? (download required)')){throw 'maui-android workload required.'}
    Run-Dotnet -arguments @('workload','install','maui-android')
}
$jdk = Locate-Jdk
if(-not $jdk) {
    Say 'JDK 21 is missing'
    if((Get-Command winget -ErrorAction SilentlyContinue) -and (Yes 'Install Microsoft OpenJDK 21 using winget?')){
        & winget install --id Microsoft.OpenJDK.21 -e --accept-package-agreements --accept-source-agreements
        if($LASTEXITCODE -ne 0){throw 'JDK installation failed.'}
        $jdk = Locate-Jdk
    }
    if(-not $jdk){throw 'JDK 21 not found. Install JDK 21 and rerun APK Builder.'}
}
$env:JAVA_HOME = $jdk
$sdk = if($env:ANDROID_HOME){$env:ANDROID_HOME}else{Join-Path $env:LOCALAPPDATA 'Android\Sdk'}
if(-not (Test-Path (Join-Path $sdk 'platform-tools\adb.exe'))) {
    if(-not (Yes "Install Android SDK dependencies to $sdk? (large download)")){
        throw 'Android SDK not ready. Install it or set ANDROID_HOME.'
    }
    New-Item -ItemType Directory -Force -Path $sdk | Out-Null
    Run-Dotnet -arguments @('build',$project,'-t:InstallAndroidDependencies','-f','net10.0-android',"-p:AndroidSdkDirectory=$sdk","-p:JavaSdkDirectory=$jdk",'-p:AcceptAndroidSdkLicenses=True')
}
$env:ANDROID_HOME = $sdk
Say 'Build a standalone APK (Fast Deployment disabled)'
Run-Dotnet -arguments @('build',$project,'-f','net10.0-android','-c','Debug',"-p:AndroidSdkDirectory=$sdk","-p:JavaSdkDirectory=$jdk",'-p:AndroidEnableFastDeployment=false','-p:EmbedAssembliesIntoApk=true','-p:AndroidPackageFormats=apk')
$folder = Join-Path $source 'apps\NativoAgent.Mobile\bin\Debug\net10.0-android'
$apk = Get-ChildItem -Path $folder -Filter '*Signed.apk' -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if(-not $apk){
    $apk = Get-ChildItem -Path $folder -Filter '*.apk' -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
}
if(-not $apk){throw 'Build succeeded but no APK was found.'}
$dest = Join-Path $env:USERPROFILE 'Downloads\NativoAgent-Mobile-Debug.apk'
Copy-Item $apk.FullName $dest -Force
Say 'APK is ready'
Write-Host "APK: $dest" -ForegroundColor Green
Write-Host 'For manual install: copy this APK to your Android device and open it.'
$adb = Join-Path $sdk 'platform-tools\adb.exe'
if(-not (Test-Path $adb)){Write-Host 'ADB not available; use manual install.'; return}
if(-not (Yes 'Install or update the app through USB/ADB? (requires phone USB authorization)' $false)){return}
& $adb start-server | Out-Null
$devices = @(& $adb devices | Select-String '^([^\s]+)\s+device$' | ForEach-Object {$_.Matches[0].Groups[1].Value})
if($devices.Count -ne 1){
    Write-Host 'Connect exactly one authorized Android device. Current device list:'
    & $adb devices
    Write-Host "The APK can still be installed manually: $dest"
    return
}
$serial = $devices[0]
Say "Installing on the authorized Android device"
& $adb -s $serial install -r $dest
if($LASTEXITCODE -ne 0) {
    Write-Warning 'ADB install failed. If signatures differ, back up app data first; do not blindly uninstall.'
    return
}
Write-Host 'App installed successfully. It can also be paired with this local Relay.' -ForegroundColor Green
if(-not (Yes 'Offer secure connection settings to the app over authorized ADB? (phone will ask confirmation)' $true)){return}
$envFile = Join-Path $env:ProgramData 'NativoAgent\service.env'
if(-not (Test-Path $envFile)){Write-Host 'Relay configuration was not found. Pair manually in the app.'; return}
$tokenLine = [IO.File]::ReadAllLines($envFile) | Where-Object { $_.StartsWith('NATIVO_RELAY_PHONE_TOKEN=') } | Select-Object -First 1
if(-not $tokenLine){Write-Host 'Relay token was not found. Pair manually.'; return}
$token = $tokenLine.Substring('NATIVO_RELAY_PHONE_TOKEN='.Length)
$tail = Get-Command tailscale.exe -ErrorAction SilentlyContinue
if(-not $tail){
    $candidate = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    if(Test-Path $candidate){$tail = $candidate}
}
if($tail){& $tail serve status | Out-Host}
$address = Read-Host 'Enter your PRIVATE Tailscale HTTPS relay URL (blank to skip)'
if([string]::IsNullOrWhiteSpace($address)){return}
$uri = $null
if(-not [Uri]::TryCreate($address.Trim(),[UriKind]::Absolute,[ref]$uri) -or $uri.Scheme -ne 'https'){
    Write-Warning 'Only HTTPS private URLs are supported for phone pairing.'; return
}
# No token is placed in a QR code, URL, shell history or third-party service.
# ADB device must be authorized; the app prompts the user to accept before saving.
& $adb -s $serial shell am start -n 'net.nativoagent.mobile/.MainActivity' --es nativo_pair_url $uri.AbsoluteUri --es nativo_pair_token $token
if($LASTEXITCODE -ne 0){Write-Warning 'Automatic pairing did not open; enter URL and operator token in the app manually.'}
else{Write-Host 'Pairing request sent. Confirm it on your phone.' -ForegroundColor Green}
