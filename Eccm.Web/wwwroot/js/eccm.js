// ECCM: theme toggle (Auto -> Light -> Dark, remembered per browser) and print helper.
(function () {
  const modes = ['auto', 'light', 'dark'], names = { auto: 'Auto', light: 'Light', dark: 'Dark' };
  function read() { try { return localStorage.getItem('eccm-theme') || 'auto'; } catch (e) { return 'auto'; } }
  function apply(m) {
    if (m === 'auto') document.documentElement.removeAttribute('data-theme');
    else document.documentElement.setAttribute('data-theme', m);
    const lbl = document.getElementById('themeLbl');
    if (lbl) lbl.textContent = names[m];
  }
  apply(read());
  document.addEventListener('click', function (e) {
    const b = e.target.closest('#themeBtn');
    if (!b) return;
    const m = modes[(modes.indexOf(read()) + 1) % modes.length];
    try { localStorage.setItem('eccm-theme', m); } catch (err) { }
    apply(m);
  });
  // re-apply the label after Blazor re-renders the top bar
  new MutationObserver(function () { const l = document.getElementById('themeLbl'); if (l && l.textContent !== names[read()]) l.textContent = names[read()]; })
    .observe(document.documentElement, { childList: true, subtree: true });
  window.eccm = { print: function () { window.print(); } };
  if ('serviceWorker' in navigator) { navigator.serviceWorker.register('/sw.js').catch(function () { }); }
})();
