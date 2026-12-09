# Live demo data sources

These sources and prebuilt apps were added to the local catalog. All fetches run in C# through `DataService`, so the browser never deals with CORS. No API keys are used.

| Source | Endpoint | Mode | Verified 2026-11-26 |
| --- | --- | --- | --- |
| Yahoo Finance · AAPL | `https://query1.finance.yahoo.com/v8/finance/chart/AAPL?range=1d&interval=5m` | JSON_API | HTTP 200, symbol AAPL, live price/change |
| Google News · technology | `https://news.google.com/rss/search?q=technology&hl=en-US&gl=US&ceid=US:en` | HTML_REGEX | HTTP 200, 100 items; title/url/date groups extracted |
| Steam · popular upcoming PC games | `https://store.steampowered.com/search/?filter=popularcomingsoon` | HTML_DOM (`.search_result_row`) | HTTP 200, 50 rows |
| Linus Tech Tips videos | `https://www.youtube.com/feeds/videos.xml?channel_id=UCX6OQ3DkcsbYNE6H8uQQuVA` | HTML_REGEX | HTTP 200, 15 entries |
| Veritasium videos | `https://www.youtube.com/feeds/videos.xml?channel_id=UC1UmujXTizWokDHojdEOdow` | HTML_REGEX | HTTP 200, 7 entries |

The Veritasium channel ID was resolved from the public `@veritasium` YouTube page; the initially guessed ID returned 404 and was corrected.

## Prebuilt example packages

Import any of these from the Workbench **Import .asaapp** button; the install preview shows declared hosts/permissions as inert text before you confirm:

- `examples/stock-watch.asaapp`
- `examples/tech-news.asaapp`
- `examples/game-releases.asaapp`
- `examples/ltt-feed.asaapp`
- `examples/veritasium-feed.asaapp`

Each package contains a full manifest (HTML + CSS + JS + data strategy), not just a URL. The data is fetched live when the app mounts or when you press **Refresh data**.

## Calculation apps

These boxes fetch live quotes and compute derived rows locally in the generated app's JavaScript.

| Package | Input source | Calculation / rows |
| --- | --- | --- |
| `silver-pruta.asaapp` | Yahoo `SI=F` (USD/troy oz) | gram USD = price / 31.1034768; gram ILS using editable USD/ILS; **שווה פרוטה = 1/40 gram**; then **שווה פרוטה עם מע"מ** and with an editable per-gram buy fee + VAT |
| `gold-pruta.asaapp` | Yahoo `GC=F` | same gram / 1/40 gram / VAT / fee rows for gold |
| `metal-ratio.asaapp` | Yahoo spark `GC=F,SI=F` | gold/silver ratio, per-gram USD for both metals |
| `btc-in-silver.asaapp` | Yahoo spark `BTC-USD,SI=F` | 1 BTC expressed in silver grams and troy ounces |
| `vat-fx.asaapp` | Yahoo `ILS=X` | USD amount → ILS at the live rate, VAT at an editable rate (default 18%), total |

Formulas and assumptions are visible and editable inside each app. FX default `3.3124`, VAT default `18%` and buy fee default `2.5 ₪/gram` are starting assumptions, **not** live dealer quotes. The labels explicitly say the fee/VAT are editable assumptions.

## Instinct AI apps (added)

These are the three single-page apps from the Instinct AI briefs, rebuilt against the aSaaSinator manifest/RPC contract.

| Package | Live endpoints | What is implemented |
| --- | --- | --- |
| `crypto-pulse-instinct.asaapp` | CoinGecko `/coins/markets?sparkline=true` + two `/market_chart` calls | Sortable top-movers table with SVG sparklines, click-to-detail with price chart, volume bars, min/max/drawdown, 12-coin correlation heatmap from daily-sampled sparkline returns, 60s opt-in refresh, last-updated stamp, skeleton loaders and a friendly rate-limit message |
| `quake-watch.asaapp` | USGS `all_week.geojson` + `all_day.geojson` | World equirectangular projection with magnitude-sized/depth-coloured markers, day histogram with magnitude filter, strongest-10 list with tsunami flag, stats row, magnitude-band donut and magnitude-vs-depth scatter |
| `weather-lens.asaapp` | Open-Meteo multi-city forecast (6 coordinates) + geocoding hint endpoint | Six comparison cards, overlaid 7-day SVG temperature lines with legend toggles, precipitation bars, focused city's 24h chart and sunrise/sunset, computed "best day outside" ranking, condition-driven gradient background, preset city search |

### Deviations from the original briefs (honest)

- **No ECharts / Recharts / Leaflet / OpenStreetMap tiles**: the sandboxed iframe cannot load external scripts or tiles. Charts are self-contained SVG/CSS equivalents.
- **WeatherLens city search filters the six preset cities**, not arbitrary global geocoding. The live geocoding response is shown as hints only; changing the forecast city set would require a host-side RPC not present in this build.
- **Correlation uses 7-day sparklines sampled daily**, not 30-day daily returns, because CoinGecko's 30-day history is only fetched for two coins.
- **CoinGecko free tier rate-limits quickly** (HTTP 429 observed during verification). The app retries with backoff and then shows a friendly "rate limited — retry shortly" state; it never substitutes mock data.

## Notes / caveats

- These are public endpoints; availability, markup and item counts can change without notice.
- Google News RSS terms restrict use to personal, non-commercial feed reading — review them before redistributing.
- YouTube RSS needs no API key and exposes only public videos.
- Yahoo's chart endpoint worked without a crumb at verification time; if it starts rejecting requests, replace the URL in the app manifest rather than adding credentials.
- Regex scraping strips HTML entities from named groups in `DataService`.
- No credentials, cookies or session headers are embedded in these examples; exports redact credential-like query parameters.
