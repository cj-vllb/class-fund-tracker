// Class Details page: the Edit Group Details popup. Saves through fetch (JSON) and updates the page.
// ES5 IIFE, same style as group.js. group.js opens the popup ([data-open-modal]) and closes it
// (Cancel button, backdrop click, Escape). Does nothing for members (the popup is not rendered).
(function () {
    'use strict';

    var form = document.getElementById('dt-form');
    var modal = document.getElementById('dt-modal');
    if (!form || !modal) return;

    var editButton = document.getElementById('dt-edit');
    var saveButton = document.getElementById('dt-save');
    var statusBox = document.getElementById('dt-status');
    var errorBox = document.getElementById('dt-error');
    var fields = ['Name', 'Section', 'AcademicYear', 'Semester', 'Category', 'Description'];
    var saving = false;

    function input(name) { return document.getElementById('dt-' + name); }

    // What the server has now. Used when the popup is closed without saving.
    var saved = {};
    fields.forEach(function (name) { saved[name] = input(name).value; });

    function show(box, message) {
        box.textContent = message || '';
        box.hidden = !message;
    }

    function clearErrors() {
        show(errorBox, '');
        Array.prototype.forEach.call(form.querySelectorAll('[data-error-for]'), function (node) { node.textContent = ''; });
        fields.forEach(function (name) { input(name).classList.remove('has-error'); });
    }

    function setView(name, value) {
        var node = document.querySelector('.dt-table [data-field="' + name + '"]');
        if (node) node.textContent = value ? value : '\u2014';
    }

    if (editButton) {
        editButton.addEventListener('click', function () { show(statusBox, ''); });
    }

    // Fires for Cancel, backdrop click, Escape and after a successful save.
    modal.addEventListener('close', function () {
        fields.forEach(function (name) { input(name).value = saved[name]; });
        clearErrors();
    });

    form.addEventListener('submit', function (event) {
        event.preventDefault();
        if (saving) return;

        clearErrors();
        saving = true;
        saveButton.disabled = true;
        saveButton.textContent = saveButton.getAttribute('data-busy-text') || 'Saving...';

        // The form carries the anti-forgery token the server checks.
        fetch(form.action, {
            method: 'POST',
            body: new FormData(form),
            credentials: 'same-origin',
            headers: { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' }
        }).then(function (response) {
            return response.json().then(function (body) {
                return { ok: response.ok, body: body };
            }, function () {
                return { ok: false, body: null };
            });
        }).then(function (result) {
            var body = result.body;

            if (!result.ok || !body || body.success === false) {
                show(errorBox, (body && body.error) || 'We couldn\u2019t save the changes. Please try again.');
                if (body && body.errors) {
                    Object.keys(body.errors).forEach(function (name) {
                        var slot = form.querySelector('[data-error-for="' + name + '"]');
                        if (slot) slot.textContent = body.errors[name];
                        if (input(name)) input(name).classList.add('has-error');
                    });
                }
                return;
            }

            // Show what the server actually stored (it trims the values).
            fields.forEach(function (name) {
                var key = name.charAt(0).toLowerCase() + name.slice(1);
                var value = body[key] || '';
                saved[name] = value;
                input(name).value = value;
                setView(name, value);
            });

            var title = document.querySelector('.db-banner-title');
            if (title && saved.Name) title.textContent = saved.Name;

            modal.close();
            if (window.FundoToast) window.FundoToast.show('success', body.message || 'Details saved.');
            else show(statusBox, body.message || 'Details saved.');
        }).catch(function () {
            show(errorBox, 'We couldn\u2019t save the changes. Check your connection and try again.');
        }).then(function () {
            saving = false;
            saveButton.disabled = false;
            saveButton.textContent = 'Save';
        });
    });
})();

// Class Details page: "Change code" popup (Owner/Admin in Admin View). Sends the form with fetch and shows the
// new join code in place; the page is not reloaded. The server checks the real role again and answers with JSON.
(function () {
    'use strict';

    var form = document.getElementById('dt-code-form');
    var modal = document.getElementById('dt-code-modal');
    var code = document.getElementById('gm-join-code');
    if (!form || !modal || !code) return;

    var submit = document.getElementById('dt-code-submit');
    var errorBox = document.getElementById('dt-code-error');
    var label = submit.textContent;
    var busy = false;   // one request at a time: a second click while it runs does nothing

    function showError(message) {
        errorBox.textContent = message || '';
        errorBox.hidden = !message;
    }

    // Cancel, backdrop click, Escape or success: start clean next time.
    modal.addEventListener('close', function () { showError(''); });

    form.addEventListener('submit', function (event) {
        event.preventDefault();
        if (busy) return;

        busy = true;
        showError('');
        submit.disabled = true;
        submit.textContent = submit.getAttribute('data-busy-text') || 'Changing...';

        // The form carries the anti-forgery token the server checks.
        fetch(form.action, {
            method: 'POST',
            body: new FormData(form),
            credentials: 'same-origin',
            headers: { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' }
        }).then(function (response) {
            return response.json().then(function (body) {
                return { ok: response.ok, body: body };
            }, function () {
                return { ok: false, body: null };
            });
        }).then(function (result) {
            var body = result.body;
            if (!result.ok || !body || body.success !== true || !body.joinCode) {
                showError((body && body.error) || 'We couldn\u2019t change the join code. Please try again.');
                return;
            }

            // The new code is only shown after the server saved it (textContent: never parsed as HTML).
            code.textContent = body.joinCode;
            modal.close();
            if (window.FundoToast) window.FundoToast.show('success', body.message || 'Join code changed.');
        }).catch(function () {
            showError('We couldn\u2019t change the join code. Check your connection and try again.');
        }).then(function () {
            busy = false;
            submit.disabled = false;
            submit.textContent = label;
        });
    });
})();
