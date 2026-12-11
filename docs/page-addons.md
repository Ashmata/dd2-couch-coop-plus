# Controller page add-ons (Ashmata's "Ideas for later", 2026-12-09)

Four additions to the phone page (`src/Plugin/Web/page/index.html`, assembled from `page-parts/`: `style/look-and-addons.css` and `script/comfort-addons.js`). Each has its own clearly named section in the page's style sheet and script, and its own block of checks in `tools/controller-mock/check_page.py` ("Ideas for later"). Built and tested outside the game only.

## Comfort settings (dd2-55)

In the Settings menu (gear in the footer), under "Comfort". Kept on this phone only, in `localStorage` under `dd2ss.comfort` (JSON: `left`, `size` 0-2, `contrast`, `motion` `auto`|`less`, `haptics`, plus the switches added below). Nothing is sent to the host.

| Setting | What it does |
|---|---|
| Text size: Normal / Large / Larger | 100 / 115 / 130 % for the whole page. The battlefield's cells are as wide as the phone allows, so the names and numbers inside them keep their size. |
| Left-handed | Settings gear, Pass, sheet Close and the picked-skill Cancel move to the left. The battlefield keeps the game's order. |
| High contrast | Black background, white text, bright borders, dashed outlines on disabled buttons, a yellow focus ring. |
| Less motion | Same as the phone's own "reduce motion": no sliding, glowing, dice tumble or flashes. On by itself when the phone asks for less motion (the switch then says so and cannot turn it off). |
| Vibration | Every buzz on the page goes through this switch (your turn, votes, dice, hold buttons, and the alerts below). |

Code: the "comfort settings" section (`comfort`, `calm()`, `buzz()`, `applyComfort()`); `reducedMotion()` now asks `calm()`.

## "Up next" alert (dd2-48)

One turn before my hero acts in a fight, a calm notice says "UP NEXT · Odile acts after this turn. Get ready.", once to screen readers ("Up next: Odile."), with one 30 ms buzz (not with Vibration off or under less motion). Switch: "Up next alert" in Settings, on by default.

- Where: on the fight screen it sits at the top of the info frame and the hero's tile in the turn order gets a dashed teal ring, so the fight screen never changes shape; on Heroes, Bag and Map it is a bar at the top.
- Data: only `view.order` and `turn.actor`, nothing new from the host. The next one is the first living unit after the one acting now in `order`; if `order` does not hold the one acting now (the game's list is called "remaining turn order"), its first living entry. Nothing is guessed past the end of the list, so the first hero of the next round gets no notice. Shown only for heroes whose `owner` is my seat, never on my own turn.
- **Check in the real game:** whether `order` includes the one acting now or starts after them, and that the notice names the right hero in both cases; whether speed tokens or Daze reshuffle the order mid-round (the notice follows whatever `order` says).

## Glossary (dd2-50)

Tap (or focus and press Enter) any effect line or resistance in a character's info card on the fight screen, or a stat row on the Heroes tab: a bottom sheet says what it does.

- **"In the game"**: the game's own description, when the host sent one. It comes from the existing `unit` answer (`lines`, built by `CombatLook.Unit` as "Name xN: description" from the game's token descriptions). No new message or field.
- **"In plain words"**: a short note from a built-in list of DD2's common tokens (Block, Dodge, Strength, Crit, Riposte, Guarded, Speed, Stealth, Taunt, Weak, Blind, Vulnerable, Daze, Stun, Immobilize, Combo), damage over time (Bleed, Blight, Burn, Horror), the resistances, Death's Door, Stress, Health and Rank. Marked on screen "A note from Couch Co-op+, not the game's own text." Written in our own words.
- Before the unit answer arrives, the card lists the view's own `status` marks (name and count), which open the plain note only.
- A mark with neither game words nor a note (an enemy's special token) is shown but cannot be tapped.
- The small marks under each character on the battlefield stay part of that character's button (a tap there shows the character, or aims a skill on your turn); their meanings are one tap further, in the card.
- **Check in the real game:** that hero-specific and enemy-specific tokens show the game's description in "In the game"; that the plain notes match what the game does in this build.

## Your hero's moments (dd2-46)

On the phone of the hero's owner only (`owner` equals my seat; the host acting for someone does not get them):

| Moment | From | What happens |
|---|---|---|
| Critical hit! | a new log line that starts "<my hero> used" (or "acted") and contains "(crit)" | gold flash with the hero's name, buzz 40-40-90 ms |
| Critical hit taken | a new log line with "<my hero> … damage (crit)" in a target part | red flash, buzz 120 ms |
| Death's Door | `deathsDoor` turns true on my living hero | red flash, a heartbeat buzz, and a slow red pulse round the screen edge for as long as any of my heroes is at Death's Door |
| Meltdown! | my hero's stress goes from under 10 to 10, or a log line "<my hero> has a Meltdown" | red flash, buzz 200-100-200 ms |

- Log lines are told apart by the notice `v` (`noticeLog` in the page's copy of the view), so redraws and reconnects never repeat an old moment. After a (re)connect only later changes count; the Death's Door edge comes back at once because it is a state, not an event.
- Settings: "Hero moments" switch (on by default) turns all of them off; "Vibration" turns off only the buzzes. Under less motion (phone setting or the switch) there is no flash, no pulse and no buzz; one line still goes to screen readers.
- Data: nothing new from the host. Crits come from the log lines `HitLog` already writes ("… 7 damage (crit)"); the host has no meltdown log line today (`CombatFeed` has a meltdown event, but it only feeds the probe), so meltdowns are read from stress reaching 10. If the hub ever adds a "<hero> has a Meltdown!" notice, the page picks it up as well.
- **Check in the real game:** that a meltdown really shows stress 10 in a view before the game lowers it again (if the game resets stress within the same frame, the page never sees 10 and no meltdown alert fires; the fix would be a hub notice from `CombatFeed`'s overstress event, which is Core/hub work); that crits on heals ("healed 6 (crit)") by my hero also count as "Critical hit!" (they do, by design); that hero names containing the same word as an enemy's name do not trigger the wrong one.

## What the mock gained for these checks

`tools/controller-mock/mock_server.py`: `ctl` keys `note=<text>` (a log line), `stress=<id>:<n>`, `door=<id>:0|1`, `mark=<id>:<name>:<tone>:<n>` (`mark=<id>` clears), and it answers `look` with `actor` by a `unit` message (made-up resistances, token lines with pretend game descriptions for Block, Blind, Combo and Bleed).

# Round 2: the table extras on the phone (2026-12-09)

The phone side of `docs/protocol-addons.md`. One section in the page, "table extras", in the style sheet and the script; hooks into existing code are one call each (`offExtras()` / `unitExtras()` in the cards, `dibsBox()` / `wishBox()` in sheets, `extrasHints()` after each redraw). Checks: the "table extras" block of `check_page.py`. Mock: `signal`, `dibs`, `wish` are handled for real (rate limit 3 per 5 s, dibs and wishlists per seat); `ctl` keys `hostdibs=<bag key>`, `hostwish=<id>:<name>`, `extrasreset=1`; incoming signals are sent with `tell=`.

## Pings and suggestions (dd2-42)

- **Quick reactions:** a speech-bubble button in the footer (next to Settings) rolls up Nice!, Careful!, Wait, Go!, Help!, Thanks. One tap sends `signal` `react` to everyone and closes the panel.
- **Suggest a target:** an enemy's card in the info frame has "Suggest <enemy> to <player>" while another player's hero is choosing (`kind:"target"`, `to` that seat, `hero` the acting hero); otherwise "Point out <enemy>" to everyone.
- **Suggest a skill:** reading a move of another player's hero (tap their tile, then the move) offers "Suggest to <player>" (`kind:"skill"`).
- **Incoming:** every signal is a toast above the footer for 4.5 s (at most three at once), fixed over the screen and never taking space, so the fight screen keeps its shape (checked). A suggestion for my hero (sent to me, or to everyone about my hero) also outlines that skill and target with a dashed gold ring on that hero's turn, for up to a minute.
- **Answers:** every `addonnote` is a toast; ok ones are short and small ("Sent."), refusals such as the rate limit's "Easy there…" stay 4.5 s with a red edge.
- **Check in the real game:** the toast does not hide something important at the bottom of the info frame for too long; partners find the suggest buttons.

## Dibs on loot (dd2-47)

- A bag item's sheet has a "Dibs" part: who called it, first caller marked "(first)", and "Call dibs" / "Release my dibs" (`dibs` with the item's bag `key`, `on` true or false). The text says plainly that dibs block nothing; the Give/Equip buttons stay exactly as before (checked).
- Bag tiles carry small seat-coloured numbers in the top-left corner for every seat that called dibs, first caller first.
- The `dibs` state message is matched to bag items by `key`.
- **Check in the real game:** dibs follow an item that only changes slot (the hub does this), and disappear when it is taken out of the bag.

## Wishlist (dd2-53)

- A trinket's sheet (in the bag, or equipped on a hero) has "☆ Add to my wishlist" / "★ On my wishlist (remove)" (`wish` with the item id and its name), and "★ Quinn wants this" when someone else listed it.
- The Bag tab ends with "Wishlists": everyone's lists, with × to remove one of mine.
- Shop: offers on someone else's wishlist carry a gold star and that seat's number; the offer's card says who wants it and, for trinkets, offers my wishlist.
- Shop offers carry `itemId` (the game's item id, round 3, `InnFeed.cs`; tested in `InnFeedTests`), and the page matches by it first. The picture address and the name are only fallbacks for an older host. Repairs and treatments have no `itemId`.
- **Check in the real game:** a shop trinket's picture id equals the trinket's item id (lowercased game ids should match); the star shows on the right offers.

## Plan ahead: removed

Plan ahead (choosing a hero's skill and target before its turn, dd2-45) was taken out on 2026-12-10 at Ashmata's request: it added complications for little use. Git history keeps it. The page no longer offers "Plan for <hero>'s turn", the "Your plan / Confirm plan / Change" box or the ember plan outlines; a page check makes sure the move card has none of them.

## Meltdown line (round 3)

`GameHits` now listens to the game's overstress event (`EventActorOverstress`; a good one, Resolute, is ignored) and calls `HitLog.Meltdown`, which writes "<hero> has a Meltdown!" as a log line of its own: at once, or right after the attack line it happened in, so the order reads true. Hooked like every other listener there: if adding it or handling it throws, that is logged once and the rest carries on. The page already recognised the line; the stress-10 watch stays as a fallback, and the two never alert twice for the same hero within 15 s. Tests: `tests/Bridge/MeltdownLineTests.cs` (HitLog side; the game event itself can only be checked in the game).

- **Check in the real game:** a meltdown writes the line once, just after the hit that caused it, and the owner's phone alerts once.

## Selling from the shared bag (dd2-67)

Page section "selling from the shared bag" (`sell`, `onSelling`, `saleTag`, `sellLine`, `sellBox`; style block of the same name). Hooks into the existing page: the `selling` message in the switch, `sellLine()` under the Bag tab's heading, `saleTag(it)` on each bag tile, `sellBox(it)` on a bag item's card.

- A gold price tag on every tile the game would buy; "The Inn buys items from the bag. Tap one to see its price." under the heading.
- The card: "Sells for 12 Relics" (the whole stack, said so), then **Sell it for 12 Relics**. First tap arms it ("Tap again to sell it for 12 Relics", ember, 5 s); the second sends `sell` with the key, stack size and price shown. The answer is a toast; the item leaves the bag with the next view.
- Host-only spending: prices stay, the button is replaced by the reason. A failed read: "The Shared Screen needs a click: …" on the Bag tab and the card, no tags, no buttons. Items the game does not buy: "Nobody here buys this."
- Checks: "selling" block in `check_page.py` (14 checks, screenshot `controller-phone-selling.png`); mock: `selling=inn|shop|stuck|hostonly|off`.
- **Check in the real game:** see `docs/inn-screens.md`, "Selling from the shared bag".
