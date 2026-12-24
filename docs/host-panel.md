# The host panel and the fight banner

The host's own controls, drawn over the game with Unity IMGUI. F8 shows or hides the panel; while it is hidden, a small banner at the bottom centre says whose turn it is during a fight. Everything is scaled by `Screen.height / 1080`, so sizes below are 1080p pixels.

No game art is used or bundled. Every picture (frames, buttons, parchment, grain, ornaments) is drawn by arithmetic at start-up and lives in memory only.

## Files

| File | Unity types? | Job |
|---|---|---|
| `src/Plugin/Coop/Panel/PanelTokens.cs` | no | **every** colour, size, font size, timing and font-name list; small text helpers; `BannerParts` |
| `src/Plugin/Coop/Panel/PanelPixels.cs` | no | generates the 25 pictures as RGBA bytes |
| `src/Plugin/Coop/Panel/PanelTheme.cs` | Unity | turns the pictures into textures, builds the styles, finds a font; `PanelSettings` |
| `src/Plugin/Coop/Panel/PanelDraw.cs` | Unity | small shared pieces: tinted picture, seat badge, marker |
| `src/Plugin/Coop/Panel/PanelDrawer.cs` (+ `PanelDrawer.Invite.cs` = Connect, `.Table.cs` + `.Settings.cs` = Players & Settings) | Unity | the F8 panel (docs/host-panel-flow.md): needs you now and the status lines above two tabs |
| `src/Plugin/Coop/Panel/HostFlow.cs` | no | which tab opens, each guide's steps and which is done or current, the room's QR code, the invite text, the status lines; tested in `tests/Bridge/HostFlowTests.cs` |
| `src/Plugin/Coop/Panel/PanelBrush.cs` | Unity | brush strokes and controls in the look of the game's shop |
| `src/Plugin/Coop/Panel/HostPanelModel.cs` | Unity | `HostPanelModel`, `HostPanelActions`, Red Hook's notice |
| `src/Plugin/Coop/Panel/PingBubbles.cs` | Unity | a ping as a speech bubble above the sender's hero |
| `src/Plugin/Coop/Panel/HostPanel.cs` | Unity | fight banner, rings, cards and tags over the game |
| `src/Plugin/Coop/Panel/RemotePanelPresenter.cs` | no | turns the remote library's status and the hub's facts into the Remote play section's words (`RemotePanelModel`); tested in `tests/Bridge/RemotePanelTests.cs` |
| `src/Plugin/Coop/CoopBridge.cs` (+ `Coop/Bridge/*.cs`) | Unity | gathers what one frame shows, carries out the buttons in `Update`, owns remote play (`RemoteAccess`), keeps the old plain panel as fallback |
| `src/Plugin/Coop/Contracts.cs` | no | `RemotePanelModel`, `RemotePanelState`, `RemotePanelDevice`, `RemotePanelAction` (plain data) |
| `tools/panel-preview/` | no | draws the real panel to PNG files without the game |

## What the panel contains

The panel opens by itself once per start of the game, on the main menu, after the studio logo, the game's opening message and the notice are gone (`TitleScreen.Opening`, `GameJourneyApi.AtMainMenu`). It also waits for a link that works: the tested internet link (`LinkCheck`), or the home one when remote play is off; a failure opens it too. Before that nothing shows unless the host presses F8. It slides in at the left, 480 wide, full height, in the look of the game's shop (`PanelBrush`, shared with the shopping cart).

Two tabs, with what needs the host above both. The full flow, every state and every step is in **`docs/host-panel-flow.md`**. In short, top to bottom:

| Part | When | What is there |
|---|---|---|
| **Needs You Now** | a vote, or someone waiting | The group decision; "Quinn wants to join" with "Came in over internet (relay), 203.0.x.x"; **Let Them In** / **No** / "This is my own phone"; "Your phone (Pixel 7) wants to be the host controller" with **Yes, That's Me** / **No**; "Sam wants to watch" |
| Status lines | while on | "Sharing the game · 2 watching" + **Stop**; "Remote play is on (internet play)" + **Stop** (or "not working" + **Fix**) |
| **Connect** tab (opens while nobody is here) | | "Connect Your Phone" first, then "How Would You Like to Connect?" → **LAN (Couch Co-op)** or **WAN (Online Co-op)** (remembered), then that way's numbered guide: done steps ticked and folded, the current one open. Room: scan the QR code, let them in. Somewhere else: turn on remote play, send the invite (QR code of the watch link, **Copy Invite (Watch Link)**), let them in, optionally share your screen. **More options** under each guide. Above both guides: **Use My Phone as the Host Controller** (the HOST CONTROLLER QR with a one-time code, one confirm; covered while sharing; see host-panel-flow.md) |
| **Players & Settings** tab (opens once someone is here) | | Who's Here (Play for Them / Give Back / Remove; **Use My Phone** / **Replace Phone** on the host's seat), **Invite Someone (Connect)**, Watching (Remove), Heroes (click to pass); Guests May; My Mouse and Keys; **Remote Play: How It Connects** (the way chooser, its switch, own address, router steps); Same Wi-Fi; About |

At the bottom: whose turn it is, "Remote play on", or a problem in red.

The panel is `PanelDrawer*.cs`: plain rectangles, no GUILayout, so `tools/panel-preview` runs the same code outside the game. It writes a picture of every state (listed in docs/host-panel-flow.md) and lists any text that does not fit: `dotnet run -c Release -- <output folder> <folder with the game's fonts> <logo png>` (the fonts are optional and never belong in this repository).

**Banner** (panel hidden, `PanelModel.Corner`): in a fight, at the bottom centre, in the empty strip under the game's skill buttons: whose turn it is, votes, who is away. Not in the bottom right corner: the game's enemy panel with the resistances is there (play test 2026-12-23). **Outside fights the picture stays clear** (2026-12-23), except for what the host must act on: someone wants to join, a vote held up by an away player, a click that could not count, a checkout stuck behind an open screen. A host who plays at the PC without a phone keeps the whole line, because they have no other place to read it. Outside fights it is at the bottom right, just above the game's money counters (`CornerElsewhere`). Join notices and shop cards stack upwards from it; a long line wraps at `BannerMax`. There is no "Remote play on" marker over the game any more (2026-12-23: only what is needed); F8 shows it. The banner is a small plate with rule lines, the acting player's seat badge and "Quinn's turn: Vann". If that player is away and the host is not playing for them: red rules and "Quinn is away: press F8 to play for them". It fades in over 0.35 s when the acting player or hero changes (`PanelSettings.ReducedMotion = true` switches the fade off; default off, no key for it yet).

**Seat colours** are the Okabe-Ito colour-blind-safe set (orange, sky blue, bluish green, reddish purple, yellow, blue, vermillion, grey; repeating after 8). The seat number is always drawn on the badge, so colour is never the only cue. Likewise toggles carry a tick and a word, and presence has a shape and a word.

## Keys

Shift, Ctrl and Alt+F8 need "Test keys" in the settings file; for players they are a plain F8 (Shift+F8 also works for them while the plain panel is on). F8 also opens when the mod could not start, and says why.

| Key | Effect | Logged as |
|---|---|---|
| **F8** | show / hide the panel | `[Dd2CouchCoopPlus][coop] panel shown` / `hidden` |
| **Esc** | hides the panel when it is open; left alone when it is closed | `[coop] panel hidden (Esc)` |
| **Shift+F8** | swap the themed panel and the old plain panel (`PanelSettings.PlainPanel`) | `[Dd2CouchCoopPlus][panel] plain panel on …` |
| **Ctrl+F8** | next font pair (`PanelSettings.UseGameFont`): the game's heading face + text face → heading face + OS serif → each game font alone → OS serif → default GUI font → round again | `[panel] fonts 2 of 9: headings 'NDDunkelD-Bold' + text OS font 'Georgia' …` |
| **Alt+F8** | next set of shield layers, for comparing them: all → canvas only → patches only → none → round again. Also shown in red on the panel for about 8 seconds | `[Dd2CouchCoopPlus][guard] shield set 2 of 4: canvas (EventSystem clicks, hover, wheel) …` |
| F6 | icon report (unchanged) | |

Keys are read from the Input System and from on-screen key events; a 250 ms guard counts a press once. Settings are kept in memory only: a restart returns to themed panel, automatic font.

### If something looks wrong in the game

- Text missing, boxes instead of letters, ugly face: **Ctrl+F8** until it reads well. The log names each pair.
- Clicks on the panel still reach the game, or the game stops answering the mouse somewhere it should: **Alt+F8** to try another set of shield layers, or switch the shield off under Options.
- Panel garbled, controls misplaced, anything odd: **Shift+F8** gives the old plain panel, which also has Copy link.
- The themed panel throwing an error switches to the plain panel by itself and says so in the log; Shift+F8 tries the themed one again. Only if the plain panel fails too is drawing switched off (the bridge keeps running), as before.

## Fonts

Nothing is copied to disk. The panel uses two faces, both taken from fonts the game itself has loaded:

- **Heading face** (title, section headings, buttons, badges, banner): the first loaded name in `PanelTokens.DisplayFonts`, `NDDunkelD-Bold` (the game's display face; the owner's pick in the game).
- **Text face** (everything meant to be read, captions, the address): the first loaded name in `PanelTokens.TextFonts`, `AlegreyaSans-Regular`.

The first version skipped AlegreyaSans only because its name contains "sans", which is on the `FontDislikes` list meant for stock UI faces; the log showed it as dynamic, so IMGUI can draw it at any size. Names in `DisplayFonts` and `TextFonts` now override the like/dislike lists. If the text face is missing or unusable, the OS serif (`OsSerifFonts`) stands in for it; if the heading face is missing, the old rule applies (a name matching `FontLikes`, else OS serif, else default).

A heading face with "bold", "black" or "heavy" in its name is not thickened again. `DisplayFaceScale` (1 = unchanged) shrinks or grows all heading-face text at once; `HeadingLetterSpacing = false` turns "P L A Y E R S" into "PLAYERS". A fixed-width button whose words do not fit steps down by `ButtonShrinkBy` points on its own instead of being cut off.

At the first draw, and then every 15 s for 5 minutes (the game loads fonts with its screens), the panel lists what it found and what it uses:

```
[Dd2CouchCoopPlus][panel] fonts the game has loaded (12): AlegreyaSans-Regular (dynamic, text face), NDDunkelD-Bold (dynamic, heading face), NotoSans-Regular (dynamic, skipped), …
[Dd2CouchCoopPlus][panel] TextMeshPro font assets loaded (…): …
[Dd2CouchCoopPlus][panel] theme ready: fonts headings 'NDDunkelD-Bold' + text 'AlegreyaSans-Regular', 25 textures made in memory
```

A font that cannot be resized is used only if it holds every character in `NeededGlyphs`.

## The panel shield

While the panel is open, mouse clicks, hover and wheel on it stay on it. Code: `src/Plugin/InputGuard/InputGuard.Shield.cs` (`NativeInputGuard.SetUiShield(Rect?)`, called by `CoopBridge.UpdateShield` every frame with the panel's rectangle in screen pixels, or null). Three layers, each of which can be left out with Alt+F8:

| Layer | What it is | What it stops |
|---|---|---|
| **canvas** | A `Canvas` (ScreenSpaceOverlay, `sortingOrder` 32000, `CanvasScaler` in ConstantPixelSize, `GraphicRaycaster`) on our hidden host object, holding one fully transparent `Image` (`raycastTarget`) laid exactly over the panel. | Everything that goes through Unity's `EventSystem`: uGUI buttons, scroll lists (wheel), drags, pointer enter/exit (tooltips, highlights), and the combat hitboxes (`CombatActorHitboxBhv` implements `IPointerClickHandler` / `IPointerEnterHandler`). An overlay canvas with the highest order is asked first, before camera canvases and physics raycasters. |
| **pointer polls** | Harmony postfix on `Assets.Code.Inputs.InputSystemBhv.GetPointerValues()` and prefix on `Assets.Code.Utils.UiUtils.IsHoveredByMouse(GameObject)`. | Game code that asks for the mouse itself: with the pointer over the panel the position stays true but no button is down, pressed or released (kingdom map camera drag and zoom), and nothing counts as hovered (hitbox hover check, embark button). |
| **mouse actions and text entry** | Harmony prefix on `Assets.Code.Inputs.InputSource_Unity.OnInput(InputAction.CallbackContext)` and postfix on its `InTextEntryMode`. | Input actions set off by a mouse button or the wheel while the pointer is over the panel are dropped (the "let go" half always passes, so nothing stays held). While one of the panel's text boxes has the keyboard, the game is told it is in text entry, as for its own name boxes, so typing there is not read as game keys. |

- **The panel still gets its own clicks.** IMGUI events come straight from the engine to `OnGUI`; they are not part of the `EventSystem`, so the transparent rectangle cannot take them, and the patches only change what the *game's* code is told.
- **Keyboard and gamepad are not shielded.** The one exception is the text-entry rule above. A click anywhere off the panel, or hiding the panel, gives the keyboard back.
- **Never outlives the panel.** The rectangle is cleared the instant the panel is hidden (F8, Esc), when drawing fails, and on destroy (canvas destroyed, patches removed). The patches do nothing unless a rectangle is set and the pointer is inside it.
- **The fight banner is not shielded**: it has nothing to press.
- **The plain panel** is shielded too, over the height it actually draws.
- A layer that cannot be set up is logged once (`[Dd2CouchCoopPlus][guard] shield ready: … Not found: …`) and the others carry on.

Known gaps (from reading the game's signatures, not from a run):

- Code that reads `Mouse.current.position` directly keeps seeing the pointer: mouse steering of the stagecoach (`StagecoachClickOverlayBhv.Update`), tooltip placement, parallax. These read position only, never clicks.
- A click on the panel can clear the game's current uGUI selection (the EventSystem treats it like a click on empty background). This matters only for keyboard/gamepad menu focus.

## Changing the look

All numbers are in `PanelTokens.cs`:

- **Colours** are `0xRRGGBBAA`: `Ink` (drawer), `Gold` / `GoldDim` (accents, rules), `Bone` / `MutedText` / `FaintText` (text), `AlertText`, `Blood*` (red button: top, bottom, edge, for normal / hover / press), `Button*` (quiet button), `Plate*` and `QrDark` (parchment and QR), `SeatColours`.
- **Feel**: `VignetteWarm`, `VignetteWarmAlpha` (the glow at the top), `VignetteDarkAlpha`, `GrainAlpha`.
- **Sizes**: `DrawerWidth`, `PadX` / `PadY`, `ControlHeight` (32, the minimum for anything clickable), `SectionGap`, `QrPlate`, widths of the buttons, `Banner*`.
- **Text**: `FontTitle`, `FontHeading`, `FontBody`, `FontSmall`, `FontButton`, `FontBanner`.
- **Behaviour**: `CopiedMs`, `BannerFadeSeconds`, `SelectableLink` (false = the address is a plain label, not a text box).

The ornaments themselves (corner brackets, diamonds, chipped button corners, tick) are short functions in `PanelPixels.cs`, one per picture.

### Look at a change without the game

```
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
"$DOTNET" run --project "$(wslpath -w tools/panel-preview/PanelPreview.csproj)" -- "$(wslpath -w /tmp/panel-preview)"   # the output folder: any temp folder
```

Writes `tex-<name>.png` for each picture (enlarged), `sheet.png` (all of them), `mock-panel.png` and `mock-banner.png`. The mock-ups use the real pictures, colours and sizes over a stand-in scene, with a crude 3x5 pixel face in capitals: they show placement, colour and contrast, **not** the real font, text wrapping or exact row heights.

## Small rules of the panel (2026-12-11 polish)

- **Home network (LAN) addresses**: `HomeAddresses` holds what a phone can reach. 127.0.0.1 (loopback: this PC only) is never in it, so no QR code is made from it and **Try Another Address** never cycles to it; the server still answers on it for the mod's own share window. The addresses are read again when F8 opens and every 5 s while it is open (on a worker thread); when they change, the links and the QR code are made again. With none, Same Wi-Fi says "No home network found yet: connect this PC to Wi-Fi or a network cable. This panel looks again every few seconds." and the Local guide's first step is remote play.
- **Could not start**: instead of the tabs, F8 shows "The mod could not start: <plain reason>. Close other copies of the game and restart it." (`HostFlow.StartFailed`; the technical error is in the log).
- **Red messages** at the bottom: the bottom line grows to hold the whole text (up to a third of the panel) and stays about 8 s, longer for long text (`HostFlow.FlashMs`: 60 ms a letter plus 2 s, at most 20 s).
- **Version**: "DD2 Couch Co-op+ 1.0.1" (`HostFlow.VersionLine`, from `Plugin.Version`) under About, and small in the top right corner of the main menu (`TitleScreen.DrawVersion`).
- **Same Wi-Fi switched off** names the file: `BepInEx\config\ashmatonia.dd2couchcoopplus.cfg`, and that a change needs a game restart.
- **Remote play** stays on until Stop and starts again with the game next time, whichever way was in view when it was turned on (the own-port way now saves that too).
- **Screen share window**: the off-screen Edge/Chrome is put in a Windows job object (a group of processes Windows closes together), so it ends with the game even after a crash.
- **Relay line**: a gap under 3 s (the relay closes a room nobody joined for an hour and the mod is back a second later) no longer shows "The relay is not answering".

## Remote play (internet play)

The states below are what `RemotePanelPresenter` reports; the panel shows them as step 1 of the Connect tab's guide (Off: **Turn On Remote Play**; Not connected: **Try Again** / **Turn Off**), and the connection choices live on the Players & Settings tab under **Remote Play: How It Connects**.

Nothing on the network changes until the host presses **Turn On Remote Play**. `CoopBridge` owns one `RemoteRoutes` (one `RemoteAccess` per way: relay, router, own port forward; see "Connection ways side by side" in `docs/remote-library.md`), reads the snapshots once per frame, and `RemotePanelPresenter.Build` turns them into the `RemotePanelModel` that `HostPanel.DrawRemote` draws.

**Remote Play: How It Connects** (in every state; changed for 1.0.2, 2026-12-21: the Cloudflare tunnel is removed and the two direct ways moved under "Advanced"):

- **Auto Relay (Recommended)** is the one way shown: its on/off switch (a tick box, like the other settings), the plain words, its state ("Connected", "Not connected: why", "On when you start remote play", "Switched off") and the technical words (WebSocket relay; outbound connection only, no open ports).
- Under it, the fold **Advanced: Direct Connection (Untested)**, closed at every opening of the panel. Inside, first the warning (`RemotePanelPresenter.AdvancedWarning`), then the two direct ways, each with its own switch, words and state: **Direct through your router** (UPnP or NAT-PMP port mapping) and **I forwarded a port myself** (manual TCP port forwarding), the second with its address field and **Router Steps**.
- The warning, word for word: "Warning: these two ways need a port open on your router, so this PC can be reached from the internet. The phone page then arrives over plain http (not encrypted), so someone on the network path could change it. Game messages stay encrypted. Both ways are less tested than Auto Relay: if Auto Relay works, leave these off."
- **Nothing that is on is hidden.** While a direct way is switched on, a gold line under the closed fold names it with its state ("On: Direct through your router (Connected)").
- **Invite link from** is the chooser of the way whose link the invite and the QR codes use (arrows, one dot per way). It shows whenever there is a choice: a direct way is switched on, or the link shown is not Auto Relay's. It only picks the link; it switches nothing on or off, and nothing moves it but the host. With Auto Relay alone it is not shown.
- A switch flipped while playing starts or stops that way only. Defaults: Auto Relay on, both direct ways off, link shown = Auto Relay.

Why the direct ways are tucked away: the relay is the only internet way where the phone page comes over `https` and no port is opened towards the host's PC. On the direct ways the link is `http://<the host's public address>:<port>/` (`RemoteAccess.FillDirect`): the page comes from the host's PC unencrypted, and that PC is reachable from the internet. Controller messages are sealed on every way (`docs/sealed-channel.md`, which also says what a changed page could do).

| State | What the section shows |
|---|---|
| **Off** | "Let a friend join over the internet. They only need the link." · **Start remote play** (red) · **Remote Play: How It Connects**: Auto Relay (Recommended), and under "Advanced" Direct through your router / I forwarded a port myself |
| **Starting** | The library's step text word for word ("Connecting to the relay…", "Asking your router to open a port…") beside a slowly pulsing dot (steady with `PanelSettings.ReducedMotion`) · **Cancel** |
| **On** (at least one way connected) | If the way whose link is shown is not connected: no internet link, and a line saying why and to pick a connected way at "Invite link from" · otherwise: green dot and **Reachable from the internet** · the method in plain words ("Auto Relay", "Direct connection through your router", "Your own port forward") · **New Link** · the remote link in a box with **Copy link** · the library's warnings word for word · "Connected from outside": each device that came in over the internet, with how and from where, and **Disconnect** · **Stop remote play** |
| **Not connected** (every switched-on way failed, or none is on) | Each way's reason in red · **Try again** (red) · **Turn off** · Remote Play: How It Connects |

**I forwarded a port myself** (under "Advanced") adds **Router Steps** (rolled up: the port-forwarding steps with this PC's address and port filled in) and a field for a public address or name (optionally `:port`; a pasted `http://…` link is accepted too), **Apply** (saves the address; when this way is already on it starts again with the new address; a bad address is said in red and the way is not switched on with the old one), **Paste** (first line of the clipboard, for when typing does not reach the field). **Start remote play** then uses that address while this way is switched on. An empty field means "find my address automatically". A text the library would refuse shows a red line and starts nothing.

Behaviour, all in `CoopBridge`:

- **Start / Try again**: the library is started with the chosen method.
- **Every status change**: the web server's remote allow-list is replaced with the status's `AllowedHosts` / `AllowedOrigins` (empty unless on), and the remote link is rebuilt (`hub.BuildJoinUrl(status.BaseUrl)`).
- **Stop / Cancel / Turn off / quitting the game / the component being destroyed**: allow-list cleared, link gone, `RemoteAccess.Stop()`. From a button the stop runs on a background chain (it may wait about 3 seconds for the router) and the panel shows "Off" at once; on quit and destroy it is waited for, so no port is left open.
- **Remove** (every guest seat, after "Remove Quinn? Their heroes go to you." with **Yes, Remove** / **Keep**) is `hub.KickSeat(seat, forget: true)`: the seat is freed, its heroes go to the host, and a device let in again gets a clean seat. It replaced "Disconnect" on 2026-12-11.
- **The switches, the way whose link is shown and the typed address** are remembered in the plugin's BepInEx settings file (section "Remote play"), reached through `Chainloader.PluginInfos[Plugin.Guid].Instance.Config`. If that is not available they last for the session. A file written by 1.0.1 or earlier still loads (`RemoteRoutes.FromSaved`): the old "Use the Cloudflare tunnel" and "Tunnel program" entries are not read; "Link shown = Tunnel" becomes Relay; the old single "How to connect" value `Auto` or `TunnelOnly` becomes Auto Relay alone, `DirectOnly` and `Manual` keep the one direct way the host had picked. Nothing is switched on in the tunnel's place: a file that had only the tunnel on ends with no way on, and the panel says "No way to connect over the internet is switched on…".
- **Log**: the library's lines are queued from its threads and written from `Update` with the prefix `[Dd2CouchCoopPlus][remote]`, as is each change of state. The link and its key are never logged; the relay or public address without the key is.
- **Relay**: switched on by default. "Relay address" in the same settings section (default `play.ashmatonia.dev`); empty means Auto Relay shows "No relay address is set…" and the other ways carry on.
- **The Cloudflare tunnel** is gone from the mod since 1.0.2 (2026-12-21). The helper program (cloudflared) had already left the package on 2026-12-08, when the relay replaced it.

**New Link** (More options, in place of New PIN since 2026-12-15): use it if the link got out. Old links and QR codes stop working at once; players already in keep their seats and get back in with the new link without a new Accept. Stopping remote play does not make a new link key, because that would also drop every player at home; the relay's line is dropped with the stop and a direct port is closed.

## Updates

Code: `src/Plugin/Coop/Update/Updater.cs` (game-free rules, tested in `tests/Bridge/UpdaterTests.cs`), `UpdateReal.cs` (the real network, files and process start), `UpdateText.cs` (the words, shared by both panels), `Coop/Bridge/Updates.cs` (settings, start and quit hooks, plain panel), `Coop/Panel/PanelDrawer.Update.cs` (the themed line and "What's new").

- **Check:** once per game start, on a background thread, one GET of `Updater.LatestUrl` (`api.github.com/.../releases/latest`) with an 8 s timeout and a `dd2-couch-coop-plus/<version>` User-Agent; nothing else is sent. No retry. A 404 (the repository is still private, or there is no release) and every other failure only log a `[Dd2CouchCoopPlus][update]` line. Drafts and pre-releases are ignored; the tag is compared with `Plugin.Version` as a semantic version.
- **Setting:** `[Updates] Check for updates` (on by default; also a switch under Players & Settings, About). Off = no request at all. `Dismissed version` and `Last version run` sit beside it.
- **The line** (above the tabs, under the status lines): *Update available: X* with *What's new* and *Dismiss*, and the button *Update when I close the game*; then *Downloading X… N%* or *X installs when you close the game*, each with *Cancel*; *Update failed: reason* with *Try again* and *Dismiss* (on a failed update Dismiss hides the line for this session only: it is offered again at the next game start; a download that stopped part way says "the download was interrupted", not checksum); *Updated to X* once after an update. *What's new* shows the release notes in place of the tab, as plain text: markdown, HTML and link targets stripped, at most 2,000 letters. The plain panel (Shift+F8) shows the same line as buttons.
- **Download:** the release asset `DD2-Couch-Co-op-Plus-<ver>-Setup.exe`, into `%TEMP%\Dd2CouchCoopPlus-update`. Redirects are followed by hand, and every hop must be https on `api.github.com`, `github.com`, `objects.githubusercontent.com` or `release-assets.githubusercontent.com` before anything is read. At most 50 MB. The SHA-256 must match the asset's `digest` from the API; no digest = refused, with the reason on F8.
- **Install:** in `OnApplicationQuit`, after everything else has stopped, the file is hashed again and Setup is started with `/SILENT /SUPPRESSMSGBOXES /NORESTART /WAITGAME=1 /DIR="<game folder>" /LOG=...`. `installer.iss` waits up to 2 minutes for `Darkest Dungeon II.exe` to be gone (`/WAITGAME`); if the game is still running, `PrepareToInstall` stops and nothing changes. Old downloads are cleared at the next start.
- **Preview pictures:** `update-01` to `update-08` in `tools/panel-preview`.

## The plain panel (Shift+F8)

The fallback follows the themed panel's order and words with stock controls: the vote and "X wants to join" (with how they came in) with **Let them in** / **No** / "This is my own phone", or a host code phone's **Yes, That's Me** / **No**; **Use my phone as the host controller** (the code, covered while sharing, Close); the status lines with **Stop**; "Connect: how are your friends joining?" with two buttons and the chosen way's numbered steps marked "(done)" / "(now)" (the room's QR code, Copy the join link, Try another address; or Turn on remote play, **Copy invite (watch link)**, Share my screen, New link, Stop remote play); who's here with Play for them and the watchers with Remove; heroes; the three switches, and the way chooser in one line for emergencies. It does not have the port-forwarding steps, the address field or Disconnect; those are in the themed panel.

## How drawing stays safe

- What a frame shows is gathered once, on the layout pass (`CoopBridge.GatherFrame`), and reused for the other passes of that frame; buttons and keys only queue work for `Update`. The set of controls therefore never differs between passes.
- Every texture, style and font step is wrapped; a missing picture is simply not drawn, a missing font falls back.
- Long names are cut with "…"; wrapped text may not widen its row (`PanelDraw.Fit`).
- Sections that open and close (Remote play, Remote Play: How It Connects) and the pasted address only change on the layout pass.
- Remote play never waits on the main thread except when the game quits.

## Limits known without an in-game run

- The banner's player, hero and away state are read back out of the hub's banner sentence (`BannerParts.Parse`), because `CoopHub` was not part of this work. A player whose name equals another's gets the first one's badge. Cleaner: the hub fills separate fields.
- With four players, four heroes and a device waiting, the content is roughly 130 pixels taller than a 1080p drawer, so the middle scrolls (about 80 without the waiting device). The scrollbar is the stock IMGUI one.
- IMGUI has no letter spacing or small caps: headings are bold capitals with a space between letters.

## Only an in-game run (or a real remote test) can confirm

Remote play and the new wiring, highest risk first:

- **Through the relay, a phone on mobile data gets in**: link opens, Accept line reading `internet (relay)`.
- **The two direct ways (under "Advanced") have had no real test**: the router way against a real router (UPnP or NAT-PMP), and a phone on mobile data getting in over a forwarded port, with the Accept line reading `internet (router)` or `internet (own port forward)`. See the list in `docs/remote-library.md`.
- **Quit and destroy clean-up**: `OnApplicationQuit` / `OnDestroy` really run and the up-to-4-second wait there is acceptable.
- **The ownership guard with the bridge's rule**: refusals name the owner, Play for Them lifts it, the phone's own changes still pass.
- **The settings file**: the plugin's own object is destroyed by the game early on; its `Config` is expected to keep working (it is plain .NET). If not, the log says so and the choice lasts for the session.
- **Typing into the address field**: legacy input is off; the field relies on IMGUI key events, and the game may react to the same keys. Paste is the fallback.
- **Height**: with remote play on, the drawer's content is well over one screen at 1080p; it scrolls.
- A direct (router) connection has never been made on a real router; this network has no automatic port opening.

The panel itself:

- **The shield, in this order of doubt**: (1) the transparent rectangle really wins the EventSystem's raycast over every game canvas and hitbox, on every screen (fight, road, inn, map, menus); (2) the panel's own buttons, scrolling and text boxes still work with it on; (3) nothing in the game stays "held" after pressing outside and releasing over the panel; (4) the action patch does not swallow something wanted (it only acts with the pointer over the panel); (5) typing in the address box under "Other ways to connect" no longer triggers game keys, and keys work again after clicking off the panel. Compare with Alt+F8 and the Options switch.
- **Hover captions** in Players: the row grows when pointed at, so rows below move; check it does not feel jumpy.
- **Heading face sizes**: NDDunkelD-Bold at the current sizes on section headings and buttons (tune `DisplayFaceScale`, `HeadingLetterSpacing`), and AlegreyaSans at 13 and 15.
- **Font**: which fonts the game has loaded, whether the chosen one draws every character at every size, and whether bold headings look right. Fix live with Ctrl+F8; fix for good in `DisplayFonts` / `TextFonts`.
- **Clipboard**: `GUIUtility.systemCopyBuffer` works inside the game and from `Update`. The code reads the clipboard back and reports a mismatch.
- **Address box**: an IMGUI text box works with the game's input setup (legacy input is off). If it throws, it becomes a label by itself; if it merely misbehaves, set `SelectableLink = false`. Also that the long address wraps inside the box rather than being clipped at its right edge.
- **Scrolling**: the mouse wheel and the scrollbar work, and the stock scrollbar does not look out of place.
- **Hover and pressed states** show under the game's input setup (clicks are known to work; hover depends on IMGUI seeing the mouse position every frame).
- **Esc** closes the panel, and what the game itself does with the same Esc press (the panel cannot keep it from the game). Same for Shift+F8 and Ctrl+F8 if the game binds them.
- **Seat badges and the banner** read well over bright scenes; the fade is subtle, not distracting.
- **QR code** still scans in parchment and near-black at 196 pixels (it was white and black at 220).
- **4K**: grain and frames are point-filtered and scale with the panel; check they do not look coarse.
