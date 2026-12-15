# Example apps

Ready-to-import `.asaapp` packages. Each one is a complete micro-app: HTML, CSS, JS and a data source. Import one, open it, then read or edit it to see how an app is put together.

## How to import one

1. Download the `.asaapp` file (open it on GitHub, then **Raw** or the download button).
2. In aSaaSinator press `Ctrl Shift D` to switch to Developer mode. Import only exists there; the Hit List home screen has no import button.
3. In the left sidebar, in the **Save as app URI** panel, press **Import .asaapp** and pick the file.
4. Read the install preview (data hosts and permissions are shown as plain text), then confirm.
5. The app opens right away and is saved to your Hit List. Switch back with `Ctrl Shift D`, or with the floating **Hit List** button.

Imported apps always run in the sandbox: an isolated frame that can reach data only through the host. Inside it, `localStorage` is unavailable; apps save state with `ctx.storage`, and the active theme's CSS variables (`--text`, `--panel`, ...) are available to use or override. See [docs/FULL_DOCS.md](../docs/FULL_DOCS.md), section 4.

## Apps in this folder

| App | File | Data source | What it shows |
| --- | --- | --- | --- |
| ISS Tracker | `iss-tracker.asaapp` | `JSON_API` (api.wheretheiss.at) | Live position, altitude and speed of the space station on a world grid |
| xkcd Today | `xkcd-today.asaapp` | `HTML_REGEX` (xkcd.com) | The latest comic and its hover text, pulled out of the page with a regex |
| Rabbit Hole | `random-wiki.asaapp` | `JSON_API` (en.wikipedia.org) | A random Wikipedia article with image and summary. Refresh for the next one |
| Focus Timer | `focus-timer.asaapp` | `NONE` | A 25/5/15 minute timer. No network at all |
| Control Center | `control-center.asaapp` | `NONE` | Multi-card dashboard: live clock, focus session, saved toggles, field note and activity log |
| Mission Board | `mission-board.asaapp` | `NONE` | Multi-card kanban board with add/move/delete and progress, persisted with `ctx.storage` |
| Signal Deck | `signal-deck.asaapp` | `NONE` | Multi-card telemetry deck with SVG sparklines, gauges and a channel matrix |

The folder also holds earlier demo packages: CryptoPulse (three variants), QuakeWatch, WeatherLens, Country Explorer, HN Reader, Game Releases, LTT Feed, Tech News, Stock Watch, the metal and FX calculators (Metal Ratio, BTC in Silver, Gold and Silver Pruta, VAT FX). They import the same way. They are demos of what a user can build for themselves, not what the product ships with.

Live apps fetch when they open and again when you press **Refresh data**.

## Starting your own

Look in [`starter/`](starter/): a minimal hello-world app and a template to copy and edit.

## Package format

A package is plain JSON:

```json
{ "format": "asaasinator-app", "version": 1, "exportedAt": "...", "name": "my-app", "tier": "free", "manifest": { } }
```

`name` is lowercase letters, digits and hyphens, 2 to 48 characters. The `manifest` fields are described in [docs/FULL_DOCS.md](../docs/FULL_DOCS.md), section 11.
