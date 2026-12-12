# The F8 panel: two tabs and a step-by-step guide

Ashmata (host, 2026-12-10): "what is the watch QR, the play QR, connect, PIN, copy. The whole menu is not intuitive at all."
The problem was missing order and guidance, not the technical names. The panel now asks one question, then walks the
host through that way in numbered steps. Nothing about networking, security, the PIN rule, Accept, or the phone page
changes: the same actions are reached in a clear order.

## Rules for the words

- Use the real technical name with a short plain explanation beside it: "Turn on remote play (internet play)",
  "Copy Invite (Watch Link + PIN)", "the relay play.ashmatonia.dev: a server that passes messages between your game
  and the phones", "Watch link: your friend watches the game and can join to play from it".
- The PIN always appears right next to the QR code or link it belongs to, never on its own.
- What is not needed right now goes under **More options** (one line of explanation each) or on Players & Settings.

## Layout

```
 [logo] DD2 Couch Co-op+                     F8 closes
 ┌ Needs You Now ────────────────────────────────┐   only when something waits on the host
 │ The group is deciding: Retreat? [Retreat][No]  │
 │ Quinn wants to join                            │
 │ They should have typed PIN 123 456             │
 │ Came in over internet (relay), 203.0.x.x       │
 │ [ Let Them In ]                [ No ]          │
 └────────────────────────────────────────────────┘
 Sharing the game · 2 watching             [Stop]    while sharing
 Remote play is on (internet play)         [Stop]    while on ("not working" + [Fix] when it failed)
   Connect  |  Players & Settings
 ── the tab ──
 ── footer: whose turn · "Remote play on" · a problem in red ──
```

**Which tab opens** (`HostFlow.Pick`, tested): Connect while nobody is here; Players & Settings once someone has a
seat or a watcher was let in. The host's own click wins until the panel closes; each F8 opening picks again.

## Connect tab

First: **Choose the Co-op Mode** with two big choices. The answer is remembered for the session (closing and
opening F8 keeps it); **Switch Local / Online** at the top right of the guide goes back to the question.

Each guide is numbered. A finished step collapses to one ticked line (a click opens it again); the current step has a
gold number and a gold bar beside it and shows its controls; steps still to come are dim titles. (`HostFlow.RoomGuide`,
`HostFlow.AwayGuide`, tested.)

### Local (Couch Co-op)

| # | Step | Open shows | Done when |
|---|---|---|---|
| (1) | Turn on remote play (internet play) | Only when there is no QR code to show (Same Wi-Fi switched off or no network, and remote play off): why, the relay sentence, **Turn On Remote Play** | remote play is on |
| 1 | Scan this QR code with your phone's camera | The QR code, and which link it is: "the remote play join link: it works on any network" or "the same-Wi-Fi join link: the phone must be on the same Wi-Fi (home network) as this PC" | a phone is waiting at the top |
| 2 | Type the PIN on the phone **123 456** | The PIN is on the title line, always visible (no step when no PIN is needed: Same Wi-Fi with remote play off) | a phone is waiting |
| 3 | Press Let Them In at the top of this panel | "Their request is at the top of this panel now…" | (repeats for each person) |

The QR code follows the settings: the remote play join link (player link) while remote play is on, else the
same-Wi-Fi link. After someone joined: "Someone has joined. Anyone else follows the same steps."
**More options:** Show the Same-Wi-Fi / Remote Play Link Instead · Try Another Address (2 of 3) · Copy the Join Link ·
the local-network help line.

### Online (Online Co-op)

| # | Step | Open shows | Done when |
|---|---|---|---|
| 1 | Turn on remote play (internet play) | Off: what it is and the relay it connects to, **Turn On Remote Play**, "It stays on until you press Stop, and starts again with the game next time." Starting: the step text, **Cancel**. Failed: the reason in red, **Try Again**, **Turn Off**, where the other ways are | remote play is on |
| 2 | Start screen share of the game window | What screen share shares (the game window and its sound only), **Share My Screen**; once its window is open: the status and sound, **Restart**, **Stop**, the **quality** (Auto, Light, Normal, Sharp, Sharp 60, 4K, 4K 60), what goes out, a warning, one line per watcher (what reaches them), a problem in red (not the game window; the window could not pick the game by itself). It can be skipped | screen share is on, or skipped |
| 3 | Send each player the watch link and PIN | QR code of the **watch link**, the PIN right under it, **Copy Invite (Watch Link + PIN)** (a sentence, the link and the PIN, ready to paste), what the watch link is | the invite really reached the clipboard (the tick reads "Invite copied"; a New PIN clears it), or someone is waiting or has joined |
| 4 | Press Let Them In at the top of this panel | where their request shows | someone came in over the internet (or a watcher was let in) and nobody is waiting |

The same screen share block is on Players & Settings while the share window is open, sharing or has a problem.
There is no "share in my own browser" any more (2026-12-11): only the game window, only through the mod's own
share window, which stays off screen (docs/screen-share.md).

All done: "All done. For another player, send them the invite in step 3." Step 3 (the invite with its PIN) stays open once remote play is on, so the PIN stays in view for every player still to join.
**More options:** Copy Player Link Only (opens the phone controller without the watch page) · Code to Type (typed
code) · New PIN · Stop Remote Play · which way the link uses.

## Your phone as the host controller (Ashmata, 2026-12-10)

"There is no clean way for the host to scan a QR code to connect their mobile as controller." Before, the host had to
scan a player code, type the PIN and spot "This is my own phone" on their own request.

**Where:** a gold **Use My Phone as the Host Controller** line right under the tabs, on every tab (both guides, the
mode question and Players & Settings), fixed while the page under it scrolls, until a phone is the host controller
(Ashmata, 2026-12-11: always one click away); and **Use My Phone** beside the host's own seat on Players & Settings. Once a phone is the host
controller the guides say "Your phone is the host controller" with **Replace**, and the seat says "Replace Phone".

**The view** (`PanelDrawer.HostQr.cs`, on the Connect tab, **Back** at the top right):

| # | Step | Open shows | Done when |
|---|---|---|---|
| 1 | Scan the host controller QR with your phone | **HOST CONTROLLER QR (your phone)** in the host's seat colour (orange, with the seat 1 badge and an orange frame around the code), "Only for your own phone, never send it…", the code, "Works once, for 1:42 more.", which link it is, the swap link. No link at all: why, and Turn On Remote Play. Run out: **Show a New Code** | a phone used the code |
| 2 | Press Yes, That's Me at the top of this panel | what to check | the host pressed Yes |

Then **Close (the code stops working)**, or **Close** once it is used. Under step 1: "Phone already waiting as a
player? Its request at the top has "This is my own phone"" (the old way stays as a fallback).

**Which link:** the same-Wi-Fi link when there is one (the host's phone is in the room), else the remote play link
(`HostFlow.Room` with wantHome; the swap link switches). The code rides after the key: `…/#k=KEY&h=CODE`.

**The code** (`Coop/Hub/HostClaim.cs`, tested in `tests/Bridge/HostClaimTests.cs`): 128 random bits, one at a time, a
new one each time the view opens or **Show a New Code** is pressed. It dies when it is used, after 5 minutes, or as
soon as the view is not on screen (Back, another tab, F8 or Esc closes the panel): the bridge checks every frame.
It is in the link's `#` part, which no server sees, and the phone sends it only inside the sealed channel. Never
logged, never copied (there is no Copy for it).

**On the phone:** no name and no PIN screen; "Confirm on the PC". **On the PC, in Needs You Now:** "Your phone
(Pixel 7) wants to be the host controller", "It scanned the host controller QR. Came in over home network,
192.168.1.60.", **Yes, That's Me** / **No**. Yes gives the phone the host seat (`CoopHub.ClaimHost`); No refuses it.
The device name is the phone page's guess from its browser ("Pixel 7", "iPhone", "Android phone"): a hint, not proof.

**A code that is not live** (used, run out, closed, wrong): the phone joins like any new device, asks its name and the
PIN, and says "That host controller QR code has expired or was already used, so this phone joins like a player…".
Nothing about the PIN rule or Accept changes for anyone else.

### Screen share

The F8 panel is drawn inside the game window, so a screen share shows it to every watcher. While the screen is shared
the HOST CONTROLLER QR is covered: "Hidden while you share your screen" with **Show Anyway** (`HostFlow.CoverHostQr`;
the press lasts until the panel closes). It is the one code that gives more than a player seat.

Left visible on purpose: the CONTROLLER QR, the SCREEN SHARE QR and the PIN. Every watcher was let in by the host and
already has the watch link and PIN from the invite, and the watch page itself shows the CONTROLLER QR; joining still
needs the host's Let Them In. Covering them would only add a click to the Online guide, whose invite step comes after
screen share. The typed code under More options is the same (it stands for the link key watchers already hold).

## Players & Settings tab

Who's Here (Play for Them / Give Back / Remove), **Invite Someone (Connect)**, Watching (Remove), Heroes (click to
pass), then Guests May, My Mouse and Keys, **Remote Play: How It Connects** (the way chooser: Auto Relay, router
(UPnP / NAT-PMP), own port forward, Cloudflare tunnel; its switch, plain and technical words, the address field and
router steps), Same Wi-Fi, About.

## What moved, and why

- **Same Wi-Fi / Over the Internet sub-tabs and the Share tab** → the question plus one guide. The host answers
  "how are they joining", and only that way's steps show, in order.
- **Watch QR vs play QR** → only one QR code is on screen, and its step says which link it is. In the room it is the
  join (player) link, because those people play; far away it is the watch link, whose page has the join button.
- **Copy Link + Copy PIN** → **Copy Invite (Watch Link + PIN)**. The PIN is still shown big under the code.
- **New PIN, typed code, player link, Stop, own-browser share** → More options, each with one line.
- The connection choices (once "Connection Options") → Players & Settings, "Remote Play: How It Connects".
- **Status** → the lines above the tabs, each with Stop, on both tabs.

## Plain panel (Shift+F8)

Same order and words with stock controls: needs you now (vote; "X wants to join", the PIN check, where from; Let them
in / No / "This is my own phone"; a host code phone gets "Your phone (…) wants to be the host controller" with
Yes, That's Me / No), "Use my phone as the host controller" (the code, covered while sharing with Show anyway, time
left, the swap, Show a new code, Close), the status lines with Stop, "Connect: how are your friends joining?" with two buttons and the chosen way's
numbered steps marked "(done)" / "(now)" (the room's QR code and PIN; or Turn on remote play, PIN, Copy invite (watch
link + PIN), Share my screen, New PIN, Stop remote play), then who's here, heroes, the switches and the way chooser.

## Previews

`tools/panel-preview` draws each state to `%TEMP%\dd2-panel-preview\`:

| Picture | State |
|---|---|
| connect-01-question | first open, nobody here |
| room-01-scan-wifi | room, remote play off: same-Wi-Fi QR code, no PIN step |
| room-02-scan-pin | room, remote play on: remote play QR code, PIN step |
| room-03-let-in | room, a phone waiting: steps 1–2 ticked, step 3 current |
| room-04-no-wifi-turn-on | room, no QR code possible: Turn on remote play first |
| room-05-more-options | room, More options open |
| room-06-someone-joined | room, after someone joined |
| away-01-turn-on | far away, step 1 (off) |
| away-02-starting | step 1, starting |
| away-03-failed | step 1, failed (status line says Fix) |
| away-04-send-invite | step 2 |
| away-05-wait-for-them | step 3 after Copy Invite |
| away-06-let-in | step 3 with a player and a watcher waiting |
| away-07-share | step 2, screen share (can be skipped) |
| away-08-all-done | everything ticked |
| away-09-done-step-reopened | step 2 opened again |
| away-10-more-options | More options open |
| players-01-table | Players & Settings, remote play on |
| players-02-sharing-vote | with sharing line and a group decision |
| players-03-failing | remote play not working |
| players-04-settings | scrolled to the settings |
| players-05-settings-own-port | own port forward chosen, a red message in the footer |
| joining-closed | the "wants to join" notice while the panel is closed |
| host-01-qr-wifi | Use My Phone as the Host Controller: the code with the same-Wi-Fi link |
| host-02-qr-remote | the same with the remote play link (no Wi-Fi link) |
| host-03-covered-while-sharing | covered while screen share is on, Show Anyway |
| host-04-confirm | a phone used the code: Your phone (Pixel 7) wants to be the host controller, Yes / No |
| host-05-done | your phone is the host controller |
| host-06-expired | the code ran out: Show a New Code |
| host-07-no-link | no link yet: turn on remote play first |
| host-08-confirm-panel-closed-elsewhere | the confirm on top of Players & Settings |
| host-09-on-phone-local | the Local guide once the phone is the host controller (Replace) |
| players-06-host-on-phone | the host's seat: "This PC and your phone", Replace Phone |

## Order and QR labels (Ashmata, 2026-12-10)
Online: 1. Turn on remote play → 2. Start screen share (or "Skip screen share") → 3. Send each player the watch link and PIN (ticked "Invite copied" only when the copy reached the clipboard; a New PIN clears it) → 4. Press Let Them In. Screen share comes before the invite, so a watcher's first sight is the game.
Every QR code has a label above it: **SCREEN SHARE QR (watch link)** in gold, or **CONTROLLER QR (player link)** in green, with one line on what opening it does. The watch page's own code is headed **CONTROLLER QR (player link)**.
