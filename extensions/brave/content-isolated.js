// Isolated world: relays between the service worker (chrome.runtime) and the page-world script (DOM events with JSON strings).
chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (msg && msg.type === 'getState') {
    let out = null;
    const onState = (e) => { try { out = JSON.parse(e.detail); } catch { out = null; } };
    window.addEventListener('pcdi-state', onState, { once: true });
    window.dispatchEvent(new CustomEvent('pcdi-req'));       // the page-world handler answers synchronously
    window.removeEventListener('pcdi-state', onState);
    sendResponse(out);
  } else if (msg && msg.type === 'cmd') {
    window.dispatchEvent(new CustomEvent('pcdi-cmd', { detail: JSON.stringify(msg.command) }));
    sendResponse(true);
  }
  return false;
});
