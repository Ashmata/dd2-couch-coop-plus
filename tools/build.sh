#!/usr/bin/env bash
# Builds with the Windows .NET SDK from WSL. Usage: tools/build.sh [extra dotnet args]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="$(command -v dotnet.exe || true)"
[ -n "$DOTNET" ] || DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
# The controller page is assembled from src/Plugin/Web/page-parts (docs/controller-page.md, "Page parts").
python3 "$ROOT/tools/controller-mock/build_page.py" --write
"$DOTNET" build "$(wslpath -w "$ROOT/src/Plugin/Dd2CouchCoopPlus.Plugin.csproj")" -c Release -nologo "$@"
