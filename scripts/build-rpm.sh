#!/usr/bin/env bash
# Build an .rpm floating-assistant package for aSaaSinator (Linux).
# Run on Linux (or WSL) with rpmbuild installed: ./scripts/build-rpm.sh
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

VERSION="${VERSION:-1.0.0}"
BIN="${BIN:-dist/asaasinator}"

[ -f "$BIN" ] || { echo "[ERROR] missing $BIN - run ./build-single.sh linux-x64 first" >&2; exit 1; }
command -v rpmbuild >/dev/null 2>&1 || { echo "[ERROR] rpmbuild not found" >&2; exit 1; }

TOP="${AIOS_RPM_TOPDIR:-/tmp}/aios-rpmbuild"
rm -rf "$TOP"
mkdir -p "$TOP/BUILD" "$TOP/RPMS" "$TOP/SOURCES" "$TOP/SPECS" "$TOP/SRPMS" "$TOP/payload"

install -D -m 0755 "$BIN" "$TOP/payload/usr/bin/asaasinator-assistant"
install -D -m 0644 assets/asaasinator-192.png "$TOP/payload/usr/share/icons/hicolor/192x192/apps/asaasinator.png" 2>/dev/null || true

mkdir -p "$TOP/payload/usr/share/applications"
cat > "$TOP/payload/usr/share/applications/asaasinator-assistant.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=aSaaSinator Assistant
Comment=Floating assistant for aSaaSinator apps - never replaces your desktop
Exec=asaasinator-assistant --assistant
Icon=asaasinator
Terminal=false
Categories=Utility;Development;
EOF

cat > "$TOP/SPECS/asaasinator-assistant.spec" <<EOF
Name:           asaasinator-assistant
Version:        $VERSION
Release:        1
Summary:        aSaaSinator AI/OS floating assistant
License:        AGPL-3.0-or-later
URL:            https://asaasinator.oyacorp.com/
BuildArch:      x86_64
Requires:       webkit2gtk4.1, gtk3, libnotify

%description
A compact, always-on-top assistant window that lists and manages native
windows without replacing the desktop, panel or taskbar.

%install
mkdir -p %{buildroot}
cp -a $TOP/payload/. %{buildroot}/

%files
/usr/bin/asaasinator-assistant
/usr/share/applications/asaasinator-assistant.desktop
%ghost %attr(0644,root,root) /usr/share/icons/hicolor/192x192/apps/asaasinator.png
EOF

rpmbuild -bb --define "_topdir $TOP" "$TOP/SPECS/asaasinator-assistant.spec" >/dev/null
cp "$TOP/RPMS/x86_64/"*.rpm dist/
echo "[OK] $(ls dist/asaasinator-assistant-*.rpm)"
