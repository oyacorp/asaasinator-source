# aSaaSinator AI/OS Platform Support



## Supported Platforms

aSaaSinator (aSaaSinator AI/OS) is distributed as a single-file desktop application for Windows, macOS, and Linux. It is NOT self-contained: it requires the system WebView/WebKit runtime on the target OS.

| Platform | Architectures | Required Runtime | Notes |
|----------|--------------|-----------------|-------|
| Linux | x86_64, arm64 | glibc 2.38+, GLIBCXX 3.4.31+, WebKit2GTK 4.1 | Debian 13+, Ubuntu 24.04+, Fedora 39+. Use install.sh to install missing deps. |
| Windows | x64, arm64 | Microsoft Edge WebView2 (Evergreen) | Download from https://developer.microsoft.com/microsoft-edge/webview2/ |
| macOS | x64, arm64 | System WKWebView (built into macOS) | macOS 10.13+. Gatekeeper may require Control-click then Open on first launch. |

## Linux Distro Requirements

### Debian / Ubuntu

- **Minimum**: Debian 13 (trixie) or Ubuntu 24.04 (noble)
- **glibc**: 2.38+
- **GLIBCXX**: 3.4.31+
- **WebKit2GTK**: libwebkit2gtk-4.1-0
- **Install**: sudo apt-get install -y libwebkit2gtk-4.1-0 libgtk-3-0

### Fedora

- **Minimum**: Fedora 39
- **glibc**: 2.38+
- **WebKit2GTK**: webkit2gtk4.1
- **Install**: sudo dnf install -y webkit2gtk4.1

### Arch Linux

- **WebKit2GTK**: webkit2gtk-4.1
- **Install**: sudo pacman -S webkit2gtk-4.1

## Windows Requirements

- **WebView2 Runtime**: Required on all Windows versions
- **Download**: https://developer.microsoft.com/microsoft-edge/webview2/
- **Installer**: Evergreen bootstrapper or standalone MSI
- The app shows a message box with the download link if WebView2 is missing

## macOS Requirements

- **WKWebView**: Built into macOS 10.13+
- **Gatekeeper**: On first launch, Control-click (right-click) the app and choose Open
- After the first explicit launch, the app can be opened normally

## Unsupported Platforms

- **Alpine Linux**: musl libc is not supported (Photino.NET requires glibc)
- **32-bit Windows**: Only x64 and arm64 are built
- **Wayland-only systems**: X11 is required for WebKit2GTK

## Packaging Formats

- **Plain binary**: Single-file executable, distributed as ZIP
- **Linux install script**: install.sh copies binary to ~/.local/opt/asaasinator, symlinks to ~/.local/bin/asaasinator, creates .desktop launcher
- **Windows**: ZIP containing saasinator.exe + run.bat + install.bat
- **macOS**: ZIP/DMG containing Saasinator.app

## CI Testing

Platforms tested in CI (GitLab CI):
- debian:12, debian:13, ubuntu:22.04, ubuntu:24.04, fedora:40 (with xvfb-run)
- windows-latest, macos-latest

See .gitlab-ci.yml for the CI pipeline definition.

For one-command local publishing see docs/PUSH_ALL.md (push-all.sh).

## aSaaSinator AI/OS image

Bootable kiosk OS (Debian-13 base, Xorg+Openbox, no Wayland). aSaaSinator AI/OS name; no upstream distro branding (license + upstream repo URLs + ID_LIKE=debian + kernel version kept; see REBRANDING_PLAN.md). Default kiosk user sicarii. ISO dist-os/asaasinator-aios-1.0.0-amd64.iso. Smoke flag --smoke. See OS_BUILD.md.

