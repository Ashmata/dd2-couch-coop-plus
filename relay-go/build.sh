#!/usr/bin/env bash
# Builds the relay as one static Linux program: dist/dd2-relay (linux/amd64, no C, pages inside).
#   relay-go/build.sh            fill assets/, build dist/dd2-relay
#   relay-go/build.sh assets     only fill assets/ (what the tests and `go run` need)
# Needs: node (for gen_app.mjs; on WSL it falls back to Windows node) and Go 1.21+ (on WSL it falls back to go.exe).
# Before a release run `python3 relay/build.py` so the new mod version's page is in relay/pages.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$here"

# 1. the saved pages and the app's files, copied in
rm -rf assets/pages assets/app.json
mkdir -p assets
cp -r ../relay/pages assets/pages
if command -v node >/dev/null 2>&1; then node gen_app.mjs assets/app.json
else cmd.exe /c "node $(wslpath -w "$here/gen_app.mjs") $(wslpath -w "$here/assets/app.json")"; fi
echo "assets: $(ls assets/pages/*.html | wc -l) pages"
[ "${1:-}" = "assets" ] && exit 0

# 2. the program
mkdir -p dist
if command -v go >/dev/null 2>&1; then
  CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -trimpath -ldflags "-s -w" -o dist/dd2-relay .
else
  GO="/mnt/c/Program Files/Go/bin/go.exe"
  # go.exe cannot build from a \\wsl.localhost path reliably: build in a Windows temp folder and copy back
  tmp="${RELAYGO_TMP:-/mnt/c/Users/$(cmd.exe /c "echo %USERNAME%" 2>/dev/null | tr -d '\r')/AppData/Local/Temp/dd2-relaygo-build}"
  rm -rf "$tmp"; mkdir -p "$tmp"; cp -r . "$tmp/"
  export WSLENV="GOOS:GOARCH:CGO_ENABLED:${WSLENV:-}"   # lets the Windows go.exe see these three
  (cd "$tmp" && CGO_ENABLED=0 GOOS=linux GOARCH=amd64 "$GO" build -trimpath -ldflags "-s -w" -o dist/dd2-relay .)
  mkdir -p dist; cp "$tmp/dist/dd2-relay" dist/dd2-relay
fi
ls -l dist/dd2-relay
sha256sum dist/dd2-relay
