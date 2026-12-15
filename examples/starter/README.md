# Starter kit

Two small packages to start from.

| File | Use it for |
| --- | --- |
| `hello-world.asaapp` | The hello world of the platform. No data source, one button. Import it first to see that everything works. |
| `template.asaapp` | A copy-and-edit template with a `JSON_API` source, a filter box, escaping, and error handling already wired. |

Import either one the same way as the other examples (see [../README.md](../README.md)).

## Make your own app

1. Copy `template.asaapp` to `my-thing.asaapp`.
2. Open it in a text editor. Everything lives under `manifest`.
3. Change these, in this order:
   - top level `name`: lowercase letters, digits, hyphens (2 to 48 characters). This becomes `asaasinator://name.faketld`.
   - `manifest.appId` and `manifest.appName`.
   - `manifest.dataSource.url`: any public JSON endpoint. Use the endpoint's real URL, not a page that renders it with JavaScript.
   - the code that reads the response, inside `renderData` in `manifest.ui.js`.
4. Import it and press **Refresh data** to test. Errors show in the status line and in `onError`.

## The manifest, field by field

| Field | Meaning |
| --- | --- |
| `appId` | Unique slug for the app. |
| `appName` | Display name. |
| `theme` | `browser`, `light`, `midnight`, `aurora`, `nord` or `cyberpunk`. |
| `dataSource.type` | `JSON_API`, `HTML_REGEX` or `NONE`. `HTML_DOM` also exists but works on desktop only. |
| `dataSource.url` | Fetched natively by the host, so there is no CORS problem. Empty for `NONE`. |
| `dataSource.selectorOrRegex` | Empty for `JSON_API`. For `HTML_REGEX`, a regular expression with named groups. Matching ignores case and lets `.` cross line breaks. |
| `ui.html` | Markup. Keep one root: `<div id='app-root'>`. Scripts and `on*` attributes are stripped. |
| `ui.css` | Style under `#app-root`. Do not style `html` or `body`. |
| `ui.js` | Plain JS. May define `mount(ctx)`, `renderData(data, ctx)`, `onError(error, ctx)`. |

## What `renderData` receives

| Source type | `data` |
| --- | --- |
| `JSON_API` | The parsed JSON. |
| `HTML_REGEX` | `{ count, matches: [ { index, value, groups: { name: text } } ] }` |
| `NONE` | Nothing is fetched. Use `mount(ctx)`. |

A `HTML_REGEX` source, for reference:

```json
"dataSource": {
  "type": "HTML_REGEX",
  "url": "https://example.com/",
  "selectorOrRegex": "<h1>(?<heading>.*?)</h1>"
}
```

## Rules that save you time

- Never call `fetch`, `XMLHttpRequest` or `WebSocket` from app code. Use the data source.
- Pass every piece of text from data through `ctx.escape()` before it goes into HTML.
- Attach events with `addEventListener` inside `mount` or `renderData`. Inline `onclick` is removed.
- Imported apps run in an isolated frame. Theme variables such as `var(--text)` may be missing there, so always give a fallback: `var(--text, #202124)`. The template does this.
- Find your root like the template's `rootOf(ctx)` does. In the isolated frame `ctx.container` is the app root itself, in shadow mode it contains it.
- `localStorage` is not available in the isolated frame. Do not rely on it.
