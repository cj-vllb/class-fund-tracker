// Summary page: period filters, SVG charts, stat cards, Fund Record table and downloads.
// Plain ES5 in an IIFE, like group.js and dashboard.js. No chart library.
(function () {
    'use strict';

    var page = document.getElementById('sm-page');
    if (!page) return;

    var NS = 'http://www.w3.org/2000/svg';
    var dataUrl = page.getAttribute('data-data-url');
    var exportUrl = page.getAttribute('data-export-url');

    var grid = document.getElementById('sm-grid');
    var errorBox = document.getElementById('sm-error');
    var showing = document.getElementById('sm-showing');
    var customBox = document.getElementById('sm-custom');
    var fromInput = document.getElementById('sm-from');
    var toInput = document.getElementById('sm-to');
    var chart = document.getElementById('sm-chart');
    var totalChart = document.getElementById('sm-total-chart');
    var totalCaption = document.getElementById('sm-total-caption');
    var rowsBody = document.getElementById('sm-rows');
    var rowsEmpty = document.getElementById('sm-rows-empty');
    var table = rowsBody.parentNode;

    var state = { period: 'week', from: '', to: '' };
    var requestId = 0;

    var captions = {
        week: 'Weekly Summary',
        month: 'Monthly Summary',
        lastmonth: 'Monthly Summary',
        year: 'Yearly Summary',
        custom: 'Range Summary'
    };

    // ---------- Helpers ----------
    function money(n) {
        var negative = n < 0;
        var text = Math.abs(n).toFixed(2).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
        return (negative ? '-' : '') + '\u20B1' + text;
    }

    function tickText(n) {
        var text = (Math.round(n * 100) / 100).toString();
        return text.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    }

    function niceMax(value) {
        if (value <= 0) return 10;
        var power = Math.pow(10, Math.floor(Math.log(value) / Math.LN10));
        var fraction = value / power;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
        return nice * power;
    }

    function svgEl(name, attrs) {
        var node = document.createElementNS(NS, name);
        Object.keys(attrs || {}).forEach(function (key) { node.setAttribute(key, attrs[key]); });
        return node;
    }

    function clear(node) {
        while (node.firstChild) node.removeChild(node.firstChild);
    }

    function showError(message) {
        errorBox.textContent = message || '';
        errorBox.hidden = !message;
    }

    // ---------- Bar chart (two bars per group: green = contribution, red = expense) ----------
    function drawBars(svg, groups, width, height, labelEvery) {
        clear(svg);
        svg.setAttribute('viewBox', '0 0 ' + width + ' ' + height);

        var max = 0;
        groups.forEach(function (g) { max = Math.max(max, g.a, g.b); });
        var top = niceMax(max);

        // Wide charts keep the fixed 52px axis gutter. Narrow ones size the gutter to the widest tick label so the bars get the rest.
        var narrow = width < 240 && window.innerWidth <= 640;   // desktop keeps the original gutter
        var longest = tickText(top).length;
        var margin = { top: 12, right: narrow ? 4 : 8, bottom: 30, left: narrow ? Math.max(26, Math.round(longest * 5.8) + 8) : 52 };
        var plotW = width - margin.left - margin.right;
        var plotH = height - margin.top - margin.bottom;

        var i;
        for (i = 0; i <= 4; i++) {
            var y = margin.top + plotH - (plotH * i / 4);
            svg.appendChild(svgEl('line', {
                x1: margin.left, x2: width - margin.right, y1: y, y2: y,
                'class': i === 0 ? 'sm-axis-line' : 'sm-grid-line'
            }));
            var tick = svgEl('text', { x: margin.left - 6, y: y + 3, 'text-anchor': 'end', 'class': 'sm-tick' });
            tick.textContent = tickText(top / 4 * i);
            svg.appendChild(tick);
        }

        var groupW = plotW / groups.length;
        var barW = Math.max(2, Math.min(22, groupW * 0.36));
        var step = labelEvery || Math.max(1, Math.ceil(groups.length / Math.max(1, Math.floor(plotW / (narrow ? 30 : 44)))));

        groups.forEach(function (g, index) {
            var center = margin.left + groupW * (index + 0.5);

            [{ v: g.a, cls: 'sm-bar-in', x: center - barW - 1, name: 'Contributions' },
             { v: g.b, cls: 'sm-bar-out', x: center + 1, name: 'Expenses' }].forEach(function (bar) {
                var h = plotH * bar.v / top;
                if (bar.v > 0) {
                    var rect = svgEl('rect', {
                        x: bar.x, y: margin.top + plotH - Math.max(h, 1), width: barW, height: Math.max(h, 1),
                        'class': bar.cls
                    });
                    var title = svgEl('title', {});
                    title.textContent = (g.label ? g.label + ': ' : '') + bar.name + ' ' + money(bar.v);
                    rect.appendChild(title);
                    svg.appendChild(rect);
                }
            });

            if (g.label && index % step === 0) {
                var label = svgEl('text', { x: center, y: height - 10, 'text-anchor': 'middle', 'class': 'sm-axis' });
                label.textContent = g.label;
                svg.appendChild(label);
            }
        });
    }

    // ---------- Fund Record table ----------
    // Column names for the phone layout, where each row is drawn as a card and the name comes from data-label.
    var LABELS = ['Fund Record', 'Total Expected', 'Total Expense', 'Collected', 'Left to Collect', 'Members Fully Paid'];

    function cell(row, text) {
        var td = document.createElement('td');
        td.textContent = text;
        td.setAttribute('data-label', LABELS[row.children.length] || '');
        if (row.children.length === 0) td.className = 'fo-stack-title';
        row.appendChild(td);
        return td;
    }

    function renderTable(funds) {
        clear(rowsBody);
        var old = table.querySelector('tfoot');
        if (old) table.removeChild(old);

        rowsEmpty.hidden = funds.length !== 0;
        table.hidden = funds.length === 0;

        var totals = { expected: 0, expense: 0, collected: 0, left: 0 };

        funds.forEach(function (f) {
            var tr = document.createElement('tr');
            cell(tr, f.name);
            cell(tr, money(f.totalExpected));
            cell(tr, money(f.totalExpense || 0));
            cell(tr, money(f.collected));
            cell(tr, money(f.leftToCollect));
            cell(tr, f.membersFullyPaid + ' out of ' + f.memberCount);
            rowsBody.appendChild(tr);

            totals.expected += f.totalExpected;
            totals.expense += (f.totalExpense || 0);
            totals.collected += f.collected;
            totals.left += f.leftToCollect;
        });

        if (funds.length > 1) {
            var foot = document.createElement('tfoot');
            var tr2 = document.createElement('tr');
            cell(tr2, 'All funds');
            cell(tr2, money(totals.expected));
            cell(tr2, money(totals.expense));
            cell(tr2, money(totals.collected));
            cell(tr2, money(totals.left));
            cell(tr2, '');
            foot.appendChild(tr2);
            table.appendChild(foot);
        }
    }

    // ---------- Charts ----------
    // The charts are drawn at the width they actually have on screen (1 SVG unit = 1 CSS pixel), so on a phone the
    // axis text stays readable and the bars are not just a shrunken copy of the desktop picture. Same chart, same data.
    var lastData = null;
    var lastWidths = '';

    function widthOf(node, fallback) {
        var w = node && node.parentNode ? node.parentNode.clientWidth : 0;
        return w > 0 ? Math.round(w) : fallback;
    }

    function paintCharts(data) {
        var groups = data.labels.map(function (label, i) {
            return { label: label, a: data.contributions[i], b: data.expenses[i] };
        });

        var mainW = Math.max(110, Math.min(900, widthOf(chart, 640)));
        var mainH = mainW < 420 ? 220 : 260;   // one height for both charts so their baselines line up
        drawBars(chart, groups, mainW, mainH, 0);
        chart.setAttribute('aria-label', 'Contributions and expenses for ' + data.rangeLabel +
            '. Total contribution ' + money(data.totalContribution) + ', total expense ' + money(data.totalExpense) + '.');

        var totalW = Math.max(64, Math.min(170, widthOf(totalChart, 170)));
        drawBars(totalChart, [{ label: '', a: data.totalContribution, b: data.totalExpense }], totalW, mainH, 1);
        totalCaption.textContent = captions[data.period] || 'Summary';
        lastWidths = mainW + 'x' + totalW;
    }

    var resizeTimer = 0;
    window.addEventListener('resize', function () {
        if (!lastData) return;
        window.cancelAnimationFrame(resizeTimer);
        resizeTimer = window.requestAnimationFrame(function () {
            var mainW = Math.max(110, Math.min(900, widthOf(chart, 640)));
            var totalW = Math.max(64, Math.min(170, widthOf(totalChart, 170)));
            if (lastWidths !== mainW + 'x' + totalW) paintCharts(lastData);
        });
    });

    // ---------- Render one response ----------
    function render(data) {
        showError('');

        showing.textContent = '';
        showing.appendChild(document.createTextNode('Showing '));
        var strong = document.createElement('strong');
        strong.textContent = data.rangeLabel;
        showing.appendChild(strong);

        lastData = data;
        paintCharts(data);

        var balance = document.getElementById('sm-balance');
        balance.textContent = money(data.currentBalance);
        balance.className = 'sm-stat-value' + (data.currentBalance < 0 ? ' is-negative' : '');
        document.getElementById('sm-contribution').textContent = money(data.totalContribution);
        document.getElementById('sm-expense').textContent = money(data.totalExpense);
        document.getElementById('sm-left').textContent = money(data.leftToCollect);

        renderTable(data.funds);
    }

    // ---------- Loading ----------
    function query() {
        var q = 'period=' + encodeURIComponent(state.period);
        if (state.period === 'custom') {
            q += '&from=' + encodeURIComponent(state.from) + '&to=' + encodeURIComponent(state.to);
        }
        return q;
    }

    function load() {
        var mine = ++requestId;
        grid.setAttribute('aria-busy', 'true');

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
            if (mine !== requestId) return;   // a newer request replaced this one
            grid.setAttribute('aria-busy', 'false');

            if (!result.ok || !result.body || result.body.success === false) {
                showError((result.body && result.body.error) || 'We couldn\u2019t load the summary. Please try again.');
                return;
            }
            render(result.body);
        }).catch(function () {
            if (mine !== requestId) return;
            grid.setAttribute('aria-busy', 'false');
            showError('We couldn\u2019t load the summary. Check your connection and try again.');
        });
    }

    // ---------- Period buttons ----------
    var chips = document.querySelectorAll('.sm-chip');
    Array.prototype.forEach.call(chips, function (chip) {
        chip.addEventListener('click', function () {
            state.period = chip.getAttribute('data-period');

            Array.prototype.forEach.call(chips, function (other) {
                var on = other === chip;
                other.classList.toggle('is-active', on);
                other.setAttribute('aria-pressed', String(on));
            });

            customBox.hidden = state.period !== 'custom';

            if (state.period === 'custom') {
                if (state.from && state.to) { load(); }
                else { fromInput.focus(); }
                return;
            }
            showError('');
            load();
        });
    });

    function onCustomChange() {
        state.from = fromInput.value;
        state.to = toInput.value;
        if (!state.from || !state.to) return;
        if (state.to < state.from) {
            showError('The end date can\u2019t be before the start date.');
            return;
        }
        load();
    }
    fromInput.addEventListener('change', onCustomChange);
    toInput.addEventListener('change', onCustomChange);

    // ---------- Download menu ----------
    var downloadBtn = document.getElementById('sm-download-btn');
    var downloadMenu = document.getElementById('sm-download-menu');
    var csvLink = document.getElementById('sm-csv');
    var printBtn = document.getElementById('sm-print');

    function setMenu(open) {
        downloadMenu.hidden = !open;
        downloadBtn.setAttribute('aria-expanded', String(open));
    }

    downloadBtn.addEventListener('click', function (event) {
        event.stopPropagation();
        if (downloadMenu.hidden && state.period === 'custom' && (!state.from || !state.to)) {
            showError('Pick a start and end date first.');
            return;
        }
        csvLink.setAttribute('href', exportUrl + (exportUrl.indexOf('?') === -1 ? '?' : '&') + query());
        setMenu(downloadMenu.hidden);
    });
    downloadMenu.addEventListener('click', function (event) { event.stopPropagation(); });
    csvLink.addEventListener('click', function () { setMenu(false); });
    printBtn.addEventListener('click', function () {
        setMenu(false);
        window.print();
    });
    document.addEventListener('click', function () { setMenu(false); });
    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape') setMenu(false);
    });

    load();
})();
