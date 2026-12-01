# Support

## Watch the walkthrough

Open `docs/tutorial/tutorial.html` in a browser and press **Play narration**. It walks through creating a first app, saving/exporting it, and the browser login path. The exact voiceover script is in `docs/VIDEO_SCRIPT.md`.

For a short, concrete build, watch `docs/tutorial/hello-world/hello-world.mp4` — a 51-second narrated MP4 that creates a Hello World app, clicks its button, and saves it as `asaasinator://hello-world.faketld`.

## Before you ask

1. Read [HOW_TO_RUN.md](HOW_TO_RUN.md) — especially the install scripts and troubleshooting sections.
2. Run `powershell -File qa.ps1` and attach `docs/qa-report.html`.
3. Try the **🧪 Test / random builder** model: if that works, the issue is provider/API-key related, not the app runtime.

## In-app actions

The Workbench sidebar has:

- **Report issue** — opens the GitHub issue form in the browser tab.
- **Check for updates** — queries GitHub Releases and shows the result in the status bar.
- **Copy diagnostics** — copies a redacted snapshot (theme, mount mode, model count, saved app count, platform) to the clipboard.

Do **not** paste API keys, session header values or private page content into an issue. These public issue URLs are hidden inside the app when `SHOW_REPO_LINK=false`; this document is for maintainers and support staff.

## GitHub

- Issues: https://github.com/sniffis-commits/aSaasinator/issues
- New bug report: https://github.com/sniffis-commits/aSaasinator/issues/new?template=bug_report.yml
- Feature request: https://github.com/sniffis-commits/aSaasinator/issues/new?template=feature_request.yml
- Repository is private; add the maintainer as a collaborator if you need access.

## What to include in a report

- Version (from **Check for updates**)
- OS and WebView version
- Model id and provider (never the key)
- Steps to reproduce
- QA report and, if relevant, the exported `.asaapp` package
