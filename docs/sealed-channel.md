# Sealed channel

How controller messages are encrypted and authenticated between the page and the plugin. This is the
"Sealed messages" item of the security model in [remote-design.md](remote-design.md), written down exactly
enough that the page and the server can be wired up independently.

Status: **in use by the mod and the phone page.** Every controller connection is sealed this way; `sealed.js` is part
of the controller page.

| Side | File | Entry point |
|---|---|---|
| Plugin (C#, net472, no Unity/game types) | `src/Plugin/Crypto/SecretBox.cs`, `SealedChannel.cs`, `Base64Url.cs` | `Dd2CouchCoopPlus.Plugin.Crypto.SealedChannel` |
| Page (ES5, one global, no dependencies) | `src/Plugin/Web/page-parts/sealed.js` | `Dd2Sealed` |
| Tests | `tests/Crypto/`, `tools/crypto-vectors/` | see "Checking it" |

## The pieces

- **Cipher:** NaCl `crypto_secretbox_xsalsa20poly1305` ("secretbox"). 32-byte key, 24-byte nonce, output is
  `tag(16) || ciphertext`. Chosen because it needs no WebCrypto: the page works over plain `http`, where
  `crypto.subtle` does not exist. Only `crypto.getRandomValues` is needed.
- **Session key:** 32 random bytes made by the plugin (`SealedChannel.NewKey()`). It is used directly as the
  secretbox key; there is no key derivation step.
- **Link:** `http://host:port/#k=<key>` where `<key>` is base64url of the 32 bytes: always 43 characters, no
  padding (`SealedChannel.KeyToText(key)`). Browsers do not send the fragment to any server.
- **Key id:** `base64url( SHA-256( "dd2ss-keyid" || key )[0..8] )`: 11 characters. `"dd2ss-keyid"` is 11 ASCII
  bytes, immediately followed by the 32 key bytes. It is safe to show: it identifies the key without revealing it.
- **base64url:** RFC 4648 section 5 alphabet (`A-Z a-z 0-9 - _`), **no `=` padding**. Decoders are strict on both
  sides: no other characters, no whitespace, no length of 1 mod 4, unused bits in the last character must be zero.

## Connecting

1. The page reads the key: `var key = Dd2Sealed.keyFromFragment(location.hash)`; `null` means the link is
   incomplete (show "ask the host for a new link"; do not connect).
2. It opens `ws(s)://host/ws?kid=<Dd2Sealed.keyId(key)>`.
3. The server compares `kid` with `SealedChannel.KeyId(sessionKey)`. No match: refuse the upgrade (strangers
   and stale links are turned away before any sealed work). Match: create `SealedChannel.ForServer(key)` **for
   this connection**; the page creates `Dd2Sealed.channel(key, true)` **for this connection**.
4. Every WebSocket message after that, in both directions, is one **text** frame holding one sealed frame.
   Binary frames and unsealed text are protocol errors: close.
5. A new WebSocket connection (reconnect) always gets new channel objects on both ends. Never reuse one.

`kid` only selects and pre-filters. It proves nothing: anyone who saw the address can repeat it. Proof of
holding the key is the first frame that opens.

## Frame format

```
frame  = base64url( nonce || box )                 one WebSocket text frame, no padding
nonce  = conn_id || counter || direction || zeros  24 bytes
           conn_id    8 bytes   random, chosen by the SENDER when it creates its channel; same for all its frames
           counter    8 bytes   unsigned big-endian; 0 for the sender's first frame, then +1 per frame
           direction  1 byte    0x01 = client (page) to server, 0x02 = server to client
           zeros      7 bytes   0x00
box    = secretbox( utf8(text), nonce, key )       16-byte Poly1305 tag, then ciphertext (same length as the text)
```

Decoded size is `40 + utf8_length` bytes; the frame is `ceil((40 + n) * 4 / 3)` characters. Each direction has
its own `conn_id` and its own counter. `text` is whatever the protocol sends today (the JSON messages in
[protocol.md](protocol.md)); this layer does not look inside it.

Worked example (from `tools/crypto-vectors/vectors.json`, `channels[0]`, second frame, text `a`): the first 32
characters of every frame in a conversation share the `conn_id`, and the decoded bytes 8..15 count 0, 1, 2...

### What the receiver checks, in this order

| # | Check | Error |
|---|---|---|
| 1 | frame length is at most `ceil((40 + max_receive) * 4 / 3)` characters | `oversize` |
| 2 | strict base64url | `base64` |
| 3 | at least 40 bytes | `short` |
| 4 | byte 16 is the **other** side's direction | `direction` |
| 5 | bytes 17..23 are zero | `nonce` |
| 6 | `conn_id` equals the one from the first accepted frame (skipped for the first frame) | `connection` |
| 7 | counter equals the number of frames accepted so far (so: 0, 1, 2, ... no repeats, no gaps, no reordering) | `counter` |
| 8 | Poly1305 tag verifies (constant-time compare), then decrypt | `auth` |
| 9 | plaintext is well-formed UTF-8 | `utf8` |

State (peer `conn_id`, expected counter) changes only after step 8 succeeds, so forged frames cannot move it.
**On any error, close the connection.** Do not tell the other side which check failed. Both implementations
return the same error words; they are for the host's log only.

### Size limits (UTF-8 bytes of plaintext)

| Direction | Default | Enforced by |
|---|---|---|
| client to server | 8 KB (8192) | page refuses to seal more; server rejects more |
| server to client | 256 KB (262144) | server refuses to seal more; page rejects more |

Configurable per channel: C# `new SealedChannel(key, isClient, maxSendBytes, maxReceiveBytes)`, JS
`Dd2Sealed.channel(key, isClient, { maxSend: n, maxReceive: n })`. Both ends must agree. The WebSocket layer
should also cap raw frame size (about 11 KB of text for client frames) before it even gets here.

## API

### JavaScript (`Dd2Sealed`)

```js
var key = Dd2Sealed.keyFromFragment(location.hash);      // Uint8Array(32) or null. Strict: "#k=" + 43 chars
var kid = Dd2Sealed.keyId(key);                          // "…11 chars…" for /ws?kid=
var ch  = Dd2Sealed.channel(key, true);                  // true = client. One per WebSocket connection.
ws.send(ch.seal(JSON.stringify(msg)));                   // throws Error('oversize') above the send limit
var r = ch.open(event.data);                             // {ok:true, text:"..."} or {ok:false, error:"auth"}; never throws
ch.localId(); ch.peerId();                               // connection ids as base64url (peerId is null before the first frame)
Dd2Sealed.randomBytes(n);                                // crypto.getRandomValues
```

Also exposed for tests and integrators: `secretbox(msg, nonce, key)`, `secretboxOpen(box, nonce, key)` (null on
failure), `sha256(bytes)`, `b64uEncode`, `b64uDecode` (null on failure), `utf8Encode`, `utf8Decode`.

The file defines exactly one global (`var Dd2Sealed`), uses ES5 syntax, and has no imports, so it can be pasted
into the page's inline script as is. `tools/crypto-vectors/run_js.py` fails if that stops being true.

### C# (`Dd2CouchCoopPlus.Plugin.Crypto`)

```csharp
byte[] key = SealedChannel.NewKey();                     // once per session
string link = baseUrl + "/#k=" + SealedChannel.KeyToText(key);
string kid = SealedChannel.KeyId(key);                   // compare with ?kid= on the WebSocket request

var ch = SealedChannel.ForServer(key);                   // one per accepted connection
string frame = ch.Seal(json);                            // ArgumentException above the send limit
if (!ch.TryOpen(incoming, out string text, out string error)) { /* log error, close */ }
ch.LocalId; ch.PeerId;
```

`SecretBox.Seal(message, nonce24, key32)` / `SecretBox.TryOpen(box, nonce24, key32, out message)` are the raw
primitive. `TryOpen` (both classes) never throws.

Threading: `TryOpen` belongs to the connection's single reader. `Seal` may be called from several threads (the
counter is locked), **but frames must be put on the wire in the order they were sealed**; if more than one thread
writes to a connection, seal and send under one lock.

## What this protects, and what it does not

Protects, given the key stays secret:

- Nobody without the link can read controller messages or have a message accepted, on any path (LAN, direct,
  relay, including whoever runs the relay).
- Within a connection: no altering, replaying, reordering, dropping-in-the-middle, or bouncing a frame back to
  its sender.

Does **not** protect, and the integrator has to handle:

1. **A plain-`http` page can be replaced in transit.** On LAN and direct links the page (and this very
   script) arrives unauthenticated. Someone on the network path (the same Wi-Fi, a router, an ISP) can serve a
   modified page that sends the fragment key to them. After that they hold the key and everything above is void
   for that session. The sealing cannot fix this: it defends against people who only *watch* the traffic or who
   connect to the port from elsewhere, not against someone who can *change* the page as it is delivered. Only
   the `https` relay path closes this (and then the trust moves to whoever runs the relay, which hands out the page, and its TLS). Host
   Accept limits what a stolen key can do, because the thief still has to be approved as a player (the PIN
   that also stood here was removed 2026-12-15, Ashmata). Until the host refuses them or presses New Link, a
   stranger with the link can appear in the waiting list under any name they choose (up to 8 waiting); nobody
   sees or controls anything before Accept.
2. **The key is a bearer secret.** Anyone who gets the link (screenshot, chat log, browser history, synced tabs,
   shoulder) has the key. Make a new key per session and when remote play is switched off and on. All
   controllers share the one key, so one player could, with network access, read or forge another player's
   frames; this layer does not tell players apart (the join/seat logic does).
3. **Whole-connection replay.** A recording of one side of an old connection, replayed from its first frame on a
   **new** connection, passes every check above (new connection, counter starts at 0 again). Without a
   countermeasure a network attacker with a recording could replay a guest's join-and-actions sequence. Fix at
   the protocol level, cheaply, with the connection ids: the server sends the first frame (a hello); the
   client's first frame (the join) carries `ch.peerId()`, i.e. the server's `conn_id` it just saw; the server
   checks it equals its own `LocalId` and closes otherwise. For the other direction the server echoes the
   client's `conn_id` (`PeerId`) in its reply and the page checks it against `ch.localId()`. Because `conn_id`
   is 8 fresh random bytes per connection, an old recording cannot contain the right value. **Recommended for
   the integrator; not enforced by this library.**
4. **Truncation at the end.** An attacker can cut the connection; frames after the cut are simply never seen.
   Gaps in the middle are detected, a missing tail is not (nothing can, short of an explicit goodbye message).
5. **Traffic shape.** Message sizes and timing are visible. The `kid` in the address is visible and stable for
   the session, so an observer can tell two connections belong to the same session.
6. **Nonce reuse discipline.** Safety rests on never sealing two different messages with the same key and nonce.
   That holds as long as each channel object is used for one connection and the random source is sound: two
   channels pick the same 8-byte `conn_id` with probability about 2^-64 per pair. Do not serialise and restore a
   channel, and do not build frames by hand outside these classes.
7. **No forward secrecy.** If the key leaks later, recorded traffic of that session can be read.
8. **Side channels.** Tag comparison is constant-time. The rest is ordinary managed C# and JavaScript with no
   secret-dependent branches or table lookups in Salsa20/Poly1305 by design, but neither runtime promises
   constant-time execution, and keys are not reliably wiped from memory (garbage-collected languages).
9. **Not audited.** These are fresh ports, verified by test vectors and cross-checks, not by a cryptographer.

## Checking it

```
cd <project root>
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
"$DOTNET" test "$(wslpath -w tests/Crypto/Dd2CouchCoopPlus.Crypto.Tests.csproj)" -nologo   # also writes generated/cs-generated.json
python3 tools/crypto-vectors/run_js.py                                                    # opens it in headless Chrome, writes generated/js-generated.json
"$DOTNET" test "$(wslpath -w tests/Crypto/Dd2CouchCoopPlus.Crypto.Tests.csproj)" -nologo   # opens what the browser just made
```

- `tools/crypto-vectors/vectors.json`: shared expected values: the official NaCl secretbox example, HSalsa20 steps
  from the same paper, Poly1305 from RFC 8439 (2.5.2 and the Appendix A.3 edge cases), SHA-256, key ids,
  base64url, and whole conversations in the frame format. Made by `gen_vectors.py` with PyNaCl (libsodium) as an
  independent third implementation; only needed to regenerate, from a throwaway virtual environment.
- `run_js.py` needs only Python 3 and Chrome/Chromium/Edge (no Node). It loads `sealed.js` into a `data:` page,
  which is deliberately **not** a secure context, and asserts `crypto.subtle` is absent there. It also times
  sealing/opening at 1, 20, 60 and 256 KB, unthrottled and with the CPU throttled 6x.
- Each side seals 220 random boxes (lengths 0, 1, 15, 16, 17, 31, 32, 33, 63, 64, 65, 1000, 8000 and random) plus
  two conversations; the other side must open every one. `generated/` holds the latest of those; safe to
  regenerate at any time.

Measured (headless Chrome 157 on the development PC; the throttled figure is a stand-in, not a real phone):

| Message | Seal, median | Open, median | Seal / open at 6x CPU throttle |
|---|---|---|---|
| 1 KB | under 0.1 ms | under 0.1 ms | about 0.1 ms |
| 20 KB | 0.7 ms | 0.5 ms | 5 ms / 4 ms |
| 60 KB | 2.0 ms | 1.5 ms | 14 ms / 12 ms |
| 256 KB | 8.5 ms | 7 ms | 56 ms / 45 ms |

## A key of its own for every connection

The host's first message ("hi") carries `e`, a fresh X25519 public key. The page answers with `{type:"key", e}`, still under the link key. From then on both sides use `HSalsa20(HSalsa20(shared, 0) xor linkKey, 0)`; connection ids and counters carry on. The hello, with the seat token, comes after that. So a guest who has the link and records another guest's traffic cannot read their token. It does not stop someone who has the link and can also change the traffic. A client that skips the `key` message is still served under the link key (test clients do this); the page never skips it when the host offers a key.

## Joining with a typed code

A guest who cannot scan can type a short code instead (`docs/typed-code.md`). The game and the page run CPace with it
and the game sends the link key sealed under the key that comes out (`Crypto/CPace.cs`, `Crypto/TypedCode.cs`,
`page-parts/typedcode.js`). Everything in this file applies unchanged from the moment the page holds the link key.
