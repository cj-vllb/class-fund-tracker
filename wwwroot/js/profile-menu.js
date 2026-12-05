// Avatar dropdown in the top bar (loaded on every page that uses the sidebar layout).
(function () {
    'use strict';

    var toggle = document.getElementById('pf-menu-toggle');
    var menu = document.getElementById('pf-menu');
    if (!toggle || !menu) return;

    function setOpen(open) {
        menu.hidden = !open;
        toggle.setAttribute('aria-expanded', String(open));
    }

    toggle.addEventListener('click', function (event) {
        event.stopPropagation();
        setOpen(menu.hidden);
    });

    // Click anywhere outside closes it.
    document.addEventListener('click', function (event) {
        if (!menu.hidden && !menu.contains(event.target)) setOpen(false);
    });

    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && !menu.hidden) {
            setOpen(false);
            toggle.focus();
        }
    });
})();
