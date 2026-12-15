# shared/

Code and data both hosts (C# desktop, Kotlin Android) use. Canonical source: do not copy files out of here by hand.

- `BRIDGE_API.md` the one JS-to-host contract.
- Branding values now live in `android/shared/branding.json` (copied into desktop builds as an asset); this folder keeps the shared bridge contract, prompt and provider catalog.
- `catalog/providers.json` LLM provider families.
- `prompts/system-prompt.txt` system prompt for manifest generation.
- `bridge/asa-android-shim.js` makes `window.external` work on Android.
- `shell/index.html` (future) the shell. Until it exists, the shell is `wwwroot/index.html`.

Android copies these at build time. See android/DESIGN.md, "Shared code rule".
