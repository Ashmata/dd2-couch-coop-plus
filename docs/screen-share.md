# Built-in screen share

Guests far away need to see and hear the game. Proven on 2026-12-10 (Chrome 147, Windows 11,
`tools/screenshare-test/`): a browser tab on the gaming PC can share the Darkest Dungeon II window with
`getDisplayMedia` and `windowAudio: "window"`. It gets an "Application Audio" track that carries the game and
nothing else (a YouTube video on the same PC was not heard), and a 3840×2160 picture reached a phone over
WebRTC. So there is no helper program: the sender is one browser window on the host PC, and the guests watch
in a browser.

Changed on 2026-12-10 after two design changes:
**watch first, then the controller**, and **no screen picker for the host; only ever the game**. Changed again
on 2026-12-11: the fallback to the host's own browser (where the host picked a window by hand) is gone, the share
window stays off screen, and every control and status is in F8.

## In plain words

1. The host presses **Share My Screen** in the F8 panel (Connect → WAN (Online Co-op), step 2 "Share your screen" (before the watch link is sent; it can be skipped)). While sharing, a line with a Stop button sits above the tabs. The mod opens its own small Edge
   or Chrome window, parked off screen, that shares the game window straight away, with the game's sound and no
   browser share box (see "No picker" below for how, and its limits). If that cannot work, nothing is shared and
   F8 says why in red. There is no way to pick another window by hand.
2. The mod checks that what is shared really is the game window. Anything else (another window, the whole
   screen, a browser tab) is refused at once: "That is not the game window. Only Darkest Dungeon II can be
   shared; nothing was sent."
3. A friend far away gets the **watch link** first: it is the link in the F8 panel's invite (Connect → WAN (Online Co-op), step 3: **Copy Invite Link**; its QR code only on request, glowing red).
   They open it on a laptop or TV, the host lets them in, and they see and hear the game. Below the picture the
   watch page shows the **player code and link**, so they can join with a phone as a player (the host's Accept
   still applies). People in the room scan the QR code under Connect → LAN (Couch Co-op), which is the controller (player) link.
4. Players who already have a controller can also watch on it: a **Watch** button in the footer opens the game
   in a small box or big over the page.
5. **Stop** on the sharing line (F8) ends it for everyone. **Restart**, the **quality**, the sound and what
   reaches each watcher are in F8 too (WAN guide step 2, and Players & Settings while sharing).
6. The video goes **peer to peer**, from the host PC straight to each watcher (WebRTC). The relay only carries
   the sealed setup messages (offers, answers, network candidates); it never sees or stores the picture or sound.

## The pieces

| Piece | Where | What it does |
|---|---|---|
| Share page (sender) | `src/Plugin/Web/page/share.html` (embedded, served at `/share`) | Captures the window, one WebRTC connection per watcher, shows the status. Pasted copy of `sealed.js`. |
| Share window | `src/Plugin/Coop/ShareBrowser.cs` | Starts Edge (or Chrome) with its own profile and the switches that pick the game window. |
| Share key and route | `src/Plugin/Web/MiniServer.cs` (`SharePage`, `ShareKeyId`), `CoopHub` (`ShareKeyText`, `ShareKeyId`) | A second 32-byte key, new every game launch, only ever handed to the PC's own browser. |
| Signalling and checks | `src/Plugin/Coop/Hub/ScreenShare.cs` | Passes offers, answers and network candidates between the share page and each watcher, sealed. Who may watch, the cap, the game-window check. |
| Watchers | `src/Plugin/Coop/Hub/Viewers.cs` | Devices on the watch link: no seat, always the host's Accept, their own tokens, the join code. |
| Viewer | `src/Plugin/Web/page/index.html` (part `page-parts/script/share-app-selling.js`), section "screen share: watch the host's game" | Watch page (watch link) and the Watch box for players. |
| F8 panel | `CoopBridge` (plain panel) and `PanelDrawer` (themed panel) | Start, Restart, Stop, quality, sound, what reaches each watcher, a problem in red, watchers with Remove, the watch link first for friends far away. |

## Watch first, then the controller

- **Watch link** = the normal join link plus `&w=1`: `…/#k=<link key>&w=1`, on this PC, the home network or
  through the relay (`https://<relay>/g/<room>/#k=…&w=1`). Same key, same sealed channel, same relay as the
  controller; the relay needs no change. The key stays in the `#` part, which is never sent to a server.
- The page remembers watch mode for that tab and uses its own device token (`dd2ss.wtoken`), so a phone that
  is also a player keeps its seat.
- Hello: `{type:"hello", …, role:"watch"}`. The mod answers `welcome` with `status:"watch"` and no seat.
  Watchers get no game picture, no `view`, and every action is refused (`notYours`).
- Watcher ids start at 1 000 000 in the same Accept list as players, shown as "*Name* wants to watch".
  At most 8 wait at once.
- **The join code on the watch page** comes from the mod (`{type:"qr", base}` → `joinqr {link, size, rows}`),
  only for a watcher the host let in. It is the normal player link `…/#k=<link key>`: the watcher already
  holds that key, so the code gives nothing new. The host's Accept still applies when they join as a player.
- The F8 panel's invite for friends far away is the **watch link**: its QR code and **Copy Invite
  Link** (one sentence and the link). "Copy Player Link Only" is under More Options. The plain
  panel has "Copy invite (watch link)". The room's QR code is the controller link (docs/host-panel-flow.md).

### Watchers always need the host's Accept

A new watch device opens the watch link and waits; the host presses Let Them In. There is no setting for this and
no way to let someone watch without the host accepting them. (The old setting
"Screen share / Watchers need", with PinAndAccept / AcceptOnly / PinOnly, is gone.)

Why: the picture can show things the host did not mean to share (their
desktop if the game is minimised is not shared, but chat pop-ups drawn over the game are), so the host
should see each watcher before they get it. A link that leaked reaches the waiting list and shows nothing. A device the host let in once comes back without asking again
until the game restarts. Remove in the F8 list ends their watch at once ("The host stopped your watch link.").

## No picker for the host, and only ever the game

### What we tested (2026-12-10, `tools/screenshare-test/picker_probe.py`)

Chrome 147.0.7727.56 and Edge 158 on Windows 11, each in a separate temporary profile, with the host's
normal Chrome and Edge already running. A stand-in window ("DD2 Picker Probe Window", an Edge app window
playing a tone) took the game's place.

| Run | Result |
|---|---|
| `--auto-select-window-capture-source-by-title=<title>` + `--system-audio-capture-default_checked`, `windowAudio:"window"` | **No picker.** Video `window:<handle>:0` of the right window; audio "Application Audio", peak 0.129 (the tone only). Same in Chrome and Edge, windowed and headless, with or without a click on the page first. |
| Only the title switch | Video, **no sound** (the sound box is unticked by default). |
| Control: `windowAudio:"system"` | "System Audio", peak ≈0.64: every sound on the PC, not wanted. |
| Normal browsers already running | No effect: the separate `--user-data-dir` starts a separate browser. |

6 of 8 full-run combinations gave window sound without a picker; the 2 without sound were the runs without
the sound switch. Also learned: the title match is a **substring** of any window title. In one run it caught
the Windows Terminal window whose title showed the command line that contained the title. A browser tab
named "Darkest Dungeon II wiki" would match too. A sound played by `winsound` from Python was not heard as
application audio (only browser and normal app sound sessions are), so the game's own sound must be checked
in the real game.

### What is built

- Share My Screen (or Restart) finds the game window (handle and title), then starts Edge (or Chrome) with its
  own profile under BepInEx's cache folder, as a small app window showing the share page with `&auto=1`, and
  the two switches above. The page starts sharing by itself. There is no setting to turn this off and no
  fallback: no game window, no Edge/Chrome, or a title that is not plain ASCII means nothing is shared and F8
  says why.
- The page asks with `surfaceSwitching`, `selfBrowserSurface` and `monitorTypeSurfaces` all `"exclude"` and
  `windowAudio: "window"`, so the browser offers no screens, no tab switching and no whole-PC sound.
- **Checked twice.** The share page stops the capture at once, before anything is sent (`notgame`), if the
  surface is not a window, the audio track is "System Audio", or the video source, audio source or surface
  changes while sharing. The mod also compares the reported `window:<handle>:0` with the game window's handle
  and refuses anything else (`refused`). This is what makes the title's substring match harmless. Without a
  known game window handle the mod accepts nothing (the checks' test picture only where allowed).
- **If the switch breaks** (the share page gets no capture within 10 s, or the browser refuses), the page
  reports `autofail`, the mod closes the share window and F8 shows in red: "The share window could not pick
  the game window by itself (a browser update may have changed this). Nothing was shared. Press Restart; if
  it keeps happening, use Discord or a call for now." Never a picker instead.
- `/share` opened by hand (without `&auto=1`) has no share button: it says only the F8 panel starts a share.

### The share window stays out of the way (measured 2026-12-11)

`tools/screenshare-test/hidden_window_probe.py`: a stand-in game window (moving square, a tone), captured by
a second browser started in different ways, on Windows 11 with Edge 158 and Chrome 147.

| Start | Window | Capture (no picker), sound | Frames a second encoded |
|---|---|---|---|
| Visible window (the old way) | on screen | yes, Application Audio | 3–29 (3 = cold start) |
| Off screen (`--window-position=-32000,-32000`) | at -32768, out of sight | yes, Application Audio | 24–29 |
| Off screen + `SW_SHOWNOACTIVATE` (**what the mod does**) | out of sight, no focus taken (4 of 4) | yes, Application Audio | 29 (once 8 on a cold Edge start) |
| "Start minimised" (`SW_SHOWMINNOACTIVE`) | **ignored by Chromium**: opened normally on screen | yes | 27–29 |
| Minimised after it started | minimised | yes | Chrome 29; **Edge 1–2 in 2 of 3 runs** |

So the mod parks the window off screen and never minimises it. `ShareBrowser.Keep` gives the focus back to
the game if the window takes it in its first 10 seconds, and once a second puts the window back off screen
if it was moved or minimised (from the taskbar). Limits: it still has a taskbar button; Alt+Tab shows it; the
focus result was noisy on a desktop in use, so check it in the game (does the game keep the keyboard when
Share My Screen is pressed?).

### Hardware encoding and capture speed: what the launch switches do (checked 2026-12-11)

Read through `ShareBrowser.Arguments`: nothing in the command line turns the GPU, hardware video encoding or the
capture's acceleration off (no `--disable-gpu`, no `--disable-accelerated-video-encode`, no software-rendering
switch); the profile is a fresh `--user-data-dir`, which leaves the browser's own GPU decisions (its block list
included) as they are. The one thing found that can slow an off-screen window is Chromium's own occlusion tracking
on Windows ("native window occlusion"): a window it believes is covered or off screen may stop drawing and
producing frames, and `--disable-backgrounding-occluded-windows` only covers the renderer's priority, not this.
So **one switch was added: `--disable-features=CalculateNativeWinOcclusion`**. Effect: the window is never treated as
hidden by that check (the older behaviour). Fallback: a browser that does not know the name ignores it, and the
share window then behaves as before; it cannot break the capture or the picker rules (the same checks apply).
Nothing else was added on purpose: forcing encoder or GPU switches (`--enable-features=...`, `--ignore-gpu-blocklist`)
can make a driver problem worse, and we do not yet know that hardware encoding is off. The log lines below say
whether it is (`hwenc=hw|sw`, `impl=`); to cross-check by hand, open `edge://gpu` in Edge on that PC and read
"Video Encode" (and "Video Decode"): "Hardware accelerated" is what we want. Whether the occlusion switch helps is
also a guess until the next test shows the capture rate (`src=`).

### The trade-off, plainly

Skipping the picker works today, but only through **Chromium test switches**
(`--auto-select-window-capture-source-by-title`, `--system-audio-capture-default_checked`). They are not a
promised feature: Google can rename or remove them in any release, and then the share window would show the
normal picker (or share without sound). The checks above keep that safe: a broken switch means no share and
a red line in F8, never a picker and never another window. Alternatives:

- **Enterprise policies** (`ScreenCaptureAllowedByOrigins`, `WindowCaptureAllowedByOrigins`,
  `ScreenCaptureWithoutGestureAllowedForOrigins`): free, but they only allow capture or drop the click; none
  skips the picker on Windows. They need registry policy keys (admin), apply to the host's whole browser
  and make it say "Managed by your organization". Not used, not installed.
- **Native capture** (not built, estimate only): a small helper using Windows Graphics Capture for the game
  window, process loopback audio (`ActivateAudioInterfaceAsync` with `PROCESS_LOOPBACK` for the game's
  process only), Media Foundation H.264, and a WebRTC stack (SIPSorcery or libwebrtc) speaking the same
  messages as the share page. No picker, no browser, game sound only, stable. Cost: about **2–4 weeks**,
  an extra executable to ship and sign, antivirus false positives to expect, and GPU/driver testing.
  Worth it only if the switches break. (Estimate re-checked 2026-12-11: still 2–4 weeks; Windows Graphics
  Capture needs Windows 10 1903+, and borderless or windowed mode like the browser capture.)

## Who may watch, and the safety rules

- Sharing only starts after the host's click on Share My Screen (or Restart) in F8.
- While sharing, the share page shows a red **SHARING** badge; the F8 panel says "Screen share: sharing to N"
  and lists each watcher with **Remove**. The browser shows its own "sharing this window" bar.
- Stopping is one click: **Stop** on the F8 panel's sharing line (closes the share window).
- Players may watch when seated; watchers when let in. A device waiting for Accept,
  refused, or with no hello gets nothing.
- A removed or freed guest or a removed watcher stops receiving at once, also after New Link: the mod tells
  the share page to close that connection and the page closes it. A device whose line dropped by itself keeps its
  picture for 15 seconds (`CoopHub.WatchKeepMs`), see "A short drop" below.
- At most **6** watch at once (`CoopHub.MaxWatchers`). The seventh gets "Six people are already watching. Ask
  the host."

## The share key and the share page

- `CoopHub` makes a share key at start, separate from the link key. Guests and watchers hold only the link
  key, so they cannot pose as the share page.
- `GET /share` is answered only when the request arrived on loopback **and** its `Host` is
  `127.0.0.1:<port>` or `localhost:<port>`. A phone, a relay guest (they arrive on loopback with the relay's
  `Host`) or a proxy on this PC gets 404. `/ws?kid=<share key id>` follows the same rule, otherwise 403. Share frames may
  be up to 72 KB raw (48 KB of JSON once opened); guests keep the 8 KB limit.
- `http://127.0.0.1` counts as a secure page, so capture is allowed without a certificate.
- The key travels in the address's `#s=` part and is kept in `sessionStorage`. A program on the same PC
  could read it from the share window's command line; such a program could capture the screen anyway.
- One share page at a time: a newer one takes over; the older gets `bye`.

## Messages

All sealed JSON, as in `docs/protocol.md`. Messages to the mod are flat objects (lists only from the mod).

### Share page ↔ mod (sealed with the share key)

1. Mod: `{type:"hi", protocol:3, sid, share:true}`.
2. Page: `{type:"hello", peer:<sid>, role:"share"}`; a wrong `peer` closes (1008).
3. Mod: `{type:"sharewelcome", echo, max, ice:[{urls:"stun:…"}…]}`; the page checks `echo`.

| Direction | Message | Meaning |
|---|---|---|
| page → mod | `state` `on`, `audio`, `app`, `w`, `h`, `surface`, `src` (track name, e.g. `window:132456:0`) | What is shared. Checked against the game window; `on:false` ends every watch. |
| mod → page | `refused` `text` | Not the game window: stop the capture. |
| mod → page | `want` `w`, `seat` (0 = watcher), `name`, `remote`, `viewer` | Make connection `w` and send an offer. |
| mod → page | `gone` `w`, `why` | Close connection `w`. |
| page → mod | `rtc` `w`, `kind:"offer"`, `sdp` / `kind:"cand"`, `c`, `mid`, `ml` / `kind:"end"` | For watcher `w`. |
| mod → page | `rtc` `w`, `kind:"answer"`, `sdp` / `kind:"cand"`, … / `kind:"view"`, `vw`, `vh`, `ms`, `show` | From the watcher. |
| page → mod | `peer` `w`, `state` | `connecting`, `connected`, `failed` (for the F8 list). |
| mod → page | `watchers` `list:[{w, seat, name, state}]` | After every change. |
| page → mod | `state` … `q` | Also carries the quality in use (one of `auto light normal sharp sharp60 uhd uhd60`). |
| mod → page | `quality` `q` | F8's quality choice; the page applies it at once and keeps it. |
| page → mod | `stats` `q`, `up`, `warn` | Every 2 s while sharing: what goes out, and a warning in plain words (F8 shows both). |
| page → mod | `wstat` `w`, `line` | Every 2 s per watcher: what reaches them (size, fps, delay), one line for F8. |
| page → mod | `slog` `k`, `w`, `line` | Diagnostics for the game log (below): `k` is `env` / `cap` (once at the start), `watch` (every ~10 s per watcher), `change` (a full snapshot when the limit changes). The mod caps, cleans and writes them; nothing reaches F8. |
| page → mod | `notgame` `why` | The page itself stopped the capture: not a window, system audio, or the source changed. F8: "That is not the game window…". |
| page → mod | `autofail` `why` | The share window could not pick the game window by itself (switch broken, browser refused, no capture in 10 s). The mod closes the window and F8 says so. |

Texts from the page are cut to 120–420 characters with control characters removed before F8 shows them (the shortage and software warnings may run to three sentences, 420). A `slog` line is cut to 700 characters, kept to printable ASCII, and has addresses and 32-character key-like tokens masked.

### Controller / watch page ↔ mod (the existing sealed channel)

| Direction | Message | Meaning |
|---|---|---|
| mod → guest | `share` `on`, `audio`, `app`, `watching`, `max` | To seated phones with a view and admitted watchers, on every change. |
| guest → mod | `watch` `on` | Start or stop. A second `on` restarts the watch (a reloaded page), so the page asks once. |
| mod → guest | `sharenote` `ok`, `text` | Status or refusal. |
| mod → guest | `rtc` `w`, `kind:"offer"`, `sdp`, `ice:[…]` / `kind:"cand"` / `kind:"end"`, `why` | From the share page, or the end of this watch. |
| guest → mod | `rtc` `w`, `kind:"answer"`, `sdp` / `kind:"cand"`, `c`, `mid`, `ml` | Answer and candidates. |
| guest → mod | `rtc` `w`, `kind:"view"`, `vw`, `vh` (1–8192), optional `ms` (0–60000), `show` (0/1), and this browser's own decoding report: `fps` (0–1000 decoded a second), `drop` (0–1 000 000 frames dropped since the last report), `dec` (`h264 vp8 vp9 av1 h265`), `dhw` (0/1: hardware decoder; left out where the browser does not say, e.g. Firefox), `dimpl` (decoder name, up to 32 of `A-Za-z0-9._ -`), `ua` (`chrome firefox safari edge other`, never the user-agent text), `mob` (0/1) | The picture's size on this screen, this side's delay, hidden or not, and how it decodes. Passed to the share page with only these fields, each checked on its own (a bad one is dropped, the rest goes on); the decoding report only ever reaches the game log. |
| watcher → mod | `qr` `base` | Asks for the join code; answered with `joinqr` `link`, `size`, `rows` (only when let in). |

Rules: an `rtc` is forwarded only for that connection's own live watch; `sdp` over 40 000 characters or `c`
over 1000 is dropped. A share-page candidate with a hidden `.local` name gets a copy with the PC's home
address, for home-network watchers only. Every pump ends watches whose permission is gone, and those whose
connection has been gone for 15 seconds.
The relay passes all of it as sealed frames and cannot read SDP or addresses; sizes stay inside its 16 KB
guest-frame limit (an answer is 2–4 KB).

## Picture, sound and upload

- **One copy per watcher (mesh).** The host's browser encodes once per watcher.
- **Default: Auto** (changed 2026-12-10 for "the highest resolution at the fastest speed"). Every copy is sized to
  the watcher's screen (below), so Auto never sends a phone more than it shows; it starts each watcher at 1080p,
  climbs to 4K only while the line and the encoder keep up, and falls back to 720p on a slow line. A still game
  screen costs almost nothing at any size (measured below). A host who picked a quality before keeps it
  (`dd2share.q`). Normal stays the safe manual choice for many watchers on a small upload.

### Quality and codecs (2026-12-10)

| Quality | Picture | Top rate per watcher (H.264 / VP9 / AV1) | Codecs offered, best first | When short of bandwidth or encoder |
|---|---|---|---|---|
| Light | 960×540, 30 fps | 1.2 | H.264, VP8 | keep the frame rate |
| Normal | 1280×720, 30 fps | 2.5 | H.264, VP8 | keep the frame rate |
| Sharp | 1920×1080, 30 fps | 6 / 2.5 / 2 (H.264 was 4 until 2026-12-24: it sat at the limit in the play test) | AV1*, VP9*, H.264, VP8 | **step the picture down, keep the frame rate** (changed 2026-12-11) |
| 1080p 60 | 1920×1080, 60 fps | 6.5 / 4 / 3.3 | AV1*, VP9*, H.264, VP8 | **step the picture down, keep the frame rate** (changed 2026-12-11) |
| 4K | 3840×2160, 30 fps | 16 / 10 / 8 | AV1*, VP9*, H.264, VP8 | keep the resolution |
| 4K 60 | 3840×2160, 60 fps | 25 / 16 / 13 | AV1*, VP9*, H.264, VP8 | keep the resolution |
| **Auto** (default) | 1080p first, then 1440p, 4K; 720p floor | as 4K | as 4K | keep the resolution; Auto steps itself |

All in Mbit/s; every quality uses `contentHint = "motion"` (measured, below). The capture runs at the
quality's frame rate (`applyConstraints`, 60 only for the 60 fps choices).

\* only when **this PC encodes it in hardware at 4K**: `navigator.mediaCapabilities.encodingInfo({type:"webrtc",
…3840×2160…})` says `powerEfficient`. A software AV1/VP9 encoder would eat the CPU, once per watcher. The
**watcher's page** checks `decodingInfo` the same way and, when it cannot decode AV1/VP9 in hardware, answers
with the host's next choice (H.264, via `setCodecPreferences` on its own side). A phone that only knows H.264
simply answers H.264. Why AV1/VP9 from 1080p up and not only at 4K: with hardware at both ends they cost no CPU
and need about half the bits for the same picture (LiveKit, 1080p gaming: H.264 8.5, AV1 3.5 Mbit/s), so the
same line carries a sharper picture. Light and Normal keep H.264 first (phones; small pictures save little).
Switching between the two codec groups gives each watcher a fresh connection (a second of black).

**Which codec the local runs picked: H.264 (OpenH264, software).** The hidden test browsers have no GPU, so
Media Capabilities reported no hardware encoder for AV1, VP9 or H.264, and the page correctly offered H.264
first. On a PC with a graphics card, Edge should report hardware H.264 (and AV1 on cards that encode it); the
share page's codec line says which ("Codecs at this quality: AV1 (hardware here) → H.264 (hardware here)").

**Where the numbers come from.** 30 fps, game/screen content:

- Stream (getstream.io, "Video bandwidth requirements"), 4K30: medium motion H.264 11.6, VP9 8.4, AV1 7.0 Mbit/s;
  high motion H.264 25, VP9 15.6, AV1 12.5. For 60 fps they say ×1.8–2.
- Google's VP9 guide (developers.google.com/media/vp9/settings): live 3840×2160 at 30 fps: 16.8 Mbit/s.
- Tencent TRTC screen-share profiles: 4K30 9 Mbit/s; their range for moving 4K screen content 9–18 Mbit/s.
- LiveKit's VMAF tests (livekit.com/webrtc/bitrate-guide), gaming 1080p: H.264 8.5, VP9 4, AV1 3.5 Mbit/s.

DD2 is turn-based: mostly still screens with short fight animations, so "medium motion" fits most of the time.
The 4K rates sit between medium and high motion; 60 fps is about ×1.6 (a game screen changes less per frame at
60). They are ceilings: a still screen uses far less, and WebRTC lowers the rate when the line is short.

**Crisp text: "keep the resolution" (4K and Auto only) and `motion`.** 4K, 4K 60 and Auto use
`degradationPreference = "maintain-resolution"`: when bandwidth or the encoder runs short the encoder gives up
frames, never pixels, so small text (skills, stress, wounds) stays readable; in a turn-based game a fight animation
at 15 fps costs little. Auto keeps it because Auto does the stepping itself, in clear steps (below): a second,
browser-side adaptation on top would step down twice for one shortage.

**Changed 2026-12-11: Sharp and 1080p 60 now use "keep the frame rate" (`maintain-framerate`), like Light and
Normal.** Why: in a real play test Sharp ran at about 15 fps for a remote watcher with good bandwidth on both sides.
With "keep the resolution" a limited encoder (or line) can only shed frames, so 1080p stays at 15 fps. With "keep the
frame rate" the browser steps the picture down instead (for example 1080p to 720p at 30 fps) and climbs back when
the load goes. For these two qualities a smaller picture at the chosen speed beats a sharp one at half of it. The text
trade-off is gone for them (a stepped-down picture is softer), and the 4K choices are unchanged. This is a guess
at the cure, not a measured one: the cause of the 15 fps is not known yet (the capture may be what is slow, and
then no encoder setting helps). The game-log lines below tell us which it is. It only works with
`contentHint = "motion"`, which every quality uses (Chrome ignores the preference for `detail`/`text`). `contentHint = "detail"` (Chrome's screen-share mode) was the planned choice for
4K, but measured on the same 4K picture it was worse on every count, with no sharper result:

| 4K test picture | fps | encode per frame | delay (median) | QP (lower = sharper) |
|---|---|---|---|---|
| normal screen, `motion` | 15–28 | 36–60 ms | 145–190 ms | 12–26 |
| normal screen, `detail` | 11–12 | 85–88 ms | 165–178 ms | 26 |
| busy screen, `motion` | 2–6 | 75–330 ms | 300–660 ms | 33–40 |
| busy screen, `detail` | 1–3 | 174–749 ms | 640–1360 ms | 34–35 |

(Three runs, software H.264 on one PC that also draws the test picture and runs three browsers; the ranges are
run-to-run spread.) So every quality uses `motion`.

**Auto.** Each watcher starts at 1080p (scaled down from the 4K capture) with the 4K top rate, so the browser's
bandwidth estimate may climb that far. Every 2 s the share page reads `getStats`: it goes **one step up**
(720p → 1080p → 1440p → 4K) after 6 s with room for the next step (the estimate covers the next step's need,
rate × (height ratio)^1.5: 0.35 of the 4K rate for 1080p, 0.54 for 1440p; or the picture uses under half of
the estimate, as a still screen does) and nothing limiting the encoder. It goes **one step down** after 4 s when
the browser reports `qualityLimitationReason` `bandwidth` or `cpu`, or when the picture uses almost all of an
estimate that is too low. Each step down doubles the wait before the next climb (20 s up to 160 s). Never above
what the watcher's screen shows. Measured: a watcher on a 4K screen went 1920 → 2560 → 3840 wide within 24 s.

### Delay and smoothness

- **Viewer:** `RTCRtpReceiver.jitterBufferTarget = 0` (or `playoutDelayHint = 0` in older Chrome) on every
  track: no extra buffering asked for; the browser still keeps what the network's jitter needs.
- **Fast start:** the share page adds `x-google-start-bitrate` (Chrome/Edge) to the watcher's answer: the
  encoder starts near the top rate (home network up to 6 Mbit/s, internet 1.5) instead of about 0.3, so the
  first seconds are sharp. The bandwidth estimate corrects it either way.
- **Key frames:** a new connection starts with one; a paused watcher resumes with one (switching the encoding
  back on). None are forced on a timer (measured: one key frame in 11 s of still and moving pictures).
- **Hardware encoder** when Media Capabilities says so (codecs above).
- **Readout:** the share page shows per watcher "delay ≈ N ms (encode, send, network, their buffer+decode)":
  encode and pacing from `totalEncodeTime` and `totalPacketSendDelay`, half the round trip, and the watcher's
  own jitter buffer + decoding (`jitterBufferDelay`, `totalDecodeTime`), which the watcher page reports as `ms`
  in its `view` message. The watch page's Stats line shows its side ("delay here").

**Measured on this PC (2026-12-10), end to end, outside the game.** Three hidden Edge/Chrome browsers on one
PC (host, a player's small Watch box, a watcher on an emulated 4K screen), software H.264, the moving test
picture with a clock drawn in it; the watcher reads the clock back from the picture it shows, so "delay" is
drawing → showing, including capture, encode, network (loopback), jitter buffer, decode. Median of 40–180 frames:

| Quality | Reached at the watcher | fps | Delay median (90 %) | Encode per frame |
|---|---|---|---|---|
| Normal | 1280×720 | 27–29 | 48–56 ms (57–67) | 3 ms |
| Sharp | 1920×1080 | 26–28 | 73–94 ms (83–104) | 12–13 ms |
| 1080p 60 | 1920×1080 | 54–56 | 78–100 ms (92–111) | 7 ms |
| 4K | 3840×2160 | 18–21 | 145–191 ms (171–208) | 56–60 ms |
| 4K 60 | 3840×2160 | 27–29 | 152–199 ms (171–214) | 43–47 ms |
| Auto, after 25 s | 3840×2160 | 17–19 | 172–189 ms | 57–59 ms |

What this says: up to 1080p (even at 60 fps) delay stays under 0.1 s. 4K in **software** H.264 costs about 60 ms
per frame per watcher and tops out near 20 fps here; "4K 60" asked for 60 and got under 30, so it only makes
sense with a hardware encoder. The bitrates on this light test picture are tiny (0.06–0.23 Mbit/s); a busy
full-screen picture used 2.2–3.5 Mbit/s (below), still under the ceilings because the CPU, not the line, was
the limit. With a GPU encoder the 4K numbers should look like the 1080p ones; check with the readout in game.

### Saving bandwidth

What is built, and what it saved (same runs; "busy" = a full-screen moving picture, the worst case):

1. **Each copy fits the watcher's screen** (details under "The watcher's side"). Measured, busy picture,
   bitrate per watcher, before → after:

   | Watcher | at Normal | at 4K |
   |---|---|---|
   | small Watch box (phone-sized corner box) | 2.44 → 0.89 Mbit/s (−64 %), sent at 180p | 2.50–3.61 → 1.05–1.08 (−57 to −71 %), 2160p → 360p |
   | watch page on a 1280×800 laptop | 2.45 → 1.65 (−32 %) | 3.09–3.30 → 1.98–2.07 (−35 to −38 %), 2160p → 540p |
   | 4K screen | unchanged (it shows all of it) | unchanged |

2. **Hidden watcher, no video:** a watch tab in the background (or a picture with no size on screen) reports
   `show:0`; the share page switches that watcher's video encoding off (`encodings[0].active = false`) and the
   sound goes on. Back in view: switched on again, with a key frame. Measured: 0.00 Mbit/s video while hidden,
   sound still arriving, the picture back with a new key frame. Closing the Watch box already ended the watch.
3. **Still screens are cheap:** measured outgoing video on a still picture (redrawn 30 times a second, as a game
   does) against a moving one: Normal 0.002 vs 0.08 Mbit/s, 4K 0.018–0.019 vs 0.08 Mbit/s, busy 2.2–3.5. No
   periodic key frames and no capture noise keep it up (the window capture is lossless), so nothing to fix.
4. **Sound:** Opus stereo (`stereo=1;sprop-stereo=1`), in-band FEC, DTX off (DTX would cut quiet music), cap
   128 kbit/s. Measured 64–68 kbit/s for both the beep and a steady sweeping tone: Chrome's stereo default,
   enough for game sound and not wasteful, so left as is. (If music ever sounds thin, `maxaveragebitrate=96000`
   in the watcher's answer would raise it.)

**Not built, an open discussion (not a task): an SFU on a server of our own.** A selective forwarding unit receives one
copy from the host and forwards it to every watcher, so the host uploads once however many watch. It needs a
server and its bandwidth, adds one network hop (about 10–40 ms), and the host can then no longer
size each copy separately unless it sends a few layers (simulcast). Rough host upload, Mbit/s, ceilings:

| Watchers | Mesh, Auto at 4K (H.264) | Mesh, Normal | SFU, one 4K copy (H.264) | SFU, 4K + 1080p + 540p layers |
|---|---|---|---|---|
| 1 | 16 | 2.5 | 16 | ~23 |
| 3 | 48 | 7.5 | 16 | ~23 |
| 6 | 96 | 15 | 16 | ~23 |

With per-watcher sizing, real mesh numbers are lower (phones and laptops get 540–1080p, 1–6 Mbit/s each).
The VPS then carries `watchers × rate` downstream instead of the host.

### Upload, honestly

The host's upload must carry `watchers × rate`, one copy each:

| Watchers | Normal | Sharp | 1080p 60 | 4K, H.264 | 4K, AV1 (hardware) | 4K 60, H.264 |
|---|---|---|---|---|---|---|
| 1 | 2.5 | 6 | 6.5 | 16 | 8 | 25 |
| 3 | 7.5 | 18 | 19.5 | 48 | 24 | 75 |
| 6 | 15 | 36 | 39 | 96 | 48 | 150 |

(Mbit/s, ceilings for watchers whose screens show the full size; smaller screens get less, see "Saving
bandwidth". Auto uses the 4K column only for watchers it has climbed to 4K.) Many home lines upload 5–40 Mbit/s, so 4K over the internet suits one or two watchers;
on the same Wi-Fi it is no problem. The share page shows:

- the sum ("up to 32.0 Mbit/s for 2 guests (2 × 16.0, one copy each)") and what really goes out now;
- **per watcher**, measured: resolution, fps, bitrate, codec (with "hardware"/"software" where the browser
  says, `powerEfficientEncoder`), the browser's bandwidth estimate (`availableOutgoingBitrate`) and why it is
  limited (`qualityLimitationReason`: nothing, bandwidth, or this PC's encoder; or "limited by their screen"
  when the copy was sized down to it), the delay (see "Delay and smoothness"), and "Picture paused" for a
  watcher whose tab is hidden;
- a **warning** after 4 s of shortage: "Not enough bandwidth for Sam … Choose Sharp, or fewer guests", or
  "This PC cannot encode fast enough for 3 copies at 4K: let fewer guests watch, or choose Sharp (1080p)."
  A low estimate alone does not warn (a still screen needs little, and the estimate only grows when used).
- a **software-encoder warning** (2026-12-11): when the browser says a watcher's encoder is not hardware
  (`powerEfficientEncoder === false`) and the picture it sends is 1080p or more, the share page and F8 say "This PC is
  encoding in software; sharing may be choppy. Lower the quality or close other programs." It is the browser's own
  answer, not a guess; where the browser does not say (no value), nothing is shown. It sits beside the other
  shortage warnings (all together up to 420 characters).
- Encoder load: every watcher is a separate encode. Consumer GPUs encode several 4K streams at once (NVIDIA
  GeForce cards allow a limited number of simultaneous encoder sessions, 8 on current drivers), but without a
  hardware encoder 4K H.264 runs in software (OpenH264) once per watcher: expect "limited by this PC's encoder"
  beyond one or two watchers.

### The watcher's side at 4K

- The picture is never cropped (`object-fit: contain`). The watch page now grows with the screen (as wide as a
  16:9 picture plus the join box fits; it was a 560 px column, which threw most of a 4K picture away);
  **Full screen** uses the whole display.
- **Each copy fits the watcher's screen.** The viewer reports the picture's real size (element × pixel density,
  density counted up to 2; the screen's size in full screen) as `rtc` `kind:"view"`, `vw`, `vh` (device pixels,
  1–8192; the mod passes only these two numbers, only for that device's own watch). It reports again when the
  size changes (rotation, full screen, small/big box), at most every 0.4 s and only on a change over 8 %.
  The share page rounds the shown picture height UP to 360/540/720/1080/1440/2160 and never sends more:
  `scaleResolutionDownBy` = capture height / that, top rate × (that / quality height)^1.5. So the small Watch
  box gets 360p, a phone about 720–1080p, a 1280×800 laptop's watch page 540p, a 4K screen 4K. A page that
  never reports keeps the quality's full size.
- **Stats** (watch page): a small readout, off on every visit (not remembered since 2026-12-21: after one press it
  stayed on for good and filled the bottom of the page), four lines of what really arrives, e.g.
  "3840×2160 · 30 fps · 11.8 Mbit/s · av1 (hardware) · shown at 2880×1620" /
  "Decoder: hardware decode (ExternalDecoder) · frames dropped: 0" /
  "Packet loss: 0.0 % · jitter: 3 ms · round trip: 24 ms · delay here 24 ms (network 12, buffer 8, decode 4)" /
  "Browser: firefox (computer)", then "updated 4 s ago" and a **Copy** button. It is read when switched on, again 2 s
  later (the first rates), then **every 10 s** (changed 2026-12-11 from every second: one `getStats` per 10 s, nothing
  running while it is off, only a one-second text update of the age). Rates are over the time since the last reading.
  **Copy** puts the same text on the clipboard as plain text (with a heading), using the clipboard API where the page
  is secure and the older copy command on plain http; it holds no address or key (none is in the readout).
  "shown at" is the picture's size on the screen in device pixels: if it is much smaller than what arrives, a lower
  quality looks the same. Firefox does not say whether its decoder is hardware: the line then says so.
- **Sound:** the captured track as it comes (no echo cancelling, noise suppression or gain control; the host
  keeps hearing the game), Opus in stereo, about 65 kbit/s (see "Saving bandwidth").

## The viewer

- **Watch page** (watch link): the picture with **Full screen** (it says **Exit full screen**, with the same label for screen readers, while in full screen, and goes back by itself when Esc or the browser leaves it), **Pop out**, **Mute**, a short **volume** slider and **Stats**, the status line
  ("Watching as Sam · game sound"), and the "To play: scan this with your phone or tablet" box with the player code, link and Copy. No game tabs,
  no seat. If the host stops, it says "The host stopped sharing." and the picture returns when they share
  again. After a blocked network or a removal it waits for **Watch again**.
- **Watch box for players:** a **Watch** button in the footer while the host shares. A **small box** floats in
  a corner (Bigger, ⤡ next corner, Stop), so the fight screen's layout never moves. Drag it by the picture to
  any of the four corners (top ones sit under the tabs); it snaps to the nearest and remembers it. **Big**
  covers the page with Smaller, Full screen, Pop out (picture-in-picture, where the browser has it), Mute,
  volume and Stop. Volume, mute and the corner are kept (`dd2ss.watch`).
- **The buttons lie over the picture and fade out (2026-12-21).** Reported: "all this noise and time line at
  the bottom of the screen by default". The bar sat under the picture for good, the volume slider stretched across it
  and read as a video timeline, and Stats, once pressed, came back on every visit. Now, on the watch page and in the
  big view, the buttons lie over the bottom edge of the picture and fade out 3 s after the last mouse move, touch or
  key (`tvWake`, class `idle` on the box); the next one brings them back. They stay while there is no picture yet,
  while the mouse rests on them, and while a key has the focus on one. On a touch screen a tap on the picture shows
  them and a second tap puts them away at once. In full screen the mouse pointer hides with them. The volume is a
  short slider (112 px); on an upright phone (under 480 px wide) it is left out so the buttons fit one row: the
  phone's own volume keys do that job, and Mute stays. Messages ("Connecting…", "The host stopped sharing.") moved to
  the top edge of the picture. The small box keeps its plain row of three buttons under the picture.
- **Full screen and other phones (fixed 2026-12-11).** Reported: when a friend tapped Watch, other
  phones dropped out of full screen. Cause, in our code: the watch page rebuilt its layout on every `share`
  message, and the hub sends one to every phone whenever the watcher count changes. Rebuilding took the
  picture's box out of the page and put it back, which ends that box's full screen and pauses the video. The
  watch page now builds once and only changes the words around the picture. Two related bugs on the player's
  own phone: the box's Full screen and Stop called `exitFullscreen()` whenever anything was full screen, so
  on a phone whose controller was in full screen, Full screen took it *out*; and leaving the picture's full
  screen counted as the Back button. Now only the picture's own full screen is ever left, and it goes on top
  of the controller's and returns to it. Check: `share_checks.py` "two phones" (tab A watches in full screen,
  tab B joins and taps Watch).
- **A short drop (since 1.0.5).** The picture runs straight from the host to the watcher, so it can outlive the
  controller line. When that line drops, the watch page stays as it is and says "Connection lost. Reconnecting…".
  The mod keeps the watch for 15 s; the same device takes it over with `{type:"watch", on:true, keep:<w>}`. If the
  picture itself broke, the page asks for a new one and shows the old one until then. Check: `share_checks.py`
  "a dropped line".
- **Browser limits, not ours.** iPhone Safari has no full screen for page elements: Full screen there is the
  video's own player (`webkitEnterFullscreen`), which the phone leaves by itself when the video's stream is
  replaced (a reconnect). iPads have element full screen. Picture-in-picture: Chrome and Edge on Android and
  PCs; Safari where it says it supports it (`webkitSetPresentationMode`; not tried on an iPhone with a live
  stream yet); Firefox has its own PiP button and no page API, so no Pop out there. The button only shows
  where the browser reports support. Some phones only allow PiP after a tap on that button (never by itself), and
  a page in PiP that the phone puts in the background may still be paused by the phone to save battery.
- **Sound needs a tap:** the Watch tap itself usually unlocks it; otherwise the picture plays muted with a big
  **Tap for sound** button. (iPhones ignore the volume slider; mute and the phone's buttons work.)
- **Blocked network:** no connection within 20 s, or a failed one → "Your network blocks direct video; use
  a voice/video call for now."

## Networks

- **Same Wi-Fi:** no outside server (host candidates plus the `.local` copy).
- **Internet:** STUN only (`stun:stun.cloudflare.com:3478`, `stun:stun.l.google.com:19302`). Works on most
  home routers and many mobile networks; fails behind symmetric NATs (some carriers, company and school
  networks): then the message above.
- **Privacy:** like any direct video call, each side's browser learns the other's public address. No picture
  or sound passes through any server.

### Follow-up (not built): a TURN server

A TURN server relays the video when a direct connection fails. What it would need:

- **Ask:** coturn (or similar) on the VPS as a fallback for DD2 screen share.
- **Ports:** UDP/TCP 3478, TCP 443 for TURN over TLS (certificate for e.g. `turn.example.com`), a UDP relay
  range (e.g. 49160–49200).
- **Bandwidth:** per relayed watcher in and out: up to 2.5 Mbit/s at Normal, up to 16 at 4K (25 at 4K 60);
  usually 1–6 because each copy is sized to the watcher's screen; only failed direct connections.
- **Credentials:** short-lived (coturn REST shared secret), handed out per game, e.g. by the relay Worker.
  Never a password in the mod.
- **Mod side:** add the TURN entry to the `ice` list; no page change.

## What the game log says (added 2026-12-11, to find what limits the frame rate)

A real play test ran Sharp (1080p) at about 15 fps for a watcher in Firefox, with good bandwidth on both sides. We do
not know the limit, so the share page now writes numbers to the game's log (`BepInEx/LogOutput.log`, through the mod's
usual log) while sharing. The share page sends `{type:"slog", k, w, line}`; `CoopHub.ShareLog` (Hub/ScreenShare.cs)
caps, cleans and writes it. Every line starts with `screen share`. A watcher is named by seat number
(`seat 2`) or `watcher w3`, never by name. No address, key or user-agent text is ever in a line (the page sends
only numbers and short words; the mod masks IPv4/IPv6 addresses and 32+ character tokens as a second lock).
Keys are `name=value`; `-` means not available; `hw` hardware, `sw` software, `?` unknown.

**1. At the start of a share (once, after the hardware probe):**

    screen share env: browser=edge 158 cores=16 surface=window capture=1920x1080@30.0 asked=30 quality=sharp hwenc4k30=av1:no,vp9:no,h264:hw hwenc1080p60=av1:no,vp9:no,h264:hw,vp8:sw hw=hardware,sw=software only,no=not supported gpu=ANGLE (NVIDIA, NVIDIA GeForce RTX 3070 Direct3D11 vs_5_0 ps_5_0, D3D11)
    screen share capture: preview showed 29.8 fps over 4 s window=1920x1080 settings_fps=30.0

`env`: the share window's browser and major version, CPU threads, the capture size and frame rate the browser
reports (`capture=WxH@fps`; the window size is the game window's) against the rate asked for, the Media
Capabilities answer per codec for hardware encoding at 4K 30 and at 1080p 60 (`hw` = encodes in hardware,
`sw` = only in software, `no` = not supported), and the graphics adapter's name (WebGL renderer text; hardware, not a
person). `capture`: how many frames a second the preview of the capture drew over 4 s, a few seconds after the start (0
means the off-screen preview did not draw; then rely on `src=` below).

**2. Every ~10 s per watcher (first 10 minutes; then once a minute; never while their tab is paused):**

    screen share stats seat 2: q=sharp lvl=0 tgt=1080 sent=1920x1080 fps=15 enc=15 src=30 kbps=3100 aob_kbps=8200 qlr=cpu codec=h264 impl=OpenH264 hwenc=sw enc_ms=41.2 rtt_ms=24 loss_pct=0.0 | watcher: fps=15 dropped=0 codec=h264 decoder=hw(ExternalDecoder) ua=firefox mobile=0

| Field | Meaning |
|---|---|
| `q` `lvl` `tgt` | The quality chosen; Auto's step for this watcher (0 when not Auto); the height the page aims at for them. |
| `sent=` | Picture size the encoder really sends. |
| `fps=` `enc=` `src=` | Frames a second **sent** (the browser's `framesPerSecond`), **encoded** (counted over the interval), and **handed to the encoder by the capture** (`src`, the media source's frame counter). `src` low = the capture or the game's own drawing is the limit; `src` high and `enc` low = the encoder; `enc` high and `fps` lower should not happen. |
| `kbps=` `aob_kbps=` | Bit rate going out; the browser's estimate of the line (`availableOutgoingBitrate`). |
| `qlr=` | `qualityLimitationReason`: `none`, `cpu` (this PC's encoder), `bandwidth`, `other`. |
| `codec=` `impl=` `hwenc=` | Codec in use; the encoder's name (`OpenH264`, `libvpx`, `ExternalEncoder`, a Media Foundation name …); hardware or software (`powerEfficientEncoder`). |
| `enc_ms=` | Encode time per frame over the interval. Above the frame time (33 ms at 30 fps) the encoder cannot keep up. |
| `rtt_ms=` `loss_pct=` | Round trip and the share of packets the watcher reports lost. |
| `\| watcher:` | What the **watcher's** browser reports back in its `view` message: `fps` decoded a second, `dropped` frames since last report, `codec`, `decoder=hw`/`sw`/`?` with its name in brackets where the browser tells, `ua` (family only: chrome, firefox, safari, edge, other) and `mobile=0/1`. |

**3. When the limit changes (a full snapshot, at most one per 4 s per watcher, e.g. `none` to `cpu`):**

    screen share snapshot seat 2: limit none->cpu q=sharp lvl=0 tgt=1080 sent=1920x1080 fps=15 enc=15 src=30 kbps=3100 aob_kbps=8200 qlr=cpu codec=h264 impl=OpenH264 hwenc=sw enc_ms=41.2 rtt_ms=24 loss_pct=0.0 qld_s=none:80.1,cpu:12.3,bandwidth:0.0,other:0.0 qlrc=3 jit_ms=3.0 nack=0 pli=2 fir=0 keyframes=5 maxkbps=4000 view=1280x720 remote=0 capture=1920x1080@30.0 | watcher: fps=15 dropped=0 codec=h264 decoder=hw(ExternalDecoder) ua=firefox mobile=0 buf+dec_ms=22

Adds: how many seconds the browser spent in each limitation state (`qld_s`), resolution-change count (`qlrc`), jitter,
NACK/PLI/FIR counts and key frames (a lossy line shows many NACKs/PLIs), the rate ceiling, the size the watcher
reported, whether the watcher is on the internet, and the capture settings.

**Cost and caps.** One compact line per watcher per 10 s at most (the mod drops a second one within 9 s); 60 lines per
watch, then one per minute; a snapshot at most every 4 s per watcher; start lines at most every 3 s; and 3000 lines
per game run in all, then one note ("no more") and silence. Nothing is written while sharing is off or a watcher's
tab is hidden. Tests: `tests/Bridge/ScreenShareTests` (the format, seat naming, each cap, the budget, address and
key masking, length) and the share page checks.

**How to read it.** Compare `src`, `enc` and the watcher's `fps`:

| You see | The limit is |
|---|---|
| `src` about 15 (in a fight, not a still screen) | the capture: the game window hands over few frames (the game's own frame rate, or the browser's window capture). No encoder setting fixes it. |
| `src` 30, `enc` 15, `qlr=cpu`, `hwenc=sw`, big `enc_ms` | this PC's encoder: software encoding. See `hwenc4k30`/`hwenc1080p60` in `env` and `edge://gpu`. |
| `src` 30, `enc` 30, `fps` 30, watcher `fps` 15, `dropped` high or `decoder=sw` | the watcher's decoder (Firefox software H.264/VP9 on a weak machine). |
| `qlr=bandwidth`, `aob_kbps` low, `loss_pct` above 1, many `nack`/`pli` | the line. |
| everything 30 and clean | not a limit on our side: the watcher's screen or their browser's playback. |

## Firefox as a watcher (read 2026-12-11; what is fixed and what is a guess)

What the watch page does that depends on the browser, and what we found:

- **Jitter buffer hint** (`jitterBufferTarget = 0`, older Chrome `playoutDelayHint = 0`): guarded by `in`; Firefox
  either lacks it or ignores it. Harmless, no effect there. Not Chrome-only in a harmful way.
- **Codec order.** When the host offers AV1 or VP9 first (only where the host's PC encodes them in hardware at 4K),
  the watch page asks Media Capabilities `decodingInfo({type:"webrtc"})`. Firefox does not answer that for WebRTC (it
  rejects or says not supported), so the code counts AV1/VP9 as "no hardware decoder" and moves them behind H.264
  through `setCodecPreferences` (Firefox 128+). That is the right outcome for Firefox, which decodes AV1/VP9 in
  software. On a Firefox without `setCodecPreferences` the browser's own choice stands, which may be AV1 (software
  decode). **Not fixed** (a guess how often it matters): an older Firefox could end up on a software AV1 decode.
- **H.264 decoding in Firefox** is a platform decoder on some systems and OpenH264 (software) on others. We cannot tell
  from here; the watcher's report now says `decoder=hw|sw|?` (Firefox sends `?`, it has no flag), plus its decoded fps
  and dropped frames. A Firefox that cannot take the host's H.264 profile (the host's hardware encoder offers High
  profiles) will answer VP8, which the host then encodes **in software** per watcher: a possible cause of the observed 15
  fps. The `codec=` and `impl=` fields in the host's line will show it. Guess, not confirmed.
- **Fixed: this side's delay was never reported by Firefox.** The delay readout needed `jitterBufferEmittedCount` and
  `totalDecodeTime`, which Firefox lacks or has late; without them the page silently stopped reporting (the host
  showed "their side not reported" and the Stats line had no delay). It now falls back to frames decoded as the
  divisor and reports what it has. (Whether Firefox exposes `jitterBufferDelay` at all is not checked here.)
- **Fixed: the watch page's report**: decoded fps, frames dropped, codec, decoder flag and name, browser family and
  mobile flag now travel in the `view` message (limits above) and appear in the host's log line.
- The host-side `x-google-start-bitrate` hint is added to the **answer** the host reads; Firefox ignores it, the
  bandwidth estimate does the same job a few seconds later. Not a cause of low fps.

## Tests

- Bridge (`tests/Bridge/ScreenShareTests.cs`, `WatcherTests.cs`): share handshake and key, who may watch,
  forwarding both ways, the `.local` copy, the cap, removal/disconnect, page replacement, internet guests;
  watchers with each gate setting, no seat and no actions, refuse/remove, coming back with a token, the join
  code only for admitted watchers, the game-window check, the `view` message (size, `ms`, `show`; bad values
  dropped, only for the device's own watch). MiniServer: `/share` and the share key only on
  loopback with a local `Host`.
- Page checks (`tools/controller-mock/check_page.py` → `share_checks.py`, mock in `mock_share.py`): a real
  share page in a second tab sends a test picture over real WebRTC; Watch button, small/big box, fight screen
  not moving, tap for sound, host stop and restart, removal, blocked network, the watch page with its code,
  phone fit, `&auto=1` without a click shares nothing; the seven qualities, 4K arriving at 3840×2160 on an
  emulated 4K screen, Auto starting at 1080p, the Stats line, the watch page wider than 560 px, copies fitted
  to the small box (360p), the big box (540p) and a laptop (540p), a hidden tab pausing the video.
- **Mock vs real:** `mock_share.py` passes `view` like `ScreenShare.cs` does (same limits).
- End to end without the game (`tools/integration-smoke/run_share.py`): the real server and hub
  (`WebHostHarness --serve-v3 --share-test-picture`), three separate hidden browsers (host, player,
  watcher); checks frames and sound arrive, the real QR, removal, stop; the sound settings (Opus stereo, no
  DTX, measured rate); fit on/off savings on a busy picture; 4K on an emulated 4K screen while the small box
  stays ≤540p; Auto climbing; the delay readout; per-quality resolution, fps, bitrate, QP, encode time and
  real delay read from a clock drawn in the test picture; `motion` vs `detail`; still vs moving bitrate; a hidden
  tab getting no video but sound, and a key frame on return. It prints the measurements quoted above.
- The game-log lines and the watcher's report (2026-12-11): Bridge tests for the `slog` message (format, seat naming, rates,
  budget, masking, length), for each added `view` field (valid ones pass, bad ones are dropped one by one, the
  user-agent text never passes) and for the launch switch (exactly one `--disable-features`, no GPU switch); share-page
  checks: Sharp keeps the frame rate, the env and watch lines arrive with their fields and no address or key, a limit
  change gives a snapshot, the software warning, the Stats readout (four lines, 10 s, "updated N s ago", Copy with and
  without the clipboard API) and the Full screen label going both ways.
- Picker probe (`tools/screenshare-test/picker_probe.py`): the switch findings above.

## Check in the real game

1. F8 → Connect → WAN (Online Co-op) → step 2 → **Share My Screen**: a small window opens and shares straight away; the panel says
   sharing, game sound (application audio). Check no browser share box appeared.
2. Watch link (F8 → Connect → WAN (Online Co-op) → Copy Invite) on a laptop: the host gets "wants to watch", accepts; picture and
   sound arrive; the join code on the laptop opens the normal join (Accept).
3. A player phone on the same Wi-Fi: **Watch**, small and big, fight screen does not jump.
4. Exclusive full screen: the panel should say "Switch to borderless or windowed for screen share…" under the share
   line once the share window opens (and Share My Screen flashes it); in borderless or windowed it must not. If
   the picture is black, switch the game to borderless/windowed and note it. The check reads Unity's
   `Screen.fullScreenMode` (`CoopBridge.ExclusiveFullScreen`, wording and rule in `CoopHub.ShareHint`, tested in
   `tests/Bridge/ShareHintTests`).
5. Put a browser tab titled "Darkest Dungeon II" in front and start again: it must be refused, never shared.
6. F8 → Remove a watcher (Players & Settings, "Watching"): their video stops at once. **Stop** on the sharing line: everyone sees "The host stopped
   sharing."; the share window closes.
7. Note the game's frame rate while 2–3 watch.
8. 4K: the share window starts on **Auto**. Open the watch link on a 4K TV or monitor, press **Stats** and
   **Full screen**: within about 20 s it should reach 3840×2160 and about 30 fps in a fight. Read the codec line
   on the share page ("AV1 (hardware here)" or "H.264 (hardware here)") and each watcher's line: resolution,
   fps, delay, and why it is limited. A phone watching at the same time should settle at 720–1080p.
9. Pick **4K 60**, then **1080p 60**: note fps and delay on the TV, and the game's own frame rate on the PC
   (two 4K encodes at 60 fps is the heaviest case).
10. **Frame-rate test for the log (2026-12-11):** see "The next play test" below.
11. Put the watcher's browser tab in the background: the share page says "Picture paused"; back in front, the
    picture is whole at once.

## Why it sat at 15 to 20 frames a second (found 2026-12-15)

**Seen in the game's log** (play test 2026-12-13, Sharp, 4K game window, watchers in Edge and Chrome, 200 stats lines):
`src` (frames the capture hands the encoder) median 18, never above 29; `enc` the same as `src`; the encoder was the
graphics card (`D3D12VideoEncodeAccelerator`) at 8 ms a frame; `aob_kbps` about 8,500 against a 4,000 limit;
`loss_pct` 0; `rtt_ms` 92; `qlr=none` in 167 of 200 lines. So the encoder, the upload and the watcher were all idle
waiting for frames. **The window capture was the limit**, not the internet. A relay or SFU would not have changed it.
(The `hwenc...` words in the `env` line said `sw` in that session while the real encoder was hardware: that probe is
not to be trusted; `impl=` and `hwenc=` in the watcher lines are.)

**Seen in a stand-in test, not yet in the game** (`tools/screenshare-test/capture_size_probe.py`: a browser window
that repaints a 4K picture 60 times a second, captured by an off-screen Edge started as the mod starts it):

| Capture asked for | Frames a second the capture gave (4K window) |
| --- | --- |
| 30 (what the mod asked) | 18 to 24 |
| 31, 45, 60, 61, 90, 120 | 25 to 30 |

- Asking for exactly 30 is the trouble: the capture skips a frame that arrives a moment before its 33 ms are up and
  waits for the next one (read from the WebRTC source, `wgc_capture_session.cc`, `MinUpdateInterval`; the numbers
  above fit it). **Fix built 2026-12-15:** the capture is asked for 60 and the encoder still sends 30
  (`captureFps` in share.html; the `env` line now shows `asked=60 send=30`).
- The window's size hardly matters: a 1080p window gave the same numbers.
- Asking the browser to shrink the capture to 1080p made it slower (20 to 25), so that is not done.
- The share window being off screen does not matter (same numbers in view).
- Chromium's `WebRtcAllowWgcUsingTexture` switch did not help; `ZeroCopyDesktopCapture` gave no picture at all.
- **Nothing lifted the capture above about 30** on this PC, whatever was asked. So the "1080p 60" and "4K 60"
  qualities cannot reach 60 through the browser's capture here. A real 60 needs our own capture program (Windows
  Graphics Capture with the graphics card's encoder, as OBS does): the "native capture" item under "Left out".

## The next play test (to get the numbers)

**First, after the 2026-12-15 fix is installed:** share on Sharp for two minutes in a fight and look for `src=` in the
`screen share stats` lines. 26 to 30 means the fix works in the game; still 15 to 20 means the stand-in misled us.
The older steps below still apply for a Firefox watcher.


1. Choose **Sharp** by hand in F8 (not Auto), one watcher in **Firefox** (the one that saw 15 fps), in a fight with
   animation (a still screen sends few frames and would look like a low rate). Keep the game borderless/windowed.
2. Let it run **3 minutes**. In Firefox open the watch page's **Stats** and press **Copy** once at the end (it is
   plain text; keep it with the log lines).
3. Repeat once with a **Chrome or Edge** watcher (one minute is enough), and once with **Normal** and Firefox (one
   minute) so we can compare.
4. If it can be done in a minute: open `edge://gpu` in Edge on the gaming PC and note the "Video Encode" line
   (hardware accelerated or software only).
5. Collect: the lines that begin `screen share` from `BepInEx/LogOutput.log` in the game's folder (they are all in one
   block: search for "screen share env"), the Copy text, which quality and how many watchers, and what the watcher
   felt (choppy, how long). Nothing in them names an address or key.

## Left out, and why

- TURN (needs a server of our own, above).
- Native capture (estimate above; only if the switches break).
- Enterprise policies (do not skip the picker; need the registry).
- Sharing from another device than the gaming PC.
- An SFU (one upload, a server copies): needs a server of our own; an open discussion, not a task (upload
  comparison under "Saving bandwidth").
