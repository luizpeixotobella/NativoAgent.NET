const $ = id => document.getElementById(id);
let token = '';
let inFlight = false;
const actions = { 'browser.open':['url'], 'browser.click':['selector'], 'browser.fill':['selector','value'], 'shell.run':['command'] };
function updateFields() {
  const fields = actions[$('action').value] || [];
  for (const f of ['url','selector','value','command']) $(f+'Group').hidden = !fields.includes(f);
  $('sensitive').hidden = !['browser.click','browser.fill'].includes($('action').value);
}
$('action').addEventListener('change', updateFields);updateFields();
async function api(path, method = 'GET', body) {
  const response = await fetch(path, {
    method, cache:'no-store',
    headers: { Authorization: 'Bearer ' + token, ...(body ? {'Content-Type':'application/json'} : {}) },
    body: body ? JSON.stringify(body) : undefined
  });
  if (!response.ok) throw Error(`HTTP ${response.status}: ${(await response.text()).slice(0,280)}`);
  return response.status === 204 ? null : await response.json();
}
$('connect').onclick = async () => {
  token = $('token').value.trim(); $('token').value='';
  try {
    const devices = await api('/api/devices');
    $('device').replaceChildren();
    if (devices.length === 0) $('device').add(new Option('No workers connected', ''));
    for (const d of devices) $('device').add(new Option(`${d.id} · ${d.online ? 'online' : 'offline'} · ${d.platform}`, d.id));
    $('send').disabled = !devices.some(d=>d.online);
    $('upload').disabled = false;
    $('connection').textContent = 'Authenticated. Select Connect to refresh workers.';
    $('nodehint').textContent = `${devices.filter(d=>d.online).length} worker(s) online.`;
  } catch (e) {
    token = ''; $('send').disabled = true; $('upload').disabled = true; $('connection').textContent = 'Authentication/connection failed: '+e.message;
  }
};
$('clear').onclick = () => { token = ''; $('send').disabled=true; $('upload').disabled = true; $('connection').textContent='Disconnected.'; $('output').textContent=''; $('screenshot').hidden = true; };
$('send').onclick = async () => {
  if (inFlight || !token || !$('device').value) return;
  inFlight = true; $('send').disabled = true; $('jobStatus').textContent = 'Sending...'; $('output').textContent=''; $('screenshot').hidden=true;
  try {
    const action=$('action').value; const args={};
    for (const f of (actions[action] || [])) args[f]=$(f).value;
    const job = await api('/api/jobs','POST',{device:$('device').value, action, args});
    const start = Date.now();
    while (true) {
      const state=await api('/api/jobs/'+job.id);
      $('jobStatus').textContent=state.status + ' · ' + state.id.slice(0,8);
      if (state.status === 'done' || state.status === 'failed') {
        if (state.result?.startsWith('data:image/jpeg;base64,')) {
          $('screenshot').src=state.result; $('screenshot').hidden=false;
        } else $('output').textContent=state.result || 'Completed without output.';
        break;
      }
      if (Date.now()-start > 120000) { $('output').textContent='The task is still running on the relay. Check later; this page does not retain historical jobs.'; break; }
      await new Promise(r=>setTimeout(r,1700));
    }
  } catch(e) { $('jobStatus').textContent='Error'; $('output').textContent=e.message; }
  finally { inFlight = false; $('send').disabled=false; }
};
if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(()=>{});

$('upload').onclick = async () => {
  if (!token || !$('attachment').files.length) return;
  const file = $('attachment').files[0];
  if (file.size > 50 * 1024 * 1024) { $('uploadResult').textContent = 'Maximum attachment size: 50 MiB.'; return; }
  const form = new FormData(); form.set('file', file);
  $('upload').disabled = true; $('uploadResult').textContent = 'Sending...';
  try {
    const response = await fetch('/api/attachments', {
      method: 'POST', headers: {Authorization:'Bearer ' + token}, body: form, cache:'no-store'
    });
    if (!response.ok) throw new Error('HTTP '+response.status+': '+(await response.text()).slice(0,150));
    const item = await response.json();
    $('uploadResult').textContent = `Received: ${item.fileName}\nID: ${item.id}\nOn the relay CLI: /inspect ${item.id}`;
  } catch (e) { $('uploadResult').textContent = e.message; }
  finally { $('upload').disabled = false; }
};
