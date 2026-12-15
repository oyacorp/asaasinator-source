# Ollama local generation

aSaaSinator can generate manifests with a **local Ollama daemon**. This is an optional, explicitly selected provider — the app never installs Ollama, never pulls a model, and never switches providers on your behalf.

## Prerequisites (your responsibility)

1. Install Ollama from ollama.com and start its daemon.
2. Pull a model yourself, for example `ollama pull llama3.2`.
3. Models are stored on **your disk**. Common models are roughly **1–10 GB each**; check free space before pulling.
4. Generation is local, but **generated apps are not automatically offline**: their declared data sources can still require network access.

The app calls only:

- `GET http://localhost:11434/api/tags` — lists already-installed models
- `POST http://localhost:11434/api/generate` — generates one manifest

It never calls `/api/pull`. Set `OLLAMA_HOST` if your daemon listens elsewhere.

## Using it

1. In the Workbench model panel, press **Detect Ollama models**.
2. If a daemon is running, installed model names appear as small buttons. Choose one — this sets the model id to `ollama-local` and remembers the exact model name for the next generation. No API key is required.
3. Write a prompt and press **Generate**.
4. Save the result as an app URI and reopen it by name from the top navbar — the same flow as any other provider.

If Ollama is not installed, the panel explains that nothing was found and points to the prerequisites. Generation with `ollama-local` will fail with a clear message; there is **no silent fallback** to a paid provider.

## Offline demo fixture

`ollama-fixture` is a no-network, no-daemon fixture that produces the deterministic Hello World manifest. It exists so the generate → save → reopen flow can be demonstrated and tested without Ollama or a paid key. It is labelled as a test entry, not a real local model.

## What is not claimed

- No download, install or model management is performed by this app.
- Local generation does not make generated apps offline.
- No credential or token is transferred to Ollama.
- No other provider is contacted when Ollama is selected.
