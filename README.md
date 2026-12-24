# DD2 Couch Co-op+

![DD2 Couch Co-op+](banner.jpg)

**Local or Online.** *An Ashmatonian Mod*

Couch co-op for **Darkest Dungeon II**, Local or Online. One person runs the game. Everyone else uses a phone, tablet or browser to control their own heroes and vote on where to go.

- **Play your own heroes.** Everyone picks their own and plays them from their own screen.
- **Vote.** Forks, encounters and regions go to a vote. The most votes win, and dice settle a tie. A vote waits for every player; if someone is away, the host can press Play for Them or remove that player in the F8 panel. Quit and menu questions are the host's alone.
- **Share the purse.** Everyone adds to one shopping cart, then you vote to check out. Dropping things from the shared bag works the same way.
- **Nothing to install for guests.** They scan a code, and the host lets them in.
- **Play in one room or far apart.** Far-away friends join with a private link and watch through the built-in screen share, which sends only the game window and its sound, straight from your PC to theirs.
- **F8 does the set-up.** The panel walks you through it: your own phone first, then **LAN (Couch Co-op)** or **WAN (Online Co-op)**.

**Host:** Windows, plus a phone or tablet. **Guests:** any phone or computer with a browser. **Players:** up to 4 (the host plus 3 guests).
Hosting from Linux or Steam Deck is not supported yet.

Free, under the MIT licence. AI-assisted, with a human in the loop: see [How we use AI](#how-we-use-ai).

> **Version 1.0.5.** Back up your saves first. We play it with two to four players ourselves, but few other groups have tried it yet. Only the campaign (Confessions mode) of the base game has been tested: Kingdoms mode is not supported yet, and no DLC has been tested. The mod's own screens are in English only, and it has only been tested with the game set to English.

## Install and host: step by step

Only the host installs anything: a Windows PC with Darkest Dungeon II (made and tested on the Steam version).

### 1. Download

Get version 1.0.5 from [GitHub Releases](https://github.com/Ashmata/dd2-couch-coop-plus/releases/latest). There are two files:

- `DD2-Couch-Co-op-Plus-1.0.5-Setup.exe`: the Setup program (recommended).
- `DD2-Couch-Co-op-Plus-1.0.5.zip`: the same mod to copy by hand. Its `README.txt` explains how.

Download it only from here or from [our Nexus Mods page](https://www.nexusmods.com/darkestdungeon2/mods/289). It is not on the Steam Workshop: it runs its own code inside the game (DLL files, loaded by BepInEx), and Red Hook does not check, approve or support it. The code is public here, and GitHub builds both files from it.

### 2. Run Setup

Close the game first. Setup is not signed yet, so Windows may say it protected your PC: choose **More info**, then **Run anyway**.

<p>
<a href="img/installer-welcome.webp"><img src="img/installer-welcome.webp" width="400" alt="Setup's welcome page: DD2 Couch Co-op+ · An Ashmatonian Mod, with the couch co-op art on the left"></a>
<a href="img/installer-folder.webp"><img src="img/installer-folder.webp" width="400" alt="Setup's folder page: the heading Choose your Darkest Dungeon II game folder, a green line saying where the game was found, and the folder filled in"></a>
</p>

- **The folder page.** Setup looks for the game by itself: Steam (every Steam library on every drive), Windows' list of installed programs, and Epic Games. A green line says where it found it. Check the folder and press **Next**.
- **Not found?** A red line says *NOT found automatically*. Press **Browse** and choose the folder that holds `Darkest Dungeon II.exe`. In Steam: right-click Darkest Dungeon II, **Manage**, **Browse local files**; the folder that opens is the one. Setup will not go on until that file is in the folder you chose.
- **Your saves.** Keep *Make a copy of my save files first (recommended)* ticked. Setup copies `SaveFiles` next to the original, as `SaveFiles before co-op mod` plus the date.
- **Windows Firewall.** Keep that box ticked too. Setup adds one rule, *DD2 Couch Co-op+ (Darkest Dungeon II mod)*, so phones on your home network can reach the game: private networks only, the game's own program, TCP ports 26953 to 26957. Windows asks for permission once.

<p>
<a href="img/installer-folder-not-found.webp"><img src="img/installer-folder-not-found.webp" width="400" alt="The folder page when the game was not found: a red line saying NOT found automatically"></a>
<a href="img/installer-saves.webp"><img src="img/installer-saves.webp" width="400" alt="Setup's task page with Make a copy of my save files first (recommended) ticked"></a>
</p>

<sub>Setup as it ships. The pictures were taken with Next only and cancelled before anything was installed. Click any picture in this guide to open it full size.</sub>

Other mods are left alone. If the game has no mod loader yet, Setup adds BepInEx 5. Remove or disable any other co-op mod: two at once will clash.

### 3. Start the game and press F8

When the main menu first appears after the game starts, the mod's panel opens on the left by itself. **F8** opens and closes it at any time. It starts with your own QR code, under **HOST ONLY** (you need a phone or tablet to host; see step 4), then asks **How Would You Like to Connect?**

<p>
<a href="img/panel-question.webp"><img src="img/panel-question.webp" width="270" alt="The F8 panel: How Would You Like to Connect?, with LAN (Couch Co-op) and WAN (Online Co-op)"></a>
<a href="img/panel-local-scan.webp"><img src="img/panel-local-scan.webp" width="270" alt="The LAN guide, step 1: scan the controller QR code (blurred here), then let them in"></a>
<a href="img/panel-online-share-controls.webp"><img src="img/panel-online-share-controls.webp" width="270" alt="The WAN guide, step 2 while sharing: Restart, Stop, the quality, and one line per watcher"></a>
</p>

<sub>F8 panel pictures from the panel preview tool: stand-in font (the game draws it in its own fonts), made-up players and links, QR codes blurred.</sub>

**LAN (Couch Co-op): everyone watches the Shared Screen.**

1. **Friends scan the QR code with their phones.** With remote play on, it is the remote play link (any network, no extra permission on the phone). With remote play off, it is the same-Wi-Fi link: the phone must be on this PC's Wi-Fi, and Chrome asks it to find devices on the local network. Tap **Allow**.
2. **Press Let Them In** at the top of the panel. Their request appears under *Needs You Now*.

**WAN (Online Co-op): players in another place.**

1. **Turn on remote play.** Press **Turn On Remote Play**. It goes through our relay; nothing on your router changes. It stays on until you press Stop, and starts again with the game next time.
2. **Share your screen.** Press **Share My Screen** (or *Skip* if your friends watch on Discord or a call). See *Screen share* below.
3. **Send your friends the link.** **Copy Invite Link** puts a ready-to-paste message on your clipboard. (Someone watching on a tablet can scan it: *Show a QR*. That one glows red, because it is the screen and not a controller.) Treat the link like a password. *More Options* has *Copy Player Link Only*, *Code to Type* (a short code friends type at `play.ashmatonia.dev`), *New Link* (use it if the link got out: old links and QR codes stop working at once; every phone drops out and gets back in with the new link, keeping its seat) and *Stop Remote Play*.
4. **Press Let Them In** at the top of the panel.

**Players & Settings** lists who is here, **Play for Them** (control a player's heroes while they step away), **Remove** (take a player out; their heroes go to you), which player owns each hero, and all settings. On the phone, **Party** at the bottom opens the same list for everyone: pass your hero on, or ask for someone else's.

### 4. Your own phone as the host controller

<a href="img/panel-host-qr.webp"><img src="img/panel-host-qr.webp" width="270" align="right" alt="Connect Your Phone: the host's own QR code (blurred), works once for 5 minutes, then press Yes, That's Me"></a>

The host needs a phone or tablet. The **HOST ONLY** QR code comes up by itself until one is connected; after *Later*, the gold **Connect Your Phone** line under the tabs brings it back. The QR code in the orange frame is only for you:

- no name to type; it works once, for 5 minutes;
- the phone says *Confirm on the PC*: press **Yes, That's Me** at the top of the panel;
- your phone gets your seat and heroes, plus a **Drive** tab (a touchpad and driving buttons for the game window).

While you share your screen, this code is covered so watchers cannot scan it. **Show Anyway** uncovers it.

<br clear="right">

### 5. Screen share (Online)

**Share My Screen** starts the mod's own Edge (or Chrome) window. It stays off screen and shares **only the game window and its sound**, with no browser share box. You never need that window: everything is in F8.

- **Restart** and **Stop**.
- **Quality**: Auto (up to 4K), Light (540p), Normal (720p), Sharp (1080p), 1080p 60, 4K and 4K 60.
- **Sound**: says whether the game's own sound is being sent.
- **Watchers**: one line per watcher with what reaches them (resolution, frames per second, delay), plus a warning in plain words when something holds the picture back (often your upload).
- The same controls are on Players & Settings while sharing.

**Only the game.** If anything else is captured (another window, a whole screen, all of the PC's sound), the share stops at once and nothing is sent. If the share window cannot pick the game window by itself (a browser update can cause this), F8 says so in red and nothing is shared. Press **Restart**, or use Discord or a call for now. There is no way to pick a window by hand.

Play in **borderless** or **windowed** mode: exclusive full screen can share a black picture. The video goes peer to peer, straight from your PC to each watcher; the relay only passes the encrypted set-up messages. Each watcher uses part of your upload.

## What guests do

Guests install nothing, need no account and do not need to own the game.

<p>
<a href="img/lan-tip.webp"><img src="img/lan-tip.webp" width="300" alt="The phone page on the same-Wi-Fi link: Your name, Play, and the line Chrome may ask to find devices on your local network: tap Allow"></a>
<a href="img/fight.webp"><img src="img/fight.webp" width="300" alt="The phone controller in a fight: the turn order, both parties, the hero's skills and sheet"></a>
<a href="img/vote-roads.webp"><img src="img/vote-roads.webp" width="300" alt="Which road? One vote each is a tie, so the dice decide: Roll the dice"></a>
</p>

<sub>The fight and road pictures are real screenshots from a play-test of the real game; the joining pictures show the real phone page against a test host.</sub>

- **In the same room:** scan the controller QR on the Shared Screen with the phone's camera, type your name, and wait for the host to let you in.
- **Same Wi-Fi link?** Chrome asks to find devices on your local network: tap **Allow**. If it was refused, the phone says *Chrome blocked the local network*: tap the lock or settings icon next to the address and allow **Local network access**, or ask the host to turn on remote play and scan again.
- **Far away:** open the watch link the host sent, on a computer or TV. Type your name; once the host lets you in, you see and hear the game. To play too, scan the controller QR on that page with your phone, and the host lets you in again.
- **On the phone:** *tap = look* (it lights up on the Shared Screen, nothing is chosen), *hold = choose* (hold until the button fills, just under a second).
- **Watching on a phone that plays:** the **Watch** button in the footer opens the game in a small box. Drag it to any corner. **Bigger** gives Full screen, Pop out (picture-in-picture, where the browser has it), Mute and volume.

<p>
<a href="img/watch-page.webp"><img src="img/watch-page.webp" width="300" alt="The watch page on a phone: the shared picture (a test picture here) and the controller QR (blurred) to join as a player"></a>
<a href="img/lan-blocked.webp"><img src="img/lan-blocked.webp" width="300" alt="The phone saying Can't reach the game: Chrome blocked the local network, with what to do"></a>
</p>

<sub>The watch pictures show the checks' moving test picture, not the game.</sub>

## Updates

When a newer version is out, the top of the F8 panel says **Update available** with **What's new**. Press **Update when I close the game**: the mod downloads Setup from this page's releases, checks it against the SHA-256 checksum GitHub publishes, and runs it silently into your game folder once the game has closed. **Dismiss** hides that version until a newer one comes out; on an update that failed, it hides it for this session only. Your version shows at the top right of the main menu and under **About** in F8. Next start, F8 says **Updated to** the new version once. Switch the check off under **Players & Settings**, **Check for updates**.

## Remove the mod

Close the game. In Windows open **Settings**, **Apps**, **Installed apps**, find **DD2 Couch Co-op+ (Darkest Dungeon II mod)** and choose **Uninstall**. It removes the mod, its settings and its Windows Firewall rule. It removes the mod loader only if Setup put it there and no other mod uses it. Your save files are not touched.

Installed by hand? Delete `BepInEx\plugins\Dd2CouchCoopPlus` from the game's folder. To remove the mod loader too, also delete the `BepInEx` folder, `winhttp.dll`, `doorstop_config.ini` and `.doorstop_version`.

## Troubleshooting

| What happens | What to do |
|---|---|
| F8 does nothing | Check that `winhttp.dll` is beside `Darkest Dungeon II.exe`, and that `BepInEx\plugins\Dd2CouchCoopPlus` is there. |
| The phone cannot open the link | WAN links work from any network. A LAN QR code with remote play off is the same-Wi-Fi link: the phone must be on this PC's Wi-Fi, and Chrome must be allowed to find devices on the local network (see *What guests do*). On this PC, Windows Firewall must allow Darkest Dungeon II (choose Allow if Windows asks). Or turn on remote play: the QR code then uses the remote play link. |
| Windows Firewall asks about the game | Choose Allow, for private networks, if you want to use the same-Wi-Fi link. Setup adds that rule for you if you leave its box ticked, so Windows may never ask. The rule is for private networks only: if Windows calls your Wi-Fi Public, set it to Private, or turn on remote play. |
| The panel says remote play is not working | Press **Fix** on that line, then try again. Some work, school and hotel networks block it. *The relay is not answering*: check this PC's internet connection; it keeps trying by itself, and no link is shown until it gets through. |
| A red line under screen share | *Not the game window*: only the game can be shared; press **Share My Screen** again. *Could not pick the game window by itself*: press **Share My Screen** again; if it keeps happening, use Discord or a call for now. |
| A watcher sees no picture | Switch the game to borderless or windowed. If their network blocks direct video, they see a message saying so: use Discord or a call. |
| A guest lost connection | They reopen the same link and get their seat back. Meanwhile press **Play for Them** under Players & Settings. |
| The game was restarted | That makes a new link and new QR codes. Everyone joins again with the new one, and you let them in again. |
| The game updated and the mod stopped working | Game updates can break mods. Remove the mod until a new version comes out. |

## Safety

- A new device needs the private link and the host's Let Them In. Treat the link like a password: anyone who has it can ask to join under any name they choose (up to 8 can wait at once), but sees and controls nothing until the host lets them in. If the link got out, say **No** to strangers and press **New Link** under *More Options*: old links and QR codes stop working at once. Every phone drops out and gets back in with the new link, keeping its seat.
- Online play is off until the host presses **Turn On Remote Play**. Far-away friends then reach the game through a small relay we run at `play.ashmatonia.dev`, on our own server with Cloudflare in front as a proxy. The game calls out to it, so nothing on the router changes. Playing on the same Wi-Fi does not need it.
- That relay way is called **Auto Relay**, and it is the only way to connect over the internet that is on by default. Two more are under **Players & Settings**, *Remote Play: How It Connects*, **Advanced: Direct Connection (Untested)**: through your router (UPnP or NAT-PMP port mapping) or a port you forwarded yourself (manual TCP port forwarding). Both need a port open on your router, so the host's PC can be reached from the internet, and the phone page then arrives over plain http (not encrypted), so someone on the network path could change it. Game messages stay encrypted. They have never had a real test: if Auto Relay works, leave them off.
- On the same Wi-Fi the phone page comes straight from your PC over plain http. Game messages are still encrypted, but someone else on that Wi-Fi could change the page as it loads, so use a Wi-Fi you trust. Remote play uses https.
- Screen share sends only the game window and its sound. The video goes peer to peer, straight from the host's PC to each watcher; the relay only passes the encrypted set-up messages and never sees the picture. As in any direct video call, each side learns the other's public internet address.
- Once at game start the mod asks GitHub (`api.github.com`) whether a newer version is out. The request carries the mod's version number and nothing about you or your game. Off under **Players & Settings**, **Check for updates**: then it never asks. Downloads only run after their SHA-256 matches the one GitHub publishes, and only once the game has closed.
- Messages between phone and PC are encrypted with a key that is only in the link and never reaches the relay. That code is new and has had no outside review.

### What the relay can and cannot see

- **Cannot see:** game messages or player names. It passes them on without being able to read them.
- **Can see:** the internet address of every device (the host's too), when and how much is sent, and which hero and item pictures are loaded (game art, which is sent unencrypted). It stores no addresses and no messages, and its log never holds an address: only start and stop, hosts coming and going by a four-character room tag, and error counts. The web server in front of it writes no access log. Cloudflare, as the proxy, keeps its normal logs.
- **Guest addresses reach the host.** The panel shows only the first half; the full address goes into the host's log file.
- **You trust whoever runs it.** The relay hands out the phone page. Whoever controls our server, or the Cloudflare account in front of it, could change that page.
- "Drive and use the mouse" for guests is **off** by default. When on, guests can move and click the host's mouse, in the game window only. Use it with people you trust.

## Code signing policy

Setup is not signed yet, so Windows shows "unknown publisher". We plan to apply to SignPath Foundation for free code signing for open-source projects. Nothing below is in force yet: it is the policy that signing will follow if they approve.

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **What gets signed:** only the Setup program and the mod's own files, built by GitHub from the code in this repository ([the build workflow](.github/workflows/build.yml)). The mod loader (BepInEx) inside the package is another project's work and is included as its authors published it.
- **Committers and reviewers:** [Ashmata](https://github.com/Ashmata), the repository's owner. Changes from anyone else come in as pull requests and are reviewed by the owner before they are merged.
- **Approvers:** [Ashmata](https://github.com/Ashmata). Every release is approved by hand before it is signed.
- **Privacy policy:** the mod sends nothing anywhere until you ask it to, with one exception that you can switch off: once when the game starts, it asks GitHub whether a newer version is out (see [Updates](#updates)). Remote play connects to our relay only after you turn it on, and screen share asks a public address service (STUN: Cloudflare or Google) how each device looks from the internet, so the video can go straight between them; [Safety](#safety) and [What the relay can and cannot see](#what-the-relay-can-and-cannot-see) say exactly what that involves. BepInEx is covered by [its own project](https://github.com/BepInEx/BepInEx).
- **Changes to your PC:** Setup says what it will do before it does it (the mod's files in the game folder, an optional copy of your save files, an optional Windows Firewall rule), and [Remove the mod](#remove-the-mod) takes it all out again.

## Support the mod

The mod is free and stays free. Nothing is locked behind a donation, now or later.
If you'd like to say thanks: [ko-fi.com/ashmatonia](https://ko-fi.com/ashmatonia)

## Bugs

Open an [issue](https://github.com/Ashmata/dd2-couch-coop-plus/issues), or write to contactus@ashmatonia.com. Please do not report problems with this mod to Red Hook Studios.
Say which version you have (top right of the main menu, or **About** in F8). `BepInEx/LogOutput.log` helps a lot, but it can contain player names and internet addresses, so read through it before you post it.

## Build it yourself

You need the .NET SDK, the game, and BepInEx 5 in the game folder. No game files are in this repository.

1. Copy `local.props.example` to `local.props` and set your game folder.
2. `dotnet build src/Plugin/Dd2CouchCoopPlus.Plugin.csproj -c Release` (from WSL: `tools/build.sh`)
3. Copy the two `Dd2CouchCoopPlus` DLLs to `BepInEx/plugins/Dd2CouchCoopPlus` (from WSL: `tools/deploy.sh`)

Tests: `dotnet test tests/Core`, and the same for `tests/Bridge`, `tests/Remote`, `tests/Crypto` and `tests/Qr`. They target .NET 7, so they need that runtime installed.

Where things are: `src` is the mod, `relay-go` is the relay that runs at `play.ashmatonia.dev`, and `relay` is the earlier Cloudflare Worker version, kept as a fallback and as the home of the saved phone pages (one per released version, so a guest's page always matches the host's mod). How it works: [docs](docs). Changes per version: [release/notes](release/notes) and the [Releases](https://github.com/Ashmata/dd2-couch-coop-plus/releases) page.

The build workflow needs a private repository with reference files made from the game, so it does not run on a fork. Building on your own PC as above does.

Pull requests are welcome. For anything large, please open an issue first.

## How we use AI

DD2 Couch Co-op+ is AI-assisted, with a human in the loop. The code was written with AI tools (Claude), and the logo and banner art with an AI image tool. We say so plainly, because you should know what you are installing.

What we do not hand over is the judgement:

- **People choose how it is built.** Before we build something, we look at the different ways it could be done and pick one for a reason.
- **A person reads the code and understands what it does.** Nothing here is a black box to us.
- **The rules came from play.** How a vote is settled and who waits for whom: we played it with friends and argued about it.
- **Nothing ships on the AI's word.** More than 2,000 automated checks must pass before a release, and we play it ourselves with two to four players.
- **We write down what is untested.** It is said at the top of this page and under [known limits](https://dd2cc.ashmatonia.com/download.html#limits) on the website, not left for you to find.
- **The code is open.** Read it, build it yourself, and tell us where it is wrong.

We would like to work with a graphic artist to replace the AI art. If you are interested, write to contactus@ashmatonia.com.

## Credits and licence

Made by Ashmatonia Studios, owned and operated by Ashmata. The code is free under the MIT licence; the names and logos of DD2 Couch Co-op+ and Ashmatonia Studios are not part of that licence. How the mod is made: [How we use AI](#how-we-use-ai).
Code: [MIT](LICENSE). Other people's work: [third-party notices](THIRD-PARTY-NOTICES.md).

DD2 Couch Co-op+ is not an official Red Hook Studios product or product modification, and Red Hook Studios Inc. is not responsible in any way for changes or damages that may result from using the mod. Furthermore, “Darkest Dungeon” and the Darkest Dungeon logo are trademarks of Red Hook Studios Inc. All content in the game is Copyright Red Hook Studios Inc. All rights reserved.
