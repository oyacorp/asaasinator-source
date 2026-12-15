# Bridge API v1

One contract for both hosts. The shell sends JSON strings with `window.external.sendMessage(raw)` and receives them through `window.external.receiveMessage(fn)`. Every message has `type` and `requestId`. A host reply carries the same `requestId`; unsolicited events have none. The desktop (Photino, `Program.cs`) provides `window.external` natively. Android provides it with `shared/bridge/asa-android-shim.js`.

A host must answer an unsupported type with `{type:"error", requestId, success:false, error:"..."}`.

## Core (both hosts)

| JS to host | Payload | Host reply |
| --- | --- | --- |
| `models` | none | `models` {free, paid, all[]} |
| `generate` | prompt, modelId, apiKey (desktop only) | `generateResult` {success, manifest, error} |
| `fetch` | dataSource {type,url,selectorOrRegex}, appId | `fetchResult` {success, data, error} |
| `appList` | none | `appList` {apps:[{name,displayName,tier,uri}]} |
| `appSave` | manifest, name, tier | `appSaved` {success, app, uri} |
| `appOpen` | uri (`asaasinator://name.faketld`) | `appResolved` {success, manifest} |
| `appDelete` | name | `appDeleted`, `appList` |
| `appExport` | manifest, name, tier | `appExportResult` {success, json, fileName} |
| `appInspect` | json | `packagePreview` {preview} |
| `appImport` | json | `appImported` {success, manifest, app, uri} |
| `settingsGet` / `settingsSet` | key, value | `settings` {values} |
| `setTheme` | theme | none |
| `ping` | none | `pong` |

Host to shell, at startup: `hostReady` {providers[], plugins[], theme, defaultLaunch, appControlsThemeDefault, mountMode, streaming, host:"desktop"|"android", bridgeVersion, capabilities, brand:{productName, osName}}. `appControlsThemeDefault` is `off` for the OS/Android-shell build and `on` for software builds; the user can override it with the `appControlsTheme` setting where the control is shown. On Android the host sends it after the shim posts `__shimReady`.

Other desktop messages in docs/FULL_DOCS.md section 10 stay desktop-only (browser*, plugins, analytics, payments, theme studio, feeds, wizard). Android answers them with the `error` reply.

## Saved workspaces (.asaworkspace)

| JS to host | Payload | Host reply |
| --- | --- | --- |
| `workspaceList` | none | `workspaceList` {workspaces[]} |
| `workspaceSave` | workspace {format,version,name,entries,windowMode,homeScreen,theme,positions,autosave} | `workspaceSaved` {success,workspace,error} |
| `workspaceDelete` | name | `workspaceDeleted` {success,error} |
| `workspaceImport` | json | `workspaceImported` {success,workspace,error} |
| `workspaceExport` | name | `workspaceExported` {success,json,fileName,error} |

A workspace stores app URIs (`asaasinator://...`) and http(s) web tabs, the multitasking mode, home screen, theme and per-window positions. Both hosts validate format/version, name length, entry count (≤50), schemes and URL length. Generated apps cannot reach these messages. `workspaceAutosave` is a shell setting; when on, the current workspace is saved after instance/window changes.

## Shell features added after v1 (both hosts)

| JS to host | Payload | Host reply | Android |
| --- | --- | --- | --- |
| `themeList` | none | `themeList` {themes[], current} | Implemented; built-in themes are read-only, custom themes are stored locally |
| `themeSave` | theme {id,name,tokens} | `themeSaved` {success,theme,error} + `themeList` broadcast | Implemented with validation; built-in ids rejected |
| `themeDelete` | id | `themeDeleted` {success,error} + broadcast | Implemented; built-in ids rejected |
| `themeDuplicate` | id, name? | `themeDuplicated` {success,theme,error} + broadcast | Implemented; works from built-ins |
| `devFsState` | none | `devFsState` {enabled:false,root:""} | Not supported: always off |
| `devFsEnable` / `devFsChooseRoot` / `devFsRead` / `devFsWrite` / `devFsList` | varies | same reply type with {success:false,error} | Not supported; clean denial, no generic bridge error |
| `devFsDisable` | none | `devFsDisable` {success:true,enabled:false} | No-op |

`hostReady` also carries `defaultLaunch` (`shell` or `devbrowser`) from Settings → **Start in**. `homeScreen` (`hitlist` or an app URI) travels as an ordinary `settingsGet` / `settingsSet` key. Desktop-only OS and filesystem capabilities must never change sandboxed app behavior.

## New in v1 (both hosts should implement; Android does everything here; desktop implements `storageGet`/`storageSet`/`storageRemove` and not yet the rest)

| JS to host | Payload | Reply |
| --- | --- | --- |
| `capabilities` | none | `capabilities` {capabilities:{host, bridgeVersion, dataSourceTypes[], messages[]}} |
| `storageGet` | appId, key | `storageResult` {success, value|null} |
| `storageSet` | appId, key, value (string) | `storageResult` {success} |
| `storageRemove` | appId, key | `storageResult` {success} |
| `launchPackage` | package | `launchResult` {success, error}. Android: starts the installed app. Desktop: may reply unsupported. |
| `nativeSettings` | none | none. Opens the host's native settings (Android: provider, key, ollama, home role). |

## OAuth + Open Banking (desktop only)

Generic OAuth2 (authorization_code + PKCE) lives in the host; financial
packages consume it through the `fintech*` wrapper. Secrets never cross this
bridge: replies carry only provider/connection metadata and normalized data.
Android answers these types with the standard error reply.

| JS to host | Payload | Host reply |
| --- | --- | --- |
| `oauthProviders` | none | `oauthProviders` {providers:[{code,name,kind}]} |
| `oauthConnect` | providerCode, displayName | `oauthConnectResult` {success, connectionId, authorizeUrl?, error?}; host opens the system browser |
| `oauthConnections` | none | `oauthConnections` {connections:[{connectionId,providerCode,displayName,status,tokenExpiresAt}]} |
| `oauthDisconnect` | connectionId | `oauthDisconnectResult` {success:true}; revokes when supported, deletes all secrets |
| `oauthCallback` | code, state | `oauthCallbackResult` {success, connectionId, error?} (manual paste fallback) |
| `fintechProviders` | none | `fintechProviders` {providers:[{code,name,kind,specVersion}]} |
| `fintechConnect` | providerCode, displayName | `fintechConnectResult` {success, connectionId, authorizeUrl?, error?} |
| `fintechConnections` | none | `fintechConnections` {connections:[{connectionId,providerCode,displayName,status,mode,consentStatus,tokenExpiresAt}]} |
| `fintechSync` | connectionId, from?, to? | `fintechSyncResult` {success, accounts, transactions, balances, error?} |
| `fintechTransactions` | connectionId?, limit? | `fintechTransactions` {transactions:[normalized transaction]} |
| `fintechRevoke` | connectionId | `fintechRevokeResult` {success}; revokes XS2A consent, then disconnects OAuth |

Sandbox providers (`kind: "sandbox"`) complete immediately in the host with
offline demo data — no browser, no network. Live bank mode stays behind
environment configuration (`FINTECH_<CODE>_BASE_URL/_CLIENT_ID/_CLIENT_SECRET`,
QWAC/QSEAL paths) and requires FISP licensing; it is not enabled by default.

## Rules

- Storage: keys are namespaced per `appId`. The shell sets `appId` from the running app, so an app cannot read another app's keys through `ctx.storage`. Key max 128 chars, value max 256 KB (UTF-8), max 500 keys per app. Desktop keeps them in the `asa_app_kv` SQLite table. `storageResult` carries `error` when `success` is false; a missing key returns `success:true` and no `value`.
- Secrets (API keys, tokens) never cross the bridge to generated apps. Android reads keys from encrypted storage in Kotlin; the shell never sees them.
- `fetch` limits: http(s) only, 8 MB response cap, 300 regex matches or DOM nodes.
- `dataSource.type`: all hosts `JSON_API`, `HTML_REGEX`, `NONE`. `HTML_DOM` is desktop only for now (`capabilities.dataSourceTypes` says which).
- Package format for import/export: `{format:"asaasinator-app", version:1, exportedAt, name, tier, manifest}`; name matches `[a-z0-9-]{2,48}`.
- Changing this contract: edit this file first, then both hosts.
