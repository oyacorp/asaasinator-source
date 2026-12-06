#!/usr/bin/env bash
# Install asaasinator as a macOS .app bundle with asaasinator:// registration.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$ROOT"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "[ERROR] .NET SDK 8+ not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0" >&2
  exit 1
fi

case "$(uname -m)" in
  arm64|aarch64) RID=osx-arm64 ;;
  x86_64) RID=osx-x64 ;;
  *) echo "[ERROR] Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

STAGE="$ROOT/.build-mac"
APP="$HOME/Applications/asaasinator.app"
rm -rf "$STAGE"
echo "[1/4] Publishing $RID"
dotnet publish AppHost.csproj -c Release -r "$RID" --self-contained false -o "$STAGE/Contents/Resources"

echo "[2/4] Creating app bundle at $APP"
rm -rf "$APP"
mkdir -p "$STAGE/Contents/MacOS"
cat > "$STAGE/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>asaasinator</string>
<key>CFBundleIdentifier</key><string>local.asaasinator.app</string>
<key>CFBundleExecutable</key><string>asaasinator</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>1.0.0</string>
<key>LSMinimumSystemVersion</key><string>11.0</string>
<key>CFBundleURLTypes</key><array><dict>
<key>CFBundleURLName</key><string>local.asaasinator.app</string>
<key>CFBundleURLSchemes</key><array><string>asaasinator</string></array>
</dict></array>
</dict></plist>
EOF
cat > "$STAGE/Contents/MacOS/asaasinator" <<EOF
#!/usr/bin/env bash
cd "\$(dirname "\$0")/../Resources"
exec dotnet AppHost.dll "\$@"
EOF
chmod +x "$STAGE/Contents/MacOS/asaasinator"
mkdir -p "$HOME/Applications"
mv "$STAGE" "$APP"

echo "[3/4] Registering URL handler"
/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$APP" 2>/dev/null || true

echo "[4/4] Done. Open $APP from Finder or run:"
echo "  $APP/Contents/MacOS/asaasinator"
