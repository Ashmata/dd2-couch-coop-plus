# Controller page (combat, hero sheets, shared bag, group decisions, sealed channel)

`src/Plugin/Web/page/index.html` is the whole controller: one self-contained file (inline CSS and JS, no frameworks, about 500 KB, of which about 45 KB is the pasted crypto) that is embedded into the plugin as-is. It is assembled from the pieces in `src/Plugin/Web/page-parts/` (see "Page parts" below): edit those, never `index.html`. It implements the controller side of `docs/protocol.md`. The only requests it makes are the WebSocket and same-origin `/icon/...png` pictures offered by the host.

## Page parts

`python3 tools/controller-mock/build_page.py --write` (run by `tools/build.sh` before every build) writes `index.html` from `page-parts/`; without `--write` it only checks that `index.html` is exactly what the parts make (`check_page.py` and `relay/build.py` check the same). Each `<!-- part: NAME -->` line in the shell is replaced by that file's bytes and nothing else changes, so the page, its hash and the relay's script hashes come out the same as if it were one hand-written file.

| Part | What it holds |
|---|---|
| `page.html` | the shell: head, body markup, the crypto's `BEGIN`/`END` blocks and where every other part goes |
| `style/basics.css` | theme tokens, screens, the fight, icons, skills, battlefield, hero cards, tabs, Drive, the Heroes and Bag tabs, the bottom sheet |
| `style/decisions-shops-map.css` | group decisions and dice, shops and the trainer, the Altar of Hope, the map, the log |
| `style/look-and-addons.css` | the shared look (gold lettering, iron frames), framed tiles, choosing heroes, Inn rooms, the fixed fight layout, comfort settings, up next, glossary, hero moments, table extras, selling, screen share |
| `sealed.js`, `typedcode.js` | the crypto, each in its own `<script>` (`sync_sealed.py`, below) |
| `script/start.js` | opens the page's one function: constants, the watch link, building nodes, the hero at a glance, state, the link and the typed code, reading a view |
| `script/connection.js` | connection, ping, wake, refusals; messages from the host |
| `script/fight.js` | orders, Auto-Focus, the moves and info frames, Pass, the wake lock, the name |
| `script/screens.js` | app feel (logo, full screen); message, code, name, lobby, waiting, battlefield and turn screens |
| `script/manage.js` | version 2: heroes and the shared bag, tabs, Back, the bottom sheet, the tab bar |
| `script/dice.js` | the d20: its faces, the throw worked out from the die's key (the same on every device), drawing it on a canvas |
| `script/decisions.js` | group decisions: votes, the dice's rounds and buttons, tap looks / hold chooses, ready circles, place cards |
| `script/camp.js` | before a run: choosing heroes and the Altar of Hope |
| `script/pointers-host-pc.js` | everyone's pointing rings; the host's phone: joins, Drive |
| `script/players.js` | the player screen: who is here, passing on and asking for heroes, Play for Them, Remove |
| `script/loot-cards-inn.js` | spoils after a fight, screen cards, the Inn |
| `script/map.js` | the map |
| `script/comfort-addons.js` | comfort settings, up next, glossary, hero moments, table extras |
| `script/dropping.js` | "Drop from bag": the list, its vote, the card on other screens |
| `script/share-app-selling.js` | screen share, the installable app, selling from the shared bag |
| `script/keyboard-start.js` | the keyboard, then the start of the page; closes the page's one function |

The `script/` parts are not scripts of their own: together they are one function inside one `<script>` (`start.js` opens it, `keyboard-start.js` closes it), so every part sees every other part's names. A part must end with a line break and must not contain `</script` or `</style`.

## Screens

| Screen (`#screen[data-screen]`) | When | What the player sees |
|---|---|---|
| `nocode` | No link key (or legacy code) in the address or in storage | "No access code: open the full link from the host (or scan the code on their screen)." A cut-off `#k=` says "This link is incomplete" |
| `badlink` | The host refused this link three times in a row | "This link is no longer valid. Ask the host for a new one." and "Try again" |
| `full` | The relay says the room has no free place: close code 4503, or (older relays) a refused line while `/here` still answers 204, twice in a row | "The game is full right now. Try again in a moment." and "Try again". The link is kept and the page keeps asking by itself |
| `unverified` | `welcome.echo` or `hi.sid` did not match this connection | "Connection could not be verified." and "Try again" |
| `name` | First visit (no stored device token), or "Change name" in the menu | Name field (max 24, prefilled from storage). Nothing is sent before a name is given |
| `connecting` / `reconnecting` | No live connection | Spinner; after four failed tries a hint that the game may have been restarted |
| `pending` | `welcome` with `pending` | "Waiting for Host to accept <name>…" |
| `rejected` | `welcome` with `rejected` | The host's `message`, and "Try again" (clears the stored device token and asks afresh). No automatic retry |
| `bye` | `bye` | The host's message and "Connect again". No automatic retry |
| `waiting` | Seated, no `view` yet | "Waiting for the game…" |
| `heroes` / `bag` | Seated, Heroes or Bag tab chosen | See "Heroes and Bag tabs" below |
| `decision` | A group decision is open, rolling, or just settled (Play tab) | Vote cards, the dice, or a ready check: see "Group decisions" |
| `place` | `view.place` present, no decision, not in combat (Play tab) | A calm card for where the party is, with the Inn page (`setOutBox`) |
| `lobby` | `inCombat` false or `turn.phase` `idle` | "Look at the Shared Screen", your seat, your hero cards, the other seats (connected / away) |
| `wait` | In combat, you may not act | One calm line ("Ash is choosing for Garrick", "Enemy turn", "Done. Watch the Shared Screen"), your hero cards, turn order, last three notices |
| `turn` | `phase` `choose` and `youMayAct` | "YOUR TURN", hero and class ("Acting for <owner>" on host takeover), skill buttons, pass, battlefield |

Your turn in detail:

- Tap looks, hold chooses (see "Tap looks, hold chooses" below): tap a skill to read it and see its targets, then hold a target until the ring is full and the order goes out. "Change skill" goes back. A skill whose only target is the acting hero shows one "Use on self" button instead.
- The battlefield is two rows of four slots in screen order: heroes rank 4 … 1, enemies rank 1 … 4. On a phone the rows are stacked (heroes above); from 900 px wide they sit side by side like the game. Legal targets are enabled and outlined, the rest are disabled and dimmed. Legality comes only from the skill's `targets`, so a corpse the host lists is targetable; fallen heroes are shown greyed out with "Dead".
- "Pass turn" needs a second tap within 3 seconds.
- After sending: everything is disabled and "Sending…" shows. `ok` gives "Done. Watch the Shared Screen". Anything else shows the host's `message` in a banner with an OK button and the controls come back. No answer in 3 s: the same order id is sent once more; still nothing after 3 more seconds: a "No answer from the host" banner.
- A new `turn.v` resets the selection. `act.v` is always `turn.v`.
- When a turn first appears the header slides in once, the phone buzzes where supported, and a screen-reader region says "Your turn: <hero>".

Keyboard: `R` relationships (not while a skill is picked); `1`-`9` pick a skill; then `1`-`4` pick an enemy rank and `Shift+1`-`4` or `Q W E R` an ally rank (only if legal); `Esc`/`Backspace` change skill; `P` `P` pass; `Enter` on "Use on self". Keys with Ctrl/Alt/Meta are left alone. Hints show from 700 px wide.

Icons (optional `icon` field on skills, heroes, enemies): only addresses matching `/icon/(skill|hero|enemy|item)/<a-z0-9_>.png` are loaded. The icon box always has its final size and shows a placeholder (a diamond for skills, the first letter for heroes and enemies) until a picture has loaded, so nothing jumps. A picture that fails is not tried again until the page is reloaded. Icon elements are re-used between redraws.

Footer: connection dot (words only when there is trouble), the latest log line, and up to five signs with their names: Party (player screen), Watch, Icons, React, Settings. Settings holds the name and "Change name", the Auto-Focus switch, "F8 menu", "Full screen", "Debug" (last events), the ping and the private-link lock.

Icon key (Icons in the footer, fights only; `legendSheet`): the tokens and effects on the field, then what a hero's moves could add. For the second list the page sends `{type:"look", moves:<hero>}`; the PC answers `{type:"moves", hero, turn, effects:[{name, tone, desc, icon?, by:[{skill, on}]}]}`: on that hero's turn only the moves they can use now, else all they have equipped. It is read from the game's own skill data (`GameCombatDetailApi.TryReadMoveEffects`) and changes nothing on the Shared Screen.

Storage keys: `dd2ss.t` (access code; session and local storage), `dd2ss.token` (device token, always replaced by the latest `welcome`), `dd2ss.token.at` (the address that token was given at; the watch page has `dd2ss.wtoken` and `dd2ss.wtoken.at`), `dd2ss.k` (version 3 link key, session and local storage); `dd2ss.name`; `dd2ss.tab` (last tab, session storage only).

Restyling: colours, radii, spacing, icon sizes and the tab bar height are custom properties in the `:root` block at the top of the style sheet.

## Group decisions (design: `docs/group-decisions.md`)

A decision in `view.decision` takes over the Play tab, ahead of the fight and the lobby. On Heroes or Bag a bar "Decision waiting: <title>" sticks to the top (above the your-turn bar when both apply) and the Play tab gets a dot.

**Vote** (`shape` anything but `ready`):

- Header: a small drawn glyph for the `moment` (fork, node, region, confession, shrine, lair, recruit; anything else gets a generic one), the title and subtitle.
- One card per option: the game's icon (`/icon/ui/...` and the other icon kinds are allowed), or the portrait of the hero who suggests it, or the option's number; the label; the description; tags with a glyph for their tone (`+` good, `!` bad, `·` neutral); "<Hero> suggests" with "yours" when it is my hero.
- Tap a card to pick, another to change. My pick shows at once in my seat colour with "✓ You"; the views confirm or correct it. Every card shows a badge (seat number in the seat's colour, and the name) for each player who picked it, live.
- Under the cards: who is still to pick, an away seat with "(phone asleep?)". While a waited seat is away, a second line (`#waitaway`) says what ends the wait: "The vote waits until they are back, or until the host presses Play for Them or Remove in the F8 panel." (on the host's phone: "…or until you press Play for Them or Remove.").
- Keys `1`-`9` pick an option.
- No options: "Waiting for the host…".

**Dice** (`state` `rolling`, or a result with `how: "dice"`): only the options in dispute stay, drawn compactly. Each rolling seat gets one real twenty-sided die (`script/dice.js`): every face carries its number all the time, it is thrown, tumbles, and comes to rest with the rolled value's own face on top, upright; the number is also written under it, above the player's badge. The dice stand in one row in seat order (the same order on every phone and on the Shared Screen), at most four across, in slots of a fixed size: nothing moves when a die lands, when a tie round starts or when the result is named. The highest wins: the winning die gets one crisp ring in the player's colour and a star by the name, the winning card lights up, the others dim. No glow, flash or shadow effect is used anywhere on the dice. A tied round stays on the table: the tied players get "Roll again" (the others see "Waiting for … to roll again"), the next round is thrown only when one of them presses it (play test 2026-12-10), and then only the tied dice are thrown again in their places; a die that is out of the tie stays where it landed, dimmed. A die that is not thrown yet (before the first press, or an away player's) lies on a corner, dimmed, so no number is "on top". One sentence goes to screen readers ("You rolled 14, Quinn rolled 9. Left road wins."), with a short buzz where the phone allows. With reduced motion there is no tumble: the dice lie at rest on their values at once. The roll plays once per decision id however many views arrive, and is allowed to finish even if the host drops the decision early.

**The same throw on every device.** A die's throw is worked out from its key, `decision id | round | seat | value` (for example `d12|0|2|17`), by `diceThrow` and `dicePose` in `script/dice.js`; the plugin has the same sums line for line (`Coop/Decisions/DiceTrack.cs`) and the Shared Screen draws from them. Nothing in the throw uses `Math.random`, the clock or anything else that differs between devices, so every phone and the Shared Screen show the same tumble path and the same resting die. Timing: the host sends `ago` with every thrown die (ms since it was thrown, when the view was made); the phone starts the tumble that far in, so it lands with the Shared Screen as far as the network allows, and a phone that joins or wakes after the tumble (`ago` of 2600 or more) shows the die at rest at once, never a new throw. The die is drawn live on a canvas from one picture sheet, `icon/dice/faces.png` (40 KB WebP: the twenty numbered faces, baked by `art/dice/bake_dice.py`); each face picture is laid onto its triangle of the turning die and darkened by how far it faces away from the candle. Until the sheet has arrived the same die is drawn with plain shapes and numerals in the same pose, so a slow connection never shows a blank face or a made-up number. For the checks the canvas reports what it drew (`data-u`, and `data-pose` once at rest), and `window.dd2dice` gives the pose of any die at any moment.

**Results**: "Agreed", "Most votes" (with "2 of 3 picked it"), "Not everyone agreed", "<Name> chose", "Host decided" or the dice line, shown for about 2.5 s (or until the host stops sending the decision, whichever is first), then the game view returns.

**Ready check** (`shape: "ready"`): the hold circle labelled by `button`; a tap undoes. A row per seat: tick and "ready", a ring and "waiting", or greyed when away (still waited for). `hold: true` gives a round press-and-hold button whose ring fills in 0.8 s; letting go early cancels and says to keep holding; holding Space or Enter works the same. A click with no press behind it (assistive technology) is asked twice instead. `canDecline: true` adds "No, keep going"; a cancelled check says who said no for 2.5 s.

**Place card** (`view.place`): title, lines, my heroes, and a button per `canPropose` entry (`rest`: the Inn page with its circle, `go`: "Continue", `done`: "I'm done here"). In a fight, `canPropose` containing `retreat` adds a quiet "Suggest retreat" under Pass (and on the waiting screen), two taps like Pass.

**Messages**: `vote`, `ready`, `decline` (each with `id`, `v` = `decision.v`, `decision` = its id) and `propose` (`id`, `kind`). One unanswered request at a time; the same id is sent once more after 3 s; a result other than `ok` shows the host's `message` and takes my pick back. Changing my vote while one is unanswered sends only the newest wish afterwards. A decision whose id changes resets everything local.

Seat colours are the host panel's (custom properties `--seat1` … `--seat8`); the seat number is always shown as well.

## Private link (protocol version 3)

**Link.** `#k=<key>` is read with `Dd2Sealed.keyFromFragment`, stored as text under `dd2ss.k` (session and local storage) and removed from the address bar. Later loads use the stored key. A new key replaces the stored one. The device token is kept when the link is for the address the token was given at (the host pressed New Link: the player is back in the same seat without a new Accept) and cleared at any other address, or when no address was noted. A token the host does not know counts as a new device and waits for Accept. Opening a new link in a tab that already shows the controller reloads the page so it is treated like a first visit. `?t=` without `#k=` is the old plain mode and behaves exactly as before; whichever kind of link was opened last is the one kept.

**Connection.** `ws:` or `wss:` (from the page's own protocol) to `/ws?kid=<key id>`, with one new sealed channel per socket. Nothing is sent until the host's first frame opens and is `hi` with `protocol: 3` and a `sid` equal to the channel's peer id. The page then sends `hello` with `peer` (that `sid`), `token` and `name`. `welcome.echo` must equal the page's own connection id, otherwise the page stops with "Connection could not be verified." Every later message is sealed and opened in order. A frame that does not open drops the socket and reconnects with a fresh channel; the reason word goes to the debug log.

**Link refused.** A socket closed with code 1008 before `hi` counts as a refusal. A socket that never opened is ambiguous (a 403 looks the same as "nobody there"), so the page asks for `GET /` once: if that succeeds, the host is there and refused the link; if it fails, the host is unreachable and the page just keeps reconnecting. The same test is used for an old `?t=` link that a host with version 1 switched off turns away. Three refusals in a row show "This link is no longer valid." and remove the key from storage (it stays in memory so "Try again" still works, and is stored again if the host accepts it). The page tries again by itself when the tab becomes visible or the network returns.

**Joining.** A new device gives its name and waits for the host's Accept ("Waiting for the host to accept."). The page has no PIN screen and never sends `pin`.

**Menu.** "Private link" with a lock when sealed, plus "Secure page" over `https`. Nothing in legacy mode. The debug log records the mode, whether the page is a secure context, why it reconnected, and for each view its size and time: `open` (unsealing), `parse`, `draw` (building the screen) and "on screen after" (including the browser's layout and paint).

**Wake lock.** On a secure page (https, or localhost) with `navigator.wakeLock`, the screen is kept awake while the page is visible and in the game. The phone drops the lock when the page is hidden; it is asked for again when the page is visible again. Never attempted on plain http, and nothing happens where the browser has no wake lock.

**Content-Security-Policy.** The page works under the header the real server sends (`default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'`); no change to the policy is needed.

**Crypto copy.** `src/Plugin/Web/page-parts/sealed.js` is pasted into the page between `sealed.js BEGIN` / `END` comments, in its own script block (by `build_page.py`, like every part). Never edit the copy. `python3 tools/controller-mock/sync_sealed.py` checks it is byte-identical; `--write` re-pastes it. `page-parts/typedcode.js` (joining with a typed code, docs/typed-code.md) is pasted the same way right after it, and the same script checks and re-pastes both.

## Heroes and Bag tabs (protocol version 2 additions)

Once seated, a tab bar shows **Play** (everything above; it was called Battle before group decisions), **Heroes** and **Bag**: at the bottom on a phone, on top from 700 px wide. Keys `B`, `H`, `G` switch tabs. The last tab survives a reload. If it becomes your turn while you are on Heroes or Bag, nothing is switched: a bar "Your turn: <hero> · tap to go to Play" sticks to the top, the Play tab gets a dot, and the buzz and spoken announcement happen as usual.

**Heroes**: a row of the four heroes (yours first, marked "yours"), then the chosen hero's sheet.

- Header: portrait, name, class · path, "Your hero" or "<owner>'s hero", hp, stress.
- Skills: one tile per skill with icon and name. Equipped tiles are filled and carry a check mark; "4 / 5 equipped" is shown. Tapping a tile on your hero equips or removes it. If all slots are taken, tapping an unequipped skill asks "Pick a skill to replace with <name>": the equipped tiles are outlined, and picking one sends `unequipSkill`, waits for `ok`, then sends `equipSkill`. Locked skills say "locked" and cannot be tapped; mastered ones carry a star.
- Every skill has a round "i" button (also: long press on touch, `I` key when a tile has focus) that opens its description in a bottom sheet. The Play tab's skill buttons get the same button when the acting hero's sheet has a description for that skill.
- Equipment: trinket slots and the combat item slot. A filled slot opens a sheet with the description and "Return to bag" (`unequipItem`). An empty slot opens a picker of bag items of that kind this hero may use (`equipItem` with `slot`).
- Quirks (tap for the description) and stats, read-only.
- Another player's hero looks the same but has no action controls; descriptions can still be opened. A host with takeover on for that seat may edit.
- While `manage.open` is false, one line at the top says why and every action is disabled.
- Server additions the page understands: `manage.itemsOpen` false with `itemsWhy` (skills can be changed, trinkets and combat items cannot: the reason is shown and only item actions are disabled), and `locked: true` on an equipped item (the game will not let it be taken off: "Return to bag" and "Replace" are disabled and say so). Both are optional; without them everything follows `manage.open`.

**Bag**: currencies, "5 / 12 slots", then the items (icon, name, kind, quantity). Tapping an item opens a sheet with its description. Trinkets and combat items list "Equip on…" with your heroes that may use it: a hero with a free slot is one tap; a hero without one asks which item to replace (the old one goes back to the bag). An item none of your heroes can use says so. Inn, stagecoach and other items are view-only.

**Sending changes** (`manage`): one request at a time from this controller. While it is unanswered all action controls are disabled and the one that was pressed shows "…". No result in 3 s: the same id is sent once more; then a message. Any result other than `ok` shows the host's `message`. The screen never assumes success: it changes only when the next `view` says so. Bag `key`s are re-read from the latest view just before sending, because they are only valid for one view. `slot` is always sent with `equipItem` (0-based; 0 for the combat item).

A server that sends no `manage`, `bag` or `sheet` fields gets "Not available yet." on those tabs; Play is unaffected.

The last three notices are shown at the bottom of both tabs, so the other players' activity is visible there too.

## Mock host

`tools/controller-mock/mock_server.py` (Python 3 standard library) serves the page straight from the source file and plays a scripted fight: two heroes for the page (seat 2), two for a pretend host (seat 1), three enemies. It also has hero sheets for all four heroes, a shared bag (trinkets, a combat item, an inn item, a stagecoach item, currencies) and applies `manage` requests. Management is open in the lobby (`--start lobby`) and closed during the fight unless `--manage open` is given.

```
python3 tools/controller-mock/mock_server.py                  # prints http://127.0.0.1:26970/#k=<key>  (version 3, sealed)
python3 tools/controller-mock/mock_server.py --wire legacy    # old plain mode, prints .../?t=<code>
python3 tools/controller-mock/mock_server.py --approve-now --speed 2
python3 tools/controller-mock/mock_server.py --bind 0.0.0.0   # for a phone on the same network
python3 tools/controller-mock/mock_server.py --start lobby --place inn --partner disagree --decide fork   # a fork vote after 3 s; the pretend host picks another road, so the dice come out
```

The mock speaks version 3 for real: `tools/controller-mock/sealed.py` is a pure-Python secretbox and frame format, checked against `tools/crypto-vectors/vectors.json` every time the mock starts (300 checks; `python3 tools/controller-mock/sealed.py` runs them alone). It sends the page with the real server's Content-Security-Policy header, refuses an unknown `kid` with 403, speaks first with `hi`, checks `peer`, echoes the connection id, and closes a connection with no hello after `--hello-deadline` seconds (default 5).

On Windows with WSL, a phone cannot normally reach a server inside WSL; run the same file with the Windows `python.exe` and `--bind 0.0.0.0` for that. `--help` lists the fault flags (`--mode stale|failed|silent|silent-once|…`, `--delay-ms`, `--drop-after`, `--bye-after`, `--reject`, `--takeover`, `--hold`). The same switches work while it runs, for example `curl "http://127.0.0.1:26970/ctl?mode=failed"`, `...?drop=1`, `...?bye=Closed`, `...?goto=hero:271`, `...?corpse=279`, `...?lateicons=1`, `...?mmode=failed` (answers every `manage` with "the bag is full"), `...?mdelay=800`, `...?manage=open|closed|auto`, `...?partner=1` (the pretend host equips an item), `...?legacy=1` (no version 2 fields), `...?resetparty=1`, group decisions: `...?decide=fork|fork2|node|region|confession|shrine|rest|embark|retreat|done|off`, `...?hostpick=<option>`, `...?hostready=1`, `...?hostdecline=1`, `...?hostdecide=<option>`, `...?hostaway=1`, `...?seat3=1`, `...?dice=7:7,14:9` (scripted rounds, host first), `...?place=inn|hospital|hoarder|road|off`, `...?dmode=stale|failed|silent-once`, `...?dpartner=agree|disagree|decline`, `...?badecho=1`, `...?badsid=1`, `...?badframe=1` (a frame that does not open), `...?refuse=403|1008|deaf|off`, `...?newkey=1` (new link, as after a game restart; the reply carries the new key), `...?bulk=1` (60 KB views); `/ctl/log` returns everything the page sent. The full key list is in the `ctl` docstring.

Dice switches of the mock: `...?dice=7:7,14:9` (the values, round by round, in seat order), `...?seat3=1` and `...?seat4=1` (a third and a fourth player, for three and four dice; `seat3pick=`/`seat4pick=` make them vote), `...?diceago=<ms>` (every thrown die claims to be that much older: a phone that wakes late), `...?diceart=0` (the face pictures do not arrive). `python.exe tools/controller-mock/dice_shots.py --out <folder>` takes the preview pictures of the dice on the phone. `decision.held` (seats whose die only the host can throw) and `decision.part` (the last round in `dice` still has dice lying) drive the dice while they wait: my own Roll button when my die lies there, "Roll for <name>" on the host's phone, and for everyone "Waiting for <name> (phone asleep?) to roll." with the host-acts sentence (`#diceheld`). `...?hostplayed=1` makes the pretend host play for seat 3, so that seat stops holding votes. Switches added with the 2026-12-11 polish: `...?hostquiet=1` (the pretend host's phone goes quiet: its seat is "away" but still waited for), `...?calloff=<why>` (the open decision is called off with that reason), `...?gamerefused=<why>` (the decision is agreed but the game refuses it), `...?dupstack=<item id>` (a second stack of that item in the bag), `...?metaken=1` (the host plays my hero for me), `...?youhost=1` (the page is told it is the host), `...?tiedonly=1` (who is named as tied after a dice tie), `...?rejectmsg=<text>` (the sentence that comes with `rejected`), `...?refuse=full` (an older relay's HTTP 503 for a full room) and `...?refuse=4503` (the relays' close code for a full or busy room, also for a typed code). `/g/<room>/here?kid=` answers 204 or 410 like the relay.

## Automated checks

```
python3 tools/controller-mock/check_page.py --shots <folder for screenshots>
```

Starts two mocks on free ports (version 3 and legacy), drives a real headless browser through its debugging port, prints PASS/FAIL per check and exits 0 only if all pass (about five minutes). `page_checks_words.py` reads the page parts themselves: no player text may say a bare "the screen" (it is the Shared Screen), hold an em dash, or say "stagecoach" (the game says "coach"). The main run loads the page from the made-up name `dd2ss.test` (mapped to 127.0.0.1 inside the browser) so that, as on a home network, the page is not a secure context; a short run on `127.0.0.1` covers the wake lock, and a short legacy run covers `?t=`. It also fails if the pasted `sealed.js` has drifted, if `index.html` is not exactly what `page-parts/` make, if any Content-Security-Policy violation is reported, or if the key or device token shows up in the page's debug log, and it prints the measured view timings. It works from WSL with Linux Chrome/Chromium, and from the same folder with the Windows `python.exe` (uses Edge or Chrome, mock runs on the Windows side). Without `--shots`, screenshots go to the system temp folder under `dd2cc`. `check_page.py` starts the browser and mocks, holds the shared helpers and runs the summary; the checks themselves sit by feature in `page_checks_play.py`, `page_checks_screens.py`, `page_checks_manage.py`, `page_checks_decisions.py`, `page_checks_comfort.py`, `page_checks_extras.py`, `page_checks_typed_code.py` and `page_checks_sealed.py` (run in that order, each as `run(t)`), then `share_checks.py`, then the secure-context and legacy runs.

## Real page against the real server (no game)

```
python3 tools/integration-smoke/run_smoke.py            # every run
python3 tools/integration-smoke/run_smoke.py --only plain
```

`WebHostHarness --serve-v3` (in `tools/webhost-harness/ServeV3.cs`) runs the real `MiniServer`, the real `CoopHub` and the real rules `Session`, wired as `CoopBridge` wires them, and serves the real embedded page. Only the game is scripted: four heroes with sheets, a bag, and a three-enemy fight in which heroes owned by the host seat play themselves. It prints one `JOIN <link>` line, accepts joins by itself with `--auto-accept` (the first guest gets two heroes), and takes `fight`, `endfight`, `drop` and `quit` on standard input; `--fight-after S` starts the fight by itself.

`run_smoke.py` builds the harness (so it embeds the current page), starts it, and drives a headless browser through: joining, the lobby, hero sheets, skill equip and swap, trinket and combat item moves through the real core, the fight starting while on another tab, an order with a real `ok` and the damage in the next view, pass, reload and a server-side drop, a second device, and an old `?t=` link. The harness is a Windows program, so when started from WSL the script continues under the Windows `python.exe` and uses Edge. Screenshots go to `dd2cc/smoke-*.png` in the temp folder.

To try a real phone against the real server without the game: run the harness by hand with `--serve-v3 --auto-accept --legacy-off` and open one of the `LAN` links it prints (Windows may ask to allow the port through its firewall).

## Tap looks, hold chooses (2026-12-06)

A tap shows the thing on the Shared Screen with the game's own hover effect; holding until the button fills (0.8 s) chooses it. Covers skills, targets, roads, encounter heroes, regions and expeditions. Keyboard and assistive technology: first press looks, second press on the same thing chooses. The page sends `look` (`skill`, `skill` + `target`, or `decision` + `option`); it never changes a vote or uses a skill. Code: `tapHold` (page), `CoopHub.AnswerLooks`, `DecisionDirector.OnLook`, `GameJourneyApi.Highlight`, `GameCombatApi.TryHighlightSkill` / `TryHoverActor`. Not covered: the Heroes and Bag tabs (nothing on the Shared Screen to highlight unless that sheet is open), lair yes/no, and Pass (tap twice).

## Layout and following the game (2026-12-06)

The fight (2026-12-08) always has the same shape, whoever's turn it is. Top to bottom: tabs; initiative (a glowing frame = whose turn; a tap highlights that character on the battlefield and the Shared Screen and shows their numbers); whose turn, Pass, Suggest retreat; battlefield; seven places for moves; the info frame. Only the info frame scrolls (screens under 560 px tall scroll as a page). It shows the move being read, or a character: the same twelve values in the same places, then Effects, then Moves. The numbers come from a `look` with `actor` and `quiet`, which changes nothing on the Shared Screen. Code: `fightScreen`. Footer: one line with the connection dot, the latest log entry (tap rolls the log up) and the Settings gear.

The phone follows the game (`autoTab`). A fight, my turn or a decision opens Play at once from any tab. The road opens Map; the host opening the character sheet opens Heroes; loot, a shop, inventory, Inn storage or the stagecoach opens Bag; the host's map opens Map (`hostScreen` in the view). When the bag is too full to drive the game opens it by itself: the view then has `bagOver` (how many stacks too many), and Bag and Drive say so. A bag the host opened while it was fine is left alone. Once it is 0 the hub leaves `hostScreen` out, so the driver gets Drive back, and closes the game's bag window 1.5 s later (`DecisionDirector.CloseBag`), because the game leaves it open, without a close button. These softer changes wait until Heroes or Bag has been untouched for 5 s.

## Auto-Focus (2026-12-08)

In a fight a watching controller follows the character whose turn it is: picture, attacks (grey = not usable now), the skill their player points at or has selected, who it can reach, and the target. On by default; the switch is in Settings and is kept per device (`dd2ss.focus`). `turn.skills` goes to everyone while a hero is choosing; only `youMayAct` allows an order. `at.picked` is the skill selected in the game (`CoopHub.FollowPick`). A watcher's `look` with `hero` answers with the same numbers and changes nothing on the Shared Screen. Each new turn also brings Play back after 5 s without a touch on another tab.

## The shared look (2026-12-07)

Drive and the Altar set the tone for every screen: gold lettering, iron frames, metal buttons, drawn icons on the tabs. One block of CSS ("the shared look") sits after the older rules and overrides them. The bag is a grid with its empty slots shown; Heroes is a character sheet; choosing heroes shows skills as pictures with one description below (tap reads, hold equips); fight names take two lines; each Inn room has a drawn sign.

## Arriving at the Inn (2026-12-08)

Arriving at the Inn or a hospital opens Play, even from Drive. Once per visit, so Drive can still be used there. The host's open screens are not followed at the Inn: the game keeps its bag open there. The game's main menu opens Drive for whoever may drive.

## Screen share: Watch box and watch link (2026-12-10)

Design and messages: `docs/screen-share.md`. Section "screen share: watch the host's game" in the page.

- Players: a **Watch** button in the footer while the host shares; a small floating box (Bigger, ⇄, Stop) or big
  over the page (Smaller, Full screen, Mute, volume, Stop). It floats, so the fight screen never moves.
- Watch link (`#k=…&w=1`): the page shows only the picture plus "Play too?" with the player code and link. Own
  device token `dd2ss.wtoken`; watch mode is kept for the tab in `sessionStorage` (`dd2ss.w`).
- Checks: `tools/controller-mock/share_checks.py` (run by `check_page.py`, mock side `mock_share.py`) and
  `tools/integration-smoke/run_share.py` (real server, three browsers).

## Installable app (2026-12-10: "installable web app now, app stores later")

Only on the relay's secure address (`https://play.ashmatonia.dev`). Home Wi-Fi is plain http, where a browser installs nothing; on the mod's own page none of this runs. The relay's side (name card, icons, service worker, offline page, start screen) is in `relay/src/app.js` and `relay/README.md`, "Installable app".

- On `/g/<room>/` over https the page adds the app's name card (`/app.webmanifest`), uses the app's home-screen icon and starts the service worker (`/sw.js`). The service worker keeps only its offline page, so this page always comes fresh, in the version of the host's mod.
- **Install app** in Settings: Android and desktop Chrome or Edge, when the browser offers it (`beforeinstallprompt`). On an iPhone the button shows the hint "tap Share, then Add to Home Screen"; that hint also appears once by itself, as a dismissible toast, after joining.
- **Join another game** in Settings, only inside the installed app: back to the start screen.
- After the host answers, the page remembers this game on this device (`dd2ss.room`: room address, link key, key id, time) for the start screen's **Rejoin last game**. Not on the watch link.
- **Watch link:** the screen-share watch page is this same page in watch mode, so on the relay it gets the same name card, home-screen icon and service worker, under the same per-version page and script hashes; nothing extra was needed. `relay/test_relay.py` checks it ("watch link"). Installing from it opens the start screen, which offers Rejoin only for player links.
- **Back in front:** the page checks the line at once when it becomes visible, is restored, the network returns, or the phone resumes a frozen app (`resume`). The wake lock is asked for again then.
- **Turn sideways:** once per page load, a toast on an upright phone when the host's screen is made bigger or the coach-driving controls open. A toast never moves the fight screen.
- **Vibration:** every buzz goes through the Vibration switch (one call to `navigator.vibrate` in the page, checked).

