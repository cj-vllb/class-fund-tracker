// Live password requirement checklists: <ul data-pw-rules="inputId">. Guidance only, the server decides.
(function () {
    'use strict';
    var tests = {
        len: function (v) { return v.length >= 8; },
        upper: function (v) { return /[A-Z]/.test(v); },
        lower: function (v) { return /[a-z]/.test(v); },
        digit: function (v) { return /[0-9]/.test(v); },
        special: function (v) { return /[^A-Za-z0-9\s]/.test(v); },
        space: function (v) { return v.length > 0 && !/\s/.test(v); }
    };
    document.querySelectorAll('[data-pw-rules]').forEach(function (list) {
        var input = document.getElementById(list.getAttribute('data-pw-rules'));
        if (!input) return;
        function update() {
            list.querySelectorAll('li[data-rule]').forEach(function (li) {
                li.classList.toggle('is-met', !!tests[li.getAttribute('data-rule')](input.value));
            });
        }
        input.addEventListener('input', update);
        update();
    });
})();
