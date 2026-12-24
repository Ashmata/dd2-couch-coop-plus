# Controller protocol (versions 1 to 3)

This page grew with the mod. Version 1 (combat only) comes first, then what versions 2 and 3 added. The game runs version 3 only.

## Version 1: combat

Transport: one WebSocket per controller at `ws://<host>:<port>/ws?t=<sessionToken>`. The page is served from `GET /` on the same port and reads `t` from its own address. Text frames, one JSON object each, max 8 KB from the controller. Server messages may be larger.

Rules of the road:
- The server is the only authority. The controller renders the latest `view` and never guesses.
- Every state change the controller could see produces a new `view` for each seat. A `view` is complete; there are no deltas.
- Numbers that are ids are JSON numbers. Unknown fields must be ignored by both sides.

## Controller to server (flat objects only)

| type | fields | meaning |
|---|---|---|
| `hello` | `token` (string, may be empty), `name` (string) | First message after connecting. `token` is the device token from an earlier `welcome`, kept in `localStorage`. |
| `ping` | `n` (number), `ms` (optional: the last round trip the phone measured) | Every 5 s. `ms` only decides the "slow" label. |
| `hero` | `verb` (`move`, `ask`, `answer`, `withdraw`), `hero`, `seat` (move: to whom), `id` and `yes` (answer, withdraw) | Who plays which hero. Answered with `heronote`. |
| `act` | `id` (string, unique per tap, max 64), `v` (number: the `turn.v` the tap was based on), `kind` (`"skill"` or `"pass"`), `hero` (number), `skill` (string, for skill), `target` (number, for skill) | Order for one of your heroes. |
| `rename` | `name` | Change display name. |

## Server to controller

| type | fields | meaning |
|---|---|---|
| `welcome` | `status` (`"seated"`, `"pending"`, `"rejected"`), `token` (string: store it), `seat` (number, 0 unless seated), `name`, `protocol` (1) | Reply to `hello`. `pending` means: show "ask the host to accept you on the Shared Screen" and wait; a `welcome` with `seated` follows on approval without a new `hello`. |
| `pong` | `n` | Reply to `ping`. |
| `heronote` | `ok`, `text` | Reply to `hero`, to that phone only. |
| `result` | `id`, `code` (`"ok"`, `"stale"`, `"notYours"`, `"nothingToDecide"`, `"invalidOption"`, `"busy"`, `"badRequest"`, `"failed"`), `message` (sentence to show), `duplicate` (bool) | Reply to `act`. `failed` = accepted by the rules but the game refused to perform it. |
| `view` | see below | Complete state for this seat. |
| `bye` | `message` | Server is closing this connection on purpose (for example, the seat was opened on another device). Do not auto-reconnect. |

### `view`

```json
{
  "type": "view",
  "v": 412,
  "you": { "seat": 2, "name": "Quinn", "isHost": false },
  "seats": [ { "seat": 1, "name": "Ash", "state": "connected", "takeover": false },
             { "seat": 2, "name": "Quinn", "state": "connected", "takeover": false } ],
  "inCombat": true,
  "round": 1,
  "heroes": [ { "id": 271, "name": "Vann", "cls": "Highwayman", "owner": 2, "rank": 2, "alive": true, "hp": 35, "hpMax": 35, "stress": 0 } ],
  "enemies": [ { "id": 279, "name": "Lost Soul", "rank": 1, "alive": true, "hp": 5, "hpMax": 13 } ],
  "order": [ 269, 276, 274, 280, 279, 281 ],
  "turn": {
    "v": 410,
    "phase": "choose",
    "actor": 271, "actorName": "Vann", "actorIsHero": true, "owner": 2, "ownerName": "Quinn",
    "youMayAct": true,
    "canPass": true,
    "skills": [ { "id": "hwm_wicked_slice", "name": "Wicked Slice", "kind": "skill", "targets": [279, 280] },
                { "id": "hwm_move", "name": "Move", "kind": "move", "targets": [274, 269, 276] } ]
  },
  "notices": [ { "v": 409, "text": "Vann used Wicked Slice" } ]
}
```

- `rank` is 1 to 4, front to back, as shown on screen. `hp` and `stress` are whole numbers. Enemies have no stress.
- `turn.phase`: `"idle"` (not in combat), `"choose"` (a hero is waiting for an order), `"acting"` (an order is being carried out or an animation is playing), `"enemy"` (an enemy is acting).
- `turn.skills` is present only when `phase` is `"choose"` and `youMayAct` is true. The pass skill is not listed; use `canPass`. `kind` is `"skill"`, `"move"` or `"item"`. Names are plain text (any game markup is stripped by the server).
- `turn.v` changes whenever a new choice opens. Send it back as `act.v`.
- Seats carry `slow`. Heroes carry `next` (the seat it goes to when the action under way is over; a hero still waiting for its order goes over at once; `nextHost`: the host ordered it, so its player cannot stop it) and `was` (the seat that played it before). `asks` lists open questions: `id`, `hero`, `from`, `answer` (you may answer it).
- `youMayAct` is true when the acting hero is yours, or you are the host and Play for Them is on for its owner (the seat's `takeover` field).
- `notices`: newest last, at most 20.

## Controller behaviour required

- Connect, send `hello`, keep `token` from `welcome` in `localStorage` (key `dd2ss.token`). The session token `t` lives in `sessionStorage` and `localStorage` (key `dd2ss.t`) and is removed from the address bar.
- App-level ping every 5 s; reconnect if no pong in 10 s; reconnect at once on `visibilitychange` to visible, `pageshow`, `online`; otherwise back off 0.5 s to 5 s with jitter. After reconnect send `hello` again and wait for a `view`.
- Generate `act.id` with `crypto.getRandomValues` (no `crypto.randomUUID` on plain http). If an `act` gets no `result` within 3 s and the connection is alive, resend the SAME `id` once.
- While waiting for a `result`, disable the buttons. On any `result` other than `ok`, show `message` and re-enable from the latest `view`.

## Icons (optional)

The game's own skill icons and portraits, when the plugin has been able to read them from the running game. Everything here is optional: a controller that ignores it keeps working, and a field that is absent means "no picture yet, show text".

- Three objects in a `view` may carry one extra string field, `icon`:
  - each item of `turn.skills[]`, for example `"icon": "/icon/skill/hwm_wicked_slice.png"`
  - each item of `heroes[]`, for example `"icon": "/icon/hero/highwayman.png"`
  - each item of `enemies[]`, for example `"icon": "/icon/enemy/lost_soul.png"`
- `icon` is present ONLY when the server can serve that picture right now. It is never empty and never `null`.
- The value is a relative address on the same host and port as the page: `/icon/<kind>/<name>.png`, where `<kind>` is `skill`, `hero` or `enemy` and `<name>` matches `^[a-z0-9_]{1,64}$`. `<name>` is the game's skill id, or the game's actor data id (the kind of hero or enemy, not the individual), lowercased with any other character turned into `_`. Two enemies of the same kind share one picture.
- Load it with a plain `<img src>`. `GET` only, no session token. The reply is `Content-Type: image/png`, `Cache-Control: public, max-age=86400`, at most 128 px on the long side, at most 256 KB. An address the server does not have answers `404`. The same `Host` header rule as the page applies.
- A picture never changes once an address has been handed out during a game session.
- Pictures turn up over time (a hero's skill icons usually on that hero's first turn). Each newly available picture produces a new `view` with a higher top-level `v`; `turn.v` does not change because of it, so a tap based on the earlier view is still valid.
- The pictures are made in memory from the running game's loaded art and are only sent to connected controllers. They are not stored on disk by the server and are not part of this project.

## Version 2 additions: managing heroes and the shared bag

All fields are optional for controllers that do not know them. Nothing here changes version 1 behaviour.

### In `view`

```json
"manage": { "v": 431, "open": true, "why": null },
"bag": {
  "slots": 12, "used": 5,
  "currencies": [ { "id": "relics", "name": "Relics", "amount": 34, "icon": "/icon/item/relics.png" } ],
  "items": [ { "key": "3:trinket_sharpening_stone", "id": "trinket_sharpening_stone", "name": "Sharpening Stone",
               "desc": "+10% damage ...", "kind": "trinket", "qty": 1, "icon": "/icon/item/trinket_sharpening_stone.png",
               "usableBy": [271, 274] } ]
}
```

and each entry of `heroes[]` may carry a `sheet`:

```json
"sheet": {
  "path": "Sharpshot",
  "stats": [ { "key": "speed", "label": "Speed", "value": "5" } ], "fit": [40,40,100,60], "reach": [60,60,60,20], "aid": "1234", "roles": [ "Healer" ], "goal": "...",
  "quirks": [ { "name": "Hard Noggin", "good": true, "desc": "..." } ],
  "bonds": [ { "hero": 269, "label": "Friendly", "tone": 1, "formed": false, "score": 15, "max": 20, "desc": "..." } ],
  "skillSlots": 5,
  "skills": [ { "id": "hwm_wicked_slice", "name": "Wicked Slice", "equipped": true, "mastered": false,
                "locked": false, "desc": "...", "icon": "/icon/skill/hwm_wicked_slice.png" } ],
  "trinketSlots": 2,
  "trinkets": [ { "key": "t0:trinket_x", "id": "trinket_x", "name": "...", "desc": "...", "icon": "..." }, null ],
  "combatItem": null
}
```

- `manage.open` is true when the game allows loadout and equipment changes (not during a fight). When false, `why` is a short sentence to show ("In a fight"). `manage.v` changes each time management opens.
- Sheets are sent for all four heroes to every seat. A controller shows other players' heroes read-only.
- `bonds` is the game's Relationships page (R): one entry per other hero. `formed` = a real relationship ("Respectful"); otherwise `label` is the affinity level. `tone` 1 good, 0 neutral, -1 bad. Left out when there are none.
- `bag.items[].key` identifies one stack in the bag for this view only. `kind` is `trinket`, `combat`, `inn`, `stagecoach` or `other`. `usableBy` lists hero ids that may equip it (class restrictions already applied by the server); only `trinket` and `combat` items have it.
- `desc` strings are plain text, at most 300 characters (600 for a relationship). Icons follow the version 1 icon rules; item icons use `/icon/item/<id>.png`.
- A slot in `trinkets` is `null` when empty. `combatItem` uses the same item shape or `null`.

### Controller to server

| type | fields | meaning |
|---|---|---|
| `manage` | `id`, `v` (the `manage.v`), `hero` (number), `verb`, plus per verb: `skill` (string) for `equipSkill` / `unequipSkill`; `item` (bag `key`) and optional `slot` (number) for `equipItem`; `slot` (number) and `what` (`"trinket"` or `"combat"`) for `unequipItem` | Change one of YOUR heroes. |

Verbs: `equipSkill`, `unequipSkill`, `equipItem` (bag to hero; if `slot` is given and occupied, the old item returns to the bag), `unequipItem` (hero to bag).

The reply is a `result` with the same codes as `act`. `notYours` if the hero belongs to another seat (the host with Play for Them on may act for that seat). `nothingToDecide` if management is closed. `failed` if the game refused (bag full, item gone, slot rule). The new state arrives in the next `view`.

Rules: a player changes only their own heroes. Either player may take any item that is in the bag. An item on a partner's hero cannot be taken; the partner must unequip it first. Skills need no approval.

### Implementation notes (server)

Where the plugin's bridge adds to, or differs from, the version 2 text above. Details: `docs/bridge.md`.

Agreed with the controller page:
- `slot` is 0-based. The page always sends `slot` with `equipItem`: the trinket slot index, or 0 for a combat item. For a combat item the server ignores the value. A named EMPTY trinket slot is not honoured as a position (the game puts the trinket in its first free slot); a named OCCUPIED slot means that occupant goes back to the bag first.
- `unequipItem` without `slot` means slot 0.
- Order of messages: after a change the server reads the game again and sends the new `view` to every seat BEFORE the `result` to the requester. The same holds for a `failed` result.
- `usableBy` is always an array on `trinket` and `combat` bag items (`[]` when no party hero can use it) and absent on other kinds.
- `manage.v` changes only when management opens. A request sent while it is closed gets `nothingToDecide` with the why sentence.
- The bag `key` is checked again at the moment the change is carried out: if that stack is no longer in that slot the answer is `failed`, "That item is no longer in the bag", and the game is not called.
- A dead hero still has a `sheet`; the game refuses changes to it (`failed`).
- Currency icons use `/icon/item/<id>.png` like items.
- A skill swap is two requests from the page (`unequipSkill`, then `equipSkill` once the first is `ok`); the server has no swap verb.

Additions (unknown fields, safe to ignore):
- `manage` also carries `itemsOpen` (bool) and `itemsWhy` (string or `null`). Skills can be open while items are locked (an encounter screen, the inn storage, choosing a new hero): `open` is then true, `itemsOpen` false, and an item verb is answered `failed` with `itemsWhy`.
- Items on a hero (`trinkets[]`, `combatItem`) also carry `qty`, and `locked: true` when the game forbids taking the item off.
- `welcome.protocol` is still `1`. Version 2 is recognised by the presence of `manage` in a `view`.

Behaviour to know:
- `ok` for a `manage` means the game has carried it out, not merely that it was accepted. There is exactly one `result` per id, sent when the outcome is known. Its `message` is the same sentence everyone sees as a notice ("Quinn equipped Sharpening Stone on Dismas"). A game refusal reads "The game refused: <reason>" and produces no notice.
- A re-sent id that is still waiting gets no second reply (the one result is on its way); a re-sent id that is finished gets the final outcome with `duplicate: true`.
- If the requester's controller is not connected when the outcome is ready, the `result` is dropped. A re-send of the same id then gets it.
- Requests waiting when a fight starts are answered `failed`, "A fight started". If management closes for another reason they are answered `failed` with that reason.
- During a fight a `manage` is answered `nothingToDecide` ("In a fight"). `busy` means 16 changes are already waiting.
- `manage`, `bag` and every `sheet` are absent until the server has read the party once (no expedition running: `manage.open` is false, `why` "No expedition is running", `heroes` empty).
- Outside a fight `heroes[]` comes from the party sheets: `rank` is the party position + 1, `hp`/`stress` as on the sheet. In a fight the fight's numbers win.
- `stats` holds speed and resistances only; `bag.currencies` holds only currencies that are items in the bag (see `docs/party-adapter.md`).
- A view is kept under about 60 KB: if it would be larger, `desc` becomes `""` for skills that are not equipped, and if that is not enough also for bag items.
- Sheet skill icons and item icons arrive over time, as in version 1; each new one produces a new `view`.

## Version 3: sealed channel, link key in the fragment (applies to local and remote play)

PIN removed 2026-12-15: version 3 used to carry a 6-digit PIN (`hi.pin`, `hello.pin`, `welcome` status `"pin"` with `triesLeft`). None of that exists any more. A new device joins with the link key and the host's Accept. The invite sent the link and the PIN together, so the PIN protected nothing that Accept does not already protect.

Replaces the `?t=<token>` scheme of version 1. Message contents (hello, view, act, manage, result, ...) are unchanged; they now travel inside sealed frames. Wire format of frames, key id and connection ids: `docs/sealed-channel.md`.

### Link
`http://<host>:<port>/#k=<key>`, or over the internet `https://<relay>/g/<room>/#k=<key>` (see "Relay" below). `<key>` is base64url of 32 random bytes, new for every game launch. The fragment is never sent to any server. The page reads it, keeps it in `sessionStorage` and `localStorage` (key `dd2ss.k`), and removes it from the address bar. `GET /` needs no secret.

### Connecting
1. The page opens `ws(s)://<location.host>/ws?kid=<keyId>` (`wss` when the page was served over `https`). The server refuses an unknown `kid` with 403 before upgrading.
2. **The server speaks first**, sealed: `{"type":"hi","protocol":3,"sid":"<server connection id>"}`. `sid` is the server channel's local id (base64url).
3. The page replies, sealed: `hello` as before plus `"peer":"<sid it received>"`. The server checks `peer` equals its own id, otherwise closes (stops replay of an old recording).
4. The server answers `welcome` as before, plus `"echo":"<the client's connection id as the server saw it>"`; the page checks it equals its own id and closes if not. A new device gets `status:"pending"` and waits for the host's Accept.
5. A device that already holds a valid device token for a seat or a waiting place gets that seat or place back without a new Accept.

Any frame that fails to open closes the connection (code 1008). A connection that has not sent a valid `hello` within 5 s of `hi` is closed.

### Limits
- At most 8 devices may wait for host approval; further joins are declined with a message.
- A device the host refused stays refused.
- The link key is the secret. A leaked link lets a stranger appear in the host's waiting list under any name they choose (up to 8 waiting), until the host refuses them or presses New Link. Nobody sees or controls anything before the host's Accept.

### Server address checks
- `Host` must be one of: this PC's own IPv4 `:port`, `localhost:port`, `127.0.0.1:port`, or an entry of the remote allow-list (exact `host[:port]` strings supplied while remote play is on).
- `Origin` on WebSocket upgrades, when present, must be `http://` + an allowed host, or an entry of the remote origin allow-list (for example `https://play.ashmatonia.dev`).
- `X-Forwarded-For` / `CF-Connecting-IP` are read only when the socket's peer is loopback, and only for display and limits. Loopback is never treated as trusted for joining.

### Icons
`GET /icon/...` stays unauthenticated (public game art thumbnails, cacheable).

### Implementation notes (server, v3)

What the server really does, where the text above leaves room. Code: `src/Plugin/Web/MiniServer.cs`, `src/Plugin/Coop/CoopHub.cs` (+ `Coop/Hub/*.cs`).

Handshake:
- `hi` is sealed and is the first frame on the connection. It leaves on the hub's next frame after the upgrade (a few milliseconds in game), and the 5 seconds count from then.
- Before a valid `hello`, every other message is ignored (not answered, not an error). Only the 5-second limit closes the connection.
- `hello.peer` is required on the first `hello` of a connection. On a later `hello` on the same connection it may be left out; if present it must still be right. A wrong or missing `peer` closes with 1008 and no `welcome`.
- `welcome.protocol` is `3` on a sealed connection (and still `1` on a version 1 token connection). `welcome.echo` is on every `welcome` of a sealed connection, including the later `seated` one after the host accepts.
- Every close caused by the sealing rules is code 1008 with a neutral reason; the page is never told which check failed. The host's log gets one line per 5 seconds at most.
- Raw size of a client frame on a sealed connection: at most 10976 characters (8192 bytes of JSON once sealed); larger closes with 1009. Server to client: a sealed frame of up to about 342 KB can occur in theory (256 KB of JSON); in practice a view is kept under 60 KB of JSON, about 80 KB sealed. The WebSocket layer refuses to send anything over 512 KB.
- Sealed frames are text frames. Binary and fragmented frames close the connection (1003), as before.

Limits:
- Eight devices already waiting for the host: `status:"rejected"`, "Too many devices are already waiting for the host. Ask the host to accept or refuse them, then try again." The connection stays open.

Host actions the page will see:
- Removed by the host: `bye` with "The host removed this device.", then close 1000. As with every `bye`: do not reconnect automatically. If the player reloads, the stored token still opens the seat, unless the host chose to forget the device: then the token counts as unknown and the device joins as new (Accept again).
- New link made by the host: `bye` with "The host made a new link. Ask the host for it.", then close 1000. The old key id now gets 403 on connect; the stored key (`dd2ss.k`) is useless and should be dropped when a connect attempt is refused. Seats and device tokens survive: a player who opens the new link is back in the seat without a new Accept. This is the F8 panel's **New Link** (in place of New PIN since 2026-12-15).

Addresses:
- `Host`: `localhost:port` is accepted only on a connection that arrived on loopback, and `<ip>:port` only when `<ip>` is the address the connection arrived on. An allow-list host without a port (the relay's name) also matches with `:443` or `:80`; one with a port is exact. Matching ignores letter case.
- `Origin` (WebSocket upgrade only, when present): `http://` + the `Host` of that same request, or an allow-list origin (letter case and the scheme's default port ignored). `Origin: null` is refused.
- A forwarded address is taken from `CF-Connecting-IP`, else the first entry of `X-Forwarded-For`, only on a loopback socket and only if it is a plain IP address. A loopback connection that carries one, or that used an allow-list host, is shown to the host as "internet (relay)" when it used the relay's host name, else as "internet (proxy)" (a reverse proxy of the host's own on this PC; before 1.0.2 this read "internet (tunnel)"). Direct internet guests read "internet (router)" or "internet (own port forward)" the same way, else "internet (direct)". It gets no other treatment: same key and Accept as everyone.

Page delivery:
- `GET /` carries `Content-Security-Policy: default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`. So: no outside files, no fonts or media from `data:`, no `eval` or text timers, no framing.

Version 1 links: `/ws?t=<token>` is accepted only while the hub's `AllowLegacyToken` is true (true until the wiring task turns it off), otherwise 403. `GET /?t=...` still returns the page; the query is ignored.

## Relay (internet play, since 2026-12-08)

The relay at `play.ashmatonia.dev` passes the sealed frames above between phone and mod without the key. Code: `relay-go/` (the Go program that runs at that address since 2026-12-11, on the owner's own server with Cloudflare in front as a proxy), `relay/src/relay.js` (the earlier Cloudflare Worker, one Durable Object per room, kept as the fallback; same wire protocol) and `src/Plugin/Remote/RelayLink.cs`, `RelayGuest.cs`. Plain words: `relay/README.md`.

Phone side, all under the room's own path (`<room>` = 16 characters `a-z2-7`):
- `GET /g/<room>/` returns the controller page the relay keeps for the host's mod version (never one from the host), with a CSP that allows only that page's two scripts by hash. No host: 503 with a plain page, title "The host's game is not connected", body "If they restarted the game, this link is old: ask them for a new one. Otherwise ask them to turn remote play on, then reload this page.", and a link to the start screen.
- `wss://<relay>/g/<room>/ws?kid=<keyId>`, `Origin` must be the relay itself. Wrong `kid`: 403; no host: 503. A full room (12 guests already) or too many typed-code guests at once: the line is opened and closed at once with close code 4503 (reason `full` or `busy`), because a page cannot read an HTTP status; the page says the game is full right now. Frames are exactly the sealed frames above.
- `GET /g/<room>/icon/<a>/<b>.png` is asked from the mod; only PNG or WebP comes back, else 404.
- Flow check: after about 1 MB to a guest the relay sends `~<random>`; the page sends it straight back. 4 MB unanswered closes the guest with 1013. A guest text over 16 KB closes with 1009, more than 1000 texts in 10 s with 1013.

Mod side, one line per running game:
- `wss://<relay>/host?page=<page id>&v=1&n=<start number>&kid=<keyId>` with `Authorization: Bearer <secret>` (43 base64url characters, new each launch) and no `Origin`. `<room>` is the first 16 base32 characters of `SHA-256("dd2-relay-room:" + secret)`. `page id` is the first 16 hex characters of the SHA-256 of the controller page. A line with a smaller `n` than the one connected gets 409.
- Every text message is a letter, a number, a colon, the rest.
  - Relay to mod: `o<guest>:<keyId> <guest address>` a guest arrived · `m<guest>:<frame>` · `c<guest>:` the guest left · `g<request>:icon/...` a picture is wanted · `q` answer to `p`.
  - Mod to relay: `p` still there? (answered without waking the room) · `m<guest>:<frame>` · `c<guest>:<close code>` send this guest away · `k0:<keyId>` the host made a new link (older links then get 403) · binary: 4-byte request number (big-endian), then the picture; nothing after the number means not found.
- Close codes to the mod: 4000 a newer start took over · 4408 the room is a day old · 4410 no guest for an hour · 4426 the relay does not have this page (mod version) · 4427 relay protocol too old · 1013 the mod sent too much (over 1 MB in one message or 3000 messages in 10 s). The mod stops for good on 4000, 4426 and 4427 and calls again on any other code; the link stays the same because the room comes from the secret.
- When the mod's line closes, every guest in the room is closed with 1012.
- Per internet address and minute: 60 new lines (`/host`, `/ws`), 1500 page and picture loads; more gets 429.

## Host phone: Play for them and Remove a player (2026-12-09)

Only from the host seat over a sealed link; anything else is ignored. Server code: `src/Plugin/Coop/Hub/HostPhoneSeats.cs`.

| Controller → server | Fields | Effect |
|---|---|---|
| `playFor` | `seat`, `on` (bool) | The F8 panel's "Play for Them" / "Give Back" (`CoopHub.SetTakeover`). |
| `remove` | `seat` | Remove a player: `CoopHub.KickSeat(seat, forget: true)`. The phone gets `bye`, the seat is freed, its heroes go to the host, and that device must join again (the host's Accept). The page asks "Remove …?" once more before it sends. |

Answer to the host's phone only: `hostnote` with `ok` (bool) and `text` ("You play for Quinn now.", "Quinn has control again.", "Quinn was removed. Their heroes are yours now.", "That is your own seat.", "That player is not here any more."). The new seat list arrives in the next `view`. The page shows a "Players" list in its Settings menu when `you.isHost`.

## Host controller code: the host's own phone (2026-12-10)

The F8 panel's **Connect Your Phone** shows the HOST CONTROLLER QR: the room's link (same Wi-Fi first,
else the remote play link) with a one-time code after the key, `…/#k=<key>&h=<code>`. Server code:
`src/Plugin/Coop/Hub/HostClaim.cs`; flow and screens: `docs/host-panel-flow.md`.

- The code: 22 base64url characters (128 random bits). One at a time, single use, dead after 5 minutes or when the
  panel stops showing it. It is in the fragment, so no server and not the relay sees the link's code; the page keeps
  it in memory only (never stored or logged) and removes it from the address bar with the key.
- `hello` (sealed only) gets `claim` (the code) and `device` (the page's guess: "Pixel 7", "iPhone", "Android phone",
  at most 24 characters; a hint for the host, not proof). The page sends them once, in the first hello, and with them
  it skips its name screen (the name may be `""`, then the host seat's name is used). It is sent
  even when the page has a device token: the code comes first.
- Live code: the device waits in the Accept list as a **host claim**. `welcome` `status:"pending"` with
  `hostClaim:true` and `message` "Confirm on the PC: press "Yes, That's Me" at the top of the F8 panel." (again on
  every reconnect while it waits). The page shows "Confirm on the PC". On the PC: "Your phone (Pixel 7) wants to be
  the host controller", **Yes, That's Me** (`CoopHub.ClaimHost`: the device gets seat 1 and `welcome` `seated`, seat 1;
  an Accept from the host's phone (`join`) does the same) or **No** (`rejected` as for any refused device).
- Code not live (used, expired, closed, wrong, or on a plain version 1 link): nothing is used up and the hello goes on
  as a normal join. The first answer's `message` starts with "That host controller QR code has expired or was already
  used, so this phone joins like a player." (before "Waiting for the host to accept.").
- A watcher hello (`role:"watch"`) ignores `claim`.

## Screen cards: run end, tutorials, memories, hero death (2026-12-09)

For game screens no other card covers. Server code: `src/Plugin/Coop/Screens/ScreenFeed.cs` (game-free), `src/Plugin/Coop/Hub/ScreenCards.cs` (wiring), `src/Plugin/Adapter/Screens/GameScreensApi.cs` (game side).

Server → controller `screens`: `cards[]`, sent to each connection on connect and whenever what that seat sees changes. Each card: `kind`, `key` (the same while it is the same screen), `title`, `text`, `lines[]`, `may` (this seat may press), `button`, and per kind:
- `runEnd` (the run's results): `ready[]`, `waiting[]` (everyone at the table who is not ready, also a player who is away; not one the host plays for). Every phone says Ready; the last one makes the server press the results' Continue.
- `tutorial`: anyone's "Got it" closes the tutorial page (the game's own close).
- `memory` (the Altar of Hope's memory picker): `hero`, `heroName`, `chooser` (0 = anyone), `chooserName`, `options[]` (`id`, `name`, `desc`). The hero's owner chooses. One who is away is waited for (`text` says so) until the host presses Play for Them or Remove; then the host chooses. For the host's own heroes anyone may when the host has no phone.
- `heroDeath`: only in the owner's cards, for 2 minutes or until OK. Everyone also gets a notice "Vann has died (Quinn's hero)". Nothing to press on the Shared Screen.
- `stuck`: "The Shared Screen needs a click", when one of those screens is up but cannot be read, or reading throws. Anyone's Continue presses that screen's own Continue / close.

Controller → server `screen`: `key`, `verb` (`ready`, `unready`, `continue`, `choose`, `ok`), `option` (for `choose`). The server re-reads the Shared Screen first; a `key` that is no longer up is refused. Answer `screennote` (`ok`, `text`), except for a `ready` that is not the last one and for `ok`.

## Screen share and watchers (2026-12-10)

Full design: `docs/screen-share.md`. In short:

- New guest messages: `watch {on}`, `rtc {w, kind, …}`, `qr {base}` to the mod; `share`, `sharenote`, `rtc`, `joinqr`
  from it. All inside the existing sealed channel, so the relay carries them unread.
- A hello with `role:"watch"` (the watch link, `#k=…&w=1`) makes a **watcher**: no seat, `welcome` with
  `status:"watch"`, no `view`, every action refused. Ids from 1 000 000 in the same Accept list
  ("wants to watch"); a watcher always needs the host's Accept.
- The host's share page connects with a second key (`/ws?kid=<share key id>`), only from this PC
  (loopback and a `127.0.0.1`/`localhost` Host). Its messages are listed in `docs/screen-share.md`.
