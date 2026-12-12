// Edit Profile page: show/hide password, image preview, validation and save.
(function () {
    'use strict';

    var form = document.getElementById('pf-form');
    if (!form) return;

    var MAX_IMAGE_BYTES = 2 * 1024 * 1024;
    var IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
    var FIELD_ORDER = ['FullName', 'Nickname', 'Section', 'PositionDescription', 'ShortDescription', 'ProfileImage', 'CurrentPassword', 'NewPassword', 'ConfirmPassword'];

    var saveButton = document.getElementById('pf-save');
    var toast = document.getElementById('pf-toast');
    var fileInput = document.getElementById('pf-ProfileImage');
    var uploadButton = document.getElementById('pf-upload');
    var avatar = document.getElementById('pf-avatar');
    var nameInput = document.getElementById('pf-FullName');
    var sectionInput = document.getElementById('pf-Section');
    var currentInput = document.getElementById('pf-CurrentPassword');
    var newInput = document.getElementById('pf-NewPassword');
    var confirmInput = document.getElementById('pf-ConfirmPassword');
    var confirmHint = form.querySelector('[data-required-for="ConfirmPassword"]');

    var saving = false;
    var toastTimer = null;

    // ---------- Small helpers ----------
    function showToast(message, isError) {
        if (window.FundoToast) { window.FundoToast.show(isError ? 'error' : 'success', message); return; }
        toast.textContent = message;
        toast.classList.toggle('is-bad', !!isError);
        toast.classList.add('show');
        clearTimeout(toastTimer);
        toastTimer = setTimeout(function () { toast.classList.remove('show'); }, 4000);
    }

    function setError(field, message) {
        var node = form.querySelector('[data-error-for="' + field + '"]');
        var input = document.getElementById('pf-' + field);
        if (node) node.textContent = message || '';
        if (input) {
            if (message) input.setAttribute('aria-invalid', 'true');
            else input.removeAttribute('aria-invalid');
        }
    }

    function clearErrors() {
        FIELD_ORDER.forEach(function (field) { setError(field, ''); });
    }

    function showErrors(errors) {
        var firstField = null;
        FIELD_ORDER.forEach(function (field) {
            if (errors[field]) {
                setError(field, errors[field]);
                if (!firstField) firstField = field;
            }
        });
        var target = firstField && document.getElementById('pf-' + firstField);
        if (target && firstField !== 'ProfileImage') target.focus();
    }

    function passwordProblem(value) {
        if (value.length < 8) return 'Password must be at least 8 characters.';
        if (!/[a-z]/.test(value)) return 'Password must include a lowercase letter.';
        if (!/[A-Z]/.test(value)) return 'Password must include an uppercase letter.';
        if (!/[0-9]/.test(value)) return 'Password must include a number.';
        if (/\s/.test(value)) return 'Password cannot contain spaces.';
        if (!/[^A-Za-z0-9\s]/.test(value)) return 'Password must include a special character.';
        return '';
    }

    // ---------- Show / hide password ----------
    form.querySelectorAll('[data-toggle-password]').forEach(function (button) {
        button.addEventListener('click', function () {
            var input = document.getElementById(button.getAttribute('data-toggle-password'));
            var label = button.getAttribute('data-label');
            var reveal = input.type === 'password';
            input.type = reveal ? 'text' : 'password';
            button.classList.toggle('is-on', reveal);
            button.setAttribute('aria-pressed', String(reveal));
            button.setAttribute('aria-label', (reveal ? 'Hide ' : 'Show ') + label);
        });
    });

    function maskAllPasswords() {
        form.querySelectorAll('[data-toggle-password]').forEach(function (button) {
            var input = document.getElementById(button.getAttribute('data-toggle-password'));
            input.type = 'password';
            button.classList.remove('is-on');
            button.setAttribute('aria-pressed', 'false');
            button.setAttribute('aria-label', 'Show ' + button.getAttribute('data-label'));
        });
    }

    // "*Required" under Confirm Password while a new password is typed but not confirmed.
    function syncConfirmHint() {
        if (confirmHint) confirmHint.hidden = !(newInput.value.length > 0 && confirmInput.value.length === 0);
    }
    newInput.addEventListener('input', syncConfirmHint);
    confirmInput.addEventListener('input', syncConfirmHint);

    // ---------- Image: pick, check, preview ----------
    uploadButton.addEventListener('click', function () { fileInput.click(); });

    fileInput.addEventListener('change', function () {
        setError('ProfileImage', '');
        var file = fileInput.files && fileInput.files[0];
        if (!file) return;

        var problem = '';
        if (IMAGE_TYPES.indexOf(file.type) === -1) problem = 'Choose a JPG, PNG or WebP image.';
        else if (file.size > MAX_IMAGE_BYTES) problem = 'Image must be 2 MB or smaller.';

        if (problem) {
            fileInput.value = '';
            setError('ProfileImage', problem);
            return;
        }

        var reader = new FileReader();
        reader.onload = function () {
            var img = avatar.querySelector('.pf-avatar-img');
            img.src = reader.result;
            avatar.classList.add('has-image');
        };
        reader.readAsDataURL(file);
    });

    // ---------- Validate before sending (the server checks everything again) ----------
    function validate() {
        var errors = {};
        var name = nameInput.value.trim();
        if (!name) errors.FullName = 'Name is required.';
        else if (name.length > 100) errors.FullName = 'Name must be 100 characters or fewer.';
        var limits = { Nickname: 50, PositionDescription: 100, ShortDescription: 300 };
        Object.keys(limits).forEach(function (key) {
            var el = document.getElementById('pf-' + key);
            if (el && el.value.trim().length > limits[key]) errors[key] = 'Must be ' + limits[key] + ' characters or fewer.';
        });
        if (sectionInput.value.trim().length > 50) errors.Section = 'Section must be 50 characters or fewer.';

        if (newInput.value || confirmInput.value) {
            if (!newInput.value) errors.NewPassword = 'Enter your new password.';
            else {
                var problem = passwordProblem(newInput.value);
                if (problem) errors.NewPassword = problem;
            }
            if (!confirmInput.value) errors.ConfirmPassword = 'Confirm your new password.';
            else if (newInput.value !== confirmInput.value) errors.ConfirmPassword = 'Passwords do not match.';
            if (!currentInput.value) errors.CurrentPassword = 'Enter your current password.';
        }
        return errors;
    }

    function setSaving(on) {
        saving = on;
        saveButton.disabled = on;
        saveButton.textContent = on ? 'Saving\u2026' : 'Save Changes';
        saveButton.setAttribute('aria-busy', String(on));
    }

    // Update the name and picture shown elsewhere on the page (top bar, dropdown).
    function applySaved(data) {
        document.querySelectorAll('[data-pf-name]').forEach(function (node) {
            node.textContent = data.fullName;
        });
        if (data.imageUrl) {
            document.querySelectorAll('[data-pf-avatar]').forEach(function (node) {
                var img = node.querySelector('.pf-avatar-img');
                if (img) {
                    img.src = data.imageUrl;
                    node.classList.add('has-image');
                }
            });
        }
        nameInput.value = data.fullName;
        fileInput.value = '';
        currentInput.value = '';
        newInput.value = '';
        confirmInput.value = '';
        maskAllPasswords();
        syncConfirmHint();
    }

    form.addEventListener('submit', function (event) {
        event.preventDefault();
        if (saving) return;

        clearErrors();
        var errors = validate();
        if (Object.keys(errors).length) {
            showErrors(errors);
            return;
        }

        var body = new FormData(form);
        if (!fileInput.files || !fileInput.files.length) body.delete('ProfileImage');

        setSaving(true);
        fetch(form.action, {
            method: 'POST',
            body: body,
            credentials: 'same-origin',
            headers: { 'X-Requested-With': 'XMLHttpRequest' }
        })
            .then(function (response) {
                // Logged-out visitors get redirected to the login page by the cookie middleware.
                if (response.redirected) {
                    window.location.href = response.url;
                    return null;
                }
                // For fetch() calls the cookie middleware answers 401/403 with no body instead of
                // redirecting: reload so the normal login redirect happens.
                var isJson = (response.headers.get('Content-Type') || '').indexOf('application/json') !== -1;
                if (!isJson && (response.status === 401 || response.status === 403)) {
                    window.location.reload();
                    return null;
                }
                return response.json().then(
                    function (data) { return { ok: response.ok, data: data }; },
                    function () { return { ok: false, data: { error: 'Something went wrong. Try again.' } }; }
                );
            })
            .then(function (result) {
                if (!result) return;
                var data = result.data || {};

                if (result.ok && data.success && data.passwordChanged) {
                    // The server signed the user out after the password change: go to the Login page,
                    // which shows the "password changed, sign in again" message. Keep the button
                    // disabled so nothing is submitted twice while the page changes.
                    showToast(data.message || 'Password changed. Redirecting to the login page…');
                    window.location.href = data.redirectUrl || '/';
                    return 'redirecting';
                }

                if (result.ok && data.success) {
                    applySaved(data);
                    showToast(data.message || 'Profile updated.');
                    return;
                }

                if (data.errors) showErrors(data.errors);
                showToast(data.error || 'Could not save your changes.', true);

                if (data.redirectUrl) {
                    setTimeout(function () { window.location.href = data.redirectUrl; }, 1800);
                }
            })
            .catch(function () {
                showToast('Could not reach the server. Check your connection and try again.', true);
            })
            .then(function (state) { if (state !== 'redirecting') setSaving(false); });
    });
})();
