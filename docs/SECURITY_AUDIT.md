# Security & secret-hygiene audit (shipping P0)

## Committed-content checks

- [x] No API keys or tokens in source or docs — keys are read from environment variables or the OS credential vault.
- [x] No local databases, DuckDB files or WebView profiles committed (`.gitignore` excludes `*.sqlite`, `*.duckdb`, `bin/`, `obj/`).
- [x] No build artifacts or native binaries committed.
- [x] `qa.ps1` scans tracked text files for common secret patterns on every QA run.
- [ ] Enable GitHub secret scanning and push protection on the private repo (repo settings — manual).
- [ ] Rotate any secret that has ever been pasted into a prompt or issue (manual).

## Runtime boundaries

| Boundary | Control |
| --- | --- |
| Generated local apps | `new Function('ctx', …)`, sanitized HTML, Shadow DOM CSS isolation |
| Imported / store apps | Forced `iframe sandbox="allow-scripts"` with opaque origin and `postMessage` RPC |
| Network fetches | http(s) only, 8 MB body cap, timeouts, no browser-side fetch |
| Secrets | OS credential vault; never logged |
| Plugins | `plugins/allowed.json` allow-list; collectible `AssemblyLoadContext` |
| Publisher keys | HMAC signed with `ASA_PUBLISHER_SECRET`; name reservation still needs backend |
| Payments | Config-driven Stripe/PayPal adapters; webhook verification intentionally not trusted yet |

## Open security work before public release

1. Verify Stripe/PayPal webhook signatures before granting entitlements.
2. Server-side name reservation and publisher identity checks (backend owner).
3. Sandbox escape testing of generated JS in both mount modes.
4. Review the CSS→XPath translator for XPath injection from untrusted selectors (it escapes literals, but fuzz-test it).
5. Add CSP headers/meta to the sandboxed standalone app document.
6. Rate-limit generation and publishing server-side.

Run `powershell -File qa.ps1` to re-check the automated portion.
