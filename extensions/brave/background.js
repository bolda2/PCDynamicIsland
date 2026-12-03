// MV3 service worker. Once per second: find the tab with media (audible tabs, else the last media tab), post its state to the local app
// (http://127.0.0.1:<port>/v1/media, bearer token), then run the commands returned in the reply on that tab.
// The loop issues extension-API calls every tick, which keeps the worker alive; an alarm restarts it if Brave stopped it anyway.
const DEFAULTS = { port: 47831, token: '' };
let currentTabId = null, ticking = false, started = false;

async function config() { return Object.assign({}, DEFAULTS, await chrome.storage.local.get(['port', 'token'])); }

async function stateOf(tabId) {
  try { return await chrome.tabs.sendMessage(tabId, { type: 'getState' }); } catch { return null; }
}

async function pickMedia() {
  const audible = await chrome.tabs.query({ audible: true });
  const ids = audible.map(t => t.id);
  if (currentTabId != null && !ids.includes(currentTabId)) ids.push(currentTabId);
  let paused = null;
  for (const id of ids) {
    const s = await stateOf(id);
    if (!s || !s.title) continue;
    if (s.playing) return { id, s };
    paused = paused || { id, s };
  }
  return paused;
}

async function tick() {
  if (ticking) return; ticking = true;
  try {
    const cfg = await config();
    if (!cfg.token) { chrome.action && chrome.action.setBadgeText && chrome.action.setBadgeText({ text: '' }); return; }
    const pick = await pickMedia();
    if (!pick) { currentTabId = null; return; }
    currentTabId = pick.id;
    const res = await fetch(`http://127.0.0.1:${cfg.port}/v1/media`, {
      method: 'POST',
      headers: { 'Authorization': 'Bearer ' + cfg.token, 'Content-Type': 'application/json' },
      body: JSON.stringify(Object.assign({ tabId: pick.id }, pick.s))
    });
    if (!res.ok) return;
    const body = await res.json();
    for (const command of (body.commands || [])) {
      try { await chrome.tabs.sendMessage(pick.id, { type: 'cmd', command }); } catch { }
    }
  } catch { /* app not running or bridge disabled: stay quiet */ }
  finally { ticking = false; }
}

function start() {
  if (started) return; started = true;
  setInterval(tick, 1000);
}
chrome.runtime.onStartup.addListener(start);
chrome.runtime.onInstalled.addListener(start);
chrome.alarms.create('keepalive', { periodInMinutes: 0.5 });
chrome.alarms.onAlarm.addListener(() => { start(); tick(); });
start();
