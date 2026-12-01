# Android base: design

Status: base builds (`./gradlew assembleDebug` verified on JDK 17, SDK 34). Runtime behavior on a device or emulator is not yet tested. The Android host implements the post-v1 shell features too: `defaultLaunch` in `hostReady`, the Theme Studio messages (`themeList`/`themeSave`/`themeDelete`/`themeDuplicate`), `homeScreen` through ordinary settings, and clean "not supported" replies for dev-filesystem messages.

## Findings

- The desktop shell is one file, `wwwroot/index.html`. It already has two modes: phone mode (Hit List home, Ctrl+K omnibox, full-screen app stage, settings overlay) and the developer workbench (Ctrl+Shift+D). Both are theme-aware through CSS variables.
- The shell talks to its host only through `window.external.sendMessage / receiveMessage` with JSON messages `{type, requestId, ...}` (docs/FULL_DOCS.md section 10). It has no other native dependency. Generated apps run in sandboxed iframes and reach data through the shell.
- Everything native lives behind that message protocol: LLM calls, data fetch, app registry, settings, credentials.

So the shell can run unchanged inside an Android WebView if Android answers the same messages.

## Chosen approach

Kotlin, one Activity, WebView shell, one APK, min SDK 26, no Google Play Services.

- **Same shell, two modes in one APK.** The APK loads the shared shell. Phone mode is the launcher home (the Hit List look). The workbench is the generator mode: prompt, `.asaapp` JSON manifest, validate, mount. The shell already switches between them, so Android adds no second UI.
- **Launcher.** One intent filter with MAIN + HOME + DEFAULT + LAUNCHER. It works as a normal app. "Make this my home app" in Device settings asks for `RoleManager.ROLE_HOME` (API 29+) or opens the system home settings (API 26-28).
- **Host in Kotlin** (`Host.kt`) implements `shared/BRIDGE_API.md`: native HTTP fetch, per-app storage, saved-app registry, import/export, LLM generate, launch an installed app by package.
- **BYOK.** Providers: OpenRouter, any OpenAI-compatible endpoint, Gemini, Anthropic. Keys live in `EncryptedSharedPreferences` (Keystore master key) and never enter the WebView. Optional "Sign in with OpenRouter" uses PKCE through Chrome Custom Tabs.
- **Local models are opt-in.** Off by default. The toggle shows a RAM/size warning. It points at an ollama server reachable from the phone (Termux or a PC); nothing is bundled.
- **Hardened WebView.** No file or content access, no universal access from file URLs, no mixed content, no multiple windows, content served from `https://appassets.androidplatform.net` through `WebViewAssetLoader`, all other hosts blocked. The bridge is a `WebMessageListener` allowed only on that origin and only for the main frame, so sandboxed app iframes (opaque origin) cannot reach it. The brief asked for an allow-listed `@JavascriptInterface`; that API is injected into every frame, including those iframes, so it was not used. The host dispatches only the message types in the bridge contract.

## Shared code rule

- `shared/` is the canonical home for everything both hosts use: bridge contract, system prompt, provider catalog, branding, Android shim, and (later) the shell.
- Android never keeps its own copy. `syncShell` in `android/app/build.gradle.kts` copies `shared/` and the shell into the APK assets at build time (`build/generated`, not in git).
- Shell source today: `wwwroot/index.html`. The desktop keeps using it untouched, so this change is additive and cannot break the desktop build.
- When the desktop is ready, move the file to `shared/shell/index.html` and have the .csproj link or copy it to `wwwroot/`. The Gradle task already prefers `shared/shell/index.html` when it exists. From then on, edit only `shared/shell/`.
- Rule for new code: if both hosts need it, it goes in `shared/`. If it is host-specific, it stays in `android/` or the C# project.

## Branding

`android/shared/branding.json` is the one place for names. Product name: aSaaSinator. OS name: AIOS, shown as the lockup "AI/OS" (large) over "aSaaSinator". Both are final. Gradle reads the file for the app label and `BuildConfig`; the host sends it in `hostReady.brand`. If a name ever changes, it is one edit in that file.

## Tradeoffs

- Reusing the shell means the Android UI is the desktop UI: the phone mode is touch-friendly, the workbench is dense. A native Compose UI would look better and cost a second codebase.
- Android has no HtmlAgilityPack, so `HTML_DOM` data sources are not supported yet. `JSON_API`, `HTML_REGEX` and `NONE` work. The shared system prompt tells models to avoid `HTML_DOM`.
- No streaming of model output yet (`streaming:false`).
- Desktop-only shell features (ephemeral browser tab, plugins, storefront, payments, dev filesystem and OS branding) answer `error` or a clean disabled reply. Theme Studio is **not** desktop-only: `Themes.kt` implements the same read-only defaults, validation and duplicate flow as the C# service. Hiding the remaining desktop-only controls is a follow-up.
- Back button does nothing on home (launcher convention). Back from an open app is a follow-up.
- OpenRouter sign-in uses a custom-scheme callback. Not tested against OpenRouter; paste-a-key works regardless.
- The C# host now implements `storageGet/Set/Remove`; `launchPackage` and `capabilities` are still Android-only (see BRIDGE_API.md).
