// Runs in the PAGE world at document_start: remembers the page's MediaSession action handlers (they are not readable later) and answers
// state requests / executes commands sent by content-isolated.js through DOM events carrying JSON strings.
(() => {
  if (window.__pcdiInstalled) return;
  window.__pcdiInstalled = true;
  const handlers = {};
  const ms = navigator.mediaSession;
  if (ms && ms.setActionHandler) {
    const orig = ms.setActionHandler.bind(ms);
    ms.setActionHandler = function (action, handler) {
      if (handler) handlers[action] = handler; else delete handlers[action];
      return orig(action, handler);
    };
  }
  const mediaEl = () => {
    const els = Array.from(document.querySelectorAll('video, audio')).filter(e => e.readyState > 0 && isFinite(e.duration) || !e.paused);
    return els.find(e => !e.paused) || els[0] || null;
  };
  const artwork = (md) => {
    if (!md || !md.artwork || !md.artwork.length) return '';
    const best = md.artwork.slice().sort((a, b) => (parseInt(b.sizes) || 0) - (parseInt(a.sizes) || 0))[0];
    try { return new URL(best.src, location.href).href; } catch { return ''; }
  };
  const snapshot = () => {
    const md = ms && ms.metadata;
    const el = mediaEl();
    const title = (md && md.title) || '';
    if (!title) return null;
    const playing = ms.playbackState ? ms.playbackState === 'playing' : !!(el && !el.paused);
    return {
      title, artist: md.artist || '', album: md.album || '', artwork: artwork(md), url: location.href,
      playing, position: el ? el.currentTime : 0, duration: el && isFinite(el.duration) ? el.duration : 0,
      canNext: !!handlers.nexttrack, canPrev: !!handlers.previoustrack, canSeek: !!(handlers.seekto || el)
    };
  };
  window.addEventListener('pcdi-req', () => {
    let s = null; try { s = snapshot(); } catch { }
    window.dispatchEvent(new CustomEvent('pcdi-state', { detail: JSON.stringify(s) }));
  });
  window.addEventListener('pcdi-cmd', (e) => {
    let c; try { c = JSON.parse(e.detail); } catch { return; }
    const el = mediaEl();
    const call = (name, details) => { try { handlers[name] && handlers[name](Object.assign({ action: name }, details || {})); return !!handlers[name]; } catch { return false; } };
    if (c.cmd === 'playpause') {
      const playing = ms && ms.playbackState ? ms.playbackState === 'playing' : !!(el && !el.paused);
      if (!call(playing ? 'pause' : 'play') && el) { playing ? el.pause() : el.play(); }
    } else if (c.cmd === 'next') call('nexttrack');
    else if (c.cmd === 'prev') call('previoustrack');
    else if (c.cmd === 'seek' && typeof c.seconds === 'number') {
      if (!call('seekto', { seekTime: c.seconds }) && el) el.currentTime = c.seconds;
    }
  });
})();
