#!/usr/bin/env python3
"""Offline smoke-check for source installer preview. Does NOT simulate Windows/.NET builds."""
from pathlib import Path
import json
import subprocess
import xml.etree.ElementTree as ET
root = Path(__file__).resolve().parents[1]
required = [
    'Install-Windows.cmd', 'Install-Linux.sh',
    'installers/windows/Control-Center.ps1', 'installers/windows/Install-Windows.ps1',
    'installers/windows/Setup-Worker.ps1', 'installers/windows/Build-Android.ps1',
    'installers/windows/Repair-Windows.ps1', 'installers/windows/Uninstall-Windows.ps1',
    'installers/linux/control-center.sh','installers/linux/install-linux.sh',
    'installers/linux/setup-worker.sh','installers/linux/build-android.sh',
    'installers/linux/repair-linux.sh','installers/linux/uninstall-linux.sh',
    'apps/NativoAgent.Mobile/PairingInbox.cs', 'docs/CONTROL_CENTER_V1.md',
    'tools/NativoAgent.BrowserBootstrap/NativoAgent.BrowserBootstrap.csproj'
]
for name in required:
    assert (root / name).is_file(), f'Missing {name}'
for p in (root / 'installers/linux').glob('*.sh'):
    subprocess.run(['bash', '-n', str(p)], check=True)
for p in root.rglob('*.csproj'):
    ET.parse(p)
for p in root.rglob('*.xaml'):
    ET.parse(p)
for p in root.rglob('*.json'):
    json.loads(p.read_text())
win=(root/'installers/windows/Install-Windows.ps1').read_text()
linux=(root/'installers/linux/install-linux.sh').read_text()
for s in (win,linux):
    assert 'NativoRelay.Worker.csproj' in s
    assert 'NativoRelay.Server.csproj' in s
    assert 'NativoAgent.csproj' in s
for name in ['installers/windows/Build-Android.ps1','installers/linux/build-android.sh']:
    s=(root/name).read_text()
    assert 'AndroidEnableFastDeployment=false' in s
    assert 'EmbedAssembliesIntoApk=true' in s
    assert 'install -r' in s
mobile=(root/'apps/NativoAgent.Mobile/Platforms/Android/MainActivity.cs').read_text()
assert 'nativo_pair_token' in mobile
assert 'net.nativoagent.mobile.MainActivity' in mobile
assert 'SecureStorage.Default.SetAsync("relay_token", token)' in (root/'apps/NativoAgent.Mobile/MainPage.xaml.cs').read_text()
worker=(root/'installers/windows/Setup-Worker.ps1').read_text()
assert "NATIVO_REMOTE_APPROVAL = $approval" in worker
assert "$approval = 'on'" in worker
assert 'if ($shellEnabled)' in worker
assert 'DELETE-DATA' in (root/'installers/windows/Uninstall-Windows.ps1').read_text()
assert 'DELETE-DATA' in (root/'installers/linux/uninstall-linux.sh').read_text()
print('Source-level smoke tests PASSED. Native Windows/.NET/Android installation still requires live validation.')
