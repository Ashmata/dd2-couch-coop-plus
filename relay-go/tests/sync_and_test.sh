#!/usr/bin/env bash
# Copies relay-go (and what the node tests need) to a Windows temp folder, then runs `go vet` and `go test` there with
# the Windows Go (only Windows Go is installed on this machine). Usage: tests/sync_and_test.sh [go test args]
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
T="${RELAYGO_RUN:-/mnt/c/Users/$(cmd.exe /c "echo %USERNAME%" 2>/dev/null | tr -d '\r')/AppData/Local/Temp/dd2-relaygo-run}"
GO="/mnt/c/Program Files/Go/bin/go.exe"
mkdir -p "$T/relay-go" "$T/relay" "$T/src/Plugin/Web"
rsync -a --delete --exclude data --exclude dist --exclude '*.exe' --exclude 'd[0-9]' --exclude '*.log' "$here/" "$T/relay-go/"
rsync -a "$here/../relay/" "$T/relay/" --exclude node_modules
rsync -a "$here/../src/Plugin/Web/page" "$here/../src/Plugin/Web/page-parts" "$T/src/Plugin/Web/"
cd "$T/relay-go"
"$GO" vet ./...
"$GO" test -count=1 "$@" ./...
