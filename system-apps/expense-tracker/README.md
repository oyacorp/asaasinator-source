# Expense Tracker — מעקב הוצאות

Minimal expense-tracking package built on the host Open Banking layer
(generic OAuth service + XS2A adapters). One Hebrew RTL screen: connect a
bank (or the offline demo), sync, see transactions, monthly expense summary,
and grouping by counterparty. Categorization is client-side only (a small
rule map in `ctx.storage`, editable per counterparty by clicking its category).

## Known limits

- **Sandbox/demo only.** A real connection to a bank in Israel requires an
  FISP license and QWAC/QSEAL certificates — out of scope. The host defaults
  to `mode: sandbox`; live endpoints/credentials come from `FINTECH_*`
  environment configuration only.
- **Bank data stays on the device** (CredentialStore + local SQLite). Nothing
  is sent to a server. Tokens and secrets never cross the bridge to this app;
  it only receives normalized transactions and connection status.
- The host OAuth service is generic: future packages can use it for any
  OAuth2-based login. Banks are only its first consumer.
- The real store backend (`asaasinator-backend`) is not online yet; this
  package ships as a base package (roster) and a SeedCatalog entry, and store
  wiring will happen when the backend goes live.
- Direction semantics follow the reference normalizer: amounts are absolute,
  `direction` is `debit`/`credit` (from sign / `creditDebitIndicator`).

## Data flow

`fintechProviders` → `fintechConnect` (generic OAuth2+PKCE in the host;
sandbox completes immediately) → XS2A consent in host → `fintechSync` →
`fintechTransactions` → local rendering. Normalized transactions are cached
in `ctx.storage` under one aggregated key (`transactions.v1`); categories
under `categories.v1`.
