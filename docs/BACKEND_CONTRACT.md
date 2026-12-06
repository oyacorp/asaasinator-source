# Backend contract (hand-off)

This project does **not** modify `D:\Projects\_AI\Shinena\VerbaMaster-backend`. The following endpoints are what `Services/BackendClient.cs` expects. They should follow that repository's existing conventions: handlers in `modules/api/app/`, route rows in `modules/api/module.php`, portable SQL with `sql_*_p()` prepared calls, JWT via `api_require_user()` for protected routes, and updates to `BACKEND_API_SPEC.md`.

Every response is JSON. Errors use the existing `api_error($message, $code)` shape: `{ "success": false, "message": "…" }`.

## Public / catalog

### `GET /api/apps/catalog`
Returns the storefront. The desktop client merges this with its local model catalog.

```json
{
  "sources":   [ { "id": "coin-gecko", "kind": "source", "tier": "free", "label": "CoinGecko", "description": "…", "url": "https://api.coingecko.com/api/v3/coins/markets", "selectorOrRegex": "", "tags": ["crypto"] } ],
  "templates": [ { "id": "table-tpl", "kind": "template", "tier": "free", "label": "Data table", "manifest": { ...AppManifest... } } ],
  "apps":      [ { "id": "weather-pro", "kind": "app", "tier": "paid", "label": "Weather Pro", "priceCents": 499, "currency": "USD", "manifest": { ...AppManifest... } } ],
  "models":    []
}
```

`kind`: `source` | `template` | `app`. `tier`: `free` | `paid`. `manifest` is the AppManifest schema (see FULL_DOCS.md). An empty array is valid for every list.

### `GET /api/llm/providers` (optional)
May override the desktop catalog. Same model shape as `LlmModelInfo` in FULL_DOCS.md. The client falls back to `config/llm-catalog.json`.

## Auth (existing)
`POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/google` already exist. `/api/auth/login` must keep returning `{ "token": "…" }`; the client stores it in the OS credential vault as `aSaaSinator:backend.jwt` and sends `Authorization: Bearer <token>`.

## Apps

### `POST /api/apps/publish` (Bearer + publisher key placeholder)
Request: `{ "name": "my-cool-app", "manifestJson": "{…}", "publisherKey": "…" }`
Response: `{ "success": true, "message": "…", "uri": "asaasinator://my-cool-app.faketld" }`

The desktop client rejects empty/invalid keys locally; with `ASA_PUBLISHER_SECRET` set it validates signed `asa_…` keys. The server should keep that gate and validate name uniqueness. This section describes the *backend* placeholder endpoint.

### `GET /api/apps/mine` (Bearer)
Returns `{ "apps": [ { name, displayName, tier, published, version, updatedAt } ] }`.

### `GET /api/apps/{name}`
Returns a single catalog item with `manifest`.

## Payments (all placeholders — no real charges)

### `POST /api/payments/checkout` (Bearer)
Request: `{ "appId": "weather-pro", "provider": "stripe" | "paypal" }`
Response shape must match `CheckoutResult`:

```json
{ "ok": false, "provider": "stripe", "checkoutUrl": "", "orderId": "stripe_placeholder_weather-pro", "message": "Stripe is not configured…" }
```

Returning `ok:false` with a descriptive message is the expected behavior in this build.

### `POST /api/payments/webhook/stripe`
### `POST /api/payments/webhook/paypal`
Placeholder endpoints that acknowledge receipt and return `{ "success": true, "received": true }`. No signature verification or entitlement changes yet.

### `GET /api/entitlements` (Bearer)
Returns `{ "entitlements": [ { "appId": "weather-pro", "active": false, "expiresAt": "", "source": "free" } ] }`. Returning an empty array is fine.

## Suggested schema additions (for the backend owner)

Follow `inc/schema.php`: add DDL to **both** SQLite and MySQL branches, and a guarded migration for existing databases.

- `asa_apps` — `name` PK, `app_id`, `display_name`, `manifest_json`, `tier`, `price_cents`, `currency`, `publisher_key_hash`, `published`, `created_at`, `updated_at`
- `asa_templates` — `id` PK, `label`, `description`, `manifest_json`, `tier`, `tags`
- `asa_data_sources` — `id` PK, `label`, `url`, `selector_or_regex`, `tier`, `tags`
- `asa_orders` — `id` PK, `user_id`, `app_id`, `provider`, `status`, `created_at`
- `asa_entitlements` — `user_id`, `app_id`, `active`, `expires_at`, `source`, PRIMARY KEY (`user_id`, `app_id`)
- `asa_publisher_keys` — `key_hash` PK, `owner_user_id`, `active`, `created_at`

Seed a handful of data sources, templates and apps so the storefront is not empty on first run.

## Conformance checklist

- [ ] Every variable-bearing query uses `_p()` prepared helpers
- [ ] Both DB driver branches updated
- [ ] New routes documented in `BACKEND_API_SPEC.md`
- [ ] CORS allows the Photino WebView origin (or `*`)
- [ ] Payment endpoints never contact Stripe/PayPal in this build
- [ ] Storefront returns `200` with empty arrays when there is no data
