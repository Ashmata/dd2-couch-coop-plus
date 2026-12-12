# Built-in screen share (task dd2-screen-share)

Guests far away need to see and hear the game. Proven on 2026-12-10 (Ashmata, Chrome 147, Windows 11,
`tools/screenshare-test/`): a browser tab on the gaming PC can share the Darkest Dungeon II window with
`getDisplayMedia` and `windowAudio: "window"`. It gets an "Application Audio" track that carries the game and
nothing else (a YouTube video on the same PC was not heard), and a 3840×2160 picture reached a phone over
WebRTC. So there is no helper program: the sender is one browser window on the host PC, and the guests watch
in a browser.

Status: built and tested outside the game. Changed on 2026-12-10 after two design changes from Ashmata:
**watch first, then the controller**, and **no screen picker for the host; only ever the game**. Changed again
on 2026-12-11: the fallback to the host's own browser (where the host picked a window by hand) is gone, the share
window stays off screen, and every control and status is in F8.

## In plain words

1. The host presses **Share My Screen** in the F8 panel (Connect → Online (Online Co-op), step 2 "Start screen share of the game window" (before the watch link is sent; it can be skipped)). While sharing, a line with a Stop button sits above the tabs. The mod opens its own small Edge
   or Chrome window, parked off screen, that shares the game window straight away, with the game's sound and no
   browser share box (see "No picker" below for how, and its limits). If that cannot work, nothing is shared and
   F8 says why in red. There is no way to pick another window by hand.
2. The mod checks that what is shared really is the game window. Anything else (another window, the whole
   screen, a browser tab) is refused at once: "That is not the game window. Only Darkest Dungeon II can be
   shared; nothing was sent."
3. A friend far away gets the **watch link** first: it is the link in the F8 panel's invite (Connect → Online (Online Co-op), step 2: **Copy Invite (Watch Link + PIN)**, or its QR code).
   They open it on a laptop or TV, the host lets them in, and they see and hear the game. Below the picture the
   watch page shows the **player code and link**, so they can join with a phone as a player (PIN and Accept
   still apply). People in the room scan the QR code under Connect → Local (Couch Co-op), which is the controller (player) link.
4. Players who already have a controller can also watch on it: a **Watch** button in the footer opens the game
   in a small box or big over the page.
5. **Stop** on the sharing line (F8) ends it for everyone. **Restart**, the **quality**, the sound and what
   reaches each watcher are in F8 too (Online guide step 2, and Players & Settings while sharing).
6. The video goes **peer to peer**, from the host PC straight to each watcher (WebRTC). The relay only carries
   the sealed setup messages (offers, answers, network candidates); it never sees or stores the picture or sound.

## The pieces

| Piece | Where | What it does |
|---|---|---|
| Share page (sender) | `src/Plugin/Web/page/share.html` (embedded, served at `/share`) | Captures the window, one WebRTC connection per watcher, shows the status. Pasted copy of `sealed.js`. |
| Share window | `src/Plugin/Coop/ShareBrowser.cs` | Starts Edge (or Chrome) with its own profile and the switches that pick the game window. |
| Share key and route | `src/Plugin/Web/MiniServer.cs` (`SharePage`, `ShareKeyId`), `CoopHub` (`ShareKeyText`, `ShareKeyId`) | A second 32-byte key, new every game launch, only ever handed to the PC's own browser. |
| Signalling and checks | `src/Plugin/Coop/Hub/ScreenShare.cs` | Passes offers, answers and network candidates between the share page and each watcher, sealed. Who may watch, the cap, the game-window check. |
| Watchers | `src/Plugin/Coop/Hub/Viewers.cs` | Devices on the watch link: no seat, PIN/Accept per the setting, their own tokens, the join code. |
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
  holds that key, so the code gives nothing new. PIN and Accept still apply when they join as a player.
- The F8 panel's invite for friends far away is the **watch link**: its QR code, the PIN under it, and **Copy Invite
  (Watch Link + PIN)** (a sentence, the link and the PIN). "Copy Player Link Only" is under More Options. The plain
  panel has "Copy invite (watch link + PIN)". The room's QR code is the controller link (docs/host-panel-flow.md).

### Does watching need Accept and/or the PIN? (setting "Screen share / Watchers need")

| Setting | A new watch device must… | For | Against |
|---|---|---|---|
| **PinAndAccept** (default, recommended) | enter the PIN (when one is set), then the host accepts | Same safety as a player; a leaked link alone shows nothing | One more click for the host per watcher |
| AcceptOnly | be accepted | No PIN to pass on | A link that leaked still reaches the Accept list (the host decides) |
| PinOnly | enter the PIN | No host click | Anyone with link + PIN watches without the host seeing it first |

Recommendation: **PinAndAccept**. The picture can show things the host did not mean to share (their
desktop if the game is minimised is not shared, but chat pop-ups drawn over the game are), so the host
should see each watcher before they get it. A device the host let in once comes back without asking again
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
- Players may watch when seated; watchers when let in (per the setting). A device waiting for Accept,
  refused, or with no hello gets nothing.
- A removed or freed guest, a removed watcher, or a disconnected device stops receiving at once: the mod tells
  the share page to close that connection and the page closes it.
- At most **6** watch at once (`CoopHub.MaxWatchers`). The seventh gets "Six people are already watching. Ask
  the host."

## The share key and the share page

- `CoopHub` makes a share key at start, separate from the link key. Guests and watchers hold only the link
  key, so they cannot pose as the share page.
- `GET /share` is answered only when the request arrived on loopback **and** its `Host` is
  `127.0.0.1:<port>` or `localhost:<port>`. A phone, a relay guest (they arrive on loopback with the relay's
  `Host`) or a tunnel gets 404. `/ws?kid=<share key id>` follows the same rule, otherwise 403. Share frames may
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
| page → mod | `notgame` `why` | The page itself stopped the capture: not a window, system audio, or the source changed. F8: "That is not the game window…". |
| page → mod | `autofail` `why` | The share window could not pick the game window by itself (switch broken, browser refused, no capture in 10 s). The mod closes the window and F8 says so. |

Texts from the page are cut to 120–300 characters with control characters removed before F8 shows them.

### Controller / watch page ↔ mod (the existing sealed channel)

| Direction | Message | Meaning |
|---|---|---|
| mod → guest | `share` `on`, `audio`, `app`, `watching`, `max` | To seated phones with a view and admitted watchers, on every change. |
| guest → mod | `watch` `on` | Start or stop. A second `on` restarts the watch (a reloaded page), so the page asks once. |
| mod → guest | `sharenote` `ok`, `text` | Status or refusal. |
| mod → guest | `rtc` `w`, `kind:"offer"`, `sdp`, `ice:[…]` / `kind:"cand"` / `kind:"end"`, `why` | From the share page, or the end of this watch. |
| guest → mod | `rtc` `w`, `kind:"answer"`, `sdp` / `kind:"cand"`, `c`, `mid`, `ml` | Answer and candidates. |
| guest → mod | `rtc` `w`, `kind:"view"`, `vw`, `vh` (1–8192), optional `ms` (0–60000), `show` (0/1) | The picture's size on this screen, this side's delay, hidden or not. Passed to the share page with only these fields. |
| watcher → mod | `qr` `base` | Asks for the join code; answered with `joinqr` `link`, `size`, `rows` (only when let in). |

Rules: an `rtc` is forwarded only for that connection's own live watch; `sdp` over 40 000 characters or `c`
over 1000 is dropped. A share-page candidate with a hidden `.local` name gets a copy with the PC's home
address, for home-network watchers only. Every pump ends watches whose connection or permission is gone.
The relay passes all of it as sealed frames and cannot read SDP or addresses; sizes stay inside its 16 KB
guest-frame limit (an answer is 2–4 KB).

## Picture, sound and upload

- **One copy per watcher (mesh).** The host's browser encodes once per watcher.
- **Default: Auto** (changed 2026-12-10 for "the highest resolution at the fastest speed"). Every copy is sized to
  the watcher's screen (below), so Auto never sends a phone more than it shows; it starts each watcher at 1080p,
  climbs to 4K only while the line and the encoder keep up, and falls back to 720p on a slow line. A still game
  screen costs almost nothing at any size (measured below). A host who picked a quality before keeps it
  (`dd2share.q`). Normal stays the safe manual choice for many watchers on a small upload.

### Quality and codecs (task dd2-share-4k, 2026-12-10)

| Quality | Picture | Top rate per watcher (H.264 / VP9 / AV1) | Codecs offered, best first | When short of bandwidth or encoder |
|---|---|---|---|---|
| Light | 960×540, 30 fps | 1.2 | H.264, VP8 | keep the frame rate |
| Normal | 1280×720, 30 fps | 2.5 | H.264, VP8 | keep the frame rate |
| Sharp | 1920×1080, 30 fps | 4 / 2.5 / 2 | AV1*, VP9*, H.264, VP8 | keep the resolution |
| 1080p 60 | 1920×1080, 60 fps | 6.5 / 4 / 3.3 | AV1*, VP9*, H.264, VP8 | keep the resolution |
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
first. On Ashmata's PC with a GPU, Edge should report hardware H.264 (and AV1 on cards that encode it); the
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

**Crisp text: "keep the resolution" and `motion`.** From 1080p up, `degradationPreference =
"maintain-resolution"`: when bandwidth or the encoder runs short the encoder gives up frames, never pixels, so
small text (skills, stress, wounds) stays readable; in a turn-based game a fight animation at 15 fps costs
little. `balanced` would let the browser shrink the picture by itself (its quality scaler), soft text exactly
when the screen gets busy; Auto shrinks in clear steps instead. Light and Normal keep "keep the frame rate"
(smoothness on a small phone). `contentHint = "detail"` (Chrome's screen-share mode) was the planned choice for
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
| 1 | 2.5 | 4 | 6.5 | 16 | 8 | 25 |
| 3 | 7.5 | 12 | 19.5 | 48 | 24 | 75 |
| 6 | 15 | 24 | 39 | 96 | 48 | 150 |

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
- **Stats** (watch page): a small line, off by default and remembered, with what really arrives: e.g.
  "3840×2160 · 30 fps · 11.8 Mbit/s · AV1 (hardware) · delay here 24 ms (network 1, buffer 15, decode 8) ·
  shown at 2880×1620". "shown at" is the picture's size
  on the screen in device pixels: if it is much smaller than what arrives, a lower quality looks the same.
- **Sound:** the captured track as it comes (no echo cancelling, noise suppression or gain control; the host
  keeps hearing the game), Opus in stereo, about 65 kbit/s (see "Saving bandwidth").

## The viewer

- **Watch page** (watch link): the picture with **Full screen**, **Mute** and **volume**, the status line
  ("Watching as Sam · game sound"), and the "CONTROLLER QR (player link)" box with the player code, link and Copy. No game tabs,
  no seat. If the host stops, it says "The host stopped sharing." and the picture returns when they share
  again. After a blocked network or a removal it waits for **Watch again**.
- **Watch box for players:** a **Watch** button in the footer while the host shares. A **small box** floats in
  a corner (Bigger, ⤡ next corner, Stop), so the fight screen's layout never moves. Drag it by the picture to
  any of the four corners (top ones sit under the tabs); it snaps to the nearest and remembers it. **Big**
  covers the page with Smaller, Full screen, Pop out (picture-in-picture, where the browser has it), Mute,
  volume and Stop. Volume, mute and the corner are kept (`dd2ss.watch`).
- **Full screen and other phones (fixed 2026-12-11).** Ashmata's report: when a friend tapped Watch, other
  phones dropped out of full screen. Cause, in our code: the watch page rebuilt its layout on every `share`
  message, and the hub sends one to every phone whenever the watcher count changes. Rebuilding took the
  picture's box out of the page and put it back, which ends that box's full screen and pauses the video. The
  watch page now builds once and only changes the words around the picture. Two related bugs on the player's
  own phone: the box's Full screen and Stop called `exitFullscreen()` whenever anything was full screen, so
  on a phone whose controller was in full screen, Full screen took it *out*; and leaving the picture's full
  screen counted as the Back button. Now only the picture's own full screen is ever left, and it goes on top
  of the controller's and returns to it. Check: `share_checks.py` "two phones" (tab A watches in full screen,
  tab B joins and taps Watch).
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
- Picker probe (`tools/screenshare-test/picker_probe.py`): the switch findings above.

## Check in the real game

1. F8 → Connect → Online (Online Co-op) → step 2 → **Share My Screen**: a small window opens and shares straight away; the panel says
   sharing, game sound (application audio). Check no browser share box appeared.
2. Watch link (F8 → Connect → Online (Online Co-op) → Copy Invite) on a laptop: the host gets "wants to watch", accepts; picture and
   sound arrive; the join code on the laptop opens the normal join (PIN, Accept).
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
10. Put the watcher's browser tab in the background: the share page says "Picture paused"; back in front, the
    picture is whole at once.

## Left out, and why

- TURN (needs a server of our own, above).
- Native capture (estimate above; only if the switches break).
- Enterprise policies (do not skip the picker; need the registry).
- Sharing from another device than the gaming PC.
- An SFU (one upload, a server copies): needs a server of our own; an open discussion, not a task (upload
  comparison under "Saving bandwidth").
