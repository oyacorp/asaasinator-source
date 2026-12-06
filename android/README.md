# aSaaSinator Android

Two installable flavors share one source tree and one windowing implementation:

| Flavor | Application id | Windowing default | Use |
| --- | --- | --- | --- |
| `shell` | `app.asaaios.shell` | permanently ON, no off switch | OS/kiosk build that replaces the desktop shell |
| `software` | `app.asaaios.software` | OFF on fresh install, opt-in in Settings | regular app installed alongside other apps |

Both install side by side. The windowing code (taskbar, app switcher, live peek, tabs/floating modes) is compiled into both; only the build-time `BuildConfig.EDITION` constant differs. The shell injects that constant into the page as `window.__ASA_BUILD_FLAVOR__`, which is the single source the gate reads.

## Build

Requirements: JDK 17, Android SDK 34, and `gradle/wrapper/gradle-wrapper.jar` (tracked in git).

```bash
cd android
export JAVA_HOME=/path/to/jdk-17            # or set ANDROID_HOME / local.properties
export ANDROID_HOME=/path/to/Android/Sdk
sh gradlew assembleShellDebug assembleSoftwareDebug
# or: sh build-both.sh
```

Outputs:

- `app/build/outputs/apk/shell/debug/asaasinator-shell-debug.apk`
- `app/build/outputs/apk/software/debug/asaasinator-software-debug.apk`

Debug builds are unsigned with the Android debug key; release signing is not configured. See `DESIGN.md` for architecture and `shared/BRIDGE_API.md` for the host contract.

## Settings toggle (software flavor only)

Settings → **OS windowing (taskbar, switcher, badges)** carries an **Experimental** badge and the warning *"Experimental - may be unstable. Turn off if apps misbehave."* It is hidden in the `shell` flavor, where the features are always on. Toggling applies immediately and persists via the normal `settingsSet` IPC; fresh installs are off.

First run on a device: open "Device" (bottom-left button), pick a provider, paste a key (or sign in with OpenRouter), then describe an app in the omnibox.
