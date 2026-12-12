// People page: the "View" button opens a read-only profile card for one member.
// Data comes from GET /Dashboard/MemberProfile (server checks group membership). textContent only.
(function () {
    'use strict';
    var dialog = document.getElementById('member-view-modal');
    if (!dialog) return;
    var q = function (sel) { return dialog.querySelector(sel); };
    var busy = false;

    function setText(sel, value, fallback) {
        var node = q(sel);
        if (node) node.textContent = value ? value : (fallback || '—');
    }

    function fill(d) {
        setText('[data-mv="name"]', d.fullName);
        setText('[data-mv="nickname"]', d.nickname);
        setText('[data-mv="position"]', d.position);
        setText('[data-mv="description"]', d.shortDescription);
        setText('[data-mv="section"]', d.section);
        setText('[data-mv="role"]', d.role);
        var joined = new Date(d.joinedAt);
        setText('[data-mv="joined"]', isNaN(joined.getTime()) ? '' : joined.toLocaleDateString([], { dateStyle: 'medium' }));
        var img = q('.mv-photo img'), fallbackIcon = q('.mv-photo .gm-icon');
        if (d.imageUrl) { img.src = d.imageUrl; img.hidden = false; if (fallbackIcon) fallbackIcon.style.display = 'none'; }
        else { img.removeAttribute('src'); img.hidden = true; if (fallbackIcon) fallbackIcon.style.display = ''; }
    }

    document.querySelectorAll('[data-member-view]').forEach(function (button) {
        button.addEventListener('click', function () {
            if (busy) return;
            busy = true;
            var url = '/Dashboard/MemberProfile/' + encodeURIComponent(button.getAttribute('data-group-id')) +
                '?memberId=' + encodeURIComponent(button.getAttribute('data-member-id'));
            fetch(url, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                .then(function (r) { if (!r.ok) throw new Error('bad'); return r.json(); })
                .then(function (d) { fill(d); if (!dialog.open) dialog.showModal(); })
                .catch(function () {
                    if (window.FundoToast) window.FundoToast.show('error', 'Could not load this profile.');
                })
                .then(function () { busy = false; });
        });
    });
})();
