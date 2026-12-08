#!/usr/bin/env python3
"""NativoRelay remote node client for OpenClaw skills (stdlib only).

Usage: python3 relay.py <device> <action> [JSON_ARGUMENTS]
Example: python3 relay.py notebook-windows browser.open '{"url":"https://example.org"}'
Requires NATIVO_RELAY_URL and NATIVO_RELAY_AUTOMATION_TOKEN.
"""
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

ALLOWED = {'system.info','gpu.info','projects.list','browser.open','browser.read',
           'browser.click','browser.fill','browser.screenshot','shell.run'}

def request(url, token, path, payload=None):
    data = None if payload is None else json.dumps(payload).encode('utf-8')
    req = urllib.request.Request(url.rstrip('/') + path, data=data,
        headers={'Authorization': 'Bearer ' + token, 'Content-Type': 'application/json'},
        method='POST' if payload is not None else 'GET')
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.load(r)

def main():
    if len(sys.argv) not in (3,4):
        print(__doc__, file=sys.stderr); return 2
    device, action = sys.argv[1:3]
    args = json.loads(sys.argv[3]) if len(sys.argv)==4 else {}
    if action not in ALLOWED or not isinstance(args, dict):
        raise ValueError('Invalid action or arguments.')
    base = os.getenv('NATIVO_RELAY_URL', '')
    token = os.getenv('NATIVO_RELAY_AUTOMATION_TOKEN', '')
    url = urllib.parse.urlparse(base)
    if url.scheme != 'https' and not (url.scheme=='http' and url.hostname in ('127.0.0.1','localhost')):
        raise ValueError('Use private HTTPS/Tailscale for remote communication.')
    if len(token) < 32:
        raise ValueError('NATIVO_RELAY_AUTOMATION_TOKEN is missing or invalid.')
    job = request(base, token, '/api/jobs', {'device':device,'action':action,'args':args})
    deadline = time.monotonic() + 100
    while time.monotonic() < deadline:
        state = request(base, token, '/api/jobs/'+job['id'])
        if state['status'] in ('done','failed'):
            result = state.get('result') or ''
            if result.startswith('data:image/jpeg;base64,'):
                import base64
                filename = 'relay-screenshot-'+job['id'][:10]+'.jpg'
                with open(filename, 'wb') as f: f.write(base64.b64decode(result.partition(',')[2]))
                result = 'Screenshot salvo localmente em '+filename
            print(json.dumps({'ok':bool(state.get('success')),'result':result},ensure_ascii=False))
            return 0 if state.get('success') else 1
        time.sleep(2)
    print(json.dumps({'ok':False,'pending':job['id'],'message':'The worker has not completed the task.'}))
    return 3

if __name__ == '__main__':
    try: sys.exit(main())
    except (OSError, ValueError, urllib.error.HTTPError, json.JSONDecodeError) as exc:
        print('NativoRelay error:', str(exc), file=sys.stderr)
        sys.exit(1)
