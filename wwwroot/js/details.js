// Class Details page: switch to edit mode, save through fetch (JSON), update the page.
// ES5 IIFE, same style as group.js. Does nothing for members (the form has no edit controls).
(function () {
    'use strict';

    var form = document.getElementById('dt-form');
    var editButton = document.getElementById('dt-edit');
    if (!form || !editButton) return;

    var actions = document.getElementById('dt-edit-actions');
    var cancelButton = document.getElementById('dt-cancel');
    var saveButton = document.getElementById('dt-save');
    var statusBox = document.getElementById('dt-status');
    var errorBox = document.getElementById('dt-error');
    var fields = ['Name', 'Section', 'Category', 'Description'];
    var saving = false;

    function input(name) { return document.getElementById('dt-' + name); }

    // What the server has now. Used by Cancel.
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

    function setEditing(on) {
        Array.prototype.forEach.call(form.querySelectorAll('[data-view]'), function (node) { node.hidden = on; });
        Array.prototype.forEach.call(form.querySelectorAll('[data-edit]'), function (node) { node.hidden = !on; });
        editButton.hidden = on;
        actions.hidden = !on;
        if (on) {
            show(statusBox, '');
            input('Name').focus();
        }
    }

    function setView(name, value) {
        var node = form.querySelector('[data-view][data-field="' + name + '"]');
        if (node) node.textContent = value ? value : '\u2014';
    }

    editButton.addEventListener('click', function () { setEditing(true); });

    cancelButton.addEventListener('click', function () {
        fields.forEach(function (name) { input(name).value = saved[name]; });
        clearErrors();
        setEditing(false);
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

            setEditing(false);
            show(statusBox, body.message || 'Details saved.');
        }).catch(function () {
            show(errorBox, 'We couldn\u2019t save the changes. Check your connection and try again.');
        }).then(function () {
            saving = false;
            saveButton.disabled = false;
            saveButton.textContent = 'Save changes';
        });
    });
})();
