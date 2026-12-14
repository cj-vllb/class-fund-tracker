// My history: filters, paging, View popup, Add Income / Add Expense.
// ES5 IIFE in the style of group.js. Text is always inserted with textContent.
(function () {
    'use strict';

    var page = document.getElementById('hs-page');
    if (!page) return;

    var dataUrl = page.getAttribute('data-data-url');
    var detailUrl = page.getAttribute('data-detail-url');
    var isAdmin = page.getAttribute('data-is-admin') === 'true';
    var balance = parseFloat(page.getAttribute('data-balance')) || 0;

    var state = { q: '', type: '', fund: '', period: 'all', from: '', to: '', page: 1 };
    var requestId = 0;

    var rowsBody = document.getElementById('hs-rows');
    var emptyBox = document.getElementById('hs-empty');
    var tableWrap = document.getElementById('hs-table-wrap');
    var pager = document.getElementById('hs-pager');
    var countText = document.getElementById('hs-count');
    var pageInfo = document.getElementById('hs-pageinfo');
    var prevBtn = document.getElementById('hs-prev');
    var nextBtn = document.getElementById('hs-next');
    var statusBox = document.getElementById('hs-status');
    var errorBox = document.getElementById('hs-error');
    var searchInput = document.getElementById('hs-q');
    var typeSelect = document.getElementById('hs-type');
    var fundSelect = document.getElementById('hs-fund');
    // The page may open pre-filtered to one Subclass (?fund=<id>): start from whatever the select shows.
    if (fundSelect) state.fund = fundSelect.value;
    var periodSelect = document.getElementById('hs-period');
    var customBox = document.getElementById('hs-custom');
    var fromInput = document.getElementById('hs-from');
    var toInput = document.getElementById('hs-to');

    // ---------- Helpers ----------
    function group(n) {
        return n.toFixed(2).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    }
    // Same format as DashboardFormat.Money ("₱1,200.00") and summary.js, so every page matches.
    function peso(n) { return (n < 0 ? '-' : '') + '\u20B1' + group(Math.abs(n)); }

    function show(box, message) {
        box.textContent = message || '';
        box.hidden = !message;
    }

    // Labels used by the phone layout (each row becomes a card; the label is drawn from data-label).
    var LABELS = ['Date', 'Name', 'Fund Record Group', 'Type', 'Amount', 'Action'];

    function cell(row, text, cls) {
        var td = document.createElement('td');
        td.textContent = text;
        if (cls) td.className = cls;
        td.setAttribute('data-label', LABELS[row.children.length] || '');
        row.appendChild(td);
        return td;
    }

    function clear(node) {
        while (node.firstChild) node.removeChild(node.firstChild);
    }

    // ---------- Table ----------
    function renderRows(result) {
        clear(rowsBody);

        result.rows.forEach(function (r) {
            var tr = document.createElement('tr');
            var income = r.type === 'Income';

            cell(tr, r.date).classList.add('fo-stack-title');
            cell(tr, r.name);
            cell(tr, r.subclass || '\u2014');

            cell(tr, r.type, 'hs-type ' + (income ? 'is-income' : 'is-expense'));

            cell(tr, peso(r.amount), 'is-amount');

            var actionCell = document.createElement('td');
            actionCell.setAttribute('data-label', 'Action');
            var view = document.createElement('button');
            view.type = 'button';
            view.className = 'hs-view';
            view.textContent = 'View';
            view.setAttribute('aria-label', 'View ' + r.type.toLowerCase() + ' of ' + peso(r.amount) + ' on ' + r.date);
            view.addEventListener('click', function () { openDetail(r.id); });
            actionCell.appendChild(view);
            tr.appendChild(actionCell);

            rowsBody.appendChild(tr);
        });

        var none = result.rows.length === 0;
        emptyBox.hidden = !none;
        rowsBody.parentNode.hidden = none;

        pager.hidden = result.totalPages <= 1 && result.totalCount <= result.pageSize;
        if (!pager.hidden) {
            var first = (result.page - 1) * result.pageSize + 1;
            var last = first + result.rows.length - 1;
            countText.textContent = none ? '' : 'Showing ' + first + '\u2013' + last + ' of ' + result.totalCount;
            pageInfo.textContent = 'Page ' + result.page + ' of ' + result.totalPages;
            prevBtn.disabled = result.page <= 1;
            nextBtn.disabled = result.page >= result.totalPages;
        }
    }

    function query() {
        var q = 'page=' + state.page;
        if (state.q) q += '&q=' + encodeURIComponent(state.q);
        if (state.type) q += '&type=' + encodeURIComponent(state.type);
        if (state.fund) q += '&fund=' + encodeURIComponent(state.fund);
        if (state.period !== 'all') {
            q += '&period=' + encodeURIComponent(state.period);
            if (state.period === 'custom') {
                q += '&from=' + encodeURIComponent(state.from) + '&to=' + encodeURIComponent(state.to);
            }
        }
        return q;
    }

    function load() {
        var mine = ++requestId;
        tableWrap.setAttribute('aria-busy', 'true');

        fetch(dataUrl + (dataUrl.indexOf('?') === -1 ? '?' : '&') + query(), {
            headers: { 'Accept': 'application/json' },
            credentials: 'same-origin'
        }).then(function (response) {
            return response.json().then(function (body) {
                return { ok: response.ok, body: body };
            }, function () {
                return { ok: false, body: null };
            });
        }).then(function (result) {
            if (mine !== requestId) return;
            tableWrap.setAttribute('aria-busy', 'false');

            if (!result.ok || !result.body || result.body.success === false) {
                show(errorBox, (result.body && result.body.error) || 'We couldn\u2019t load the history. Please try again.');
                return;
            }
            show(errorBox, '');
            state.page = result.body.page;
            renderRows(result.body);
        }).catch(function () {
            if (mine !== requestId) return;
            tableWrap.setAttribute('aria-busy', 'false');
            show(errorBox, 'We couldn\u2019t load the history. Check your connection and try again.');
        });
    }

    // ---------- Filters ----------
    var searchTimer = null;
    function applySearch() {
        var value = searchInput.value.trim();
        if (value === state.q) return;
        state.q = value;
        state.page = 1;
        load();
    }
    searchInput.addEventListener('input', function () {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(applySearch, 300);
    });
    searchInput.addEventListener('keydown', function (event) {
        if (event.key === 'Enter') { clearTimeout(searchTimer); applySearch(); }
    });
    document.getElementById('hs-search-btn').addEventListener('click', applySearch);

    typeSelect.addEventListener('change', function () { state.type = typeSelect.value; state.page = 1; load(); });
    fundSelect.addEventListener('change', function () { state.fund = fundSelect.value; state.page = 1; load(); });

    periodSelect.addEventListener('change', function () {
        state.period = periodSelect.value;
        state.page = 1;
        customBox.hidden = state.period !== 'custom';
        if (state.period === 'custom') {
            if (state.from && state.to) load(); else fromInput.focus();
            return;
        }
        load();
    });

    function onCustomChange() {
        state.from = fromInput.value;
        state.to = toInput.value;
        if (!state.from || !state.to) return;
        if (state.to < state.from) {
            show(errorBox, 'The end date can\u2019t be before the start date.');
            return;
        }
        state.page = 1;
        load();
    }
    fromInput.addEventListener('change', onCustomChange);
    toInput.addEventListener('change', onCustomChange);

    prevBtn.addEventListener('click', function () { if (state.page > 1) { state.page--; load(); } });
    nextBtn.addEventListener('click', function () { state.page++; load(); });

    // ---------- Dialog helpers ----------
    function openDialog(dialog) {
        if (dialog && typeof dialog.showModal === 'function' && !dialog.open) dialog.showModal();
    }

    Array.prototype.forEach.call(document.querySelectorAll('dialog.db-modal'), function (dialog) {
        if (dialog.id !== 'hs-detail-modal' && dialog.id !== 'hs-add-modal') return;
        // Clicking the dimmed backdrop closes the popup.
        dialog.addEventListener('click', function (event) { if (event.target === dialog) dialog.close(); });
        Array.prototype.forEach.call(dialog.querySelectorAll('[data-hs-close]'), function (button) {
            button.addEventListener('click', function () { dialog.close(); });
        });
    });

    // ---------- View popup ----------
    var detailDialog = document.getElementById('hs-detail-modal');
    var detailList = document.getElementById('hs-detail');
    var proofWrap = document.getElementById('hs-proof-wrap');
    var proofImg = document.getElementById('hs-proof');
    var proofLink = document.getElementById('hs-proof-link');

    function addDetail(label, value) {
        if (value === null || value === undefined || value === '') return;
        var dt = document.createElement('dt');
        dt.textContent = label;
        var dd = document.createElement('dd');
        dd.textContent = value;
        detailList.appendChild(dt);
        detailList.appendChild(dd);
    }

    function openDetail(id) {
        fetch(detailUrl + '?txId=' + encodeURIComponent(id), {
            headers: { 'Accept': 'application/json' },
            credentials: 'same-origin'
        }).then(function (response) {
            if (!response.ok) throw new Error('failed');
            return response.json();
        }).then(function (d) {
            clear(detailList);
            var income = d.type === 'Income';

            addDetail('Type', d.type);
            addDetail('Amount', (income ? '+' : '\u2212') + peso(d.amount));
            addDetail('Date', d.date);
            addDetail('Name', d.name);
            addDetail('Subclass', d.subclass || 'None');
            addDetail('Description', d.description);
            addDetail('Source', d.source);
            addDetail('Remarks', d.remarks);
            addDetail('Recorded by', d.recordedBy);

            var when = new Date(d.recordedAt);
            if (!isNaN(when.getTime())) {
                addDetail('Recorded on', when.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }));
            }

            if (d.proofUrl) {
                proofImg.src = d.proofUrl;
                proofLink.href = d.proofUrl;
                proofWrap.hidden = false;
            } else {
                proofImg.removeAttribute('src');
                proofWrap.hidden = true;
            }

            openDialog(detailDialog);
        }).catch(function () {
            show(errorBox, 'We couldn\u2019t open that transaction. Please try again.');
        });
    }

    // ---------- Add Income / Add Expense ----------
    var addDialog = document.getElementById('hs-add-modal');
    if (isAdmin && addDialog) {
        var form = document.getElementById('hs-add-form');
        var typeInput = document.getElementById('hs-add-type');
        var title = document.getElementById('hs-add-title');
        var intro = document.getElementById('hs-add-intro');
        var formError = document.getElementById('hs-add-error');
        var amountInput = document.getElementById('hs-amount');
        var payerSelect = document.getElementById('hs-payer');
        var otherField = document.getElementById('hs-other-field');
        var otherInput = document.getElementById('hs-other');
        var descriptionInput = document.getElementById('hs-description');
        var dateInput = document.getElementById('hs-date');
        var warn = document.getElementById('hs-warn');
        var saveButton = document.getElementById('hs-save');
        var payerLabel = document.getElementById('hs-payer-label');
        var addLabel = 'Add Income';
        var saving = false;
        var inputsByName = {
            Amount: amountInput, Payer: payerSelect, PaidByName: otherInput,
            Description: descriptionInput, Date: dateInput, FundId: document.getElementById('hs-fundid')
        };

        var slot = function (name) { return form.querySelector('[data-error-for="' + name + '"]'); };
        var setError = function (name, message) {
            var node = slot(name);
            if (node) node.textContent = message || '';
            if (inputsByName[name]) inputsByName[name].classList.toggle('has-error', !!message);
        };
        var clearErrors = function () {
            Object.keys(inputsByName).forEach(function (name) { setError(name, ''); });
            show(formError, '');
        };

        var updateOther = function () {
            var other = payerSelect.value === 'other';
            otherField.hidden = !other;
            if (!other) { otherInput.value = ''; setError('PaidByName', ''); }
        };

        var updateWarning = function () {
            var value = window.FundoMoney.parse(amountInput.value);
            if (typeInput.value === 'Expense' && !isNaN(value) && value > balance) {
                warn.textContent = 'This is more than the current balance (' + peso(balance) + '). The balance will be negative.';
                warn.hidden = false;
            } else {
                warn.hidden = true;
            }
        };

        var openAdd = function (type) {
            form.reset();
            clearErrors();
            typeInput.value = type;
            addLabel = type === 'Income' ? 'Add Income' : 'Add Expense';
            title.textContent = addLabel;
            saveButton.textContent = addLabel;
            payerLabel.textContent = type === 'Income' ? 'Name (person who paid it)' : 'Name (person who paid)';
            intro.hidden = type !== 'Income';
            updateOther();
            updateWarning();
            openDialog(addDialog);
            amountInput.focus();
        };

        Array.prototype.forEach.call(document.querySelectorAll('[data-add]'), function (button) {
            button.addEventListener('click', function () { openAdd(button.getAttribute('data-add')); });
        });

        payerSelect.addEventListener('change', updateOther);
        amountInput.addEventListener('input', updateWarning);

        // Quick checks so mistakes show before the request is sent. The server checks everything again.
        var validate = function () {
            var errors = {};
            var raw = amountInput.value.trim();
            if (raw === '') errors.Amount = 'Enter the amount.';
            else if (isNaN(window.FundoMoney.parse(raw)) || window.FundoMoney.parse(raw) <= 0) errors.Amount = 'Enter a valid amount greater than zero, e.g. 1,000 or 1,000.50.';
            else if (window.FundoMoney.decimals(raw) > 2) errors.Amount = 'Use at most two decimal places.';

            if (payerSelect.value === '') errors.Payer = 'Choose who paid.';
            else if (payerSelect.value === 'other' && otherInput.value.trim() === '') errors.PaidByName = 'Type the name of the person who paid.';

            if (descriptionInput.value.trim() === '') errors.Description = 'Enter a description.';

            if (dateInput.value === '') errors.Date = 'Choose a date.';
            else if (dateInput.max && dateInput.value > dateInput.max) errors.Date = 'The date can\u2019t be in the future.';

            return errors;
        };

        form.addEventListener('submit', function (event) {
            event.preventDefault();
            if (saving) return;

            clearErrors();
            var errors = validate();
            var names = Object.keys(errors);
            if (names.length > 0) {
                names.forEach(function (name) { setError(name, errors[name]); });
                inputsByName[names[0]].focus();
                return;
            }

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
                    return { ok: response.ok, status: response.status, body: body };
                }, function () {
                    return { ok: false, status: response.status, body: null };
                });
            }).then(function (result) {
                var body = result.body;

                if (!result.ok || !body || body.success === false) {
                    var message = (body && body.error) ||
                        (result.status === 403 ? 'Only the owner and admins can add entries.' : 'We couldn\u2019t save the entry. Please try again.');
                    show(formError, message);
                    if (body && body.errors) {
                        Object.keys(body.errors).forEach(function (name) { setError(name, body.errors[name]); });
                    }
                    return;
                }

                addDialog.close();
                if (window.FundoToast) window.FundoToast.show('success', body.message); else show(statusBox, body.message);

                balance = body.balance;
                page.setAttribute('data-balance', String(body.balance));
                var total = document.querySelector('.db-banner-total strong');
                if (total && body.totalFundsLabel) total.textContent = body.totalFundsLabel;

                state.page = 1;
                load();
            }).catch(function () {
                show(formError, 'We couldn\u2019t save the entry. Check your connection and try again.');
            }).then(function () {
                saving = false;
                saveButton.disabled = false;
                saveButton.textContent = addLabel;
            });
        });
    }

    load();
})();
