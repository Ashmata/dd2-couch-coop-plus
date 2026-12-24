# The F8 panel: two tabs and a step-by-step guide

Ashmata (host, 2026-12-10): "what is the watch QR, the play QR, connect, PIN, copy. The whole menu is not intuitive at all."
The problem was missing order and guidance, not the technical names. The panel now asks one question, then walks the
host through that way in numbered steps. Nothing about networking, security, Accept, or the phone page
changes: the same actions are reached in a clear order.

PIN removed 2026-12-15 (Ashmata): joining is the link or QR code, then the host's Let Them In. The invite sent the
link and the PIN together, so the PIN protected nothing that Accept does not already protect. The steps below are the
panel without it.

## Rules for the words (Ashmata, 2026-12-23)

"The logon panel on the side always felt super busy and more words than anyone is actually going to read."

- One thing to do per step, and at most one short line under it. Explanations live in the manual.
- What is not needed right now goes under **More Options**, one short line each.
- Real technical names stay where a name is needed (remote play, relay, Wi-Fi).
- **QR codes are controllers** (phones and tablets). The screen share is a **link**. The one screen QR is behind a
  button, says "SCREEN ONLY, NOT A CONTROLLER" and glows red (`PanelBrush.RedGlow`).

## Layout

```
 [logo] DD2 Couch Co-op+                     F8 closes
 ┌ Needs You Now ────────────────────────────────┐   only when something waits on the host
 │ The group is deciding: Retreat? [Retreat][No]  │
 │ Quinn wants to join                            │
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

**Requests:** every phone or watcher that waits has a lit box of its own (`PanelBrush.Card`), the host's phone first
(Ashmata, 2026-12-23: "so it stands out that action needs to be taken").
For 0.6 s after the boxes move, no press counts (`PanelDrawer.Settled`), so a click on its way to one person never lands on
another. At most three boxes, two while the host's own code is up, then "and 1 more".

## Connect tab

First: **Connect Your Phone** (below), because the host needs a phone or tablet. A controls window on the PC was
considered and dropped: a click in it takes the focus off the game. Then **How Would You Like to Connect?** with two big
choices. The answer is remembered for the session; **Switch LAN / WAN** goes back to the question.

Each guide is numbered. A finished step collapses to one ticked line (a click opens it again); the current step has a
gold number and a gold bar beside it and shows its controls; steps still to come are dim titles. (`HostFlow.RoomGuide`,
`HostFlow.AwayGuide`, tested.)

### LAN (Couch Co-op)

| # | Step | Open shows | Done when |
|---|---|---|---|
| (1) | Turn on remote play | Only when there is no QR code to show: why, **Turn On Remote Play** | remote play is on |
| 1 | Friends scan this with their phones | The QR code; for a same-Wi-Fi link also "Use this PC's Wi-Fi. If the phone asks about your local network, tap Allow." | a phone is waiting at the top |
| 2 | Press Let Them In above | nothing more | (repeats for each person) |

The code is the remote play join link while remote play is on, else the same-Wi-Fi link.
**More Options:** the other link · Try Another Address (2 of 3) · Copy the Join Link · New Link · page will not open.

### WAN (Online Co-op)

| # | Step | Open shows | Done when |
|---|---|---|---|
| 1 | Turn on remote play | One sentence naming the relay, **Turn On Remote Play**. Starting: **Cancel**. Failed: the reason in red, **Try Again**, **Turn Off** | remote play is on |
| 2 | Share your screen | **Share My Screen**, or "Skip (we use Discord or a call)". Once on: sound, **Restart**, **Stop**, quality, one line per watcher, a problem in red | the screen is shared, or skipped |
| 3 | Send your friends the link | **Copy Invite Link**, "They open it on a computer or TV.", "Watching on a Tablet? Show a QR" (the red one) | the invite really reached the clipboard, or someone is waiting or has joined |
| 4 | Press Let Them In above | nothing more | someone came in and nobody is waiting |

The same screen share block is on Players & Settings while the share window is open, sharing or has a problem.
There is no "share in my own browser" any more (2026-12-11): only the game window, only through the mod's own
share window, which stays off screen (docs/screen-share.md).

All done: "All set. The same link works for anyone else." Step 3 (the invite) stays open once remote play is on, so the invite stays in view for every player still to join.
**More options:** Copy Player Link Only (opens the phone controller without the watch page) · Code to Type (typed
code) · New Link (use it if the link got out: old links and QR codes stop working at once; players already in keep
their seats and get back in with the new link without a new Let Them In) · Stop Remote Play · which way the link uses.

## Your phone as the host controller (Ashmata, 2026-12-10)

"There is no clean way for the host to scan a QR code to connect their mobile as controller." Before, the host had to
scan a player code and spot "This is my own phone" on their own request.

**Where:** F8 opens on it (`HostFlow.AskForPhone`) until a phone has been the host's once this session, the host presses
**Later**, or the friends' way was chosen. After that: the gold **Connect Your Phone** line under the tabs until a phone
is connected, **Use My Phone** / **Replace Phone** beside the host's seat, and **Replace** in the guides.

**It comes up by itself** (Ashmata, 2026-12-23: "when the game launches automatically have the host's QR code with bold
title HOST ONLY"). Earlier that day it needed a press, because the panel opens on the main menu and a friend watching over
Discord could scan the code first. That is still possible: what protects the host seat is the single use and **Yes, That's
Me**, which names the device. Our own screen share covers the code. No new code is made behind What's New or while a phone
waits for the yes, and one that ran out needs **Show a New Code**.

**The view** (`PanelDrawer.HostQr.cs`): **HOST ONLY** in bold, "Scan this with your phone or tablet", the code in an orange frame, "Only for you: never send it. Works once, for 1:42", the swap link. No
link at all: why, and Turn On Remote Play. Run out: **Show a New Code**. A phone that scanned: "Now press Yes, That's Me
above". After Yes the panel goes on by itself (`HostFlow.PhoneDone`), back to the tab it was opened from. **Later**
(first time) or **Back** at the top right closes it, and the code stops working.

**Which link:** the same-Wi-Fi link when there is one (the host's phone is in the room), else the remote play link
(`HostFlow.Room` with wantHome; the swap link switches). The code rides after the key: `…/#k=KEY&h=CODE`.

**The code** (`Coop/Hub/HostClaim.cs`, tested in `tests/Bridge/HostClaimTests.cs`): 128 random bits, one at a time, a
new one each time the view opens or **Show a New Code** is pressed. It dies when it is used, after 5 minutes, or as
soon as the view is not on screen (Back, another tab, F8 or Esc closes the panel): the bridge checks every frame.
It is in the link's `#` part, which no server sees, and the phone sends it only inside the sealed channel. Never
logged, never copied (there is no Copy for it).

**On the phone:** no name screen; "Confirm on the PC". **On the PC, in Needs You Now:** "Your phone
(Pixel 7) wants to be the host controller", "It scanned the host controller QR. Came in over home network,
192.168.1.60.", **Yes, That's Me** / **No**. Yes gives the phone the host seat (`CoopHub.ClaimHost`); No refuses it.
The device name is the phone page's guess from its browser ("Pixel 7", "iPhone", "Android phone"): a hint, not proof.

**A code that is not live** (used, run out, closed, wrong): the phone joins like any new device, asks its name,
and says "That host controller QR code has expired or was already used, so this phone joins like a player…".
Nothing about Accept changes for anyone else.

### Screen share

The F8 panel is drawn inside the game window, so a screen share shows it to every watcher. While the screen is shared
the HOST CONTROLLER QR is covered: "Hidden while you share your screen" with **Show Anyway** (`HostFlow.CoverHostQr`;
the press lasts until the panel closes). It is the one code that gives more than a player seat.

Left visible on purpose: the players' code and the red screen QR. Every watcher was let in by the host and
already has the watch link from the invite, and the watch page itself shows the CONTROLLER QR; joining still
needs the host's Let Them In. Covering them would only add a click to the WAN guide, whose invite step comes after
screen share. The typed code under More options is the same (it stands for the link key watchers already hold).

## Players & Settings tab

Who's Here (Play for Them / Give Back / Remove), **Invite Someone (Connect)**, Watching (Remove), Heroes (click to
pass), then Guests May, My Mouse and Keys, **Remote Play: How It Connects** (Auto Relay with its switch, plain and technical
words; under the closed fold "Advanced: Direct Connection (Untested)" a warning, then the router way (UPnP / NAT-PMP)
and the own port forward with their switches, the address field and router steps; "Invite link from" whenever a
direct way is on), Same Wi-Fi, About.

## What moved, and why

- **Same Wi-Fi / Over the Internet sub-tabs and the Share tab** → the question plus one guide. The host answers
  "how are they joining", and only that way's steps show, in order.
- **Watch QR vs play QR** → since 2026-12-23 every QR code is a controller; the watch link is a link, and its QR only on request, in red.
- **Copy Link + Copy PIN** → one invite button, since 2026-12-15 **Copy Invite Link** (the PIN is gone).
- **New Link (New PIN until 2026-12-15), typed code, player link, Stop, own-browser share** → More options, each with one line.
- The connection choices (once "Connection Options") → Players & Settings, "Remote Play: How It Connects".
- **Status** → the lines above the tabs, each with Stop, on both tabs.

## Plain panel (Shift+F8)

Same order and words with stock controls: needs you now (vote; "X wants to join", where from; Let them
in / No / "This is my own phone"; a host code phone gets "Your phone (…) wants to be the host controller" with
Yes, That's Me / No), "Connect your phone (you need one to host)" (the code, covered while sharing with Show anyway, time
left, the swap, Show a new code, Close), the status lines with Stop, "Connect: How Would You Like to Connect?" with two buttons and the chosen way's
numbered steps marked "(done)" / "(now)" (the room's QR code; or Turn on remote play, Copy invite link,
Share my screen, New link, Stop remote play), then who's here, heroes, the switches and the way chooser.

## Previews

`tools/panel-preview` draws each state to `%TEMP%\dd2-panel-preview\`:

| Picture | State |
|---|---|
| connect-00b-your-code | first open: HOST ONLY and the code |
| connect-01-question | the phone is in: How Would You Like to Connect? |
| connect-02-confirm | the phone scanned: Yes, That's Me |
| connect-03-confirm-and-friend | the same with a friend and a watcher waiting: one lit box each |
| room-01-scan-wifi | room, remote play off: same-Wi-Fi QR code |
| room-02-scan-remote | room, remote play on: remote play QR code |
| room-03-let-in | room, a phone waiting: step 1 ticked, step 2 current |
| room-04-no-wifi-turn-on | room, no QR code possible: Turn on remote play first |
| room-05-more-options | room, More options open |
| room-06-someone-joined | room, after someone joined |
| away-01-turn-on | far away, step 1 (off) |
| away-02-starting | step 1, starting |
| away-03-failed | step 1, failed (status line says Fix) |
| away-04-send-invite | step 3: the link, no QR |
| away-04b-screen-qr | step 3 with the red screen QR open |
| away-05-wait-for-them | step 3 after Copy Invite |
| away-06-let-in | step 3 with a player and a watcher waiting |
| away-07-share | step 2, screen share (can be skipped) |
| away-08-all-done | everything ticked |
| away-09-done-step-reopened | step 2 opened again |
| away-10-more-options | More options open |
| players-01-table | Players & Settings, remote play on |
| players-02-sharing-vote | with sharing line and a group decision |
| players-03-failing | remote play not working |
| players-04-settings | scrolled to the settings: Auto Relay alone, "Advanced" closed |
| players-05-settings-advanced-open | "Advanced" open: the warning and the two direct ways, a red message in the footer |
| players-07-settings-direct-on | "Advanced" closed while the router way is on: the line naming it, and "Invite link from" |
| players-08-settings-advanced-open-direct-on | "Advanced" open with both direct ways on |
| joining-closed | the "wants to join" notice while the panel is closed |
| host-01-qr-wifi | Connect Your Phone from a guide: the code with the same-Wi-Fi link |
| host-02-qr-remote | the same with the remote play link (no Wi-Fi link) |
| host-03-covered-while-sharing | covered while screen share is on, Show Anyway |
| host-04-confirm | a phone used the code: Your phone (Pixel 7) wants to be the host controller, Yes / No |
| host-05-done | the phone is in: the panel went on by itself |
| host-06-expired | the code ran out: Show a New Code |
| host-07-no-link | no link yet: turn on remote play first |
| host-08-confirm-panel-closed-elsewhere | the confirm on top of Players & Settings |
| host-09-on-phone-local | the LAN guide once the phone is the host controller (Replace) |
| players-06-host-on-phone | the host's seat: "This PC and your phone", Replace Phone |
