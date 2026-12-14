// Peso amounts typed by users: "1000", "1,000", "10,500.50". A comma is ONLY a thousands separator and must be
// placed correctly ("1,00" or "1,5" are rejected). Same rule as Services/MoneyInput.cs, which checks again on the server.
window.FundoMoney = {
    pattern: /^(?:[1-9][0-9]{0,2}(?:,[0-9]{3})+|[0-9]+)?(?:\.[0-9]+)?$/,
    // The number, or NaN when the text is not a well-formed amount.
    parse: function (text) {
        var t = String(text == null ? '' : text).trim();
        if (!/[0-9]/.test(t) || !this.pattern.test(t)) return NaN;
        return parseFloat(t.replace(/,/g, ''));
    },
    decimals: function (text) {
        var t = String(text == null ? '' : text).trim();
        var dot = t.indexOf('.');
        return dot < 0 ? 0 : t.length - dot - 1;
    }
};

(function () {
    'use strict';

    var shell = document.getElementById('gm-shell');

    // ---------- Sidebar toggle ----------
    var toggle = document.getElementById('gm-toggle');
    if (toggle && shell) {
        var narrow = window.matchMedia('(max-width: 860px)');
        var setCollapsed = function (collapsed) {
            shell.classList.toggle('is-collapsed', collapsed);
            toggle.setAttribute('aria-expanded', String(!collapsed));
        };
        // The layout already collapsed the rail before first paint on phones (inline script); this only syncs aria-expanded
        // and never re-opens or re-closes anything on its own, so there is nothing left to flicker on load or navigation.
        setCollapsed(shell.classList.contains('is-collapsed') || narrow.matches);
        toggle.addEventListener('click', function () {
            setCollapsed(!shell.classList.contains('is-collapsed'));
        });
        // Only crossing the phone/desktop breakpoint (rotating a tablet, resizing a window) resets the state. The on-screen
        // keyboard changes height, not width, so it can never trigger this.
        var onBreakpoint = function (event) { setCollapsed(event.matches); };
        if (narrow.addEventListener) narrow.addEventListener('change', onBreakpoint); else if (narrow.addListener) narrow.addListener(onBreakpoint);
    }

    // ---------- Modals ----------
    function openModal(dialog) {
        if (dialog && typeof dialog.showModal === 'function' && !dialog.open) {
            dialog.showModal();
            // Create/Join modals: stop the page behind them from scrolling.
            if (dialog.hasAttribute('data-scroll-lock')) {
                document.documentElement.classList.add('gm-modal-open');
            }
        }
    }

    document.querySelectorAll('dialog[data-scroll-lock]').forEach(function (dialog) {
        // 'close' fires for Cancel/Back, backdrop click and the Escape key.
        dialog.addEventListener('close', function () {
            document.documentElement.classList.remove('gm-modal-open');
        });
    });

    document.querySelectorAll('[data-open-modal]').forEach(function (button) {
        button.addEventListener('click', function () {
            openModal(document.getElementById(button.getAttribute('data-open-modal')));
        });
    });

    document.querySelectorAll('[data-close-modal]').forEach(function (button) {
        button.addEventListener('click', function () {
            var dialog = button.closest('dialog');
            if (dialog) dialog.close();
        });
    });

    // Clicking the dimmed backdrop closes EVERY modal (gm-modal and db-modal families) the same way.
    // The press must also start on the backdrop, so selecting text inside a form and releasing the
    // mouse outside never closes it by accident. A dialog can opt out with data-static.
    document.querySelectorAll('dialog.gm-modal, dialog.db-modal').forEach(function (dialog) {
        var pressedOnBackdrop = false;
        dialog.addEventListener('pointerdown', function (event) { pressedOnBackdrop = event.target === dialog; });
        dialog.addEventListener('click', function (event) {
            if (event.target === dialog && pressedOnBackdrop && !dialog.hasAttribute('data-static')) dialog.close();
            pressedOnBackdrop = false;
        });
    });

    // After a failed Create/Join POST the server asks us to re-open the right modal.
    document.querySelectorAll('dialog[data-open-on-load="true"]').forEach(openModal);

    // ---------- Card "..." menus ----------
    function closeMenus(except) {
        document.querySelectorAll('.gm-menu-toggle[aria-expanded="true"]').forEach(function (button) {
            if (button === except) return;
            button.setAttribute('aria-expanded', 'false');
            button.nextElementSibling.hidden = true;
        });
    }

    document.querySelectorAll('.gm-menu-toggle').forEach(function (button) {
        button.addEventListener('click', function (event) {
            event.stopPropagation();
            var menu = button.nextElementSibling;
            var willOpen = menu.hidden;
            closeMenus(button);
            menu.hidden = !willOpen;
            button.setAttribute('aria-expanded', String(willOpen));
        });
    });

    document.addEventListener('click', function () { closeMenus(null); });
    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape') closeMenus(null);
    });

    // ---------- Confirmation before Delete / Delete permanently ----------
    var confirmDialog = document.getElementById('confirm-modal');
    var confirmMessage = document.getElementById('confirm-message');
    var confirmAccept = document.getElementById('confirm-accept');
    var pendingForm = null;

    document.addEventListener('submit', function (event) {
        var form = event.target;
        if (!(form instanceof HTMLFormElement)) return;

        var message = form.getAttribute('data-confirm');
        if (!message || form.getAttribute('data-confirmed') === '1' || !confirmDialog) return;

        event.preventDefault();
        pendingForm = form;
        confirmMessage.textContent = message;
        confirmAccept.textContent = form.getAttribute('data-confirm-label') || 'Confirm';
        openModal(confirmDialog);
    });

    if (confirmAccept) {
        confirmAccept.addEventListener('click', function () {
            if (!pendingForm) return;
            pendingForm.setAttribute('data-confirmed', '1');
            confirmDialog.close();
            pendingForm.submit();   // the anti-forgery token is already inside the form
        });
    }

    // ---------- Copy join code ----------
    document.querySelectorAll('[data-copy-target]').forEach(function (button) {
        button.addEventListener('click', function () {
            var source = document.getElementById(button.getAttribute('data-copy-target'));
            if (!source || !navigator.clipboard) return;
            var original = button.textContent;
            navigator.clipboard.writeText(source.textContent.trim()).then(function () {
                button.textContent = 'Copied';
                setTimeout(function () { button.textContent = original; }, 1500);
            });
        });
    });

    // ---------- Show history times in the visitor's local time ----------
    document.querySelectorAll('time[data-local]').forEach(function (node) {
        var date = new Date(node.getAttribute('datetime'));
        if (!isNaN(date.getTime())) {
            node.textContent = date.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
        }
    });
})();
