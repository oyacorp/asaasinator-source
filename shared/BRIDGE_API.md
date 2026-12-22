# Bridge API v1

One contract for both hosts. The shell sends JSON strings with `window.external.sendMessage(raw)` and receives them through `window.external.receiveMessage(fn)`. Every message has `type` and `requestId`. A host reply carries the same `requestId`; unsolicited events have none. The desktop (Photino, `Program.cs`) provides `window.external` natively. Android provides it with `shared/bridge/asa-android-shim.js`.

A host must answer an unsupported type with `{type:"error", requestId, success:false, error:"..."}`.

## Core (both hosts)

| JS to host | Payload | Host reply |
| --- | --- | --- |
| `models` | none | `models` {free, paid, all[]} |
| `generate` | prompt, modelId, apiKey, model?, streaming? (desktop only) | enqueues a host-owned build job (id = this requestId); `generateResult` {success, manifest?, error?, errorKind?, cancelled?, elapsedMs} plus `llmProgress` events (below) |
| `generateCancel` | requestId (the build to cancel; omit for the most recent active build) | none — the job answers `generateResult` {success:false, cancelled:true, errorKind:"cancelled"} |
| `generateAttach` | jobId | `generateJobState` {job:{id,state,phase,elapsedMs,output,errorKind?,error?,appName?,manifest?}} — reattach a view to an existing job; never starts a second build |
| `generateJobs` | none | `generateJobList` {jobs:[...]} — active and recently finished jobs (shell rehydration) |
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

Generation progress (`llmProgress`, desktop): carries the build job's `requestId`, a `phase` (`sending` → `waiting` → `receiving` → `validating`) and `elapsedMs`. `waiting` means the provider call is in flight with no output yet; `receiving` fires on the first output chunk. Raw `delta` text is included only when the streaming preference is on. Phases report real events only — no percentages or ETAs. Jobs run on a bounded host-side worker queue (8 waiting + 1 running); a full queue answers immediately with `errorKind:"queue_full"`. A job only publishes its staged manifest after validation passes — failed or cancelled jobs publish nothing and never overwrite a working app. `generateResult.errorKind` distinguishes failures: `timeout` (bounded local budget exceeded), `cancelled` (via `generateCancel`), `invalid` (reply was not a valid app manifest), `provider` (provider/HTTP error), `queue_full`. Progress events share the job's requestId and never resolve the pending `generate` request. Jobs are independent of the shell view: leaving a view keeps the job running, `generateAttach` reattaches by id, and host quit cancels active and queued jobs without publishing partial results (builds do not survive shutdown).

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
| `fintechTransactions` | connectionId?, limit? | `fintechTransactions` {success, error?, transactions:[normalized transaction]} |
| `fintechRevoke` | connectionId | `fintechRevokeResult` {success}; revokes XS2A consent, then disconnects OAuth |

Sandbox providers (`kind: "sandbox"`) complete immediately in the host with
offline demo data — no browser, no network. Live bank mode stays behind
environment configuration (`FINTECH_<CODE>_BASE_URL/_CLIENT_ID/_CLIENT_SECRET`,
QWAC/QSEAL paths) and requires FISP licensing; it is not enabled by default.

### Protected data sources

The host classifies every capability (fetch, connect, sync, read, disconnect)
from a maintainer-reviewed registry shipped with the host, using trusted
connector metadata, provider scopes and operation effect only — never app-,
website- or model-supplied claims, and never fetched content. Known public
read-only fetch hosts stay ordinary. Credentialed connectors (bank/card/
payment/sandbox kinds), destructive operations, writes, external disclosure
and unknown sources are protected by default; the user can mark additional
hosts protected in Mine (Insiders → “Protect host”).

Protected calls require a grant for (app, source/connection, operation,
scopes); the caller identity is injected by the shell from the host-verified
instance context (`callerAppId` on `oauth*`/`fintech*` messages), so an app
cannot act as another app, and the bridge allowlist alone is not
authorization. Without a covering grant the host shows an approval prompt
naming the app, the source/account and the requested action/scopes
(`protectedApprovalRequest`, desktop shell only; answers via
`protectedApprovalDecision` {approvalId, approved}, 3-minute timeout =
deny). Scope expansion or a new connection re-prompts. Denials and missing
grants fail closed: connect replies carry
`Protected provider requires user approval.`, sync/read return
`protected_source_requires_approval`, fetches carry
`Protected source requires user approval.` Cached reads (e.g.
`fintechTransactions`) are gated identically.

Grants are listed in Mine (`mineList` carries `grants` and `userPatterns`)
with per-grant revocation (`protectedRevoke` {grantId}) that takes effect on
the next request and never disconnects the underlying bank connection for
other apps. `protectedSourceAdd`/`protectedSourceRemove` {host} manage the
user-marked protected hosts; all three reply `protectedResult` {success}.

## Rules

- Storage: keys are namespaced per `appId`. The shell sets `appId` from the running app, so an app cannot read another app's keys through `ctx.storage`. Key max 128 chars, value max 256 KB (UTF-8), max 500 keys per app. Desktop keeps them in the `asa_app_kv` SQLite table. `storageResult` carries `error` when `success` is false; a missing key returns `success:true` and no `value`.
- Secrets (API keys, tokens) never cross the bridge to generated apps. Android reads keys from encrypted storage in Kotlin; the shell never sees them.
- `fetch` limits: http(s) only, 8 MB response cap, 300 regex matches or DOM nodes.
- `dataSource.type`: all hosts `JSON_API`, `HTML_REGEX`, `NONE`. `HTML_DOM` is desktop only for now (`capabilities.dataSourceTypes` says which).
- Package format for import/export: `{format:"asaasinator-app", version:1, exportedAt, name, tier, manifest}`; name matches `[a-z0-9-]{2,48}`.
- Changing this contract: edit this file first, then both hosts.
