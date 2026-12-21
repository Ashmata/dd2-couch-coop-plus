# Joining with a typed code

Status (dd2-62, 2026-12-10): built and tested outside the game; not tried in the game, not on the live relay, and no
outside review of the cryptography. The controller page uses it since 2026-12-10 (see "What the page needs"; checked
with the mock server, which plays the game's side in `tools/controller-mock/typed_code.py`).

## In plain words

Today a guest joins by scanning the QR code or opening the link. The link carries a long secret key after `#k=`.
Someone on a laptop on a call cannot scan, and reading out 43 random characters is no fun. So the host can also
show a **short code**, for example `K7MP-3QXD`, and the guest types it at `play.ashmatonia.dev`.

A short code is far too easy to guess to be used as a key. So the phone and the game run a **password-authenticated
key exchange** (a "PAKE") with it: both sides prove to each other that they know the same code without sending it,
and out comes a strong key that only these two have. Someone who watches all the traffic, the relay included,
learns nothing that helps them guess the code. Someone who tries to guess gets exactly **one guess per try**, and
the game only allows a few tries.

Over that strong key the game hands the phone the normal link key. From there on everything is the same as a
scanned link: the host still has to press Accept, and all limits stay.

The code:

- 8 characters, shown as two groups of four: `K7MP-3QXD`. Letters and digits without the ones people mix up: no
  `0`, `O`, `1`, `I`. Lower case, spaces and dashes are fine when typing.
- The first four (`K7MP`) tell the relay which game it is. The relay chose them and knows them. The last four
  (`3QXD`) are made by the game and never leave the host's screen and the guest's fingers.
- Made only when the host asks for one (F8 panel, "Code to Type" under More Options, while remote play is on).
- Lives **10 minutes**. Dies after **5 wrong tries**. Several friends may use the same code while it lives.
- Works over Auto Relay and at the game's own address: home network, the router way, own port forward (see "Home network").

What the relay sees: the first four characters, which room they belong to, when someone looks them up, and the
key-exchange messages, which are random-looking numbers. It does not see the last four characters or any key.

## Threats and what stops them

| Who | Tries to | What stops it |
|---|---|---|
| Someone watching the network, or the relay itself, passively | Work out the code or the key from the recorded exchange | CPace: the messages are random curve points; testing a guess needs a live run. |
| A stranger online | Guess the code | One guess per run, 5 wrong runs kill the code, 10 minutes at most. Chance per code about 5 in a million. A right guess only reaches the host's waiting list: then still Accept. |
| A stranger online | Find live codes by trying first halves | The first half only finds a room, which already is public in every link. Lookups count against the relay's 60-per-minute limit. |
| The relay, actively | Pretend to be the game to a guest, or a guest to the game | Still one guess per run; it does not know the last four characters. |
| Someone who replays an old exchange | Get a new link key | The game picks a fresh random session id (`sid`) for every run; old messages do not fit. |
| A guest with a typo | | Counts as one wrong try; the page says "That code did not work". |

**Not protected:**

1. **The relay hands out the page.** Whoever controls the relay (its Cloudflare account) could serve a page that
   sends the typed code, or the link key, somewhere else. Same as today with `#k=`.
2. **Anyone who hears or sees the code** in its 10 minutes can use it, like anyone who sees the link: they can ask to
   join under any name. The host's Accept is the guard for that (PIN removed 2026-12-15, Ashmata).
3. **Burning a code.** A stranger who finds a live first half can spend its 5 tries on purpose. The host then makes
   a new code. Annoying, not dangerous.
4. **After joining, the guest holds the normal link key**, exactly like a guest who scanned the QR code. Everything
   in [sealed-channel.md](sealed-channel.md) "What this protects" applies from then on.
5. **Side channels and audit.** New code, checked against the published test vectors and between C# and JavaScript,
   not by a cryptographer. Neither runtime promises constant time.
6. **Traffic shape.** The relay sees that a code was used, from which internet address, and when.

## For engineers

### Which PAKE

**CPace**, cipher suite **CPACE-X25519-SHA512**, from the CFRG draft `draft-irtf-cfrg-cpace-21` (April 2026, sent
to the RFC Editor). Reasons: standardised and balanced (both sides know the same code, nothing stored), one round,
and on X25519 it needs only a Montgomery ladder, which both sides already have (`Curve25519.Multiply`,
`Dd2Sealed._x25519`). New pieces, all from published specs with their official vectors:

| Piece | Spec | Vectors | C# | JS |
|---|---|---|---|---|
| SHA-512 | FIPS 180-4 | NIST examples | .NET `SHA512` | new, `typedcode.js` |
| Elligator 2 map to Curve25519 (u only) | RFC 9380 section 6.7.1, CPace draft A.5 | RFC 9380 J.4.1/J.4.2 (`u[0]` to `Q.x`, 15 cases) and CPace B.1.1 | `Curve25519.Elligator2` | `typedcode.js` |
| CPace (generator string, lv_cat, ISK) | CPace draft sections 6-8, A.1-A.3 | CPace A.1-A.3, B.1.1-B.1.5, B.1.10 | `Crypto/CPace.cs` | `typedcode.js` |

Nothing else is invented: CPace is used exactly as specified, and the result is fed into the existing sealed channel.

### Inputs

| CPace input | Value |
|---|---|
| PRS | ASCII of the 8 code characters, upper case, no dash (`K7MP3QXD`) |
| CI | `lv_cat("dd2-typed-code-v1", room)`; `room` is the 16-character relay room name. Binds the run to this game. |
| sid | 16 random bytes, made by the game for each run and sent first |
| ADa / ADb | `"dd2 guest"` / `"dd2 host"` (fixed, not sent) |
| roles | initiator-responder: guest = A (sends Ya), game = B; `transcript_ir` |

`ISK = SHA-512(lv_cat("CPace255_ISK", sid, K) || lv_cat(Ya, ADa) || lv_cat(Yb, ADb))`. Either side aborts when K is
all zero (low-order point). The channel key is `SHA-512(lv_cat("dd2-typed-code-key", ISK))[0..32]`: the draft
recommends a KDF step over ISK before use.

### Messages on the code connection

A guest opens `wss://<relay>/g/<room>/ws?code=<first four>`. The mod handles this connection itself (it does not
forward it to its web server). All text frames:

1. game: `{"type":"code","v":1,"sid":"<b64u 16 bytes>"}`
2. guest: `{"type":"ya","ya":"<b64u 32>"}`
3. game: `{"type":"yb","yb":"<b64u 32>","box":"<one sealed frame, server to client>"}`; the frame, under the channel
   key, holds `{"k":"<43-char link key>"}`.
4. guest: one sealed frame, client to server, `{"type":"ok"}`. This is the key confirmation (draft section 10.4):
   the game counts the try as good only when it opens. Then the game closes with 1000.

The guest can tell a wrong code at step 3: the frame does not open. The sealed frames use the normal
`SealedChannel` / `Dd2Sealed.channel` with the channel key, so direction, connection ids and counters are checked as
always. The page then stores the link key as `dd2ss.k` and joins as if it had come from `#k=`. That is the one
place the PAKE changes: it replaces "key from the link", nothing after it.

Close codes from the game to the guest: 4401 wrong code (confirmation did not open), 4404 no live code, 4429 this
code has used up its tries, 4408 too slow (30 s for the whole run).

### Counting tries (game side, `Remote/TypedCodeDesk.cs`)

- A try is counted as wrong when Ya arrives, and given back when the confirmation opens. So a guest who leaves
  half-way also costs a try, and no timer is needed for counting.
- 5 wrong: the code dies at once, the relay is told to forget it, open code runs are closed with 4429.
- 10 minutes after it was made, the same. A new code replaces the old one at once.
- At most 3 code runs at once; a run has 30 seconds.

### Relay

- Mod to relay `t0:` = "give me a first half". The room picks 4 random characters from the code alphabet and
  claims them in a Durable Object named `code:<four>` (class `Code`), for 10 minutes. Taken: tries again (up to 8
  times). Answers `t0:<four>`, or `t0:` when it could not. The room remembers the four in the host's attachment.
- Mod to relay `x0:` = "forget the code".
- `GET /c/<four>` (counts against `CALLS`, 60 a minute per address): the `Code` object answers the room, and the
  relay redirects (302) to `/g/<room>/`. The browser keeps the `#c=...` fragment across the redirect. Unknown or
  old: a 404 page "No game has that code".
- `GET /` is a small page with one input. Its script (allowed by hash) turns `k7mp 3qxd` into
  `/c/K7MP#c=K7MP3QXD`. The full code only ever sits in the fragment, which browsers do not send.
- `wss://<relay>/g/<room>/ws?code=<four>`: allowed only while that room's live first half is `<four>`, at most 3 at
  once per room, same `Origin` rule as `?kid=`. The mod hears `n<guest>:<four> <address>`; messages and closing
  work like any guest (`m`, `c`).
- Old mods never send `t0:`, so nothing changes for them. A new mod on an old relay gets no answer to `t0:` and the
  panel says typed codes are not available. The relay line version stays `1`.

### Page

`src/Plugin/Web/page-parts/typedcode.js` defines one global, `Dd2Code` (ES5, needs `Dd2Sealed` loaded first):

```js
Dd2Code.normalise(text)             // "K7MP3QXD" or null
Dd2Code.display(code)               // "K7MP-3QXD"
Dd2Code.fromFragment(location.hash) // "#c=K7MP3QXD" -> "K7MP3QXD" or null
Dd2Code.join(code, function (err, key) { ... })  // key: Uint8Array(32) link key; err: see below
```

`join` opens the code connection on the page's own room and returns the link key. Errors: `format`, `wrong`,
`expired`, `used`, `slow`, `network`. Plain texts for them are in `Dd2Code.messages`.

### What the page needs (for whoever owns `index.html`)

Done (2026-12-10): all four points below are in the page. `tools/controller-mock/sync_sealed.py` now checks both pasted
scripts; the "typed code" block of `check_page.py` covers the field, every error, `#c=` and a real CPace run against
the mock (`code=<8 characters>|off`). The room page is `/g/<room>/`; the home page (`/`) has the same field since
2026-12-10 (see "Home network").

1. Paste `src/Plugin/Web/page-parts/typedcode.js` verbatim into its own `<script>` right **after** the sealed.js
   script (it uses `Dd2Sealed`). `relay/build.py` accepts the page's third script and the relay allows it by hash.
2. On start, before looking for `#k=`: `var typed = Dd2Code.fromFragment(location.hash)`. If there is one, remove the
   fragment from the address bar (as for `#k=`), show "Checking the code…", and call
   `Dd2Code.join(typed, function (err, key) { ... })`. On success treat `key` exactly like a key from `#k=`: store
   `Dd2Sealed.b64uEncode(key)` as `dd2ss.k`, then connect and show the name screen as usual.
3. When the page is opened at `/g/<room>/` with no key and no code (today: "ask the host for a new link"), also show
   a field "Type the code from the host's screen" (8 characters, `autocapitalize="characters"`, `autocomplete="off"`)
   and a Join button that calls the same `Dd2Code.join`.
4. Errors: show `Dd2Code.messages[err]` under the field and let the guest type again:

| `err` | Text |
|---|---|
| `format` | A code has 8 letters and digits, like K7MP-3QXD. |
| `wrong` | That code did not work. Check it and try again. |
| `expired` | That code has run out. Ask the host for a new one. |
| `used` | That code was tried too often. Ask the host for a new one. |
| `slow` | That took too long. Try again. |
| `network` | Could not reach the game. Check the internet connection and try again. |

A wrong try costs one of the code's 5 tries, so do not retry by yourself.

### Checking it

| What | How | Last run |
|---|---|---|
| C#: SHA-512, Elligator 2 (15 RFC 9380 cases), CPace B.1 and low-order points, code rules, runs, C# against JS runs | `tests/Crypto` (`CPaceTests`) | 42 passed (whole project) |
| JS: the same vectors in headless Chrome on a non-secure page, C# runs opened in JS | `python3 tools/crypto-vectors/run_js.py`, then `tests/Crypto` again | 761 checks passed |
| Game side: tries, life, relay lines | `tests/Remote` (`TypedCodeDeskTests`) | 213 passed (whole project) |
| Panel line | `tests/Bridge` (`TypedCodePanelTests`) | 322 passed (whole project) |
| Relay: first half, redirect, code guests, limits; a real browser types a code and gets the key through the real mod line | `relay/test_relay.py` (runs `relay/test_codes.mjs`) | 58 passed |

`tools/crypto-vectors/cpace-vectors.json` is made by `official_cpace.py` from the two published texts, so no value
was typed by hand. A whole run (both ends) takes about 30 ms in headless Chrome on the development PC.

### Home network, router way, own port forward

Status (2026-12-10): game side built and tested outside the game (`wt/sturdy`); the page offers it on `/` (`wt/page2`).

- The game's own web server takes `ws://<address>/ws?code=<first four>` (`MiniServer.CodeDoor`, `Coop/CodeDoor.cs`).
  The connection goes to the code desk, never to the hub. Same `Host` and `Origin` rules as `?kid=`; `code` together
  with `kid` or `t` is refused (400); first half not 4 characters of the alphabet: 400; no door: 404; more than 4
  code connections at once: 503. Messages: the same four as on the relay, at most 1 KB each.
- CPace's room for these runs is the fixed word `home` (`TypedCodeDesk.HomeRoom`), because the page at `/` has no
  relay room. Both ends know which way they came, so a run made for one cannot be finished on the other.
- **One desk, one code, one count.** A code from the relay also works at the game's own address, and its tries, its
  10 minutes and its 3 runs at once are shared between both ways.
- **Without the relay** (relay off or unreachable) "Code to Type" makes the whole code in the game
  (`TypedCodeDesk.AskHere`): it never reaches the relay, works only at the game's own address, and survives the relay
  line coming and going. A relay code dies with the relay line, and its open home runs are closed with 4404.
- Panel words: relay view "They type K7MP-3QXD at play.ashmatonia.dev" (as before); other ways, or a code made without
  the relay, "They open 203.0.113.9:26953 and type K7MP-3QXD" (the address of the link in view; the home address when
  the relay view shows a home-only code). Switching remote play off forgets a home code.
- Tested: `tests/Remote/TypedCodeHomeTests` (desk), `tests/Bridge/HomeTypedCodeTests` (real server, real WebSocket
  client, panel words), `tools/integration-smoke/run_homecode.py` (the page's own `Dd2Code.join` in a real browser
  against the real server, no relay).

**What the page does** (built 2026-12-10, `wt/page2`; nothing in `typedcode.js` changed). Checked by the "typed code
at home" block of `check_page.py` (the mock answers `/ws?code=` in room `home`) and by `run_homecode.py`, which now
types the right code into the home page's own field against the real server:

1. On the home page (`/`), with no key in storage and no `#k=`, also show the same code field and Join button as on
   the room page.
2. Call `Dd2Code.join(code, done, { room: 'home', url: (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws' })`.
   On the room page (`/g/<room>/`) keep calling it without options. `#c=` on the home page works the same way.
3. Error texts as above. `expired` also means "no code here right now", so the text "That code has run out. Ask the
   host for a new one." fits.

### Left out this round

- A "Code to Type" button while remote play is off (couch only): the code line lives in the panel's remote section.
- Putting the relay online: the new version adds a Durable Object class (`Code`, migration `v2`), so it needs a
  `wrangler deploy` that a human approves.
