# Privacy, terms and attribution (shipping draft)

This is a shipping-readiness draft, not legal advice. Replace placeholders with your product's real details before publishing.

## What the app stores locally

| Data | Location | Purpose |
| --- | --- | --- |
| Saved app manifests, settings, fetch history | `%LOCALAPPDATA%\asaasinator\asa-store.sqlite` | Local app registry and preferences |
| Usage aggregates | `%LOCALAPPDATA%\asaasinator\asa-analytics.duckdb` | Performance analytics shown in the Usage panel |
| API keys, backend JWT, session header values | OS credential vault (Windows Credential Manager / Keychain / libsecret) | Never written to plain files or committed |
| Browser login profile | `%LOCALAPPDATA%\asaasinator\browser-profile` | Keeps you signed in; cleared from **Advanced → Clear saved logins** |
| UI preferences (active tab, last address-bar text) | SQLite | Convenience between launches |

No browsing history, cookies or page content is uploaded anywhere by this app. LLM prompts and API keys go only to the provider you select.

## Network calls

- Model generation: directly to the selected provider's API (OpenAI, Anthropic, Google, Groq, Mistral, Cerebras, OpenRouter, GitHub Models, Cloudflare, Hugging Face, xAI, NVIDIA, or your local OpenCode instance).
- Data fetches: directly from C# `HttpClient` to the URL in the app manifest.
- Backend catalog/publishing/payments: only if you configured a backend URL; otherwise the app works with local seeds.
- Update check: GitHub Releases API for `sniffis-commits/aSaasinator` (opt-out by going offline).

## Scraping consent

The browser tab and session bridge are intended for sites you own or are explicitly authorized to access. Do not use them to bypass authentication, rate limits, robots policies or terms of service of third-party sites.

## Data-source attribution

Seeded examples use public endpoints: CoinGecko, Hacker News (Firebase API), Open-Meteo, REST Countries and httpbin. Each provider's terms and attribution requirements apply to apps you publish. The storefront should show attribution once the backend catalog is live.

## Provider terms

Free tiers still require an account and are governed by each provider's terms and rate limits. Model catalog notes are informational, not guarantees of availability. You are responsible for complying with each provider's usage policies when generating and distributing apps.

## Children / sensitive data

This is a developer tool. Do not use it to collect personal data from children or regulated data (health, financial, biometric) without appropriate safeguards and consent.

## Shipping TODO

- [ ] Replace this draft with the product's real privacy policy URL.
- [ ] Add terms of service and an acceptable-use policy.
- [ ] Add a DMCA / takedown contact for published apps.
- [ ] Confirm each seeded data source's licence/attribution text.
- [ ] Confirm LLM provider terms allow generated app distribution.
- [ ] Add consent copy for the session bridge and scraping.
