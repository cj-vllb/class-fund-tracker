// Group workspace scripts. group.js (loaded first) already handles the sidebar toggle and
// opening/closing of dialogs; this file only adds what is specific to the dashboard.
(function () {
    'use strict';

    // ---------- Notifications bell (interface only, no backend yet) ----------
    var bell = document.getElementById('db-bell');
    var bellPanel = document.getElementById('db-bell-panel');
    if (bell && bellPanel) {
        var setBell = function (open) {
            bellPanel.hidden = !open;
            bell.setAttribute('aria-expanded', String(open));
        };
        bell.addEventListener('click', function (event) {
            event.stopPropagation();
            setBell(bellPanel.hidden);
        });
        bellPanel.addEventListener('click', function (event) { event.stopPropagation(); });
        document.addEventListener('click', function () { setBell(false); });
        document.addEventListener('keydown', function (event) {
            if (event.key === 'Escape') setBell(false);
        });
    }

    // ---------- Forms marked data-submit-once: block double submits ----------
    // The check happens one tick later so a form that failed validation (default prevented)
    // stays usable.
    document.querySelectorAll('form[data-submit-once]').forEach(function (form) {
        form.addEventListener('submit', function (event) {
            if (form.getAttribute('data-submitting') === '1') {
                event.preventDefault();
                return;
            }
            setTimeout(function () {
                if (event.defaultPrevented) return;
                form.setAttribute('data-submitting', '1');
                var button = form.querySelector('button[type="submit"]');
                if (button) {
                    button.setAttribute('data-original-text', button.textContent);
                    button.textContent = button.getAttribute('data-busy-text') || button.textContent;
                    button.disabled = true;
                }
            }, 0);
        });
    });

    // Coming back with the browser's Back button must not leave a form stuck on "Submitting...".
    window.addEventListener('pageshow', function (event) {
        if (!event.persisted) return;
        document.querySelectorAll('form[data-submitting="1"]').forEach(function (form) {
            form.removeAttribute('data-submitting');
            var button = form.querySelector('button[type="submit"]');
            if (button) {
                button.textContent = button.getAttribute('data-original-text') || button.textContent;
                button.disabled = false;
            }
        });
    });

    // ---------- Add Contribution popup ----------
    var contributionModal = document.getElementById('add-contribution-modal');
    var contributionForm = document.getElementById('add-contribution-form');
    if (contributionModal && contributionForm) {
        var amount = document.getElementById('contribution-amount');
        var date = document.getElementById('contribution-date');
        var proof = document.getElementById('contribution-proof');
        var reference = document.getElementById('contribution-reference');
        var submit = document.getElementById('contribution-submit');
        var cancelDialog = document.getElementById('db-cancel-confirm');
        var maxProofBytes = parseInt(contributionForm.getAttribute('data-max-proof-bytes'), 10) || 5242880;
        var inputs = { amount: amount, date: date, proof: proof };
        var touched = { amount: false, date: false, proof: false };

        var slot = function (name) {
            return contributionForm.querySelector('[data-js-error="' + name + '"]');
        };
        var showError = function (name, message) {
            var node = slot(name);
            if (node) node.textContent = message || '';
            inputs[name].classList.toggle('has-error', !!message);
        };

        // Works out, for each field, whether it is valid ("msg" = what is wrong with what was typed,
        // "required" = the message for an empty required field).
        var evaluate = function () {
            var result = {
                amount: { ok: true, msg: '', required: '' },
                date: { ok: true, msg: '', required: '' },
                proof: { ok: true, msg: '', required: '' }
            };

            var raw = amount.value.trim();
            var max = parseFloat(amount.getAttribute('max'));
            if (raw === '') {
                result.amount.ok = false;
                result.amount.required = 'Enter the amount you are paying.';
            } else if (isNaN(parseFloat(raw)) || parseFloat(raw) <= 0) {
                result.amount.ok = false;
                result.amount.msg = 'Enter an amount greater than zero.';
            } else if (!/^(\d+\.?\d{0,2}|\.\d{1,2})$/.test(raw)) {
                result.amount.ok = false;
                result.amount.msg = 'Use at most two decimal places.';
            } else if (!isNaN(max) && parseFloat(raw) > max + 0.000001) {
                result.amount.ok = false;
                result.amount.msg = 'You can pay at most P ' + max.toFixed(2) + ' more.';
            }

            if (date.value === '') {
                result.date.ok = false;
                result.date.required = 'Choose the date you paid.';
            } else if (date.getAttribute('max') && date.value > date.getAttribute('max')) {
                result.date.ok = false;
                result.date.msg = 'The date can\u2019t be in the future.';
            }

            if (proof.files && proof.files.length > 0) {
                var file = proof.files[0];
                if (file.size > maxProofBytes) {
                    result.proof.ok = false;
                    result.proof.msg = 'The proof must be 5 MB or smaller.';
                } else if (file.type && !/^image\/(png|jpeg|gif|webp)$/.test(file.type)) {
                    result.proof.ok = false;
                    result.proof.msg = 'Upload a JPG, PNG, GIF or WEBP image.';
                }
            }

            result.ok = result.amount.ok && result.date.ok && result.proof.ok;
            return result;
        };

        // Updates the messages (only for fields the member has touched, or all of them after a
        // Submit attempt) and the Submit button.
        var render = function (forceAll) {
            var result = evaluate();
            ['amount', 'date', 'proof'].forEach(function (name) {
                if (!touched[name] && !forceAll) return;
                var field = result[name];
                showError(name, field.msg || (forceAll ? field.required : ''));
            });
            if (contributionForm.getAttribute('data-submitting') !== '1') {
                submit.disabled = !result.ok;
            }
            return result;
        };

        var isDirty = function () {
            return amount.value !== '' || date.value !== '' || reference.value !== '' ||
                (proof.files && proof.files.length > 0);
        };

        var resetForm = function () {
            amount.value = '';
            date.value = '';
            reference.value = '';
            proof.value = '';
            touched = { amount: false, date: false, proof: false };
            ['amount', 'date', 'proof'].forEach(function (name) { showError(name, ''); });
            submit.disabled = true;
        };

        var closeAndReset = function () {
            resetForm();
            if (contributionModal.open) contributionModal.close();
        };

        // Cancel / the X / Esc: ask first, but only when there is something to lose.
        var requestClose = function () {
            if (!isDirty()) {
                closeAndReset();
                return;
            }
            if (cancelDialog && typeof cancelDialog.showModal === 'function') {
                if (!cancelDialog.open) cancelDialog.showModal();
            } else if (window.confirm('Are you sure you want to cancel? All answers will not be saved after confirming')) {
                closeAndReset();
            }
        };

        contributionModal.querySelectorAll('[data-db-cancel]').forEach(function (button) {
            button.addEventListener('click', requestClose);
        });
        contributionModal.addEventListener('cancel', function (event) {
            event.preventDefault();   // Esc
            requestClose();
        });

        if (cancelDialog) {
            var no = document.getElementById('db-cancel-no');
            var yes = document.getElementById('db-cancel-yes');
            if (no) no.addEventListener('click', function () { cancelDialog.close(); });
            if (yes) yes.addEventListener('click', function () {
                cancelDialog.close();
                closeAndReset();
            });
        }

        ['amount', 'date', 'proof'].forEach(function (name) {
            var handler = function () {
                touched[name] = true;
                render(false);
            };
            inputs[name].addEventListener('input', handler);
            inputs[name].addEventListener('change', handler);
        });

        contributionForm.addEventListener('submit', function (event) {
            if (!render(true).ok) {
                event.preventDefault();
                var first = contributionForm.querySelector('.has-error');
                if (first) first.focus();
            }
        });

        // Opening the popup (group.js opens it): put the cursor in the first field.
        document.querySelectorAll('[data-open-modal="add-contribution-modal"]').forEach(function (button) {
            button.addEventListener('click', function () {
                setTimeout(function () { amount.focus(); }, 0);
            });
        });

        // Starting state: Submit stays disabled until the required fields are valid.
        // Server-side error messages already on the page are left as they are.
        submit.disabled = !evaluate().ok;
    }

    // ---------- Record Payment popup (Admin View) ----------
    // "Fill the full remaining balance" puts the most that may still be recorded into the amount box.
    document.querySelectorAll('[data-fill-amount]').forEach(function (button) {
        button.addEventListener('click', function () {
            var input = document.getElementById(button.getAttribute('data-fill-amount'));
            if (!input) return;
            input.value = button.getAttribute('data-fill-value') || '';
            input.focus();
        });
    });

    // A date box marked data-default-today starts on the visitor's own "today" when it is empty.
    document.querySelectorAll('input[data-default-today]').forEach(function (input) {
        if (input.value) return;
        var now = new Date();
        var pad = function (n) { return (n < 10 ? '0' : '') + n; };
        input.value = now.getFullYear() + '-' + pad(now.getMonth() + 1) + '-' + pad(now.getDate());
    });

    // ---------- Member Contribution List (Admin View): "mark as paid" checkbox ----------
    // Ticking a box asks for confirmation (group.js shows the shared confirm popup because the form
    // has data-confirm) and then records the member's remaining balance as one payment.
    // If the admin cancels, the box is cleared again. A ticked, paid-in-full box is locked.
    var markForms = document.querySelectorAll('form[data-mark-paid]');
    if (markForms.length) {
        var localToday = function () {
            var now = new Date();
            var pad = function (n) { return (n < 10 ? '0' : '') + n; };
            return now.getFullYear() + '-' + pad(now.getMonth() + 1) + '-' + pad(now.getDate());
        };

        markForms.forEach(function (form) {
            var box = form.querySelector('input[type="checkbox"]');
            var dateInput = form.querySelector('[data-today]');
            if (!box) return;

            box.addEventListener('change', function () {
                if (!box.checked) return;   // a recorded payment is never undone from here
                if (typeof form.requestSubmit !== 'function') {
                    box.checked = false;
                    return;
                }
                if (dateInput) dateInput.value = localToday();
                form.removeAttribute('data-confirmed');
                form.requestSubmit();
            });
        });

        var markConfirm = document.getElementById('confirm-modal');
        if (markConfirm) {
            markConfirm.addEventListener('close', function () {
                markForms.forEach(function (form) {
                    var box = form.querySelector('input[type="checkbox"]');
                    if (!box) return;
                    if (form.getAttribute('data-confirmed') === '1') {
                        box.disabled = true;    // confirmed: the form is being sent
                    } else {
                        box.checked = false;    // cancelled
                    }
                });
            });
        }

        // The page may come back from the browser's Back button with a box still ticked.
        window.addEventListener('pageshow', function () {
            markForms.forEach(function (form) {
                var box = form.querySelector('input[type="checkbox"]');
                if (box) {
                    box.checked = false;
                    box.disabled = false;
                }
                form.removeAttribute('data-confirmed');
            });
        });
    }

    // ---------- Member Contribution List: search by name + filter by status ----------
    var memberRows = document.getElementById('db-member-rows');
    var memberSearch = document.getElementById('db-member-search');
    var memberStatus = document.getElementById('db-member-status');
    var memberEmpty = document.getElementById('db-member-empty');
    var memberModal = document.getElementById('member-list-modal');
    if (memberRows && memberSearch && memberStatus && memberEmpty) {
        var applyMemberFilter = function () {
            var term = memberSearch.value.trim().toLowerCase();
            var wanted = memberStatus.value;   // "" and "all" both mean "everyone"
            var shown = 0;

            memberRows.querySelectorAll('tr').forEach(function (row) {
                var nameMatches = term === '' || (row.getAttribute('data-name') || '').indexOf(term) !== -1;
                // "waiting" matches anyone with a submission waiting, even if they also have an approved partial payment.
                var statusMatches = wanted === '' || wanted === 'all' ||
                    (wanted === 'waiting' ? row.getAttribute('data-pending') === '1' : row.getAttribute('data-status') === wanted);
                var visible = nameMatches && statusMatches;
                row.hidden = !visible;
                if (visible) shown++;
            });

            memberEmpty.hidden = shown !== 0;
        };

        memberSearch.addEventListener('input', applyMemberFilter);
        memberStatus.addEventListener('change', applyMemberFilter);

        // A fresh look every time the list is opened.
        if (memberModal) {
            memberModal.addEventListener('close', function () {
                memberSearch.value = '';
                memberStatus.value = '';
                applyMemberFilter();
            });
        }
    }
})();
