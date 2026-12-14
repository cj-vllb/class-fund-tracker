/* Reset Password page (Account/ResetPassword): the same field behaviour as the Register form in auth.js
   (show/hide password, strength meter, "passwords don't match"). The form still posts normally to
   /Account/ResetPassword and the server (ASP.NET Core Identity) makes every decision. */
(() => {
  const form = document.getElementById('resetCard');
  if (!form) return;

  const pw = document.getElementById('Password');
  const confirm = document.getElementById('ConfirmPassword');
  const btn = document.getElementById('resetBtn');
  const label = btn.textContent;

  const rules = x => x.length >= 8 && /[a-z]/.test(x) && /[A-Z]/.test(x) && /\d/.test(x) && /[^A-Za-z0-9\s]/.test(x) && !/\s/.test(x)
    ? '' : 'Use 8+ characters with upper and lower case letters, a number and a special character, and no spaces.';
  const strength = p => {
    let s = 0;
    if (p.length >= 8) s++;
    if (/[a-z]/.test(p) && /[A-Z]/.test(p) && /\d/.test(p) && /[^A-Za-z0-9\s]/.test(p)) s++;
    if (p.length >= 12 || /[^A-Za-z0-9]/.test(p)) s++;
    return p ? Math.max(1, s) : 0;
  };

  function setErr(input, msg) {
    const e = document.getElementById(input.id + '-e');
    if (e) e.textContent = msg;
    input.setAttribute('aria-invalid', msg ? 'true' : 'false');
    if (!msg) input.classList.remove('input-validation-error');
  }
  const matchCheck = () => setErr(confirm, confirm.value && confirm.value !== pw.value ? 'Passwords don’t match.' : '');

  /* show / hide password (icon is drawn by auth.css from aria-pressed) */
  form.querySelectorAll('.eye').forEach(b => b.addEventListener('click', () => {
    const i = b.previousElementSibling, show = i.type === 'password';
    i.type = show ? 'text' : 'password';
    b.setAttribute('aria-pressed', show);
    b.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
  }));

  pw.addEventListener('input', () => {
    const s = strength(pw.value), c = ['#c0392b', '#d98a1f', '#2e7d4f'][s - 1];
    form.querySelectorAll('.meter i').forEach((bar, i) => bar.style.background = i < s ? c : '#d6cce6');
    document.getElementById('rm').textContent = ['', 'Weak', 'Medium', 'Strong'][s];
    setErr(pw, '');
    if (confirm.value) matchCheck();
  });
  pw.addEventListener('blur', () => setErr(pw, pw.value ? rules(pw.value) : 'Create a new password.'));
  confirm.addEventListener('input', matchCheck);
  confirm.addEventListener('blur', matchCheck);

  form.addEventListener('submit', e => {
    const pwMsg = pw.value ? rules(pw.value) : 'Create a new password.';
    setErr(pw, pwMsg);
    if (!confirm.value) setErr(confirm, 'Confirm your new password.'); else matchCheck();

    if (pwMsg || !confirm.value || confirm.value !== pw.value) {
      e.preventDefault();
      form.classList.remove('shake'); void form.offsetWidth; form.classList.add('shake');
      return;
    }

    // Busy state like the Log in button. Only the button is disabled: disabled inputs would not be posted.
    btn.disabled = true;
    btn.innerHTML = '<span class="spin"></span>';
  });

  // Coming back with the browser's Back button restores the page from cache: make the button usable again.
  window.addEventListener('pageshow', () => { btn.disabled = false; btn.textContent = label; });
})();
