// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System.Text.Json;
using asaasinator.Models;

namespace asaasinator.Services;

/// <summary>
/// Built-in seed data so the storefront and the offline test builder work without
/// the PHP backend or any API key. The backend catalog, when present, is merged on top.
/// </summary>
public static class SeedCatalog
{
    public static List<CatalogItem> Sources() => new()
    {
        new CatalogItem
        {
            Id = "coingecko", Kind = "source", Tier = "free", Label = "CoinGecko markets",
            Description = "Live crypto prices, market caps and 24h change. No key.",
            Url = "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&order=market_cap_desc&per_page=20&page=1",
            Tags = new List<string> { "crypto", "json" }
        },
        new CatalogItem
        {
            Id = "hackernews", Kind = "source", Tier = "free", Label = "Hacker News top stories",
            Description = "Top story IDs from the official Firebase API.",
            Url = "https://hacker-news.firebaseio.com/v0/topstories.json",
            Tags = new List<string> { "news", "json" }
        },
        new CatalogItem
        {
            Id = "open-meteo", Kind = "source", Tier = "free", Label = "Open-Meteo weather",
            Description = "Current temperature/wind for Tel Aviv. No key.",
            Url = "https://api.open-meteo.com/v1/forecast?latitude=32.08&longitude=34.78&current=temperature_2m,wind_speed_10m",
            Tags = new List<string> { "weather", "json" }
        },
        new CatalogItem
        {
            Id = "restcountries", Kind = "source", Tier = "free", Label = "REST Countries",
            Description = "Country names, flags and populations.",
            Url = "https://restcountries.com/v3.1/all?fields=name,flags,population",
            Tags = new List<string> { "reference", "json" }
        },
        new CatalogItem
        {
            Id = "httpbin-ip", Kind = "source", Tier = "free", Label = "httpbin IP echo",
            Description = "Tiny JSON echo — great for verifying the C# fetch pipeline.",
            Url = "https://httpbin.org/ip", Tags = new List<string> { "test", "json" }
        },
        new CatalogItem
        {
            Id = "yahoo-aapl", Kind = "source", Tier = "free", Label = "Yahoo Finance · AAPL",
            Description = "Live Apple stock price, change and day range. Public chart endpoint, no key.",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/AAPL?range=1d&interval=5m",
            Tags = new List<string> { "stocks", "live" }
        },
        new CatalogItem
        {
            Id = "google-news-tech", Kind = "source", Tier = "free", Label = "Google News · technology",
            Description = "Latest technology headlines from the public RSS feed.",
            Url = "https://news.google.com/rss/search?q=technology&hl=en-US&gl=US&ceid=US:en",
            SelectorOrRegex = @"(?s)<item><title>(?<title>.*?)</title><link>(?<url>.*?)</link>.*?<pubDate>(?<date>.*?)</pubDate>.*?</item>",
            Tags = new List<string> { "news", "live" }
        },
        new CatalogItem
        {
            Id = "steam-upcoming", Kind = "source", Tier = "free", Label = "Steam · popular upcoming PC games",
            Description = "Upcoming PC game releases from the Steam store search page.",
            Url = "https://store.steampowered.com/search/?filter=popularcomingsoon",
            SelectorOrRegex = ".search_result_row",
            Tags = new List<string> { "games", "live" }
        },
        new CatalogItem
        {
            Id = "ltt-videos", Kind = "source", Tier = "free", Label = "Linus Tech Tips · latest videos",
            Description = "Public YouTube RSS feed for Linus Tech Tips. No API key.",
            Url = "https://www.youtube.com/feeds/videos.xml?channel_id=UCX6OQ3DkcsbYNE6H8uQQuVA",
            SelectorOrRegex = @"(?s)<entry>.*?<yt:videoId>(?<id>.*?)</yt:videoId>.*?<title>(?<title>.*?)</title>.*?<link rel=""alternate"" href=""(?<url>[^""]+)"".*?</entry>",
            Tags = new List<string> { "youtube", "live" }
        },
        new CatalogItem
        {
            Id = "veritasium-videos", Kind = "source", Tier = "free", Label = "Veritasium · latest videos",
            Description = "Public YouTube RSS feed for Veritasium / InGenius. No API key.",
            Url = "https://www.youtube.com/feeds/videos.xml?channel_id=UC1UmujXTizWokDHojdEOdow",
            SelectorOrRegex = @"(?s)<entry>.*?<yt:videoId>(?<id>.*?)</yt:videoId>.*?<title>(?<title>.*?)</title>.*?<link rel=""alternate"" href=""(?<url>[^""]+)"".*?</entry>",
            Tags = new List<string> { "youtube", "live" }
        },
        new CatalogItem
        {
            Id = "silver-ounce", Kind = "source", Tier = "free", Label = "Silver futures · USD/ozt",
            Description = "COMEX silver futures price per troy ounce from Yahoo Finance.",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/SI=F?range=1d&interval=5m",
            Tags = new List<string> { "metals", "live" }
        },
        new CatalogItem
        {
            Id = "gold-ounce", Kind = "source", Tier = "free", Label = "Gold futures · USD/ozt",
            Description = "COMEX gold futures price per troy ounce from Yahoo Finance.",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/GC=F?range=1d&interval=5m",
            Tags = new List<string> { "metals", "live" }
        },
        new CatalogItem
        {
            Id = "usd-ils", Kind = "source", Tier = "free", Label = "USD/ILS exchange rate",
            Description = "Live US dollar to Israeli shekel rate from Yahoo Finance.",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/ILS=X?range=1d&interval=5m",
            Tags = new List<string> { "fx", "live" }
        },
        new CatalogItem
        {
            Id = "metals-spark", Kind = "source", Tier = "free", Label = "Gold + Silver multi-quote",
            Description = "Yahoo spark feed with GC=F and SI=F in one JSON response.",
            Url = "https://query1.finance.yahoo.com/v7/finance/spark?symbols=GC=F,SI=F&range=1d&interval=5m",
            Tags = new List<string> { "metals", "live" }
        },
        new CatalogItem
        {
            Id = "crypto-metals-spark", Kind = "source", Tier = "free", Label = "Bitcoin + Silver multi-quote",
            Description = "Yahoo spark feed with BTC-USD and SI=F in one JSON response.",
            Url = "https://query1.finance.yahoo.com/v7/finance/spark?symbols=BTC-USD,SI=F&range=1d&interval=5m",
            Tags = new List<string> { "crypto", "metals", "live" }
        },
        new CatalogItem
        {
            Id = "coingecko-markets", Kind = "source", Tier = "free", Label = "CoinGecko · top 50 markets",
            Description = "Top 50 coins by market cap with 7-day sparklines, no API key.",
            Url = "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&order=market_cap_desc&per_page=50&page=1&sparkline=true&price_change_percentage=24h,7d",
            Tags = new List<string> { "crypto", "live" }
        },
        new CatalogItem
        {
            Id = "coingecko-history", Kind = "source", Tier = "free", Label = "CoinGecko · 30-day history",
            Description = "30-day price history for Bitcoin and Ethereum.",
            Url = """["https://api.coingecko.com/api/v3/coins/bitcoin/market_chart?vs_currency=usd&days=30","https://api.coingecko.com/api/v3/coins/ethereum/market_chart?vs_currency=usd&days=30"]""",
            Tags = new List<string> { "crypto", "history", "live" }
        },
        new CatalogItem
        {
            Id = "usgs-quakes", Kind = "source", Tier = "free", Label = "USGS · earthquakes this week + today",
            Description = "Real-time GeoJSON feeds from the USGS earthquake catalog.",
            Url = """["https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_week.geojson","https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_day.geojson"]""",
            Tags = new List<string> { "earth", "live" }
        },
        new CatalogItem
        {
            Id = "openmeteo-cities", Kind = "source", Tier = "free", Label = "Open-Meteo · 6 cities",
            Description = "One forecast request covering Tel Aviv, Paris, New York, London, Tokyo and Sydney.",
            Url = "https://api.open-meteo.com/v1/forecast?latitude=32.08,48.8566,40.7128,51.5074,35.6762,-33.8688&longitude=34.78,2.3522,-74.0060,-0.1276,139.6503,151.2093&current=temperature_2m,wind_speed_10m,uv_index&hourly=temperature_2m,precipitation_probability&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset&timezone=auto&forecast_days=7",
            Tags = new List<string> { "weather", "live" }
        }
    };

    public static List<CatalogItem> Templates() => new()
    {
        Template("table-template", "Data table", "Generic JSON array → searchable table.", BuildTable(null)),
        Template("cards-template", "Metric cards", "Turn numeric fields into big stat cards.", BuildCards(null)),
        Template("list-template", "Searchable list", "Filterable list from any JSON array.", BuildList(null))
    };

    /// <summary>Deterministic fixture used by the local-generation demo and tests.</summary>
    /// <summary>Fixture source app: publishes only declared fields, never its secret.</summary>
    public static AppManifest StoryReader() => new()
    {
        AppId = "story-reader", AppName = "Story Reader", Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE", Url = string.Empty, SelectorOrRegex = string.Empty },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Story Reader (feed source)</h2><p id='state'>Ready.</p><button id='send'>Publish stories</button></div>",
            Css = "#app-root{padding:22px}#send{padding:9px 14px;border:0;border-radius:9px;background:#1a73e8;color:#fff;font-weight:700;cursor:pointer}",
            Js = "function mount(ctx){ctx.container.querySelector('#send').onclick=function(){" +
                 "var rows=[{title:'Story A',url:'https://example.com/a',secret:'DO-NOT-SHARE'}," +
                 "{title:'Story B',url:'https://example.com/b',secret:'ALSO-PRIVATE'}];" +
                 "ctx.post('feedPublish',{feed:'stories',sourceApp:'story-reader',data:rows})" +
                 ".then(function(r){ctx.container.querySelector('#state').textContent=r.success?'Published declared fields only.':(r.message||'Blocked.');});};}"
        }
    };

    /// <summary>Fixture destination app: can read only an approved, active feed.</summary>
    public static AppManifest Digest() => new()
    {
        AppId = "digest", AppName = "Digest", Theme = "aurora",
        DataSource = new DataSourceSpec { Type = "NONE", Url = string.Empty, SelectorOrRegex = string.Empty },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Digest (feed destination)</h2><button id='load'>Load shared stories</button><div id='rows'></div></div>",
            Css = "#app-root{padding:22px}#load{padding:9px 14px;border:0;border-radius:9px;background:#188038;color:#fff;font-weight:700;cursor:pointer}#rows{margin-top:14px}.item{padding:8px;border-bottom:1px solid var(--border)}",
            Js = "function mount(ctx){ctx.container.querySelector('#load').onclick=function(){" +
                 "ctx.post('feedRead',{feed:'stories',destApp:'digest'}).then(function(r){" +
                 "var box=ctx.container.querySelector('#rows');" +
                 "if(!r.success){box.innerHTML='<p>'+ctx.escape(r.message||'No access.')+'</p>';return;}" +
                 "box.innerHTML=(r.data||[]).map(function(x){return '<div class=\"item\">'+ctx.escape(x.title)+' — '+ctx.escape(x.url)+'</div>';}).join('');" +
                 "});};}"
        }
    };

    public static AppManifest HelloWorld() => new()
    {
        AppId = "hello-world",
        AppName = "Hello World",
        Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE", Url = string.Empty, SelectorOrRegex = string.Empty },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><div class='hello'><h1>Hello, world! 👋</h1><p id='msg'>Your first micro-app is alive.</p><div class='row'><input id='name' placeholder='Your name'><button id='greet'>Greet me</button></div></div></div>",
            Css = "#app-root{padding:34px;font-family:system-ui;text-align:center}" +
                  ".hello h1{color:#1a73e8;font-size:32px}#msg{color:#5f6368;font-size:17px}" +
                  ".row{display:flex;gap:8px;justify-content:center;margin-top:18px}" +
                  "#name{padding:10px;border:1px solid #d9dee6;border-radius:9px}" +
                  "#greet{padding:10px 18px;border:0;border-radius:9px;background:#1a73e8;color:#fff;font-weight:700;cursor:pointer}",
            Js = "function mount(ctx){var n=ctx.container.querySelector('#name')," +
                 "b=ctx.container.querySelector('#greet'),m=ctx.container.querySelector('#msg');" +
                 "b.onclick=function(){m.textContent='Hello, '+(n.value||'world')+'! 👋';};}"
        }
    };

    /// <summary>
    /// Loads an importable example package from the repo so the storefront can
    /// offer the richer multi-card demos without duplicating their HTML/CSS/JS.
    /// Falls back to a small placeholder when examples are not shipped (single-file).
    /// </summary>
    private static AppManifest ExampleManifest(string name)
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, "examples", name + ".asaapp");
                if (!File.Exists(path)) continue;
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(path));
                    if (document.RootElement.TryGetProperty("manifest", out var manifest))
                        return JsonSerializer.Deserialize<AppManifest>(manifest.GetRawText()) ?? ExampleFallback(name);
                }
                catch (JsonException) { break; }
            }
        }
        return ExampleFallback(name);
    }

    private static AppManifest ExampleFallback(string name) => new()
    {
        AppId = name, AppName = name, Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE" },
        Ui = new UiSpec { Html = "<div id='app-root'><p>Example package not available in this build.</p></div>" }
    };

    private static AppManifest ExpenseTrackerManifest() => new()
    {
        AppId = "expense-tracker", AppName = "Expense Tracker", Theme = "browser",
        DataSource = new DataSourceSpec { Type = "NONE" },
        Ui = new UiSpec { Html = "<div id='app-root' dir='rtl'>\n  <header class='titlebar'>\n    <h2>מעקב הוצאות</h2>\n    <span class='badge' id='demoBadge' hidden>הדגמה · Sandbox</span>\n  </header>\n  <p class='hint'>חיבור מאובטח לבנק דרך OAuth — הנתונים נשארים במכשיר, ההרשאה ניתנת לביטול בכל עת.</p>\n\n  <section id='wizard'>\n    <h3>1 · בחרו בנק / כרטיס</h3>\n    <div id='providers' class='list'><p class='hint'>טוען ספקים…</p></div>\n    <div id='cbRow' hidden>\n      <p class='hint'>לא חזרתם מהדפדפן? הדביקו את קוד האישור מהכתובת:</p>\n      <div class='row'>\n        <input id='cbCode' placeholder='code' autocomplete='off'>\n        <input id='cbState' placeholder='state' autocomplete='off'>\n        <button id='cbBtn' type='button'>סיום חיבור</button>\n      </div>\n    </div>\n  </section>\n\n  <section id='connSection' hidden>\n    <h3>2 · חיבור</h3>\n    <div id='connInfo' class='panel'></div>\n    <div class='row' style='margin-top:8px'>\n      <button id='syncBtn' type='button'>סנכרון</button>\n      <button id='disconnectBtn' type='button' class='g'>ניתוק</button>\n    </div>\n    <p class='hint' id='syncMsg'></p>\n  </section>\n\n  <section id='summarySection' hidden>\n    <h3>סיכום חודשי</h3>\n    <div id='monthly'></div>\n    <h3>לפי נותן/מקבל</h3>\n    <div id='byCounterparty'></div>\n  </section>\n\n  <section id='listSection' hidden>\n    <h3>תנועות אחרונות</h3>\n    <div id='txList' class='list'></div>\n  </section>\n</div>\n", Css = "/* aSaaSinator system app design system v1\n   Injected before each app's own CSS. App rules win; this sets the shared\n   type/spacing/radius/button/input/panel language on the shell theme vars. */\n#app-root{box-sizing:border-box;min-height:100%;display:flex;flex-direction:column;gap:16px;padding:20px;\n  background:var(--bg,var(--panel,#0f1420));color:var(--text,#e8eefb);\n  font-family:var(--font,system-ui,sans-serif);font-size:14px;line-height:1.5}\n#app-root *{box-sizing:border-box}\n#app-root h1,#app-root h2,#app-root h3{margin:0;font-weight:800;letter-spacing:-.2px;line-height:1.25}\n#app-root h1{font-size:22px}\n#app-root h2{font-size:17px}\n#app-root h3{font-size:14px}\n#app-root .sub,#app-root .hint{margin:0;color:var(--muted,#93a4bd);font-size:12px}\n#app-root .warn{margin:0;color:var(--warn,#fbbf24);font-size:12px}\n#app-root .titlebar{display:flex;align-items:center;gap:10px;padding-bottom:12px;\n  border-bottom:1px solid var(--border,#26324a)}\n#app-root .titlebar h2{flex:1;margin:0}\n#app-root .badge{font:700 9.5px var(--mono,monospace);letter-spacing:.08em;text-transform:uppercase;\n  padding:3px 8px;border-radius:999px;background:var(--accent-soft,rgba(91,140,255,.16));color:var(--accent,#5b8cff)}\n#app-root button{font:inherit;font-weight:700;border:1px solid var(--border,#2a3550);border-radius:10px;\n  padding:8px 14px;background:var(--panel-2,#182036);color:var(--text,#e8eefb);cursor:pointer;\n  transition:border-color .12s,background .12s,color .12s}\n#app-root button:hover{border-color:var(--accent,#5b8cff);color:var(--accent,#5b8cff)}\n#app-root button:disabled{opacity:.5;cursor:not-allowed}\n#app-root button.g,#app-root button.ghost{background:transparent}\n#app-root button:not(.g):not(.ghost){background:var(--accent,#4f7cff);border-color:transparent;color:#fff}\n#app-root input,#app-root select,#app-root textarea{font:inherit;color:var(--text,#e8eefb);\n  background:var(--panel-2,#121a2b);border:1px solid var(--border,#2a3550);border-radius:10px;\n  padding:9px 11px;outline:none;min-width:0}\n#app-root input:focus,#app-root select:focus,#app-root textarea:focus{\n  border-color:var(--accent,#5b8cff);box-shadow:0 0 0 3px var(--accent-soft,rgba(91,140,255,.18))}\n#app-root .row{display:flex;gap:8px;align-items:center;flex-wrap:wrap}\n#app-root .card,#app-root .item,#app-root .panel{background:var(--panel,#141c2e);\n  border:1px solid var(--border,#26324a);border-radius:var(--radius,12px);padding:12px 14px}\n#app-root .list{display:flex;flex-direction:column;gap:8px;min-height:0;overflow:auto}\n#app-root pre,#app-root code{font-family:var(--mono,monospace);font-size:12.5px}\n#app-root pre{margin:0;background:var(--panel-2,#0d1422);border:1px solid var(--border,#26324a);\n  border-radius:10px;padding:10px 12px;overflow:auto;white-space:pre-wrap;word-break:break-word}\n#app-root ::-webkit-scrollbar{width:10px;height:10px}\n#app-root ::-webkit-scrollbar-thumb{background:var(--border,#2a3550);border-radius:999px}\n#app-root ::-webkit-scrollbar-track{background:transparent}\n\n#app-root{font-family:var(--font,system-ui,sans-serif)}\n#app-root .prov{display:flex;align-items:center;gap:10px;padding:10px 12px}\n#app-root .prov .grow{flex:1;min-width:0}\n#app-root .prov .kind{color:var(--muted,#93a4bd);font-size:11px}\n#app-root table{width:100%;border-collapse:collapse;font-size:13px}\n#app-root th,#app-root td{padding:6px 8px;border-bottom:1px solid var(--border,#26324a);text-align:right}\n#app-root .tx{display:flex;align-items:center;gap:10px;padding:8px 10px}\n#app-root .tx .grow{flex:1;min-width:0}\n#app-root .tx .desc{font-weight:700;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}\n#app-root .tx .sub{color:var(--muted,#93a4bd);font-size:11px}\n#app-root .amt-debit{color:#fb7185;font-weight:800}\n#app-root .amt-credit{color:#34d399;font-weight:800}\n#app-root .cat{font-size:11px;padding:3px 8px;border-radius:999px;border:1px solid var(--border,#2a3550);background:transparent;color:inherit;cursor:pointer}\n#app-root .empty{color:var(--muted,#93a4bd);font-size:12px;padding:10px 2px}\n", Js = "function etEsc(ctx, v) {\n  var s = String(v == null ? '' : v);\n  if (ctx && typeof ctx.escape === 'function') return ctx.escape(s);\n  return s.replace(/[&<>\"']/g, function (c) {\n    return ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '\"': '&quot;', \"'\": '&#39;' })[c];\n  });\n}\n\nvar ET_DEFAULT_RULES = [\n  [/electric|חשמל/i, 'חשמל ומים'],\n  [/water|מים/i, 'חשמל ומים'],\n  [/mobile|telecom|cellular|סלולר|תקשורת|פלאפון|פרטנר|הוט/i, 'תקשורת'],\n  [/supermarket|שופרסל|רמי לוי|יינות ביתן|מזון/i, 'מזון וסופר'],\n  [/restaurant|cafe|מסעדה|קפה|פיצה/i, 'מסעדות'],\n  [/fuel|דלק|פז|סונול/i, 'דלק ורכב'],\n  [/pharmacy|סופר פארם|be/i, 'בריאות']\n];\n\nfunction etCategorize(counterparty, rules) {\n  var name = String(counterparty || '');\n  var map = rules || ET_DEFAULT_RULES;\n  for (var i = 0; i < map.length; i++) {\n    var rule = map[i];\n    var pattern = rule[0];\n    var category = rule[1];\n    if (pattern && typeof pattern.test === 'function') { if (pattern.test(name)) return category; }\n    else if (name.toLowerCase().indexOf(String(pattern).toLowerCase()) >= 0) return category;\n  }\n  return 'אחר';\n}\n\nfunction etMonthOf(tx) {\n  var d = String((tx && tx.bookingDate) || (tx && tx.valueDate) || '').slice(0, 7);\n  return /^\\d{4}-\\d{2}$/.test(d) ? d : 'לא ידוע';\n}\n\nfunction etMonthlySummary(txs) {\n  var by = {};\n  (txs || []).forEach(function (tx) {\n    var m = etMonthOf(tx);\n    var row = by[m] || (by[m] = { month: m, debit: 0, credit: 0, net: 0, count: 0 });\n    var amount = Math.abs(Number(tx.amount) || 0);\n    if (tx.direction === 'debit') { row.debit += amount; row.net -= amount; }\n    else { row.credit += amount; row.net += amount; }\n    row.count++;\n  });\n  return Object.keys(by).sort().reverse().map(function (m) {\n    var r = by[m];\n    r.debit = Math.round(r.debit * 100) / 100;\n    r.credit = Math.round(r.credit * 100) / 100;\n    r.net = Math.round(r.net * 100) / 100;\n    return r;\n  });\n}\n\nfunction etGroupByCounterparty(txs) {\n  var by = {};\n  (txs || []).forEach(function (tx) {\n    var cp = String(tx.counterparty || tx.description || '—');\n    var row = by[cp] || (by[cp] = { counterparty: cp, debit: 0, credit: 0, count: 0 });\n    var amount = Math.abs(Number(tx.amount) || 0);\n    if (tx.direction === 'debit') row.debit += amount; else row.credit += amount;\n    row.count++;\n  });\n  return Object.keys(by).map(function (k) { return by[k]; })\n    .sort(function (a, b) { return (b.debit - a.debit) || (b.credit - a.credit); });\n}\n\nfunction mount(ctx) {\n  var r = (ctx.container && ctx.container.querySelector) ? (ctx.container.querySelector('#app-root') || ctx.container) : ctx.container;\n  function q(sel) { return r.querySelector(sel); }\n  function esc(v) { return etEsc(ctx, v); }\n  var state = { providers: [], connections: [], connection: null, transactions: [], categories: {} };\n\n  function fmt(amount, currency) {\n    return Number(amount || 0).toFixed(2) + ' ' + (currency || 'ILS');\n  }\n  function categoryFor(cp) {\n    if (state.categories[cp]) return state.categories[cp];\n    return etCategorize(cp, ET_DEFAULT_RULES);\n  }\n\n  function renderProviders() {\n    var box = q('#providers');\n    if (!box) return;\n    if (!state.providers.length) { box.innerHTML = \"<p class='hint'>אין ספקים זמינים</p>\"; return; }\n    box.innerHTML = state.providers.map(function (p) {\n      var demo = p.kind === 'sandbox';\n      return \"<div class='prov panel'><span class='grow'><b>\" + esc(p.name) + \"</b><br><span class='kind'>\" +\n        esc(demo ? 'הדגמה · Demo' : p.kind) + \"</span></span>\" +\n        \"<button type='button' data-connect='\" + esc(p.code) + \"'>\" + (demo ? 'חיבור הדגמה' : 'חיבור') + \"</button></div>\";\n    }).join('');\n    box.querySelectorAll('[data-connect]').forEach(function (b) {\n      b.addEventListener('click', function () { connect(b.dataset.connect); });\n    });\n  }\n\n  function renderConnection() {\n    var sec = q('#connSection'); if (!sec) return;\n    var c = state.connection;\n    sec.hidden = !c;\n    q('#demoBadge').hidden = !(c && c.providerCode === 'sandbox');\n    if (!c) { q('#summarySection').hidden = true; q('#listSection').hidden = true; return; }\n    var consent = c.consentStatus || c.status || '';\n    q('#connInfo').innerHTML = \"<b>\" + esc(c.displayName || c.providerCode) + \"</b> · מצב: \" + esc(c.status || '') +\n      (consent ? \" · הרשאת בנק: \" + esc(consent) : '') +\n      (consent === 'valid' ? \"<br><span class='hint'>הרשאה לקרוא תנועות ל־90 יום, ניתנת לביטול בכל עת.</span>\" : '');\n    renderData();\n  }\n\n  function renderData() {\n    var txs = state.transactions;\n    var has = txs.length > 0;\n    q('#summarySection').hidden = !has;\n    q('#listSection').hidden = !has;\n    if (!has) return;\n    var monthly = etMonthlySummary(txs);\n    q('#monthly').innerHTML = \"<table><tr><th>חודש</th><th>הוצאות</th><th>הכנסות</th><th>נטו</th><th>תנועות</th></tr>\" +\n      monthly.map(function (m) {\n        return \"<tr><td>\" + esc(m.month) + \"</td><td class='amt-debit'>-\" + fmt(m.debit, 'ILS') + \"</td><td class='amt-credit'>+\" +\n          fmt(m.credit, 'ILS') + \"</td><td>\" + fmt(m.net, 'ILS') + \"</td><td>\" + m.count + \"</td></tr>\";\n      }).join('') + \"</table>\";\n    q('#byCounterparty').innerHTML = \"<table><tr><th>גורם</th><th>קטגוריה</th><th>הוצאות</th><th>הכנסות</th></tr>\" +\n      etGroupByCounterparty(txs).map(function (g) {\n        return \"<tr><td>\" + esc(g.counterparty) + \"</td><td><button type='button' class='cat' data-cp='\" + esc(g.counterparty) + \"'>\" +\n          esc(categoryFor(g.counterparty)) + \"</button></td><td class='amt-debit'>-\" + fmt(g.debit, 'ILS') + \"</td><td class='amt-credit'>+\" + fmt(g.credit, 'ILS') + \"</td></tr>\";\n      }).join('') + \"</table>\";\n    q('#byCounterparty').querySelectorAll('[data-cp]').forEach(function (b) {\n      b.addEventListener('click', function () {\n        var cp = b.dataset.cp;\n        var next = null;\n        try { next = window.prompt('קטגוריה עבור ' + cp, categoryFor(cp)); } catch (e) { }\n        if (next) {\n          state.categories[cp] = next;\n          saveCategories();\n          renderData();\n        }\n      });\n    });\n    q('#txList').innerHTML = txs.map(function (tx) {\n      var sign = tx.direction === 'debit' ? '-' : '+';\n      var cls = tx.direction === 'debit' ? 'amt-debit' : 'amt-credit';\n      return \"<div class='tx panel'><span class='grow'><span class='desc'>\" + esc(tx.description || '') + \"</span><br><span class='sub'>\" +\n        esc(tx.bookingDate || tx.valueDate || '') + \" · \" + esc(tx.counterparty || '') + \" · \" + esc(categoryFor(tx.counterparty || tx.description || '')) +\n        \"</span></span><span class='\" + cls + \"'>\" + sign + fmt(tx.amount, tx.currency) + \"</span></div>\";\n    }).join('');\n  }\n\n  function saveTransactions() {\n    try { ctx.storage.set('transactions.v1', JSON.stringify(state.transactions)); } catch (e) { }\n  }\n  function saveCategories() {\n    try { ctx.storage.set('categories.v1', JSON.stringify(state.categories)); } catch (e) { }\n  }\n\n  function loadProviders() {\n    return ctx.post('fintechProviders', {}).then(function (res) {\n      state.providers = (res && res.providers) || [];\n      renderProviders();\n    }).catch(function () { renderProviders(); });\n  }\n\n  function refreshConnections() {\n    return ctx.post('fintechConnections', {}).then(function (res) {\n      state.connections = (res && res.connections) || [];\n      state.connection = state.connections[0] || null;\n      renderConnection();\n      return state.connection;\n    });\n  }\n\n  function loadTransactions() {\n    if (!state.connection) return Promise.resolve();\n    return ctx.post('fintechTransactions', { connectionId: state.connection.connectionId, limit: 200 }).then(function (res) {\n      state.transactions = (res && res.transactions) || [];\n      saveTransactions();\n      renderData();\n    });\n  }\n\n  function connect(providerCode) {\n    var meta = null;\n    state.providers.forEach(function (p) { if (p.code === providerCode) meta = p; });\n    var msg = q('#syncMsg');\n    ctx.post('fintechConnect', { providerCode: providerCode, displayName: meta ? meta.name : providerCode }).then(function (res) {\n      if (!res || res.success === false) {\n        if (msg) msg.textContent = 'החיבור נכשל: ' + ((res && res.error) || 'שגיאה לא ידועה');\n        return;\n      }\n      if (res.authorizeUrl) {\n        q('#cbRow').hidden = false;\n        if (msg) msg.textContent = 'הדפדפן נפתח — השלימו את האישור, או הדביקו כאן את הקוד.';\n        try { window.open(res.authorizeUrl, '_blank'); } catch (e) { }\n      }\n      return refreshConnections().then(function (c) {\n        if (c && !res.authorizeUrl) return loadTransactions();\n      });\n    }).catch(function (e) { if (msg) msg.textContent = 'החיבור נכשל: ' + e; });\n  }\n\n  q('#syncBtn').addEventListener('click', function () {\n    if (!state.connection) return;\n    var msg = q('#syncMsg');\n    msg.textContent = 'מסנכרן…';\n    ctx.post('fintechSync', { connectionId: state.connection.connectionId }).then(function (res) {\n      if (!res || res.success === false) { msg.textContent = 'סנכרון נכשל: ' + ((res && res.error) || ''); return; }\n      msg.textContent = 'סונכרן: ' + (res.accounts || 0) + ' חשבונות, ' + (res.transactions || 0) + ' תנועות חדשות.';\n      return loadTransactions();\n    }).catch(function (e) { msg.textContent = 'סנכרון נכשל: ' + e; });\n  });\n\n  q('#disconnectBtn').addEventListener('click', function () {\n    if (!state.connection) return;\n    var id = state.connection.connectionId;\n    ctx.post('fintechRevoke', { connectionId: id }).then(function () {\n      state.connection = null;\n      state.transactions = [];\n      saveTransactions();\n      renderConnection();\n      refreshConnections();\n    });\n  });\n\n  q('#cbBtn').addEventListener('click', function () {\n    var code = q('#cbCode').value.trim();\n    var stateV = q('#cbState').value.trim();\n    var msg = q('#syncMsg');\n    ctx.post('oauthCallback', { code: code, state: stateV }).then(function (res) {\n      if (res && res.success) {\n        if (msg) msg.textContent = 'מחובר. מסנכרן…';\n        return refreshConnections().then(function () { return loadTransactions(); });\n      }\n      if (msg) msg.textContent = 'האישור נכשל: ' + ((res && res.error) || '');\n    });\n  });\n\n  // Cached data first (instant paint), then live refresh.\n  try {\n    var cachedCats = ctx.storage.get('categories.v1');\n    var applyCats = function (v) { try { state.categories = v ? JSON.parse(v) : {}; } catch (e) { state.categories = {}; } };\n    if (cachedCats && typeof cachedCats.then === 'function') cachedCats.then(applyCats); else applyCats(cachedCats);\n    var cachedTx = ctx.storage.get('transactions.v1');\n    var applyTx = function (v) {\n      try { state.transactions = v ? JSON.parse(v) : []; } catch (e) { state.transactions = []; }\n      if (state.transactions.length) { q('#connSection').hidden = false; renderData(); }\n    };\n    if (cachedTx && typeof cachedTx.then === 'function') cachedTx.then(applyTx); else applyTx(cachedTx);\n  } catch (e) { }\n\n  loadProviders();\n  refreshConnections().then(function (c) { if (c) return loadTransactions(); });\n}\n" }
    };

    public static List<CatalogItem> Apps() => new()
    {
        App("crypto-pulse", "Crypto Pulse", "free", 0, BuildCards(
            "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&order=market_cap_desc&per_page=12&page=1")),
        App("hn-reader", "HN Reader", "free", 0, BuildList(
            "https://hacker-news.firebaseio.com/v0/topstories.json")),
        App("weather-now", "Weather Now", "free", 0, BuildWeather()),
        App("country-explorer", "Country Explorer", "free", 0, BuildTable(
            "https://restcountries.com/v3.1/all?fields=name,flags,population")),
        App("crypto-pulse-pro", "Crypto Pulse Pro", "paid", 499, BuildCards(
            "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&order=market_cap_desc&per_page=50&page=1")),
        App("stock-watch", "Stock Watch", "free", 0, BuildStock()),
        App("tech-news", "Tech News", "free", 0, BuildNews()),
        App("game-releases", "PC Game Releases", "free", 0, BuildGames()),
        App("ltt-feed", "LTT Videos", "free", 0, BuildVideoFeed("https://www.youtube.com/feeds/videos.xml?channel_id=UCX6OQ3DkcsbYNE6H8uQQuVA", "Linus Tech Tips")),
        App("veritasium-feed", "Veritasium Videos", "free", 0, BuildVideoFeed("https://www.youtube.com/feeds/videos.xml?channel_id=UC1UmujXTizWokDHojdEOdow", "Veritasium")),
        App("silver-pruta", "Silver שווה פרוטה", "free", 0, BuildMetalPruta("SI=F", "כסף", "https://query1.finance.yahoo.com/v8/finance/chart/SI=F?range=1d&interval=5m")),
        App("gold-pruta", "Gold שווה פרוטה", "free", 0, BuildMetalPruta("GC=F", "זהב", "https://query1.finance.yahoo.com/v8/finance/chart/GC=F?range=1d&interval=5m")),
        App("metal-ratio", "Gold / Silver Ratio", "free", 0, BuildMetalRatio()),
        App("btc-in-silver", "BTC in Silver Grams", "free", 0, BuildBtcInSilver()),
        App("vat-fx", "USD → ILS + VAT", "free", 0, BuildVatFx()),
        App("crypto-pulse-instinct", "CryptoPulse", "free", 0, BuildCryptoPulse()),
        App("quake-watch", "QuakeWatch", "free", 0, BuildQuakeWatch()),
        App("weather-lens", "WeatherLens", "free", 0, BuildWeatherLens()),
        App("control-center", "Control Center", "free", 0, ExampleManifest("control-center")),
        App("mission-board", "Mission Board", "free", 0, ExampleManifest("mission-board")),
        App("signal-deck", "Signal Deck", "free", 0, ExampleManifest("signal-deck")),
        App("expense-tracker", "Expense Tracker", "free", 0, ExpenseTrackerManifest())
    };

    /// <summary>Offline random manifest generator used by the test-random model.</summary>
    public static AppManifest RandomManifest(string prompt)
    {
        var pool = Apps();
        var pick = pool[Random.Shared.Next(pool.Count)];
        var manifest = JsonClone(pick.Manifest!);

        string slug = string.IsNullOrWhiteSpace(prompt)
            ? "test-app"
            : new string(prompt.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray())
                .Split('-', StringSplitOptions.RemoveEmptyEntries).Take(4).Aggregate("", (a, b) => a + (a.Length > 0 ? "-" : "") + b);

        manifest.AppId = string.IsNullOrEmpty(slug) ? "test-app-" + Random.Shared.Next(1000, 9999) : slug;
        manifest.AppName = (string.IsNullOrWhiteSpace(prompt) ? "Test Build" : prompt.Trim()) + " (test)";
        string[] themes = { "browser", "light", "midnight", "aurora", "nord", "cyberpunk" };
        manifest.Theme = themes[Random.Shared.Next(themes.Length)];
        return manifest;
    }

    private static CatalogItem Template(string id, string label, string description, AppManifest manifest) => new()
    {
        Id = id, Kind = "template", Tier = "free", Label = label,
        Description = description, Manifest = manifest, Tags = new List<string> { "template" }
    };

    private static CatalogItem App(string id, string label, string tier, int price, AppManifest manifest) => new()
    {
        Id = id, Kind = "app", Tier = tier, Label = label,
        Description = "Prebuilt micro-app — mounted from the local seed catalog.",
        Manifest = manifest, PriceCents = price, Tags = new List<string> { "prebuilt" }
    };

    private static AppManifest JsonClone(AppManifest source) =>
        System.Text.Json.JsonSerializer.Deserialize<AppManifest>(
            System.Text.Json.JsonSerializer.Serialize(source)) ?? new AppManifest();

    private static AppManifest BuildTable(string? url) => new()
    {
        AppId = "table",
        AppName = "Data Table",
        Theme = "browser",
        DataSource = new DataSourceSpec
        {
            Type = string.IsNullOrEmpty(url) ? "JSON_API" : "JSON_API",
            Url = url ?? "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&per_page=10&page=1",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><div class='head'><strong>Data table</strong><input id='q' placeholder='Filter…'></div><div class='rows'></div></div>",
            Css = "#app-root{padding:16px}#app-root .head{display:flex;gap:10px;align-items:center;margin-bottom:12px}" +
                  "#app-root input{padding:7px 10px;border:1px solid #d9dee6;border-radius:8px;min-width:220px}" +
                  "#app-root .rows{display:flex;flex-direction:column;gap:5px}" +
                  "#app-root .row{display:flex;justify-content:space-between;gap:12px;padding:9px 12px;border:1px solid var(--border);border-radius:8px;background:var(--panel-2)}",
            Js = """
                function renderData(data, ctx) {
                  var root = ctx.container.querySelector('#app-root');
                  var list = Array.isArray(data) ? data : (data.items || data.coins || []);
                  var box = root.querySelector('.rows');
                  var filter = root.querySelector('#q');
                  function draw() {
                    var term = (filter.value || '').toLowerCase();
                    box.innerHTML = list.filter(function(x){ return JSON.stringify(x).toLowerCase().indexOf(term) >= 0; })
                      .slice(0, 40).map(function(x){
                        var name = x.name || x.title || x.id || JSON.stringify(x).slice(0,40);
                        var value = x.current_price || x.population || x.score || '';
                        return '<div class="row"><span>'+ctx.escape(String(name))+'</span><span>'+ctx.escape(String(value))+'</span></div>';
                      }).join('') || '<div class="empty">No rows.</div>';
                  }
                  filter.oninput = draw; draw();
                }
                """
        }
    };

    private static AppManifest BuildCards(string? url) => new()
    {
        AppId = "cards",
        AppName = "Metric Cards",
        Theme = "aurora",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = url ?? "https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&per_page=8&page=1",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Live metrics</h2><div class='cards'></div></div>",
            Css = "#app-root{padding:18px}#app-root h2{margin:0 0 16px;font-size:18px}" +
                  "#app-root .cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(190px,1fr));gap:12px}" +
                  "#app-root .card{padding:16px;border:1px solid var(--border);border-radius:12px;background:var(--panel-2);box-shadow:var(--shadow)}" +
                  "#app-root .v{font-size:20px;font-weight:800;color:var(--accent)}",
            Js = """
                function renderData(data, ctx) {
                  var list = Array.isArray(data) ? data : (data.items || []);
                  ctx.container.querySelector('.cards').innerHTML = list.slice(0,12).map(function(x){
                    var v = x.current_price != null ? x.current_price : (x.value != null ? x.value : '');
                    return '<div class="card"><div>'+ctx.escape(String(x.name||x.id||'item'))+'</div>'+
                           '<div class="v">'+ctx.escape(String(v))+'</div></div>';
                  }).join('');
                }
                """
        }
    };

    private static AppManifest BuildList(string? url) => new()
    {
        AppId = "list",
        AppName = "Searchable List",
        Theme = "nord",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = url ?? "https://hacker-news.firebaseio.com/v0/topstories.json",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><input id='f' placeholder='Filter items…'><div class='items'></div></div>",
            Css = "#app-root{padding:16px}#app-root input{width:100%;padding:9px;border:1px solid var(--border);border-radius:8px;margin-bottom:10px}" +
                  "#app-root .item{padding:8px 10px;border-bottom:1px solid var(--border)}",
            Js = """
                function renderData(data, ctx) {
                  var list = Array.isArray(data) ? data : [];
                  var f = ctx.container.querySelector('#f'), box = ctx.container.querySelector('.items');
                  function draw(){ box.innerHTML = list.filter(function(v){return String(v).indexOf(f.value)>=0;})
                    .slice(0,50).map(function(v){return '<div class="item">'+ctx.escape(String(v))+'</div>';}).join(''); }
                  f.oninput = draw; draw();
                }
                """
        }
    };

    private static AppManifest BuildMetalPruta(string symbol, string metalHe, string url) => new()
    {
        AppId = symbol.Replace("=", "-").ToLowerInvariant(), AppName = metalHe + " · שווה פרוטה", Theme = "aurora",
        DataSource = new DataSourceSpec { Type = "JSON_API", Url = url, SelectorOrRegex = string.Empty },
        Ui = new UiSpec
        {
            Html = """
                <div id='app-root'><h2 id='title'></h2>
                <div class='inputs'><label>USD/ILS <input id='fx' type='number' step='0.0001' value='3.3124'></label>
                <label>מע"מ % <input id='vat' type='number' step='0.5' value='18'></label>
                <label>עמלת קנייה ₪/גרם <input id='fee' type='number' step='0.1' value='2.5'></label></div>
                <div id='rows'></div><p class='note'>העמלה והמע"מ הם הנחות הניתנות לעריכה — לא נתוני שוק.</p></div>
                """,
            Css = """
                #app-root{padding:22px}#app-root h2{color:var(--accent);margin:0 0 14px}
                #app-root .inputs{display:flex;gap:12px;flex-wrap:wrap;margin-bottom:16px}
                #app-root label{font-size:11px;color:var(--muted)}#app-root input{display:block;width:120px;padding:7px;margin-top:4px;border:1px solid var(--border);border-radius:8px}
                #app-root .row{display:flex;justify-content:space-between;padding:9px 10px;border-bottom:1px solid var(--border);font-size:13px}
                #app-root .row b{color:var(--accent)}#app-root .note{font-size:10px;color:var(--muted);margin-top:14px}
                """,
            Js = "var METAL=" + System.Text.Json.JsonSerializer.Serialize(metalHe) + ";\n" + """
                var PRICE=null;
                function draw(){
                  if(PRICE===null)return;
                  var fx=Number(document.getElementById('fx').value)||0;
                  var vat=Number(document.getElementById('vat').value)||0;
                  var fee=Number(document.getElementById('fee').value)||0;
                  var gramUsd=PRICE/31.1034768, gramIls=gramUsd*fx, pruta=gramIls/40;
                  var prutaVat=pruta*(1+vat/100), withFee=(pruta+fee/40)*(1+vat/100);
                  var rows=[
                    ['שווי אונקיה (USD)',PRICE.toFixed(2)+' $'],
                    ['גרם '+METAL+' (USD)',gramUsd.toFixed(4)+' $'],
                    ['גרם '+METAL+' (₪)',gramIls.toFixed(3)+' ₪'],
                    ['שווה פרוטה (1/40 גרם)',pruta.toFixed(4)+' ₪'],
                    ['שווה פרוטה עם מע"מ',prutaVat.toFixed(4)+' ₪'],
                    ['שווה פרוטה עם מע"מ + עמלת קנייה',withFee.toFixed(4)+' ₪']
                  ];
                  document.getElementById('rows').innerHTML=rows.map(function(r){
                    return '<div class="row"><span>'+ctxEscape(r[0])+'</span><b>'+ctxEscape(r[1])+'</b></div>';
                  }).join('');
                }
                function ctxEscape(v){return String(v);}
                function renderData(data,ctx){
                  var r=data&&data.chart&&data.chart.result&&data.chart.result[0];
                  if(!r){document.getElementById('rows').textContent='No quote';return;}
                  PRICE=Number(r.meta.regularMarketPrice||0);
                  document.getElementById('title').textContent=METAL+' · שווי שוק + פרוטה';
                  ['fx','vat','fee'].forEach(function(id){document.getElementById(id).addEventListener('input',draw);});
                  draw();
                }
                """
        }
    };

    private static AppManifest BuildMetalRatio() => new()
    {
        AppId = "metal-ratio", AppName = "Gold / Silver Ratio", Theme = "nord",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = "https://query1.finance.yahoo.com/v7/finance/spark?symbols=GC=F,SI=F&range=1d&interval=5m",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Gold / Silver</h2><div id='rows'></div></div>",
            Css = "#app-root{padding:22px}#app-root .row{display:flex;justify-content:space-between;padding:10px;border-bottom:1px solid var(--border)}#app-root b{color:var(--accent)}",
            Js = """
                function renderData(data,ctx){
                  var out={};(data.spark.result||[]).forEach(function(r){
                    var m=r.response&&r.response[0]&&r.response[0].meta;if(m)out[r.symbol]=m.regularMarketPrice;});
                  var gold=out['GC=F']||0,silver=out['SI=F']||0;
                  var rows=[['Gold (USD/ozt)',gold.toFixed(2)],['Silver (USD/ozt)',silver.toFixed(3)],
                    ['Gold / Silver ratio',(silver?gold/silver:0).toFixed(2)],
                    ['Gold per gram',(gold/31.1034768).toFixed(2)+' $'],
                    ['Silver per gram',(silver/31.1034768).toFixed(4)+' $']];
                  ctx.container.querySelector('#rows').innerHTML=rows.map(function(r){
                    return '<div class="row"><span>'+ctx.escape(r[0])+'</span><b>'+ctx.escape(r[1])+'</b></div>';}).join('');
                }
                """
        }
    };

    private static AppManifest BuildBtcInSilver() => new()
    {
        AppId = "btc-in-silver", AppName = "BTC in Silver Grams", Theme = "cyberpunk",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = "https://query1.finance.yahoo.com/v7/finance/spark?symbols=BTC-USD,SI=F&range=1d&interval=5m",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>1 BTC = ? grams of silver</h2><div id='rows'></div></div>",
            Css = "#app-root{padding:22px}#app-root .row{display:flex;justify-content:space-between;padding:10px;border-bottom:1px solid var(--border)}#app-root b{color:var(--accent)}",
            Js = """
                function renderData(data,ctx){
                  var out={};(data.spark.result||[]).forEach(function(r){
                    var m=r.response&&r.response[0]&&r.response[0].meta;if(m)out[r.symbol]=m.regularMarketPrice;});
                  var btc=out['BTC-USD']||0,silver=out['SI=F']||0,gram=silver/31.1034768;
                  var rows=[['BTC (USD)',btc.toFixed(2)],['Silver (USD/ozt)',silver.toFixed(3)],
                    ['Silver per gram',gram.toFixed(4)+' $'],
                    ['1 BTC in silver grams',(gram?btc/gram:0).toFixed(2)+' g'],
                    ['1 BTC in silver ounces',(silver?btc/silver:0).toFixed(2)+' ozt']];
                  ctx.container.querySelector('#rows').innerHTML=rows.map(function(r){
                    return '<div class="row"><span>'+ctx.escape(r[0])+'</span><b>'+ctx.escape(r[1])+'</b></div>';}).join('');
                }
                """
        }
    };

    private static AppManifest BuildVatFx() => new()
    {
        AppId = "vat-fx", AppName = "USD → ILS + VAT", Theme = "browser",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/ILS=X?range=1d&interval=5m",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>USD → ILS + מע\"מ</h2><label>USD <input id='usd' type='number' step='1' value='100'></label><label>מע\"מ % <input id='vat' type='number' step='0.5' value='18'></label><div id='rows'></div></div>",
            Css = "#app-root{padding:22px}#app-root label{font-size:11px;color:var(--muted);margin-right:10px}#app-root input{width:110px;padding:7px;margin:4px 0 14px;border:1px solid var(--border);border-radius:8px}#app-root .row{display:flex;justify-content:space-between;padding:9px;border-bottom:1px solid var(--border)}#app-root b{color:var(--accent)}",
            Js = """
                var RATE=null;
                function draw(){
                  if(RATE===null)return;
                  var usd=Number(document.getElementById('usd').value)||0;
                  var vat=Number(document.getElementById('vat').value)||0;
                  var base=usd*RATE, tax=base*vat/100;
                  var rows=[['USD/ILS',RATE.toFixed(4)],''];

                  function row(a,b){return '<div class="row"><span>'+ctx.escape(a)+'</span><b>'+ctx.escape(b)+'</b></div>';}
                  document.getElementById('rows').innerHTML=
                    row('USD/ILS',RATE.toFixed(4))+row('סכום ב₪',base.toFixed(2)+' ₪')+
                    row('מע"מ ('+vat+'%)',tax.toFixed(2)+' ₪')+row('סה"כ',(base+tax).toFixed(2)+' ₪');
                }
                function renderData(data,ctx){
                  var r=data&&data.chart&&data.chart.result&&data.chart.result[0];
                  if(!r){ctx.container.querySelector('#rows').textContent='No rate';return;}
                  RATE=Number(r.meta.regularMarketPrice||0);
                  ['usd','vat'].forEach(function(id){document.getElementById(id).addEventListener('input',draw);});
                  draw();
                }
                """
        }
    };

    private static AppManifest BuildCryptoPulse() => new()
    {
        AppId = "crypto-pulse-instinct", AppName = "CryptoPulse", Theme = "midnight",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_MULTI",
            Url = """
                ["https://api.coingecko.com/api/v3/coins/markets?vs_currency=usd&order=market_cap_desc&per_page=50&page=1&sparkline=true&price_change_percentage=24h,7d","https://api.coingecko.com/api/v3/coins/bitcoin/market_chart?vs_currency=usd&days=30","https://api.coingecko.com/api/v3/coins/ethereum/market_chart?vs_currency=usd&days=30"]
                """,
            RefreshIntervalSec = 60
        },
        Ui = new UiSpec
        {
            Html = """
                <div id='app-root'><div class='head'><h2>CryptoPulse</h2><span id='updated'>Loading live data…</span></div>
                <div class='stats' id='stats'><div class='skeleton'></div><div class='skeleton'></div><div class='skeleton'></div></div>
                <div class='grid'><div class='card'><h3>Top movers</h3><div id='table' class='skeleton'></div></div>
                <div class='card'><h3 id='detailTitle'>Select a coin</h3><div id='detail' class='skeleton'></div></div></div>
                <div class='card'><h3>Correlation · top 12</h3><div id='corr' class='skeleton'></div></div></div>
                """,
            Css = """
                #app-root{padding:20px;background:linear-gradient(135deg,#0b1020,#141b34);color:#e8eefb;min-height:100%}
                #app-root h2,#app-root h3{margin:0 0 10px}#app-root .head{display:flex;justify-content:space-between;align-items:center}
                #app-root #updated{font:11px Consolas,monospace;color:#8b9ab3}
                #app-root .stats{display:flex;gap:10px;margin:14px 0}
                #app-root .stat{flex:1;background:rgba(255,255,255,.05);border-radius:12px;padding:12px}
                #app-root .stat b{display:block;font-size:20px;color:#5b8cff}
                #app-root .grid{display:grid;grid-template-columns:1.2fr .8fr;gap:14px}
                #app-root .card{background:rgba(255,255,255,.05);border:1px solid rgba(255,255,255,.08);border-radius:14px;padding:14px;margin-bottom:14px}
                #app-root table{width:100%;border-collapse:collapse;font-size:12px}
                #app-root th{cursor:pointer;text-align:left;color:#8b9ab3;padding:6px;border-bottom:1px solid rgba(255,255,255,.1)}
                #app-root td{padding:6px;border-bottom:1px solid rgba(255,255,255,.06)}#app-root tr{cursor:pointer}
                #app-root .up{color:#34d399}#app-root .down{color:#fb7185}
                #app-root .skeleton{height:90px;border-radius:10px;background:linear-gradient(90deg,#1b2440,#26324f,#1b2440);background-size:200% 100%;animation:sk 1.2s infinite}
                @keyframes sk{to{background-position:-200% 0}}
                #app-root .heat{display:grid;grid-template-columns:repeat(12,1fr);gap:2px;font-size:8px}
                #app-root .heat div{height:18px;display:grid;place-items:center;border-radius:3px}
                """,
            Js = """
                var MARKETS=null,HIST={},SORT='market_cap',DESC=true,SELECTED=null;
                function esc(v){return ctx.escape(v);}
                function sparkline(arr,w,h){
                  if(!arr||!arr.length)return '';
                  var min=Math.min.apply(null,arr),max=Math.max.apply(null,arr),span=(max-min)||1;
                  var pts=arr.map(function(v,i){return (i/(arr.length-1))*w+','+(h-((v-min)/span)*h);}).join(' ');
                  return '<svg width="'+w+'" height="'+h+'"><polyline fill="none" stroke="#5b8cff" stroke-width="1.5" points="'+pts+'"/></svg>';
                }
                function corr(a,b){
                  var n=Math.min(a.length,b.length);if(n<3)return 0;
                  var ma=0,mb=0;for(var i=0;i<n;i++){ma+=a[i];mb+=b[i];}ma/=n;mb/=n;
                  var x=0,y=0,z=0;for(var j=0;j<n;j++){var da=a[j]-ma,db=b[j]-mb;x+=da*db;y+=da*da;z+=db*db;}
                  return (y&&z)?x/Math.sqrt(y*z):0;
                }
                function drawTable(){
                  var rows=(MARKETS||[]).slice().sort(function(a,b){
                    var av=a[SORT]||0,bv=b[SORT]||0;return DESC?bv-av:av-bv;});
                  var h='<table><tr><th data-s="current_price">Price</th><th data-s="price_change_percentage_24h">24h</th><th data-s="market_cap">Cap</th><th>7d</th></tr>';
                  rows.slice(0,20).forEach(function(c){
                    var ch=c.price_change_percentage_24h||0;
                    h+='<tr data-id="'+esc(c.id)+'"><td>'+esc(c.symbol.toUpperCase())+' '+esc((c.current_price||0).toFixed(2))+'</td>'+
                       '<td class="'+(ch>=0?'up':'down')+'">'+esc(ch.toFixed(2))+'%</td>'+
                       '<td>'+esc(((c.market_cap||0)/1e9).toFixed(1))+'B</td><td>'+
                       sparkline(c.sparkline_in_7d&&c.sparkline_in_7d.price,60,20)+'</td></tr>';
                  });
                  document.getElementById('table').innerHTML=h+'</table>';
                  document.querySelectorAll('#table th').forEach(function(th){th.onclick=function(){SORT=th.dataset.s;DESC=!DESC;drawTable();};});
                  document.querySelectorAll('#table tr[data-id]').forEach(function(tr){tr.onclick=function(){selectCoin(tr.dataset.id);};});
                }
                function selectCoin(id){
                  SELECTED=id;var c=(MARKETS||[]).find(function(x){return x.id===id;});if(!c)return;
                  document.getElementById('detailTitle').textContent=c.name+' · detail';
                  var arr=(c.sparkline_in_7d&&c.sparkline_in_7d.price)||[];
                  var min=Math.min.apply(null,arr),max=Math.max.apply(null,arr),dd=0,peak=arr[0]||0;
                  arr.forEach(function(v){if(v>peak)peak=v;if(peak)dd=Math.min(dd,(v-peak)/peak);});
                  var hist=HIST[id];
                  var body=hist&&hist.prices?sparkline(hist.prices.map(function(p){return p[1];}),420,120):sparkline(arr,420,120);
                  document.getElementById('detail').innerHTML=body+
                    '<div>Min '+esc(min.toFixed(2))+' · Max '+esc(max.toFixed(2))+' · Drawdown '+esc((dd*100).toFixed(2))+'%</div>'+
                    '<div>Volume bars</div>'+sparkline((MARKETS||[]).slice(0,10).map(function(x){return x.total_volume||0;}),420,40);
                }
                function drawCorr(){
                  var top=(MARKETS||[]).slice(0,12);
                  var series=top.map(function(c){return c.sparkline_in_7d&&c.sparkline_in_7d.price?c.sparkline_in_7d.price.filter(function(_,i){return i%24===0;}):[];});
                  var h='<div class="heat">';
                  series.forEach(function(a,i){series.forEach(function(b,j){var v=corr(a,b);h+='<div title="'+esc(top[i].symbol)+' / '+esc(top[j].symbol)+'" style="background:rgba(91,140,255,'+Math.abs(v).toFixed(2)+')">'+v.toFixed(1)+'</div>';});});
                  document.getElementById('corr').innerHTML=h+'</div>';
                }
                function draw(){
                  if(!MARKETS)return;
                  document.getElementById('updated').textContent='Updated '+new Date().toLocaleTimeString();
                  document.getElementById('stats').innerHTML=
                    '<div class="stat"><b>'+MARKETS.length+'</b>coins tracked</div>'+
                    '<div class="stat"><b>'+esc((MARKETS[0]&&MARKETS[0].current_price||0).toFixed(2))+'</b>top price USD</div>'+
                    '<div class="stat"><b>'+esc((MARKETS[0]&&MARKETS[0].price_change_percentage_24h||0).toFixed(2))+'%</b>top 24h</div>';
                  drawTable();drawCorr();if(SELECTED)selectCoin(SELECTED);
                }
                function renderData(data,ctx){
                  (data||[]).forEach(function(x){
                    var u=x.url||'';
                    if(u.indexOf('/coins/markets')>=0)MARKETS=x.data;
                    else if(u.indexOf('bitcoin/market_chart')>=0)HIST.bitcoin=x.data;
                    else if(u.indexOf('ethereum/market_chart')>=0)HIST.ethereum=x.data;
                  });
                  if(!MARKETS){document.getElementById('table').innerHTML='Rate limited — retry shortly.';return;}
                  draw();
                }
                function onError(err,ctx){document.getElementById('table').innerHTML='Live feed unavailable: '+ctx.escape(err.message||String(err))+' — Retry';}
                """
        }
    };

    private static AppManifest BuildQuakeWatch() => new()
    {
        AppId = "quake-watch", AppName = "QuakeWatch", Theme = "aurora",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_MULTI",
            Url = """
                ["https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_week.geojson","https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_day.geojson"]
                """,
            RefreshIntervalSec = 60
        },
        Ui = new UiSpec
        {
            Html = """
                <div id='app-root'><div class='head'><h2>QuakeWatch</h2><span id='updated'>Loading live feed…</span></div>
                <div class='stats' id='stats'><div class='skeleton'></div><div class='skeleton'></div><div class='skeleton'></div></div>
                <div class='grid'><div class='card'><h3>World projection</h3><div id='map' class='skeleton'></div></div>
                <div class='card'><h3>Timeline + magnitude filter</h3><label>Min magnitude <input id='minmag' type='range' min='0' max='7' step='0.5' value='0'></label><div id='timeline'></div></div></div>
                <div class='grid'><div class='card'><h3>Strongest 10</h3><div id='top'></div></div>
                <div class='card'><h3>Magnitude vs depth</h3><div id='scatter'></div><div id='donut'></div></div></div></div>
                """,
            Css = """
                #app-root{padding:20px;background:#07121c;color:#d8f3f7;min-height:100%}
                #app-root h2,#app-root h3{margin:0 0 10px}#app-root h2{color:#22d3ee}
                #app-root #updated{font:11px Consolas,monospace;color:#7fb0bd}
                #app-root .head{display:flex;justify-content:space-between}
                #app-root .stats{display:flex;gap:10px;margin:14px 0}
                #app-root .stat{flex:1;background:rgba(34,211,238,.08);border:1px solid rgba(34,211,238,.2);border-radius:12px;padding:12px}
                #app-root .stat b{display:block;font-size:20px;color:#22d3ee}
                #app-root .grid{display:grid;grid-template-columns:1.2fr .8fr;gap:14px}
                #app-root .card{background:rgba(34,211,238,.05);border:1px solid rgba(34,211,238,.18);border-radius:14px;padding:14px;margin-bottom:14px}
                #app-root .item{padding:6px 0;border-bottom:1px solid rgba(34,211,238,.15);font-size:12px}
                #app-root .bar{height:10px;background:#22d3ee;margin:2px;border-radius:2px}
                #app-root .skeleton{height:120px;background:linear-gradient(90deg,#0d1b26,#163141,#0d1b26);background-size:200% 100%;animation:sk 1.2s infinite;border-radius:10px}
                @keyframes sk{to{background-position:-200% 0}}
                """,
            Js = """
                var QUAKES=[];
                function esc(v){return ctx.escape(v);}
                function project(lon,lat,w,h){return [(lon+180)/360*w,(90-lat)/180*h];}
                function drawMap(){
                  var w=520,h=260,s='<svg width="100%" viewBox="0 0 '+w+' '+h+'"><rect width="'+w+'" height="'+h+'" fill="#0d1b26"/>';
                  for(var lon=-180;lon<=180;lon+=30){var x=(lon+180)/360*w;s+='<line x1="'+x+'" y1="0" x2="'+x+'" y2="'+h+'" stroke="#1e4352"/>';}
                  for(var lat=-90;lat<=90;lat+=30){var y=(90-lat)/180*h;s+='<line x1="0" y1="'+y+'" x2="'+w+'" y2="'+y+'" stroke="#1e4352"/>';}
                  QUAKES.forEach(function(q){
                    var c=q.geometry&&q.geometry.coordinates||[];if(c.length<2)return;
                    var p=project(c[0],c[1],w,h),m=q.properties.mag||0,d=c[2]||0;
                    var r=Math.max(2,Math.min(9,m*1.4)),color=d>300?'#fb7185':d>70?'#fbbf24':'#22d3ee';
                    s+='<circle cx="'+p[0]+'" cy="'+p[1]+'" r="'+r+'" fill="'+color+'" opacity=".75"><title>'+ctx.escape(q.properties.place||'quake')+' M'+m+'</title></circle>';
                  });
                  document.getElementById('map').innerHTML=s+'</svg>';
                }
                function drawTimeline(){
                  var min=Number(document.getElementById('minmag').value)||0;
                  var by={};QUAKES.forEach(function(q){if((q.properties.mag||0)<min)return;
                    var day=new Date(q.properties.time).toISOString().slice(0,10);by[day]=(by[day]||0)+1;});
                  var h='';Object.keys(by).sort().forEach(function(d){h+='<div class="bar" style="width:'+Math.min(100,by[d]*8)+'%" title="'+d+': '+by[d]+'"></div>';});
                  document.getElementById('timeline').innerHTML=h||'No quakes above filter.';
                }
                function drawTop(){
                  var top=QUAKES.slice().sort(function(a,b){return (b.properties.mag||0)-(a.properties.mag||0);}).slice(0,10);
                  document.getElementById('top').innerHTML=top.map(function(q){
                    return '<div class="item">M'+ctx.escape((q.properties.mag||0).toFixed(1))+' · '+ctx.escape(q.properties.place||'unknown')+
                      (q.properties.tsunami?' · 🌊 tsunami':'')+'</div>';}).join('');
                }
                function drawScatter(){
                  var w=400,h=200,s='<svg width="100%" viewBox="0 0 '+w+' '+h+'"><rect width="'+w+'" height="'+h+'" fill="#0d1b26"/>';
                  QUAKES.forEach(function(q){var c=q.geometry.coordinates,m=q.properties.mag||0,d=c[2]||0;
                    var x=((m/8)*w)||0,y=(1-Math.min(1,d/700))*h;s+='<circle cx="'+x+'" cy="'+y+'" r="2" fill="#a78bfa" opacity=".7"/>';});
                  document.getElementById('scatter').innerHTML=s+'</svg>';
                  var bands=[0,0,0,0];QUAKES.forEach(function(q){var m=q.properties.mag||0;bands[m<2?0:m<4?1:m<6?2:3]++;});
                  var total=QUAKES.length||1,p1=bands[0]/total*100,p2=p1+bands[1]/total*100,p3=p2+bands[2]/total*100;
                  document.getElementById('donut').innerHTML='<div style="width:120px;height:120px;border-radius:50%;background:conic-gradient(#22d3ee 0 '+p1+'%,#a78bfa '+p1+'% '+p2+'%,#fbbf24 '+p2+'% '+p3+'%,#fb7185 '+p3+'% 100%)"></div>'+
                    '<div style="font-size:11px">Bands: &lt;2 · 2-4 · 4-6 · 6+</div>';
                }
                function renderData(data,ctx){
                  var week=(data||[]).find(function(x){return (x.url||'').indexOf('all_week')>=0;});
                  QUAKES=(week&&week.data&&week.data.features)||[];
                  if(!QUAKES.length){document.getElementById('map').innerHTML='Feed unavailable — retry shortly.';return;}
                  document.getElementById('updated').textContent='Updated '+new Date().toLocaleTimeString();
                  var mags=QUAKES.map(function(q){return q.properties.mag||0;});
                  var strongest=Math.max.apply(null,mags);
                  document.getElementById('stats').innerHTML=
                    '<div class="stat"><b>'+QUAKES.length+'</b>this week</div><div class="stat"><b>M'+strongest.toFixed(1)+'</b>strongest</div>'+
                    '<div class="stat"><b>'+esc((mags.reduce(function(a,b){return a+b;},0)/mags.length).toFixed(2))+'</b>avg mag</div>';
                  drawMap();drawTimeline();drawTop();drawScatter();
                  document.getElementById('minmag').addEventListener('input',drawTimeline);
                }
                function onError(err,ctx){document.getElementById('map').innerHTML='USGS feed unavailable: '+ctx.escape(err.message||String(err))+' — Retry';}
                """
        }
    };

    private static AppManifest BuildWeatherLens() => new()
    {
        AppId = "weather-lens", AppName = "WeatherLens", Theme = "light",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_MULTI",
            Url = """
                ["https://api.open-meteo.com/v1/forecast?latitude=32.08,48.8566,40.7128,51.5074,35.6762,-33.8688&longitude=34.78,2.3522,-74.0060,-0.1276,139.6503,151.2093&current=temperature_2m,wind_speed_10m,uv_index&hourly=temperature_2m,precipitation_probability&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset&timezone=auto&forecast_days=7","https://geocoding-api.open-meteo.com/v1/search?name=Tel%20Aviv&count=5&language=en&format=json"]
                """,
            RefreshIntervalSec = 60
        },
        Ui = new UiSpec
        {
            Html = """
                <div id='app-root'><div class='head'><h2>WeatherLens</h2><span id='updated'>Loading forecast…</span></div>
                <div class='search'><input id='citySearch' placeholder='Filter cities (preset list, max 6)…'><span id='hints'></span></div>
                <div class='cards' id='cards'><div class='skeleton'></div><div class='skeleton'></div><div class='skeleton'></div></div>
                <div class='grid'><div class='card'><h3>7-day temperature</h3><div id='lines'></div><div id='legend'></div></div>
                <div class='card'><h3>Precipitation probability</h3><div id='bars'></div></div></div>
                <div class='card'><h3 id='focusTitle'>City focus</h3><div id='hourly'></div><div id='arc'></div></div>
                <div class='card'><h3>Best day outside</h3><div id='rank'></div></div></div>
                """,
            Css = """
                #app-root{padding:20px;min-height:100%;background:linear-gradient(135deg,#e8f4ff,#f7fbff);color:#202124}
                #app-root h2,#app-root h3{margin:0 0 10px}#app-root .head{display:flex;justify-content:space-between}
                #app-root #updated{font:11px Consolas,monospace;color:#5f6368}
                #app-root .search{margin:12px 0}#app-root input{padding:8px;border:1px solid #d8e0ee;border-radius:9px;width:280px}
                #app-root #hints{font-size:10px;color:#5f6368;margin-left:10px}
                #app-root .cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(170px,1fr));gap:10px}
                #app-root .wcard{background:rgba(255,255,255,.65);backdrop-filter:blur(8px);border:1px solid rgba(255,255,255,.8);border-radius:14px;padding:12px;cursor:pointer}
                #app-root .wcard b{font-size:22px;color:#1a73e8}#app-root .grid{display:grid;grid-template-columns:1.3fr .7fr;gap:14px}
                #app-root .card{background:rgba(255,255,255,.6);backdrop-filter:blur(8px);border:1px solid rgba(255,255,255,.8);border-radius:14px;padding:14px;margin-top:14px}
                #app-root .bar{height:10px;background:#1a73e8;margin:2px;border-radius:2px}
                #app-root .rank{display:flex;justify-content:space-between;padding:6px;border-bottom:1px solid #d8e0ee;font-size:12px}
                #app-root .skeleton{height:80px;border-radius:12px;background:linear-gradient(90deg,#e8eef8,#fff,#e8eef8);background-size:200% 100%;animation:sk 1.2s infinite}
                @keyframes sk{to{background-position:-200% 0}}
                """,
            Js = """
                var CITIES=[],NAMES=['Tel Aviv','Paris','New York','London','Tokyo','Sydney'],FOCUS=0,HIDE={};
                function esc(v){return ctx.escape(v);}
                function drawCards(){
                  var q=(document.getElementById('citySearch').value||'').toLowerCase();
                  document.getElementById('cards').innerHTML=CITIES.map(function(c,i){
                    if(NAMES[i].toLowerCase().indexOf(q)<0)return '';
                    return '<div class="wcard" data-i="'+i+'"><strong>'+esc(NAMES[i])+'</strong><br><b>'+esc((c.current&&c.current.temperature_2m||0).toFixed(1))+'°</b>'+
                      '<div style="font-size:11px">wind '+esc((c.current&&c.current.wind_speed_10m||0).toFixed(0))+' km/h · UV '+esc(c.current&&c.current.uv_index||0)+'</div></div>';
                  }).join('')||'No matching preset city.';
                  document.querySelectorAll('.wcard').forEach(function(el){el.onclick=function(){FOCUS=Number(el.dataset.i);drawFocus();};});
                }
                function drawLines(){
                  var w=500,h=160,s='<svg width="100%" viewBox="0 0 '+w+' '+h+'"><rect width="'+w+'" height="'+h+'" fill="#fff"/>';
                  CITIES.forEach(function(c,i){
                    if(HIDE[i])return;
                    var arr=(c.daily&&c.daily.temperature_2m_max)||[],min=Math.min.apply(null,arr),max=Math.max.apply(null,arr),span=(max-min)||1;
                    var pts=arr.map(function(v,j){return (j/(arr.length-1||1))*w+','+(h-((v-min)/span)*h);}).join(' ');
                    s+='<polyline fill="none" stroke="hsl('+(i*60)+',70%,45%)" stroke-width="2" points="'+pts+'"/>';
                  });
                  document.getElementById('lines').innerHTML=s+'</svg>';
                  document.getElementById('legend').innerHTML=NAMES.map(function(n,i){
                    return '<button data-lg="'+i+'" style="border:0;background:none;cursor:pointer;color:hsl('+(i*60)+',70%,45%);font-size:11px">'+(HIDE[i]?'○':'●')+n+'</button>';
                  }).join(' ');
                  document.querySelectorAll('[data-lg]').forEach(function(b){b.onclick=function(){var i=Number(b.dataset.lg);HIDE[i]=!HIDE[i];drawLines();};});
                }
                function drawBars(){
                  var arr=CITIES[0]&&CITIES[0].daily&&CITIES[0].daily.precipitation_probability_max||[];
                  document.getElementById('bars').innerHTML=arr.map(function(v){return '<div class="bar" style="width:'+v+'%" title="'+v+'%"></div>';}).join('');
                }
                function drawFocus(){
                  var c=CITIES[FOCUS];if(!c)return;
                  document.getElementById('focusTitle').textContent=NAMES[FOCUS]+' · next 24h';
                  var arr=(c.hourly&&c.hourly.temperature_2m||[]).slice(0,24);
                  var min=Math.min.apply(null,arr),max=Math.max.apply(null,arr),span=(max-min)||1;
                  var pts=arr.map(function(v,j){return (j/23)*500+','+(120-((v-min)/span)*100);}).join(' ');
                  var rise=(c.daily&&c.daily.sunrise&&c.daily.sunrise[0]||'').slice(-5),set=(c.daily&&c.daily.sunset&&c.daily.sunset[0]||'').slice(-5);
                  document.getElementById('hourly').innerHTML='<svg width="100%" viewBox="0 0 500 130"><polyline fill="none" stroke="#1a73e8" stroke-width="2" points="'+pts+'"/></svg>';
                  document.getElementById('arc').innerHTML='<div style="font-size:12px">Sunrise '+esc(rise)+' · Sunset '+esc(set)+'</div>';
                }
                function drawRank(){
                  var scored=CITIES.map(function(c,i){
                    var t=(c.current&&c.current.temperature_2m||0),rain=(c.daily&&c.daily.precipitation_probability_max||[])[0]||0,
                        wind=(c.current&&c.current.wind_speed_10m||0);
                    return {i:i,score:20-Math.abs(t-22)-rain*0.2-wind*0.1};
                  }).sort(function(a,b){return b.score-a.score;});
                  document.getElementById('rank').innerHTML=scored.map(function(x){
                    return '<div class="rank"><span>'+esc(NAMES[x.i])+'</span><b>'+esc(x.score.toFixed(1))+'</b></div>';}).join('');
                }
                function renderData(data,ctx){
                  var forecast=(data||[]).find(function(x){return (x.url||'').indexOf('/v1/forecast')>=0;});
                  var geo=(data||[]).find(function(x){return (x.url||'').indexOf('geocoding')>=0;});
                  CITIES=forecast&&Array.isArray(forecast.data)?forecast.data.slice(0,6):[];
                  if(!CITIES.length){document.getElementById('cards').innerHTML='Forecast unavailable — retry shortly.';return;}
                  if(geo&&geo.data&&geo.data.results)document.getElementById('hints').textContent='Geocoding hints: '+geo.data.results.map(function(r){return r.name;}).join(', ');
                  document.getElementById('updated').textContent='Updated '+new Date().toLocaleTimeString();
                  var avg=CITIES.reduce(function(a,c){return a+(c.current&&c.current.temperature_2m||0);},0)/CITIES.length;
                  document.getElementById('app-root').style.background=avg>25?'linear-gradient(135deg,#ffe8d6,#fff6e9)':avg<10?'linear-gradient(135deg,#dceeff,#f4faff)':'linear-gradient(135deg,#e8f4ff,#f7fbff)';
                  drawCards();drawLines();drawBars();drawFocus();drawRank();
                  document.getElementById('citySearch').addEventListener('input',drawCards);
                }
                function onError(err,ctx){document.getElementById('cards').innerHTML='Forecast unavailable: '+ctx.escape(err.message||String(err))+' — Retry';}
                """
        }
    };

    private const string NewsRegex = @"(?s)<item><title>(?<title>.*?)</title><link>(?<url>.*?)</link>.*?<pubDate>(?<date>.*?)</pubDate>.*?</item>";
    private const string VideoRegex = @"(?s)<entry>.*?<yt:videoId>(?<id>.*?)</yt:videoId>.*?<title>(?<title>.*?)</title>.*?<link rel=""alternate"" href=""(?<url>[^""]+)"".*?</entry>";

    private static AppManifest BuildStock() => new()
    {
        AppId = "stock-watch", AppName = "Stock Watch", Theme = "aurora",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = "https://query1.finance.yahoo.com/v8/finance/chart/AAPL?range=1d&interval=5m",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Yahoo Finance · AAPL</h2><div class='price'>—</div><div class='meta'></div></div>",
            Css = "#app-root{padding:26px}#app-root h2{margin:0 0 12px}#app-root .price{font-size:40px;font-weight:800;color:var(--accent)}#app-root .meta{color:var(--muted);margin-top:6px}",
            Js = """
                function renderData(data, ctx) {
                  var r = data && data.chart && data.chart.result && data.chart.result[0];
                  var m = r && r.meta;
                  if (!m) { ctx.container.querySelector('.price').textContent='No quote data'; return; }
                  var change = Number(m.regularMarketChangePercent || 0).toFixed(2);
                  ctx.container.querySelector('.price').textContent = m.currency + ' ' + Number(m.regularMarketPrice || 0).toFixed(2);
                  ctx.container.querySelector('.meta').textContent =
                    m.longName + ' · ' + (change >= 0 ? '+' : '') + change + '% · day ' +
                    Number(m.regularMarketDayLow || 0).toFixed(2) + '–' + Number(m.regularMarketDayHigh || 0).toFixed(2);
                }
                """
        }
    };

    private static AppManifest BuildNews() => new()
    {
        AppId = "tech-news", AppName = "Tech News", Theme = "browser",
        DataSource = new DataSourceSpec
        {
            Type = "HTML_REGEX",
            Url = "https://news.google.com/rss/search?q=technology&hl=en-US&gl=US&ceid=US:en",
            SelectorOrRegex = NewsRegex
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Technology headlines</h2><div class='items'></div></div>",
            Css = "#app-root{padding:22px}#app-root .item{padding:10px 0;border-bottom:1px solid var(--border)}#app-root a{color:var(--accent);font-weight:600}#app-root small{color:var(--muted)}",
            Js = """
                function renderData(data, ctx) {
                  var rows = (data && data.matches) || [];
                  ctx.container.querySelector('.items').innerHTML = rows.slice(0,20).map(function(m){
                    var g = m.groups || {};
                    return '<div class="item"><a href="'+ctx.escape(g.url||'#')+'" target="_blank" rel="noreferrer">'+ctx.escape(g.title||'')+'</a>'+
                           '<div><small>'+ctx.escape(g.date||'')+'</small></div></div>';
                  }).join('') || '<p>No headlines right now.</p>';
                }
                """
        }
    };

    private static AppManifest BuildGames() => new()
    {
        AppId = "game-releases", AppName = "PC Game Releases", Theme = "nord",
        DataSource = new DataSourceSpec
        {
            Type = "HTML_DOM",
            Url = "https://store.steampowered.com/search/?filter=popularcomingsoon",
            SelectorOrRegex = ".search_result_row"
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Popular upcoming on Steam</h2><div class='items'></div></div>",
            Css = "#app-root{padding:22px}#app-root .item{padding:9px 0;border-bottom:1px solid var(--border)}",
            Js = """
                function renderData(data, ctx) {
                  var rows = (data && data.items) || [];
                  ctx.container.querySelector('.items').innerHTML = rows.slice(0,25).map(function(x){
                    return '<div class="item">'+ctx.escape(String(x.text||'').replace(/\s+/g,' ').trim())+'</div>';
                  }).join('') || '<p>No upcoming games found.</p>';
                }
                """
        }
    };

    private static AppManifest BuildVideoFeed(string url, string channel) => new()
    {
        AppId = channel.ToLowerInvariant().Replace(" ", "-"),
        AppName = channel + " Videos",
        Theme = "cyberpunk",
        DataSource = new DataSourceSpec { Type = "HTML_REGEX", Url = url, SelectorOrRegex = VideoRegex },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><h2>Latest videos</h2><div class='items'></div></div>",
            Css = "#app-root{padding:22px}#app-root .item{padding:10px 0;border-bottom:1px solid var(--border)}#app-root a{color:var(--accent);font-weight:600}",
            Js = """
                function renderData(data, ctx) {
                  var rows = (data && data.matches) || [];
                  ctx.container.querySelector('.items').innerHTML = rows.slice(0,12).map(function(m){
                    var g = m.groups || {};
                    return '<div class="item"><a href="'+ctx.escape(g.url||'#')+'" target="_blank" rel="noreferrer">'+ctx.escape(g.title||'')+'</a></div>';
                  }).join('') || '<p>No videos found.</p>';
                }
                """
        }
    };

    private static AppManifest BuildWeather() => new()
    {
        AppId = "weather",
        AppName = "Weather Now",
        Theme = "light",
        DataSource = new DataSourceSpec
        {
            Type = "JSON_API",
            Url = "https://api.open-meteo.com/v1/forecast?latitude=32.08&longitude=34.78&current=temperature_2m,wind_speed_10m",
            SelectorOrRegex = string.Empty
        },
        Ui = new UiSpec
        {
            Html = "<div id='app-root'><div class='weather'>Loading…</div></div>",
            Css = "#app-root{padding:26px}#app-root .weather{font-size:34px;font-weight:800;color:var(--accent)}",
            Js = """
                function renderData(data, ctx) {
                  var c = data && data.current ? data.current : {};
                  ctx.container.querySelector('.weather').textContent =
                    (c.temperature_2m != null ? c.temperature_2m : '?') + '°C  ·  wind ' + (c.wind_speed_10m != null ? c.wind_speed_10m : '?') + ' km/h';
                }
                """
        }
    };
}
