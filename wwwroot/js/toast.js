(function () {
    'use strict';
    var host = document.getElementById('ui-toasts');
    if (!host) return;

    var ICONS = {
        success: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="9.5"/><path d="M7.5 12.5l3 3 6-6.5"/></svg>',
        error: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="9.5"/><path d="M12 7.5v5.5M12 16.4v.1"/></svg>',
        warning: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 3.5l9.5 16.5h-19z"/><path d="M12 10v4.5M12 17.4v.1"/></svg>'
    };

    function typeOf(node) {
        return node.classList.contains('ui-toast-error') ? 'error'
            : node.classList.contains('ui-toast-warning') ? 'warning' : 'success';
    }

    function dismiss(node) {
        if (node.__gone) return;
        node.__gone = true;
        node.classList.remove('is-in');
        node.classList.add('is-out');
        var remove = function () { if (node.parentNode) node.parentNode.removeChild(node); };
        node.addEventListener('transitionend', remove, { once: true });
        setTimeout(remove, 450);   // fallback (reduced motion / no transition)
    }

    function setup(node) {
        var type = typeOf(node);
        var text = node.textContent;
        node.textContent = '';
        var icon = document.createElement('span');
        icon.className = 'ui-toast-icon';
        icon.innerHTML = ICONS[type];
        var msg = document.createElement('span');
        msg.className = 'ui-toast-text';
        msg.textContent = text;                       // textContent: never interpreted as HTML
        var close = document.createElement('button');
        close.type = 'button';
        close.className = 'ui-toast-close';
        close.setAttribute('aria-label', 'Dismiss message');
        close.textContent = '×';
        close.addEventListener('click', function () { dismiss(node); });
        node.appendChild(icon); node.appendChild(msg); node.appendChild(close);

        requestAnimationFrame(function () { requestAnimationFrame(function () { node.classList.add('is-in'); }); });
        setTimeout(function () { dismiss(node); }, type === 'error' ? 7000 : 4500);
    }

    host.querySelectorAll('[data-toast]').forEach(setup);

    window.FundoToast = {
        show: function (type, message) {
            if (!message) return;
            var node = document.createElement('div');
            node.className = 'ui-toast ui-toast-' + (ICONS[type] ? type : 'success');
            node.setAttribute('role', type === 'error' ? 'alert' : 'status');
            node.textContent = message;
            host.appendChild(node);
            setup(node);
        }
    };
})();
