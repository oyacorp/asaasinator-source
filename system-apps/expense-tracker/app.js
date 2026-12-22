function etEsc(ctx, v) {
  var s = String(v == null ? '' : v);
  if (ctx && typeof ctx.escape === 'function') return ctx.escape(s);
  return s.replace(/[&<>"']/g, function (c) {
    return ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c];
  });
}

var ET_DEFAULT_RULES = [
  [/electric|חשמל/i, 'חשמל ומים'],
  [/water|מים/i, 'חשמל ומים'],
  [/mobile|telecom|cellular|סלולר|תקשורת|פלאפון|פרטנר|הוט/i, 'תקשורת'],
  [/supermarket|שופרסל|רמי לוי|יינות ביתן|מזון/i, 'מזון וסופר'],
  [/restaurant|cafe|מסעדה|קפה|פיצה/i, 'מסעדות'],
  [/fuel|דלק|פז|סונול/i, 'דלק ורכב'],
  [/pharmacy|סופר פארם|be/i, 'בריאות']
];

function etCategorize(counterparty, rules) {
  var name = String(counterparty || '');
  var map = rules || ET_DEFAULT_RULES;
  for (var i = 0; i < map.length; i++) {
    var rule = map[i];
    var pattern = rule[0];
    var category = rule[1];
    if (pattern && typeof pattern.test === 'function') { if (pattern.test(name)) return category; }
    else if (name.toLowerCase().indexOf(String(pattern).toLowerCase()) >= 0) return category;
  }
  return 'אחר';
}

function etMonthOf(tx) {
  var d = String((tx && tx.bookingDate) || (tx && tx.valueDate) || '').slice(0, 7);
  return /^\d{4}-\d{2}$/.test(d) ? d : 'לא ידוע';
}

function etMonthlySummary(txs) {
  var by = {};
  (txs || []).forEach(function (tx) {
    var m = etMonthOf(tx);
    var row = by[m] || (by[m] = { month: m, debit: 0, credit: 0, net: 0, count: 0 });
    var amount = Math.abs(Number(tx.amount) || 0);
    if (tx.direction === 'debit') { row.debit += amount; row.net -= amount; }
    else { row.credit += amount; row.net += amount; }
    row.count++;
  });
  return Object.keys(by).sort().reverse().map(function (m) {
    var r = by[m];
    r.debit = Math.round(r.debit * 100) / 100;
    r.credit = Math.round(r.credit * 100) / 100;
    r.net = Math.round(r.net * 100) / 100;
    return r;
  });
}

function etGroupByCounterparty(txs) {
  var by = {};
  (txs || []).forEach(function (tx) {
    var cp = String(tx.counterparty || tx.description || '—');
    var row = by[cp] || (by[cp] = { counterparty: cp, debit: 0, credit: 0, count: 0 });
    var amount = Math.abs(Number(tx.amount) || 0);
    if (tx.direction === 'debit') row.debit += amount; else row.credit += amount;
    row.count++;
  });
  return Object.keys(by).map(function (k) { return by[k]; })
    .sort(function (a, b) { return (b.debit - a.debit) || (b.credit - a.credit); });
}

function mount(ctx) {
  var r = (ctx.container && ctx.container.querySelector) ? (ctx.container.querySelector('#app-root') || ctx.container) : ctx.container;
  function q(sel) { return r.querySelector(sel); }
  function esc(v) { return etEsc(ctx, v); }
  var state = { providers: [], connections: [], connection: null, transactions: [], categories: {} };

  function fmt(amount, currency) {
    return Number(amount || 0).toFixed(2) + ' ' + (currency || 'ILS');
  }
  function categoryFor(cp) {
    if (state.categories[cp]) return state.categories[cp];
    return etCategorize(cp, ET_DEFAULT_RULES);
  }

  function renderProviders() {
    var box = q('#providers');
    if (!box) return;
    if (!state.providers.length) { box.innerHTML = "<p class='hint'>אין ספקים זמינים</p>"; return; }
    box.innerHTML = state.providers.map(function (p) {
      var demo = p.kind === 'sandbox';
      return "<div class='prov panel'><span class='grow'><b>" + esc(p.name) + "</b><br><span class='kind'>" +
        esc(demo ? 'הדגמה · Demo' : p.kind) + "</span></span>" +
        "<button type='button' data-connect='" + esc(p.code) + "'>" + (demo ? 'חיבור הדגמה' : 'חיבור') + "</button></div>";
    }).join('');
    box.querySelectorAll('[data-connect]').forEach(function (b) {
      b.addEventListener('click', function () { connect(b.dataset.connect); });
    });
  }

  function renderConnection() {
    var sec = q('#connSection'); if (!sec) return;
    var c = state.connection;
    sec.hidden = !c;
    q('#demoBadge').hidden = !(c && c.providerCode === 'sandbox');
    if (!c) { q('#summarySection').hidden = true; q('#listSection').hidden = true; return; }
    var consent = c.consentStatus || c.status || '';
    q('#connInfo').innerHTML = "<b>" + esc(c.displayName || c.providerCode) + "</b> · מצב: " + esc(c.status || '') +
      (consent ? " · הרשאת בנק: " + esc(consent) : '') +
      (consent === 'valid' ? "<br><span class='hint'>הרשאה לקרוא תנועות ל־90 יום, ניתנת לביטול בכל עת.</span>" : '');
    renderData();
  }

  function renderData() {
    var txs = state.transactions;
    var has = txs.length > 0;
    q('#summarySection').hidden = !has;
    q('#listSection').hidden = !has;
    if (!has) return;
    var monthly = etMonthlySummary(txs);
    q('#monthly').innerHTML = "<table><tr><th>חודש</th><th>הוצאות</th><th>הכנסות</th><th>נטו</th><th>תנועות</th></tr>" +
      monthly.map(function (m) {
        return "<tr><td>" + esc(m.month) + "</td><td class='amt-debit'>-" + fmt(m.debit, 'ILS') + "</td><td class='amt-credit'>+" +
          fmt(m.credit, 'ILS') + "</td><td>" + fmt(m.net, 'ILS') + "</td><td>" + m.count + "</td></tr>";
      }).join('') + "</table>";
    q('#byCounterparty').innerHTML = "<table><tr><th>גורם</th><th>קטגוריה</th><th>הוצאות</th><th>הכנסות</th></tr>" +
      etGroupByCounterparty(txs).map(function (g) {
        return "<tr><td>" + esc(g.counterparty) + "</td><td><button type='button' class='cat' data-cp='" + esc(g.counterparty) + "'>" +
          esc(categoryFor(g.counterparty)) + "</button></td><td class='amt-debit'>-" + fmt(g.debit, 'ILS') + "</td><td class='amt-credit'>+" + fmt(g.credit, 'ILS') + "</td></tr>";
      }).join('') + "</table>";
    q('#byCounterparty').querySelectorAll('[data-cp]').forEach(function (b) {
      b.addEventListener('click', function () {
        var cp = b.dataset.cp;
        var next = null;
        try { next = window.prompt('קטגוריה עבור ' + cp, categoryFor(cp)); } catch (e) { }
        if (next) {
          state.categories[cp] = next;
          saveCategories();
          renderData();
        }
      });
    });
    q('#txList').innerHTML = txs.map(function (tx) {
      var sign = tx.direction === 'debit' ? '-' : '+';
      var cls = tx.direction === 'debit' ? 'amt-debit' : 'amt-credit';
      return "<div class='tx panel'><span class='grow'><span class='desc'>" + esc(tx.description || '') + "</span><br><span class='sub'>" +
        esc(tx.bookingDate || tx.valueDate || '') + " · " + esc(tx.counterparty || '') + " · " + esc(categoryFor(tx.counterparty || tx.description || '')) +
        "</span></span><span class='" + cls + "'>" + sign + fmt(tx.amount, tx.currency) + "</span></div>";
    }).join('');
  }

  function saveTransactions() {
    try { ctx.storage.set('transactions.v1', JSON.stringify(state.transactions)); } catch (e) { }
  }
  function saveCategories() {
    try { ctx.storage.set('categories.v1', JSON.stringify(state.categories)); } catch (e) { }
  }

  function loadProviders() {
    var box = q('#providers');
    var settled = false;
    var timer = setTimeout(function () {
      if (settled) return;
      settled = true;
      if (box) box.innerHTML = "<p class='hint'>לא התקבלה תשובה מהמארח (timeout)</p>";
    }, 4000);
    return ctx.post('fintechProviders', {}).then(function (res) {
      settled = true; clearTimeout(timer);
      state.providers = (res && res.providers) || [];
      // Demo first: a new user should reach the offline sandbox in one click.
      state.providers.sort(function (a, b) { return (a.kind === 'sandbox' ? 0 : 1) - (b.kind === 'sandbox' ? 0 : 1); });
      renderProviders();
    }).catch(function (e) {
      settled = true; clearTimeout(timer);
      if (box) box.innerHTML = "<p class='hint'>שגיאה: " + esc((e && e.message) || e) + "</p>";
    });
  }

  function refreshConnections() {
    return ctx.post('fintechConnections', {}).then(function (res) {
      state.connections = (res && res.connections) || [];
      state.connection = state.connections[0] || null;
      renderConnection();
      return state.connection;
    });
  }

  function loadTransactions() {
    if (!state.connection) return Promise.resolve();
    return ctx.post('fintechTransactions', { connectionId: state.connection.connectionId, limit: 200 }).then(function (res) {
      state.transactions = (res && res.transactions) || [];
      saveTransactions();
      renderData();
    });
  }

  function connect(providerCode) {
    var meta = null;
    state.providers.forEach(function (p) { if (p.code === providerCode) meta = p; });
    var msg = q('#syncMsg');
    ctx.post('fintechConnect', { providerCode: providerCode, displayName: meta ? meta.name : providerCode }).then(function (res) {
      if (!res || res.success === false) {
        if (msg) msg.textContent = 'החיבור נכשל: ' + ((res && res.error) || 'שגיאה לא ידועה');
        return;
      }
      if (res.authorizeUrl) {
        q('#cbRow').hidden = false;
        if (msg) msg.textContent = 'הדפדפן נפתח — השלימו את האישור, או הדביקו כאן את הקוד.';
        try { window.open(res.authorizeUrl, '_blank'); } catch (e) { }
      }
      return refreshConnections().then(function (c) {
        if (c && !res.authorizeUrl) return loadTransactions();
      });
    }).catch(function (e) { if (msg) msg.textContent = 'החיבור נכשל: ' + e; });
  }

  q('#syncBtn').addEventListener('click', function () {
    if (!state.connection) return;
    var msg = q('#syncMsg');
    msg.textContent = 'מסנכרן…';
    ctx.post('fintechSync', { connectionId: state.connection.connectionId }).then(function (res) {
      if (!res || res.success === false) { msg.textContent = 'סנכרון נכשל: ' + ((res && res.error) || ''); return; }
      msg.textContent = 'סונכרן: ' + (res.accounts || 0) + ' חשבונות, ' + (res.transactions || 0) + ' תנועות חדשות.';
      return loadTransactions();
    }).catch(function (e) { msg.textContent = 'סנכרון נכשל: ' + e; });
  });

  q('#disconnectBtn').addEventListener('click', function () {
    if (!state.connection) return;
    var id = state.connection.connectionId;
    ctx.post('fintechRevoke', { connectionId: id }).then(function () {
      state.connection = null;
      state.transactions = [];
      saveTransactions();
      renderConnection();
      refreshConnections();
    });
  });

  q('#cbBtn').addEventListener('click', function () {
    var code = q('#cbCode').value.trim();
    var stateV = q('#cbState').value.trim();
    var msg = q('#syncMsg');
    ctx.post('oauthCallback', { code: code, state: stateV }).then(function (res) {
      if (res && res.success) {
        if (msg) msg.textContent = 'מחובר. מסנכרן…';
        return refreshConnections().then(function () { return loadTransactions(); });
      }
      if (msg) msg.textContent = 'האישור נכשל: ' + ((res && res.error) || '');
    });
  });

  // Cached data first (instant paint), then live refresh.
  try {
    var cachedCats = ctx.storage.get('categories.v1');
    var applyCats = function (v) { try { state.categories = v ? JSON.parse(v) : {}; } catch (e) { state.categories = {}; } };
    if (cachedCats && typeof cachedCats.then === 'function') cachedCats.then(applyCats); else applyCats(cachedCats);
    var cachedTx = ctx.storage.get('transactions.v1');
    var applyTx = function (v) {
      try { state.transactions = v ? JSON.parse(v) : []; } catch (e) { state.transactions = []; }
      if (state.transactions.length) { q('#connSection').hidden = false; renderData(); }
    };
    if (cachedTx && typeof cachedTx.then === 'function') cachedTx.then(applyTx); else applyTx(cachedTx);
  } catch (e) { }

  loadProviders();
  refreshConnections().then(function (c) { if (c) return loadTransactions(); });
}
