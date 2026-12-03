const $ = (id) => document.getElementById(id);
chrome.storage.local.get({ port: 47831, token: '' }).then(v => { $('port').value = v.port; $('token').value = v.token; });
$('save').onclick = async () => {
  await chrome.storage.local.set({ port: parseInt($('port').value, 10) || 47831, token: $('token').value.trim() });
  $('msg').textContent = 'Saved.';
};
$('test').onclick = async () => {
  const port = parseInt($('port').value, 10) || 47831;
  try {
    const r = await fetch(`http://127.0.0.1:${port}/v1/ping`, { headers: { Authorization: 'Bearer ' + $('token').value.trim() } });
    $('msg').textContent = r.ok ? 'Connected to PC Dynamic Island.' : (r.status === 401 ? 'Wrong token.' : 'App answered with HTTP ' + r.status);
  } catch { $('msg').textContent = 'Cannot reach the app (is it running, is the bridge enabled, is the port right?).'; }
};
