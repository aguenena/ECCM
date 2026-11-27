// ECCM idle sign-out for the self-service page (/me).
// No mouse / key / touch / scroll for `minutes` -> warning with a countdown -> sign out at the end.
// Activity in another tab of the same browser counts too (shared through localStorage).
(function () {
  let timer = null, tick = null, cfg = null, box = null;
  const KEY = 'eccm-last-activity';
  const now = () => Date.now();
  function stamp() { try { localStorage.setItem(KEY, String(now())); } catch (e) { } }
  function last() { try { return Number(localStorage.getItem(KEY)) || 0; } catch (e) { return 0; } }

  function hideWarning() { if (box) { box.remove(); box = null; } if (tick) { clearInterval(tick); tick = null; } }

  function signOut() {
    hideWarning();
    window.location.href = cfg.signOutUrl;
  }

  function showWarning() {
    if (box || !cfg) return;
    box = document.createElement('div');
    box.className = 'idle-warn';
    box.setAttribute('role', 'alertdialog');
    box.setAttribute('aria-live', 'assertive');
    box.innerHTML = '<div class="idle-card"><b>Still there?</b><p>For your privacy you will be signed out in <span class="mono" id="idleLeft"></span> s.</p>' +
      '<div class="btns"><button type="button" class="btn primary" id="idleStay">Stay signed in</button>' +
      '<button type="button" class="btn ghost" id="idleOut">Sign out now</button></div></div>';
    document.body.appendChild(box);
    const end = last() + cfg.minutes * 60000;
    const paint = () => {
      const left = Math.max(0, Math.ceil((end - now()) / 1000));
      const el = document.getElementById('idleLeft'); if (el) el.textContent = left;
      if (last() + (cfg.minutes * 60000) - cfg.warnSeconds * 1000 > now()) { hideWarning(); schedule(); return; } // active elsewhere
      if (left <= 0) signOut();
    };
    paint();
    tick = setInterval(paint, 1000);
    document.getElementById('idleStay').addEventListener('click', () => { stamp(); hideWarning(); schedule(); });
    document.getElementById('idleOut').addEventListener('click', signOut);
  }

  function schedule() {
    clearTimeout(timer);
    if (!cfg) return;
    const warnAt = last() + cfg.minutes * 60000 - cfg.warnSeconds * 1000;
    const wait = Math.max(500, warnAt - now());
    timer = setTimeout(() => {
      if (last() + cfg.minutes * 60000 - cfg.warnSeconds * 1000 > now()) { schedule(); return; } // activity since
      showWarning();
    }, wait);
  }

  let lastStamp = 0;
  function activity() {
    if (box) return;                       // while the warning shows, only the button keeps the session
    const t = now();
    if (t - lastStamp > 5000) { lastStamp = t; stamp(); }   // throttle writes
  }

  window.eccmIdle = {
    start: function (minutes, warnSeconds, signOutUrl) {
      if (!minutes || minutes <= 0) return;
      cfg = { minutes: minutes, warnSeconds: Math.min(warnSeconds || 60, minutes * 60 - 5), signOutUrl: signOutUrl || '/account/idle' };
      stamp();
      ['mousemove', 'mousedown', 'keydown', 'touchstart', 'scroll', 'wheel', 'input', 'change'].forEach(function (ev) {
        window.addEventListener(ev, activity, { passive: true, capture: true });
      });
      window.addEventListener('storage', function (e) { if (e.key === KEY && box) { hideWarning(); schedule(); } });
      schedule();
    },
    stop: function () { clearTimeout(timer); hideWarning(); cfg = null; }
  };
})();
