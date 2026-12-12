#!/usr/bin/env bash
# The restart test with a real SIGTERM (a clean stop) on the Linux program. The relay runs here; node runs wherever
# it is installed (on WSL without node, the Windows node reaches the relay through localhost).
#   tests/run_restart_linux.sh dist/dd2-relay [page id]
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
bin="$(readlink -f "$1")"
page="${2:-$(sha256sum "$here/../../src/Plugin/Web/page/index.html" | cut -c1-16)}"
data="$(mktemp -d)"; state="$data/state.json"; port=$((8900 + RANDOM % 90))
if command -v node >/dev/null 2>&1; then runnode() { node "$@"; }; else
  runnode() { local a=(); for x in "$@"; do if [ -e "$x" ] || [ -d "$(dirname "$x")" ]; then a+=("$(wslpath -w "$x" 2>/dev/null || echo "$x")"); else a+=("$x"); fi; done; cmd.exe /c node "${a[@]}" | tr -d '\r'; }
fi
start() { ROOM_IDLE_MS=8000 ROOM_AGE_MS=12000 "$bin" -listen "127.0.0.1:$port" -data "$data/db" 2>>"$data/relay.log" & pid=$!; for _ in $(seq 50); do curl -fs "http://127.0.0.1:$port/health" >/dev/null && return; sleep 0.1; done; echo "relay did not start"; exit 1; }
start; sleep 1.5   # Windows node sees a new WSL port a moment after WSL does
runnode "$here/test_restart.mjs" "http://127.0.0.1:$port" "$page" before "$state" > "$data/before.out" &
npid=$!
for _ in $(seq 100); do [ -e "$state" ] && break; sleep 0.1; done; sleep 0.5
kill -TERM "$pid"; wait "$pid"; echo "relay exit status after SIGTERM: $?"
wait "$npid"; cat "$data/before.out"
sleep 2
start; sleep 1.5   # Windows node sees a new WSL port a moment after WSL does
runnode "$here/test_restart.mjs" "http://127.0.0.1:$port" "$page" after "$state" 12000
kill -TERM "$pid"; wait "$pid"; echo "relay exit status after SIGTERM: $?"
echo "--- relay log"; cat "$data/relay.log"
ls -l "$data/db"
