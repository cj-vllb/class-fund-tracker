(() => {
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];

const v = {
  email: x => /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(x) ? '' : 'Enter a valid email, like name@example.com.',
  name:  x => x.trim() ? '' : 'Enter your name.',
  newPw: x => x.length >= 8 && /[a-z]/.test(x) && /[A-Z]/.test(x) && /\d/.test(x) && /[^A-Za-z0-9\s]/.test(x) && !/\s/.test(x)
              ? '' : 'Use 8+ characters with upper and lower case letters, a number and a special character, and no spaces.'
};
const strength = p => {
  let s = 0;
  if (p.length >= 8) s++;
  if (/[a-z]/.test(p) && /[A-Z]/.test(p) && /\d/.test(p) && /[^A-Za-z0-9\s]/.test(p)) s++;
  if (p.length >= 12 || /[^A-Za-z0-9]/.test(p)) s++;
  return p ? Math.max(1, s) : 0;
};

function toast(m, bad) {
  const t = $('#toast'); t.textContent = m; t.className = 'toast show' + (bad ? ' bad' : '');
  clearTimeout(toast.t); toast.t = setTimeout(() => t.className = 'toast', 3200);
}
function setErr(id, msg) {
  const i = $('#' + id), e = $('#' + id + '-e'); if (!e) return;
  e.textContent = msg; i.setAttribute('aria-invalid', msg ? 'true' : 'false');
}
function shake(sel) { const c = $(sel); c.classList.remove('shake'); void c.offsetWidth; c.classList.add('shake'); }

// POST a form to its controller action. FormData must be built BEFORE inputs are disabled.
async function send(form, fd) {
  let r;
  try { r = await fetch(form.action, { method: 'POST', body: fd, headers: { 'X-Requested-With': 'XMLHttpRequest' } }); }
  catch { return { success: false, error: 'Can’t reach the server. Check your connection and try again.' }; }
  try { return await r.json(); }
  catch { return { success: false, error: 'Your session expired. Refresh the page and try again.' }; }
}
async function busy(btn, formId, fn) {
  const lbl = btn.textContent; btn.innerHTML = '<span class="spin"></span>'; btn.disabled = true;
  $$('#' + formId + ' input').forEach(i => i.disabled = true);
  try { await fn(); }
  finally { $$('#' + formId + ' input').forEach(i => i.disabled = false); btn.textContent = lbl; refresh(); }
}

/* show / hide password */
$$('.eye').forEach(b => b.onclick = () => {
  const i = b.previousElementSibling, s = i.type === 'password';
  i.type = s ? 'text' : 'password'; b.setAttribute('aria-pressed', s);
  b.setAttribute('aria-label', s ? 'Hide password' : 'Show password');   // icon is drawn by auth.css from aria-pressed
});
$$('.chk').forEach(c => c.onkeydown = e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); c.previousElementSibling.click(); } });

/* login validation */
const L = { e: $('#le'), p: $('#lp') };
const loginOk = () => !v.email(L.e.value) && L.p.value.length > 0;
L.e.onblur = () => setErr('le', L.e.value ? v.email(L.e.value) : 'Enter your email.');
L.p.onblur = () => setErr('lp', L.p.value ? '' : 'Enter your password.');
L.e.oninput = () => { if (L.e.getAttribute('aria-invalid') === 'true') setErr('le', v.email(L.e.value)); refresh(); };
L.p.oninput = () => { setErr('lp', ''); refresh(); };

/* signup validation */
const S = { n: $('#sn'), e: $('#se'), p: $('#sp'), c: $('#sc'), t: $('#st') };
const signOk = () => !v.name(S.n.value) && !v.email(S.e.value) && !v.newPw(S.p.value)
                     && S.p.value === S.c.value && S.c.value && S.t.checked;
S.n.onblur = () => setErr('sn', v.name(S.n.value));
S.e.onblur = () => setErr('se', S.e.value ? v.email(S.e.value) : 'Enter your email.');
S.p.onblur = () => setErr('sp', S.p.value ? v.newPw(S.p.value) : 'Create a password.');
S.c.onblur = matchCheck;
function matchCheck() { setErr('sc', S.c.value && S.c.value !== S.p.value ? 'Passwords don’t match.' : ''); }
S.p.oninput = () => {
  const s = strength(S.p.value), c = ['#c0392b', '#d98a1f', '#2e7d4f'][s - 1];
  $$('.meter i').forEach((b, i) => b.style.background = i < s ? c : '#d6cce6');
  $('#sm').textContent = ['', 'Weak', 'Medium', 'Strong'][s];
  if (S.c.value) matchCheck(); refresh();
};
[S.n, S.e, S.c].forEach(i => i.oninput = () => { if (i === S.c) matchCheck(); $('#sform-e').textContent = ''; refresh(); });
S.t.onchange = refresh;
function refresh() { $('#loginBtn').disabled = !loginOk(); $('#signBtn').disabled = !signOk(); }

/* LOG IN -> POST /Account/Login */
$('#loginCard').onsubmit = async e => {
  e.preventDefault();
  if (!loginOk()) { L.e.onblur(); L.p.onblur(); return; }
  const form = e.target, fd = new FormData(form);
  await busy($('#loginBtn'), 'loginCard', async () => {
    const d = await send(form, fd);
    if (d.success) { toast('Signed in. Redirecting…'); location.href = d.redirectUrl || '/'; }
    else if (d.needsVerification) { toast(d.error); location.href = d.redirectUrl; }   // correct password, email not verified yet
    else { shake('#loginCard'); setErr('lp', d.error); toast(d.error, true); }
  });
};

/* SIGN UP -> POST /Account/Register */
$('#signCard').onsubmit = async e => {
  e.preventDefault();
  if (!S.t.checked) {
    const t = $('#sTerms'); t.classList.remove('nudge'); void t.offsetWidth; t.classList.add('nudge');
    toast('Accept the terms to create an account.', true);
  }
  S.n.onblur(); S.e.onblur(); S.p.onblur(); matchCheck();
  if (!signOk()) return;
  const form = e.target, fd = new FormData(form);
  await busy($('#signBtn'), 'signCard', async () => {
    const d = await send(form, fd);
    if (d.success) { toast('Account created. Check your email to verify it.'); location.href = d.redirectUrl || '/'; }
    else { shake('#signCard'); $('#sform-e').textContent = d.error; toast(d.error, true); }
  });
};
$('#signBtn').parentElement.addEventListener('click', e => {
  const b = e.target.closest('#signBtn');
  if (b && b.disabled && !S.t.checked) $('#signCard').requestSubmit();
});

/* FORGOT PASSWORD -> POST /Account/ForgotPassword */
const modal = $('#modal');
$('#forgot').onclick = () => { modal.classList.add('open'); $('#fe').value = L.e.value; $('#fe').focus(); };
const close = () => { modal.classList.remove('open'); $('#forgot').focus(); };
$('#fpCancel').onclick = close;
modal.onclick = e => { if (e.target === modal) close(); };
document.addEventListener('keydown', e => { if (e.key === 'Escape' && modal.classList.contains('open')) close(); });
$('#fpForm').onsubmit = async e => {
  e.preventDefault();
  const m = v.email($('#fe').value); setErr('fe', m); if (m) return;
  const form = e.target, fd = new FormData(form);
  await busy($('#fpBtn'), 'fpForm', async () => {
    const d = await send(form, fd);
    if (d.success) { close(); toast('If that email has an account, a reset link is on its way.'); }
    else toast(d.error, true);
  });
};

/* Log in <-> Register switch: one card, one form visible at a time.
   The initial form comes from the server (?mode=register); switching keeps ?mode in the URL in sync. */
const shell = $('#shell');
const TITLES = { login: 'ClassFund – Log in', signup: 'ClassFund – Create an account' };
function setView(view, focusFirst) {
  if (!shell || shell.dataset.view === view) return;
  const reduce = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  const h0 = shell.getBoundingClientRect().height;
  shell.style.transition = 'none'; shell.style.height = '';          // measure the new form's natural height
  shell.dataset.view = view;
  $('#loginCard').inert = view !== 'login';
  $('#signCard').inert = view !== 'signup';
  const h1 = shell.getBoundingClientRect().height;
  if (!reduce && Math.abs(h0 - h1) > 1) {                             // glide the card to its new height
    shell.style.height = h0 + 'px'; void shell.offsetHeight;
    shell.style.transition = ''; shell.style.height = h1 + 'px';
    clearTimeout(setView.t); setView.t = setTimeout(() => { shell.style.height = ''; }, 450);
  } else { shell.style.transition = ''; }
  document.title = TITLES[view];
  try {
    const u = new URL(location.href); u.searchParams.set('mode', view === 'signup' ? 'register' : 'login');
    history.replaceState(history.state, '', u);
  } catch { /* URL sync is cosmetic */ }
  if (focusFirst) { const f = $(view === 'signup' ? '#sn' : '#le'); if (f) f.focus({ preventScroll: true }); }
}
$$('[data-v]').forEach(b => b.onclick = e => setView(b.dataset.v, e.detail === 0));   // focus the form only for keyboard use

/* message passed from the server (e.g. after a password reset) */
const flash = $('#flash'); if (flash && flash.textContent.trim()) toast(flash.textContent.trim());
refresh();
})();
