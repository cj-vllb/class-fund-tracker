/* Page transition (ripple rings + circular wipe). Loaded synchronously in <head>.
   data-role is a space-separated list:
     "intercept"  links marked [data-transition] (and the old .lp-actions buttons) play the wipe, and only
                  then navigate to the link's own href. Runs for EVERY visitor, signed in or not.
     "reveal"     if the previous page started a wipe (sessionStorage key, single use, 6 s fresh),
                  play the reverse reveal on this page.
   Used by: Home/Index (intercept), Account/Start (reveal intercept), Account/Auth (reveal) and the
   group layout (reveal, so a signed-in user who is redirected from Login/Register still sees the reveal).
   Every failure path falls back to plain navigation; the links remain normal links. */
(function () {
  'use strict';
  var script = document.currentScript;
  var roles = ((script && script.getAttribute('data-role')) || '').split(/\s+/);
  // legacy values from earlier versions
  if (roles.indexOf('landing') > -1) roles.push('intercept');
  if (roles.indexOf('auth') > -1) roles.push('reveal');
  var KEY = 'cft-transition', FRESH_MS = 6000, OUT_MS = 720, OUT_REDUCED_MS = 170, IN_MS = 800, HARD_MS = 2500;
  var doc = document.documentElement;

  function store(v) { try { if (v == null) sessionStorage.removeItem(KEY); else sessionStorage.setItem(KEY, v); } catch (e) {} }
  function load() { try { return sessionStorage.getItem(KEY); } catch (e) { return null; } }
  function reduced() { try { return !!(window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches); } catch (e) { return false; } }

  function buildVeil(cls, x, y) {
    var w = window.innerWidth, h = window.innerHeight;
    var r = Math.ceil(Math.sqrt(Math.max(x, w - x) * Math.max(x, w - x) + Math.max(y, h - y) * Math.max(y, h - y))) + 2;
    var v = document.createElement('div');
    v.className = 'cft-veil ' + cls;
    v.setAttribute('aria-hidden', 'true');
    v.style.setProperty('--x', x + 'px');
    v.style.setProperty('--y', y + 'px');
    v.style.setProperty('--r', r + 'px');
    v.style.setProperty('--d', r * 2 + 'px');
    v.innerHTML = '<div class="cft-fill"></div><div class="cft-ring"></div><div class="cft-ring"></div><div class="cft-ring"></div>';
    return v;
  }

  function reveal() {
    var raw = load();
    store(null);                       // single use, so refresh / direct visits never replay it
    if (!raw) return;
    try {
      var p = JSON.parse(raw);
      if (!p || Date.now() - p.t > FRESH_MS) return;
      var veil = buildVeil('cft-in', p.x * window.innerWidth, p.y * window.innerHeight);
      doc.appendChild(veil);          // covers the page (static) until the first paint
      var rm = function () { if (veil.parentNode) veil.parentNode.removeChild(veil); };
      var start = function () {
        if (veil.className.indexOf('cft-go') > -1) return;
        veil.className += ' cft-go';  // starts the reveal after the page has painted
        veil.firstChild.addEventListener('animationend', rm);
        setTimeout(rm, IN_MS);
      };
      var begin = function () { if (window.requestAnimationFrame) requestAnimationFrame(function () { requestAnimationFrame(start); }); else start(); };
      if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', begin); else begin();
      setTimeout(function () { start(); setTimeout(rm, IN_MS); }, HARD_MS); // safety: never linger, even if rAF is paused
      window.addEventListener('pageshow', function (e) { if (e.persisted) rm(); });
    } catch (e) { /* no reveal; auth page is simply shown */ }
  }

  function intercept() {
  store(null);
  var busy = false, veilEl = null;

  function reset() {
    busy = false;
    document.body && document.body.classList.remove('cft-leaving');
    if (veilEl && veilEl.parentNode) veilEl.parentNode.removeChild(veilEl);
    veilEl = null;
  }
  // Back button / bfcache restore: return to a clean landing page.
  window.addEventListener('pageshow', function (e) { if (e.persisted) reset(); });

  function onClick(e) {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    var a = e.currentTarget, href = a.href;
    if (busy) { e.preventDefault(); return; }
    var go = function () { location.href = href; };
    try {
      var rect = a.getBoundingClientRect();
      var x = rect.left + rect.width / 2, y = rect.top + rect.height / 2;
      var quick = reduced();
      e.preventDefault();
      busy = true;
      store(JSON.stringify({ t: Date.now(), x: x / window.innerWidth, y: y / window.innerHeight }));
      veilEl = buildVeil('cft-out', x, y);
      document.body.appendChild(veilEl);
      document.body.classList.add('cft-leaving');
      setTimeout(go, quick ? OUT_REDUCED_MS : OUT_MS);   // always navigates, even if animationend never fires
    } catch (err) {
      store(null);
      go();
    }
  }

  document.addEventListener('DOMContentLoaded', function () {
    var links = document.querySelectorAll('a[data-transition][href], .lp-actions a.lp-btn[href]');
    for (var i = 0; i < links.length; i++) links[i].addEventListener('click', onClick);
  });
  }

  if (roles.indexOf('reveal') > -1) reveal();
  if (roles.indexOf('intercept') > -1) intercept();
})();
