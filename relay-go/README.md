# The relay in Go (`relay-go/`)

This is the relay that runs at `play.ashmatonia.dev` since 2026-12-11: on the owner's own server, behind Caddy, with
Cloudflare in front as a proxy. The live checks (`relay/test_limits.mjs`, 7 of 7) pass there.

This is the Cloudflare Worker in `relay/` as one standalone Linux program that keeps its state in a small SQLite
database. It speaks the same wire protocol, so the mod and the phone pages work unchanged. `relay/` stays as the
Cloudflare fallback and still holds the pages and the start screen this program is built from. What a relay is and why the mod uses one: `relay/README.md`.

- **One file.** `dist/dd2-relay`: static Linux (amd64) program, no C library, the saved controller pages and the start
  screen's files are inside it.
- **State survives a restart or reboot.** Rooms and typed-code holds are in `relay.db` (SQLite, WAL mode) in one data folder.
- **Behind Caddy.** The relay listens on `127.0.0.1:8787`; Caddy does HTTPS. Public name: `play.ashmatonia.dev`.

## Run it here

```
relay-go/build.sh assets          # copies relay/pages in and makes assets/app.json (needs node; the tests need this once)
go run . -listen 127.0.0.1:8787 -data ./data
```

In the mod's settings file set "Relay address" to `http://127.0.0.1:8787/` (or this PC's home address and the port).
Stop with Ctrl-C (same as SIGTERM: a clean stop).

Settings: every one is a flag or an environment variable; the flag wins.

| Flag | Variable | Default | |
|---|---|---|---|
| `-listen` | `LISTEN_ADDR` | `127.0.0.1:8787` | |
| `-data` | `DATA_DIR`, else `STATE_DIRECTORY` (systemd sets it) | `./data` | folder with `relay.db` |
| `-ip-header` | `IP_HEADER` | `none` | `cf` = `CF-Connecting-IP`, `xff` = last `X-Forwarded-For`, `none` = the connection's own address. Only believed when the connection comes from this machine (Caddy) |
| `-public-origin` | `PUBLIC_ORIGIN` | worked out per request | e.g. `https://play.ashmatonia.dev`; what a guest page's `Origin` must equal |
| `-room-idle-ms` | `ROOM_IDLE_MS` | 3600000 (1 hour) | a room with no guest closes (host gets 4410) |
| `-room-age-ms` | `ROOM_AGE_MS` | 86400000 (1 day) | any room closes (host gets 4408) |
| `-calls-per-min` | `CALLS_PER_MIN` | 60 | opening a line: `/host`, `…/ws`, `/c/…` (429 over it) |
| `-loads-per-min` | `LOADS_PER_MIN` | 1500 | page and picture loads (429 over it) |
| `-max-lines` | `MAX_LINES` | 3000 | lines open at the same moment, in all (503 over it) |
| `-lines-per-ip` | `LINES_PER_IP` | 64 | lines open at the same moment from one address (429 over it) |
| `-assets-dir` | `ASSETS_DIR` | the built-in pages | read pages from a folder instead (same layout as `assets/`) |
| `-log-format` | `LOG_FORMAT` | `text` | or `json` |

## Build

`relay-go/build.sh` copies `relay/pages` into `assets/`, makes `assets/app.json` from `relay/src/app.js` (so the start
screen, offline page, manifest, service worker and their script hashes are the Worker's own text, not a re-write),
and cross-builds `dist/dd2-relay` with `CGO_ENABLED=0 GOOS=linux GOARCH=amd64`. Needs node, and Go 1.21 or newer (on this
machine it falls back to Windows `go.exe` and a Windows temp folder). Before a release run `python3 relay/build.py`
so the new mod version's controller page is in `relay/pages`; a mod whose page the relay does not have cannot connect (close code 4426).

## Deploy (Debian 13)

These are the steps the live relay was installed with. Only with the owner's yes.

```
sudo useradd --system --no-create-home --shell /usr/sbin/nologin dd2-relay
sudo install -m 0755 dist/dd2-relay /usr/local/bin/dd2-relay
sudo install -m 0644 dd2-relay.service /etc/systemd/system/dd2-relay.service
sudo systemctl daemon-reload && sudo systemctl enable --now dd2-relay
# Caddy: put Caddyfile.example in /etc/caddy/Caddyfile (check the Cloudflare block), then
sudo systemctl reload caddy
curl https://play.ashmatonia.dev/health        # ok
```

`dd2-relay.service` runs it as its own user with `ProtectSystem=strict`, `NoNewPrivileges`, an empty capability set, a
system-call filter and a private `/var/lib/dd2-relay` (`StateDirectory=`). `IP_HEADER=cf` in the unit assumes Cloudflare's
proxy is on (orange cloud), as on the live relay; with Caddy alone use `xff`. With `cf`, Caddy must refuse every
connection that does not come from Cloudflare (the block in `Caddyfile.example`), or a visitor could fake an address.

Update: `tools/relay-deploy.sh` does all of it. By hand: copy the new binary over `/usr/local/bin/dd2-relay`, `sudo systemctl restart dd2-relay` (every line is told to come back; see below).
Back up: copy `/var/lib/dd2-relay/relay.db` while the relay runs (SQLite, `sqlite3 relay.db ".backup x.db"`), or just don't: losing it costs one reconnect (below).

## How persistence works

The program's memory is the working copy; the database is written just behind it (one background writer, so a slow disk
never stalls a game) and read once at start.

| Table | Fields | Why |
|---|---|---|
| `rooms` | room id, page id, link key id, start number `n`, born time, last-guest time | so the room, its link and its clocks outlive a restart |
| `codes` | typed code's first half, room id, expiry | the 10-minute hold |

Never stored: message contents, pictures, the host's secret, addresses. (Test: `TestDatabaseHoldsNoSecretsOrMessages`.)
The room id is a fingerprint of the secret and is already in every link; the link key itself lives only after the `#`
and never reaches the relay.

After a restart:

- Rooms and holds are reloaded. A room whose time ran out while the relay was down is dropped; expired rows are also swept every minute.
- **True schedule.** The room keeps its born time and quiet clock. The first host connection after a restart resumes the
  room: it still closes a day after it was first born (4408) and an hour after its last guest left (4410), not an hour or a day after the restart.
  The quiet clock for rooms with guests is renewed every 30 s and at a clean stop, so even a crash counts from within 30 s.
- **Older start numbers are refused** (409), as long as the room is remembered.
- **Same room and link.** The room name comes from the secret, so a host who reconnects with the same secret gets the same room.
  The link's key id is kept, so phones that open the link or press Rejoin work again as soon as the host is back.
- A host who drops while the relay is up is forgotten at once, exactly as in the Worker (no state, no start number).

## What is logged

The program's own log (the systemd journal): start and stop, how many rooms and codes were loaded, a host connecting or
leaving and a room closing (each with the first four characters of the room id, never the whole id), a count of calls
turned away by the rate limit in the last minute, and database errors. Never a visitor's address, a guest joining, a
message or a key. Caddy has no `log` block, so it writes no access log. Rate-limit counters hold addresses in memory
for at most a minute or so and are gone on restart. Cloudflare, as the proxy in front, sees every connection and keeps
its own normal logs.

## What a reboot costs a live game

Live WebSocket lines cannot survive a reboot, so every host and guest line drops. A clean stop (`systemctl restart`,
SIGTERM) closes each with 1012 ("service restart"); a crash or power cut just cuts them.

- **The mod** (`RelayLink.Run`) treats any close it does not recognise as "try again": it waits 1 s (growing to 15 s) and calls again with
  the same secret and start number, so within a few seconds it has the same room and link. Only 4000 (replaced),
  4426 (unknown mod version) and 4427 (update the mod) stop it. Checked by reading the client; not run against the mod.
- **Guests** see "Reconnecting…" on the controller page (its `onclose` schedules a retry) and rejoin by themselves once the
  host is back, with the same link. While the host is still away, the relay answers 503 and the page keeps trying.
  Someone who opens the link meanwhile gets a plain page, title "The host's game is not connected", body "If they restarted the game, this link is old: ask them for a new one. Otherwise ask them to turn remote play on, then reload this page.".
- **A typed code in use stops working.** The mod forgets its code whenever its relay line is lost (`TypedCodeDesk.LineLost`),
  so the host has to press "make a new code". The first half stays in the database and still leads to the room until its 10 minutes
  are up, but a guest who types it gets "ran out" (close 4404), because the live code lived on the host's line.
- Message contents are never stored, so anything in flight is lost. What the game does about seats after a dropped line is the mod's and the page's business, unchanged from any other dropped line.

## What is the same as the Worker

Routes, answers and headers: `/host`, `/g/<room>/ws`, `/g/<room>/` (page by id, same Content-Security-Policy and headers),
`/g/<room>/icon/…`, `/g/<room>/here` (204 / 410), `/c/<half>`, `/`, `/offline`, `/app.webmanifest`, `/sw.js`, `/app/<icon>`, `/health`;
close codes 4000, 4404, 4408, 4410, 4426, 4427, 4503 (a full room, reason `full`, or too many typed-code guests at once, reason `busy`:
a close code and not HTTP 503, because a page cannot read an HTTP status), 1009, 1012, 1013; 12 guests a room, 3 typed-code guests, 16 KB guest messages,
guest flow control (ask after 1 MB, drop 4 MB behind), 1000 messages per 10 s per guest, host 1 MB a message and 3000 per 10 s,
64 pictures at once with an 8 s wait, `p`→`q`, typed code claims no faster than one a second.

## Differences from the Worker

- Rate limits are a fixed one-minute window per address, in this program's memory (Cloudflare's are counted by Cloudflare).
  They restart from zero when the program restarts. The map is swept every 30 s and capped at 200 000 addresses.
- The address passed to the host in an arrival line is the visitor's address as worked out above; with no proxy header the
  Worker passed an empty one. Nothing logs an address (see "What is logged").
- After a restart a room is remembered and its older start numbers refused while the host is away; the Worker had no memory.
- A host's first reconnect after a restart keeps the room's age and quiet time. (Any other reconnect starts a new room, as in the Worker.)
- On shutdown lines get 1012; a line whose send queue fills (1,024 messages, the host's line 8,192, and never more than 4 MB) is cut.
- `Origin` for guests is compared with `scheme://Host`, scheme from the connection or from `X-Forwarded-Proto` when it comes from Caddy,
  or exactly `-public-origin` if set.
- A broken WebSocket handshake gets the library's 400 rather than the Worker's.
- Database or disk trouble is logged and the live game goes on; only the memory across a restart suffers.

## Tests

- `tests/sync_and_test.sh`: copies to a Windows temp folder and runs `go vet` and `go test` with Windows Go (`relay_test.go`: rooms,
  protocol, flow control and floods, typed codes, limits, visitor address, idle and age, clean-up, and restart tests that stop the
  relay and start it again on the same folder).
- `tests/run_all.mjs <relay program>`: starts the relay and runs the original `relay/test_limits.mjs` (7 checks), `test_codes.mjs`,
  `test_idle.mjs` unchanged, then `tests/test_restart.mjs` (the relay is killed and started again on the same data folder).
- `tests/run_restart_linux.sh dist/dd2-relay`: the same restart test with a real SIGTERM on the Linux program.
