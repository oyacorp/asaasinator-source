// SPDX-License-Identifier: AGPL-3.0-or-later
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const api = vm.runInNewContext(
  fs.readFileSync(__dirname + '/app.js', 'utf8') + '\n({etCategorize, etMonthlySummary, etGroupByCounterparty, mount})',
  { console, Promise, JSON, Math, Date, RegExp, Array, Object, String, Number, setTimeout, clearTimeout, window: { prompt: () => null } });

test('native package matches sources', () => {
  const pk = JSON.parse(fs.readFileSync(__dirname + '/expense-tracker.asaapp'));
  assert.equal(pk.system, true);
  assert.equal(pk.privilege, 0);
  assert.equal(pk.name, pk.manifest.appId);
  assert.equal(pk.manifest.dataSource.type, 'NONE');
  assert.equal(pk.manifest.ui.html, fs.readFileSync(__dirname + '/app.html', 'utf8'));
  assert.equal(pk.manifest.ui.js, fs.readFileSync(__dirname + '/app.js', 'utf8'));
  const shared = fs.readFileSync(__dirname + '/../shared/design.css', 'utf8');
  assert.equal(pk.manifest.ui.css, shared + '\n' + fs.readFileSync(__dirname + '/app.css', 'utf8'));
});

test('categorization defaults for common counterparties', () => {
  assert.equal(api.etCategorize('Electricity Co.'), 'חשמל ומים');
  assert.equal(api.etCategorize('Mobile provider'), 'תקשורת');
  assert.equal(api.etCategorize('Some Unknown Shop'), 'אחר');
  assert.equal(api.etCategorize('Electricity Co.', [['Electricity', 'Bills']]), 'Bills');
});

const sandboxTxs = [
  { externalId: 'sandbox:sbx-tx-1-1', bookingDate: '2026-12-01', amount: 148.5, currency: 'ILS', direction: 'credit', description: 'Sandbox electricity bill', counterparty: 'Electricity Co.' },
  { externalId: 'sandbox:sbx-tx-1-2', bookingDate: '2026-12-01', amount: 89.9, currency: 'ILS', direction: 'debit', description: 'Sandbox mobile refund', counterparty: 'Mobile provider' }
];

test('monthly summary aggregates debit/credit/net', () => {
  const rows = api.etMonthlySummary(sandboxTxs);
  assert.equal(rows.length, 1);
  assert.equal(rows[0].month, '2026-12');
  assert.equal(rows[0].debit, 89.9);
  assert.equal(rows[0].credit, 148.5);
  assert.equal(rows[0].net, 58.6);
  assert.equal(rows[0].count, 2);
});

test('counterparty grouping sums and sorts by debit', () => {
  const groups = api.etGroupByCounterparty(sandboxTxs);
  assert.equal(groups.length, 2);
  assert.equal(groups[0].counterparty, 'Mobile provider');
  assert.equal(groups[0].debit, 89.9);
  assert.equal(groups[1].counterparty, 'Electricity Co.');
  assert.equal(groups[1].credit, 148.5);
});

function fakeElement() {
  return {
    innerHTML: '', textContent: '', hidden: false, value: '', dataset: {},
    handlers: {},
    addEventListener(name, fn) { this.handlers[name] = fn; },
    querySelector() { return fakeElement(); },
    querySelectorAll() { return []; }
  };
}

test('mount renders providers, connection and transactions through the bridge', async () => {
  const els = {};
  const root = {
    querySelector(sel) { return els[sel] || (els[sel] = fakeElement()); },
    querySelectorAll() { return []; }
  };
  const calls = [];
  const ctx = {
    container: { querySelector: (sel) => (sel === '#app-root' ? root : null) },
    escape: (v) => String(v),
    storage: {
      get: (k) => Promise.resolve(k === 'transactions.v1' ? JSON.stringify(sandboxTxs) : '{}'),
      set: () => Promise.resolve(true)
    },
    post: (type, payload) => {
      calls.push(type);
      if (type === 'fintechProviders') return Promise.resolve({ providers: [{ code: 'sandbox', name: 'Offline sandbox (example)', kind: 'sandbox', specVersion: 'general-1.6' }] });
      if (type === 'fintechConnections') return Promise.resolve({ connections: [{ connectionId: 'conn-1', providerCode: 'sandbox', displayName: 'Offline sandbox (example)', status: 'active', mode: 'sandbox', consentStatus: 'valid' }] });
      if (type === 'fintechTransactions') return Promise.resolve({ transactions: sandboxTxs });
      return Promise.resolve({ success: true });
    }
  };
  api.mount(ctx);
  await new Promise((r) => setTimeout(r, 30));
  assert.ok(calls.includes('fintechProviders'));
  assert.ok(calls.includes('fintechTransactions'));
  assert.match(els['#providers'].innerHTML, /Offline sandbox/);
  assert.match(els['#monthly'].innerHTML, /148\.50/);
  assert.match(els['#txList'].innerHTML, /Electricity Co\./);
});
