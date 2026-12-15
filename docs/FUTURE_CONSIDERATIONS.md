# Future considerations

This document records open decisions, known limitations and ideas that are deliberately **not** in the current build.

## 1. Browser mode decision (explicit reminder)

You asked to be reminded to decide between the two browser implementations:

- **Full docked WebView** (current default) — real JavaScript, cookies, logins; uses a private persistent profile under `%LOCALAPPDATA%\asaasinator\browser-profile`, cleared on demand from Advanced options.
- **C# proxy reader** — implemented as the **Reader mode** button. It fetches and rewrites HTML through `HttpClient` and renders it in a constrained iframe. Reliable and lean, but no JavaScript or logins, so it cannot support authenticated data sources.

Because logins are a hard requirement for your data sources, the full WebView should remain the default. Both code paths are available; pick one after trying them and then remove or demote the other.

The browser profile is now persistent so logins survive launches; this intentionally supersedes the earlier "wipe everything on exit" rule. Advanced options remain hidden from normal users. If strict non-persistence is ever required again, make the profile directory per-run and remove `browserClearSession`.

## 2. What DuckDB is, and why both engines exist

**DuckDB** is an embedded, in-process **columnar analytical SQL database**. It is often described as "SQLite for analytics": a single file, no server process, full SQL, very fast `GROUP BY` / window functions over large scans. **SQLite** is row-oriented and optimized for transactional writes — ideal for saving one app or one setting at a time.

In this app:

- SQLite stores apps, preferences and raw fetch events (transactional).
- DuckDB aggregates those events into `TopSources`, `TopHosts` and `ModelUsage` (analytical).

DuckDB is best-effort: if the native library fails to load, analytics is disabled and the shell keeps working. Alternatives if deployment weight becomes a problem: store events in SQLite and run periodic rollups, or use a pure-managed columnar store.

## 3. CSS selector coverage

The translator is a **practical subset**, not a CSS engine. Notable gaps: `:is()`, `:where()`, `:has()`, `:nth-of-type()`, `::before`/`::after`, attribute flags (`i`, `s`), and case-insensitive matching. Because HtmlAgilityPack only ships XPath, and the popular `HtmlAgilityPack.CssSelectors` package targets .NET Framework 4.5 only, there is no clean maintained .NET 8 CSS engine today. Options: maintain the translator, vendor/port a CSS library, or use AngleSharp (a full HTML/CSS parser) for scraping while keeping HtmlAgilityPack for simple cases.

## 4. JS isolation

Shadow DOM isolates CSS and DOM queries but **not** JavaScript. Generated code shares the window realm with the shell. The `new Function` wrapper and HTML sanitization prevent accidents, not malice. The sandboxed iframe mode is the actual security boundary (opaque origin, no `allow-same-origin`). For the strongest isolation, run each app in its own process or WebView with a narrow RPC channel.

## 5. Streaming trade-offs

Streaming improves perceived latency and exposes generation progress, but the final artifact is still one JSON object, so the app cannot render until parsing completes. True progressive UI would require the model to emit multiple valid objects or a streaming JSON parser that tolerates partial documents. Current implementation replays SSE deltas from a buffered string; a true incremental reader would reduce memory for very long responses.

## 6. Retries and rate limits

Retries use exponential backoff with jitter and honor `Retry-After`, but they are stateless across requests. Free tiers can still exhaust quotas. A future token-budget scheduler could distribute requests across the 10 free models, track remaining quota per key, and fall back automatically.

## 7. Persisted settings and secrets

Non-secret settings live in SQLite. Secrets go to the OS credential vault. Consider: encrypted export/import of settings, per-model key profiles, and a "forget this key" action that scrubs all stored credentials.

## 8. External plugin assembly loading

Plugins are loaded in collectible `AssemblyLoadContext`s with an allow-list, but they still execute in-process with full trust. For untrusted providers, use a separate process with a named-pipe/stdio protocol, or require signed assemblies and verify signatures before loading.

## 9. Tests

The checked-in xUnit suite covers translators, parsing, storage, session scoping, retry behavior and all three fetch modes. Gaps worth adding: mocked `HttpMessageHandler` tests for each provider's request shape and streaming SSE parsing, iframe bridge integration tests (Playwright/WebView2), and end-to-end IPC tests against a running host.

## 10. Backend ownership

All backend work is intentionally out of scope for this repository. The contract in [BACKEND_CONTRACT.md](BACKEND_CONTRACT.md) is the hand-off. Keep this project's client tolerant of missing endpoints — it already degrades to an empty storefront and local catalog.

## 11. Legal / ethical

Scraping authenticated pages and reusing session headers must only be done against sites you own or are explicitly authorized to access. Generated apps are untrusted code; do not run store apps in Shadow DOM mode. Free-tier LLM usage is subject to each provider's terms, which change frequently — the catalog notes are informational, not guarantees.
