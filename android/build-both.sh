#!/usr/bin/env bash
# Build both installable flavors: app.asaaios.shell and app.asaaios.software.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

if [ -n "${JAVA_HOME:-}" ] && [ -x "$JAVA_HOME/bin/java" ]; then
  export PATH="$JAVA_HOME/bin:$PATH"
fi

if ! command -v java >/dev/null 2>&1; then
  echo "[ERROR] JDK 17 not found. Set JAVA_HOME to a JDK 17 installation." >&2
  exit 1
fi
if [ ! -f gradle/wrapper/gradle-wrapper.jar ]; then
  echo "[ERROR] gradle/wrapper/gradle-wrapper.jar is missing. Restore it from git." >&2
  exit 1
fi

bash gradlew assembleShellDebug assembleSoftwareDebug --console=plain

echo
for apk in app/build/outputs/apk/*/debug/*.apk; do
  [ -f "$apk" ] || continue
  printf '[OK] %s (%s bytes)\n' "$apk" "$(wc -c < "$apk" | tr -d ' ')"
done
