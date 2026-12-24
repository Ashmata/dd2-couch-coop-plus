DD2 COUCH CO-OP+  -  version @VERSION@
=====================================================================
Local or Online. An Ashmatonian Mod.

Play Darkest Dungeon II together. One person runs the game. Everyone else
joins from a phone, tablet or browser, controls their own heroes and votes
on where to go. Guests don't install anything and don't need to own the game.

Guests need to SEE the game:
  - same room: look at the Shared Screen (the screen the game is on)
  - far away:  the mod's built-in screen share (the game window and its
               sound only, nothing else on your PC), or Discord or
               similar if you prefer

Download: the newest version is on the GitHub Releases page (the Setup
file, or the zip to install by hand).


WHAT YOU NEED
-------------
  Host: Windows. Guests: any phone or computer with a browser.
  Hosting from Linux or Steam Deck is not supported yet.

  - A Windows PC with Darkest Dungeon II
    (made and tested on the Steam version; Epic is untested)
  - A phone, tablet or computer with a browser for each guest
  - An internet connection, if you play Online


INSTALL (host only, about 1 minute)
-----------------------------------
1. Close the game.

2. Run "DD2-Couch-Co-op-Plus-@VERSION@-Setup.exe".
   The first page says "Choose your Darkest Dungeon II game folder" and,
   in green, where it found the game (Steam, any Steam library on any
   drive, or Epic Games). If it says in red "NOT found automatically",
   click Browse and choose the folder with "Darkest Dungeon II.exe"
   (Steam: right-click Darkest Dungeon II > Manage > Browse local files).
   Setup will not go on until that file is in the chosen folder.
   It then offers to copy your save files first, and to add a Windows
   Firewall rule so phones on your home network can reach the game
   (private networks only; Windows asks for permission once). Then it
   puts the mod in. The copy of your saves lands beside the original, as
   "SaveFiles before co-op mod <date>" in
     %USERPROFILE%\AppData\LocalLow\RedHook\Darkest Dungeon II
   Windows may say it does not know this program, because it is new and
   not signed yet. Choose "More info", then "Run anyway".
   Other mods are left alone. If the game has no mod loader (BepInEx),
   Setup adds it.

3. Remove or disable any other co-op mod. Two at once will clash.

4. Start the game. A panel opens on the left of the main menu.
   (F8 opens and closes it.)

By hand instead: use the zip.
   Copy everything INSIDE "COPY CONTENTS INTO GAME FOLDER" into the game's
   folder, so that "winhttp.dll" sits right beside "Darkest Dungeon II.exe".
   Already have BepInEx 5? Copy only BepInEx\plugins\Dd2CouchCoopPlus.
   Steam Deck / Linux (hosting there is not supported yet; if you try
   anyway): also set the game's launch options in Steam to
     WINEDLLOVERRIDES="winhttp=n,b" %command%
   Back up your saves first. Press Windows+R, paste this, press Enter, and
   copy the SaveFiles folder somewhere safe:
     %USERPROFILE%\AppData\LocalLow\RedHook\Darkest Dungeon II


INVITE A FRIEND
---------------
Start the game. The panel opens on the main menu (F8 opens and closes it).

FIRST, YOUR OWN PHONE. The host needs a phone or tablet too. The panel shows
a QR code under HOST ONLY: scan it, then press "Yes, That's Me" on the PC.
It is only for you, works once and for 5 minutes. Pressed Later? The gold
line "Connect Your Phone" under the tabs brings it back. While you share
your screen the code is covered (press Show Anyway). If you stream your
screen another way, such as Discord, check that the request names your own
phone before you press Yes.

Then the panel asks: How Would You Like to Connect?

LAN (COUCH CO-OP): everyone watches the Shared Screen (this PC's game)
1. Friends scan the QR code with their phone's camera.
   With remote play on, this code uses the remote play link, which works on
   any network and needs no extra permission on the phone. With remote play
   off it is the same-Wi-Fi link: phones will ask to find devices on your
   local network. Tap Allow.
2. Their request appears in a gold box at the top of the panel: press
   Let Them In.

WAN (ONLINE CO-OP): players in another place
1. Turn on remote play (internet play). It goes through our relay; nothing
   on your router changes.
2. Share your screen. The mod's own Edge (or Chrome) window starts off
   screen and shares only the game window and its sound, with no browser
   share box. You never need that window: Restart, Stop, the quality, the
   sound and what reaches each watcher are all in F8.
   (Or press Skip if you use Discord or a call instead.)
3. Press Copy Invite Link and send it to your friends.
   They open it on a computer or TV to see your game, then scan the QR code
   on that page with their phone or tablet to play.
4. Press Let Them In on their request at the top of the panel.

QR codes are for controllers; the screen share is a link. Someone watching on
a tablet can ask you for a screen QR code: it glows red and says "Screen
only, not a controller".

Players & Settings tab: who is here, Play for Them / Give Back, Remove,
heroes and owners, and all settings. "Sharing the game" and "Remote play is
on" lines at the top of the panel each have a Stop button.

Your own phone can also join like a player: press "This is my own phone" on
its request. Your phone gets a Drive tab with a touchpad and
driving buttons. Guests get it too if you switch on "Drive and use the
mouse" in Settings. It only ever reaches the game window.

Choosing heroes: each player picks their own heroes. When everyone has
pressed Ready, the party sets out. Already on the road? Click the name
beside a hero under Players & Settings.

Press F8 again to hide the panel, and play.

Screen share: only the game window can ever be shared. If anything else is
captured (another window, a whole screen, all of the PC's sound), it stops at
once and nothing is sent. If the share window cannot pick the game window by
itself (a browser update can cause this), F8 says so in red and nothing is
shared: press Share My Screen again, or use Discord or a call for now.
There is no way to pick a window by hand.
The video goes straight from your PC to each watcher (peer to peer). The
relay only passes the encrypted set-up messages; it never sees the picture.
As in any direct video call, each side learns the other's public internet
address.
Tips: play in borderless or windowed mode (exclusive full screen can share
a black picture). Quality is Auto by default: it climbs up to 4K while your
upload and PC keep up. Each watcher uses part of your upload. F8 shows what
reaches each watcher (resolution, frame rate, delay).
Watching on a phone: drag the small Watch box to any corner (it stays
there), or press Bigger, then Full screen or Pop out (picture-in-picture,
where the phone's browser has it).


HOW TO PLAY ON THE PHONE
------------------------
  TAP  = look.   It lights up on the Shared Screen. Nothing is chosen.
  HOLD = choose. Hold until the button fills (just under a second).

  Fights      Tap a skill, tap targets to compare, hold a target to use it.
              Skills that only affect yourself: hold the skill.
              Tap a face in the turn order to see that character's stats.
  Forks, encounters, next region
              Everyone votes and the most votes win. Dice settle a tie:
              highest wins.
              After a tie, only the tied players press Roll again.
              The die of a player who is away is thrown by the host only
              ("Roll for <name>" on the Shared Screen or the host's phone).
              A vote waits for every player. If someone is away, it waits
              until they are back, or until the host presses Play for
              Them or Remove in the F8 panel.
  The Inn     Buy, use items and pick where you want to go next. When you
              are done, hold "Set out". When everyone has, the party
              leaves for the place most of you want. Dice settle a tie.
  Ready       Wherever the whole party has to agree, hold the circle.
              The party waits for everyone, also for someone who is
              away, until the host presses Play for Them or Remove.
  Quit, menu  Pause, options and quitting are the host's alone, never a
              vote. Abandoning the run is still a vote.
  After a fight
              Anyone can take the loot. Any one player can leave the rest
              behind (two taps), so take what you want first.
  Shops       One purse, one shopping cart. Anyone adds to it, then vote to
              check out. Shops on the road close when everyone is done.
  Heroes      The Party button at the bottom shows who is here and who plays
              which hero. Pass a hero on, or ask for one. If a hero died,
              choose the new one there or at the Inn.
  Trainer     Mastery points are split between players. Use yours on any hero.
  Altar       Hold to buy upgrades with candles. The host can turn this off
              for guests under Settings on the panel.
  Colours     Each player has a colour. A ring shows what they point at.
  Heroes/Bag  Change your own heroes' skills, trinkets and items.
              To drop items: tap one in the Bag and add it to "Drop from
              bag". It goes once more than half of the players agree.
              Heroes also shows their relationships, like the game's R page.

The phone switches screens by itself to follow the game.
On a keyboard: first press looks, second press chooses.


IF SOMETHING GOES WRONG
-----------------------
F8 does nothing
    Check that winhttp.dll is beside "Darkest Dungeon II.exe".

The link does not open
    WAN (Online Co-op) links work from any network. The LAN QR code
    may be the same-Wi-Fi link: then the phone must be on the same Wi-Fi
    (home network) as this PC, and its browser needs its "local network"
    permission (tap Allow when asked). The phone page says "Chrome blocked
    the local network" if it was refused: tap the lock or settings icon by
    the address and allow Local network access, or turn on remote play and
    scan again.
    On this PC, Windows Firewall must allow Darkest Dungeon II (choose
    Allow if Windows asks).

The panel says remote play is not working
    Press Fix on that line, then try again. Some work, school and hotel
    networks block it.

A watcher sees no picture
    Switch the game to borderless or windowed. If their network blocks
    direct video, they see a message saying so: use Discord or a call.
    F8 says in red when the share window could not pick the game window.

Windows Firewall asks about the game
    Allow it for private networks if you want to use the same-Wi-Fi link.
    Setup adds that rule for you if you leave its box ticked ("DD2 Couch
    Co-op+ (Darkest Dungeon II mod)", private networks only). Removing the
    mod removes the rule. If Windows calls your Wi-Fi Public, the rule does
    not apply: set the Wi-Fi to Private in Windows, or turn on remote play.

A guest lost connection
    They reopen the same link and get their seat back. Meanwhile press
    "Play for Them" under Players & Settings to control their heroes.

The game was restarted
    That makes a new link and new QR codes. Everyone joins again with the
    new one, and you let them in again.

The game updated and the mod stopped working
    Game updates can break mods. Remove the mod (see below) until a new
    version comes out.

Reporting a bug
    Say what happened and include BepInEx\LogOutput.log from the game's
    folder. It can contain player names and internet addresses, so read
    through it before you post it.
    On GitHub: https://github.com/Ashmata/dd2-couch-coop-plus/issues
    By email:  contactus@ashmatonia.com


SAFETY AND PRIVACY
------------------
  - Online play is off until you turn on remote play. It then
    starts with the game, and only works while the game is running. Press
    Stop Remote Play and it stays off until you turn it on again.
  - A new device needs the private link and your Let Them In. Treat the
    link like a password: share it only with people you are playing with.
    Anyone who has it can ask to join under any name they choose (up to 8
    can wait at once), but sees and controls nothing until you let them
    in. If the link got out, say No to strangers and press New Link under
    More Options: old links and QR codes stop working at once. Every phone
    drops out and gets back in with the new link, keeping its seat.
  - The mod has no accounts. Friends reach your game through a small relay
    we run at play.ashmatonia.dev, on our own server with Cloudflare in
    front as a proxy. Your game calls out to it, so nothing on your router
    changes.
  - That relay way is called Auto Relay, and it is the only way to connect
    over the internet that is on by default. Two more are on the F8 panel
    under Players & Settings, "Remote Play: How It Connects", "Advanced:
    Direct Connection (Untested)": through your router (UPnP or NAT-PMP
    port mapping) or a port you forwarded yourself (manual TCP port
    forwarding). Both need a port open on your router, so your PC can be
    reached from the internet, and the phone page then arrives over plain
    http (not encrypted), so someone on the network path could change it.
    Game messages stay encrypted. They have never had a real test: if Auto
    Relay works, leave them off.
  - On the same Wi-Fi the phone page comes straight from your PC over plain
    http. Game messages are still encrypted, but someone else on that Wi-Fi
    could change the page as it loads, so use a Wi-Fi you trust. Remote
    play uses https.
  - What the relay cannot see: game messages (they're encrypted with a key
    that only exists in your link and never reaches the relay) and names.
    It passes them on without being able to read them.
    What it can see: the internet address of each device (yours too),
    when and how much is sent, and which hero and item pictures are loaded.
    It stores no addresses and no messages, and its log never holds an
    address: only start and stop, hosts coming and going by a
    four-character room tag, and error counts. The web server in front of
    it writes no access log. Cloudflare, as the proxy, keeps its normal
    logs.
  - Each guest's internet address is passed on to your PC. The panel shows
    only the first half; the full address goes into the log file.
  - The relay hands out the phone page. Whoever controls our server, or
    the Cloudflare account in front of it, could change that page, so you
    are trusting us there.
  - Screen share asks a public address service (STUN: Cloudflare or Google)
    how each PC or phone looks from the internet, so the video can go
    straight between them. Those services see that address, not the video.
    The advanced direct ways also ask api.ipify.org or checkip.amazonaws.com
    for this PC's own address.
  - The encryption code is new and nobody outside the project has reviewed it.
  - Updates: once when the game starts, the mod asks GitHub
    (api.github.com) whether a newer version is out. The request carries
    the mod's version number and nothing about you or your game. Switch it
    off on the F8 panel (Players & Settings, "Check for updates") and it
    never asks. It downloads only when you
    press "Update when I close the game", checks the file against the
    SHA-256 checksum GitHub publishes, and runs Setup only once the game
    has closed. A file that does not match is thrown away, never run.


REMOVE THE MOD
--------------
Close the game. In Windows, open Settings > Apps > Installed apps, find
"DD2 Couch Co-op+" and choose Uninstall. It removes the mod, its
settings and its Windows Firewall rule (Windows asks for permission
once). It removes the mod loader only if Setup put it there and no other
mod uses it. Your save files are not touched.

Installed by hand? Delete BepInEx\plugins\Dd2CouchCoopPlus from the game's
folder. To remove the mod loader too, also delete the BepInEx folder,
winhttp.dll, doorstop_config.ini and .doorstop_version.


KNOWN LIMITS
------------
  - Early release. Keep that save backup, and report what you find.
  - Up to 4 players: the host and 3 guests. Few groups besides ours
    have tried it so far.
  - Built-in screen share at 4K needs your graphics card's video encoder;
    it has not been tried on many PCs yet.
  - Only the campaign (Confessions mode) has been tested. Kingdoms mode is
    not supported yet.
  - No DLC has been tested: the mod was made and tested with the base game
    only.
  - English only: the F8 panel and the phone page are in English. Names and
    descriptions that come from the game should follow the game's language,
    but only English has been tested.


SAY THANKS
----------
The mod is free and stays free. If you'd like to say thanks: https://ko-fi.com/ashmatonia

CREDITS
-------
Made by Ashmatonia Studios, owned and operated by Ashmata.
AI-assisted, with a human in the loop: the code was written with AI tools
(Claude) and the logo and banner art with an AI image tool. People choose
how it is built, read the code and understand what it does, play-test it
and decide what ships. More: https://dd2cc.ashmatonia.com
We would like to work with a graphic artist to replace the AI art. If you
are interested, write to contactus@ashmatonia.com.
Free (MIT licence).
Includes BepInEx. See the "licences" folder.

DD2 Couch Co-op+ is not an official Red Hook Studios product or product
modification, and Red Hook Studios Inc. is not responsible in any way for
changes or damages that may result from using the mod. Furthermore, "Darkest
Dungeon" and the Darkest Dungeon logo are trademarks of Red Hook Studios Inc.
All content in the game is Copyright Red Hook Studios Inc. All rights
reserved.

Please do not report problems with this mod to Red Hook Studios.
