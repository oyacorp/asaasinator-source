#!/usr/bin/env bash
# Build and launch asaasinator from source (Linux/macOS).
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "[ERROR] .NET SDK 8+ was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0" >&2
  exit 1
fi

echo "[asaasinator] Using dotnet $(dotnet --version)"
dotnet build AppHost.csproj -c Debug
exec dotnet run --project AppHost.csproj -c Debug --no-build -- "$@"
