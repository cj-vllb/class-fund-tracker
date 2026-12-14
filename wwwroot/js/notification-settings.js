// Details page: Notification Settings. Saves and restores through fetch (JSON) and updates the switches
// to what the server stored. ES5 IIFE, same style as details.js. Without JavaScript the form still works
// (plain posts that redirect back with a toast).
(function () {
    'use strict';

    var form = document.getElementById('dt-ns-form');
    if (!form || !window.fetch) return;

    var saveButton = document.getElementById('dt-ns-save');
    var restoreButton = document.getElementById('dt-ns-restore');
    var errorBox = document.getElementById('dt-ns-error');
    var stateText = document.getElementById('dt-ns-state');
    var busy = false;

    var DEFAULT_TEXT = 'You are using the default settings: every notification is on.';
    var CUSTOM_TEXT = 'You have changed some settings for this group.';

    function switches() { return form.querySelectorAll('.dt-ns-switch'); }

    function showError(message) {
        errorBox.textContent = message || '';
        errorBox.hidden = !message;
    }

    function setBusy(on, button) {
        busy = on;
        [saveButton, restoreButton].forEach(function (b) {
            b.disabled = on;
            if (!b.hasAttribute('data-label')) b.setAttribute('data-label', b.textContent);
            b.textContent = on && b === button ? (b.getAttribute('data-busy-text') || 'Saving...') : b.getAttribute('data-label');
        });
        Array.prototype.forEach.call(switches(), function (s) { s.disabled = on; });
    }

    // Show exactly what the server stored.
    function apply(body) {
        (body.settings || []).forEach(function (item) {
            var input = document.getElementById('dt-ns-' + item.key);
            if (input) input.checked = !!item.enabled;
        });
        stateText.textContent = body.customized ? CUSTOM_TEXT : DEFAULT_TEXT;
    }

    function send(url, button, fallbackError) {
        if (busy) return;
        showError('');

        // Collect the form BEFORE disabling the switches (disabled inputs are not submitted).
        var data = new FormData(form);
        setBusy(true, button);

        // The form carries the anti-forgery token the server checks.
        fetch(url, {
            method: 'POST',
            body: data,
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
                showError((body && body.error) || fallbackError);
                return;
            }
            apply(body);
            if (window.FundoToast) window.FundoToast.show('success', body.message);
        }).catch(function () {
            showError('We couldn\u2019t reach the server. Check your connection and try again.');
        }).then(function () {
            setBusy(false, button);
        });
    }

    // Which button sent the form (event.submitter is missing in older browsers).
    var restoreClicked = false;
    restoreButton.addEventListener('click', function () { restoreClicked = true; });
    saveButton.addEventListener('click', function () { restoreClicked = false; });

    form.addEventListener('submit', function (event) {
        event.preventDefault();
        var restoring = event.submitter ? event.submitter === restoreButton : restoreClicked;
        restoreClicked = false;
        send(restoring ? restoreButton.getAttribute('formaction') : form.action,
             restoring ? restoreButton : saveButton,
             restoring ? 'We couldn\u2019t restore the default settings. Please try again.'
                       : 'We couldn\u2019t save your notification settings. Please try again.');
    });
})();
