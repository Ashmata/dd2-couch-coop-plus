# The relay

A relay is a server on the internet that passes messages between the game and the phones. In the game it is called **Auto Relay**. Its web address stays the same; the key in the link is new every time the game starts. It runs at `play.ashmatonia.dev`, on Cloudflare's computers (see "Online" below).

1. The mod calls the relay and keeps the line open. It shows a secret that only this game has, new at every launch, so an old link leads nowhere. The room name is a fingerprint of that secret, so nobody else can open the same room.
2. The link is `<relay>/g/<room>/#k=<key>`. The part after `#` never reaches the relay.
3. The relay hands the phone the controller page that belongs to the mod's version. A host cannot supply a page.
4. Locked messages pass through. Pictures of skills and items pass through unlocked; they are game art, not private.
5. For each guest the mod opens a line to its own web server, so PIN, Accept and all limits work as before.

What to trust: the relay cannot read game messages, but it does hand out the page. Whoever controls the Cloudflare account could change that page. It sees every device's internet address and when and how much is sent, and passes each guest's address on to the host. The players' version of this is under "Safety and privacy" in `tools/package/README.txt`.

A room closes when nobody has been in it for an hour (close code 4410 to the mod), and in any case after a day (4408). Both are Durable Object alarms, so a quiet room can sleep. Tests shorten them with `wrangler dev --var ROOM_IDLE_MS:3000 --var ROOM_AGE_MS:9000`; online they are not set.

Run it here: `python build.py`, then `npx wrangler dev --ip 0.0.0.0 --port 8787`. In the mod's settings file, set "Relay address" to `http://<this PC's home address>:8787/`.

Before going online: keep the pages of every released version, check that the rate limits in `wrangler.jsonc` work on the free plan, and protect the account with two-step sign-in.

## Typed codes

A guest who cannot scan types the host's short code (`K7MP-3QXD`) on the front page. The first four characters are
the relay's: they point to the room for 10 minutes (a `Code` Durable Object per first half). The last four never
reach the relay; the phone and the mod use the whole code to agree on a key the relay cannot work out, and the mod
hands over the normal link key under it. Details and what is not protected: `docs/typed-code.md`. Tested by
`test_codes.mjs` (started from `test_relay.py`).

## Installable app

Ashmata, 2026-12-10: "installable web app now, app stores later". The relay's address is secure (https), so phones and laptops can install the controller as an app. The same files serve every mod version; they live in `src/app.js`.

- `/` is the start screen, and what the installed app opens on: **Rejoin last game** (only when that game is still on, asked at `/g/<room>/here?kid=<key id>`: 204 yes, 410 no), **Scan a code** (the browser's own QR reader where there is one: Android Chrome, Mac; elsewhere a hint to use the camera app), and **Type a code** (the typed-code field, as before). Plus **Install app** where the browser offers it, and once on an iPhone the hint "tap Share, then Add to Home Screen".
- `/app.webmanifest`: name "Couch Co-op+", standalone, the page's colours, icons in `pages/app/` (made from the brand master by `python make_app_icons.py`, which needs Pillow).
- `/sw.js`: only makes the app installable and shows `/offline` when there is no network. It keeps nothing else: not the controller page, not pictures, not keys. The controller page always comes fresh from the relay in the host's mod version, so an update can never leave a phone on an old page.
- The controller page may start that service worker (`worker-src 'self'` in its Content-Security-Policy); its scripts are still allowed only by their hashes. The start screen and offline page work the same way.

Limits: iPhones have no install button and no QR reader in the browser (type the code, or use the Camera app, which opens Safari rather than the app). An app installed on an iPhone keeps its own storage, so "Rejoin" knows only games joined inside the app.

## Online

The relay runs at `https://play.ashmatonia.dev` on Ashmata's Cloudflare account (approved and first put online on 2026-12-08). It is a "Worker": a small program Cloudflare runs for us, so there is no server of our own to look after.

To put a new version online:

1. `python3 relay/build.py` so the controller page of the build is in `relay/pages`, then commit `relay/pages`. A mod whose page the relay does not have cannot connect.
2. Copy `src`, `pages`, `wrangler.jsonc` and `package.json` to a Windows folder with wrangler installed (`npm install`), and run `npx wrangler deploy` there. `npx wrangler login` once per PC.
3. Check it: `node relay/test_limits.mjs https://play.ashmatonia.dev <page id>` must print seven lines starting with `ok`.

The full local test (`python relay/test_relay.py <folder with wrangler>`, Windows) also runs `relay/test_idle.mjs`, which checks that rooms close by themselves. It cannot run against the live relay, whose times are an hour and a day.

Always put the relay online before giving a new package to anyone. Old pages stay in `relay/pages`, so older mods keep working.

Limits that protect the bill: 60 new lines a minute per visitor address, 12 guests a room, a room closes after an hour with no guest and after a day in any case, and a host or guest who sends too much is dropped.

Still to do by hand in the Cloudflare dashboard: turn on two-step sign-in for the account, and add one rate-limiting rule for `play.ashmatonia.dev` (Security, then WAF) so floods are stopped before they reach the relay.

