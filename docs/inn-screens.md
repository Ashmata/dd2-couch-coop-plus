# Shops and the Inn: shopping cart, trainer

`InnFeed` (game-free) holds the rules; `GameInnApi` talks to the game; `ShopGate` knows which road shop is open and holds its exit.

- **One purse, one cart (2026-12-08).** Money is not split, and nothing in the cart is marked for anyone. Every player can add or take out anything. More than half of the players must vote to check out (with two players: both); then everything is bought. Any change to the cart or a price, or "Not yet", starts the vote again. A vote names the cart it saw (`cart.stamp`). What cannot be bought stays in the cart.
- **The host's clicks** on the game's shelf go into the cart while a connected guest is there (`ShopGate.ToCart`); alone, the game sells directly. `CartOverlay` shows the cart on the Shared Screen, left of the shop and level with the bottom of its list, as soon as the shop opens: title, what would be left of each currency, one row per thing. It grows upwards and never covers the shop. Repairs, treatments and upgrades clicked in the game itself are bought at once.
- **Mastery points** are split evenly between the connected players; dice decide odd ones (`roll: true` until any player sends `{type:"roll"}`; the point is held back until the dice land). Saved points carry over to the next Inn until a new run starts or a new player joins (then they are split again). A point the host spends with the mouse comes off the host's share first.
- **Items are bought through the game's own shelf.** At the Inn the shop opens by itself if no other screen is open.
- **Trainer.** Your points work on any hero.
- **Leaving a road shop (Hoarder, hospital).** It closes when the host and every connected guest are done. A disconnected guest, or one the host plays for, does not hold it up.
- **Hospital.** Heal, cure a disease, remove a bad quirk, lock in a good one. They go through the cart like everything else.
- **Colours.** `Pointers` shares what each player points at (the host's by mouse); every screen draws one ring per player in their seat colour. `GameMarks` finds the same things on the Shared Screen.
- **Region cards** list the goal's reward; picks appear as name tags on the game's cards.
- `[token_x]` in game texts becomes the game's picture (`pictures()` in the page).

## A new hero for an empty place

- **Who sees it:** everyone. Empty places show on the Inn's first page, in the Heroes tab and on the player screen, and everyone can open the list.
- **Who chooses:** the player who lost the hero, and they play the new one; the host while that player is away; anyone when nobody saw the loss, because it happened before the game was last started (`Session.PickersFor`, 0 = anyone). The host may fill any place and says who plays the hero. Others can suggest one. The host can still choose on the Shared Screen.
- **Anyone (2026-12-23):** one player may fill every open place, then pass heroes on. Passing moves who controls the hero; it does not open the choice again. The mod has no swap: a hero who has joined stays. The game's code has parts for replacing a living hero at the Inn (`TryRemovePartyActor` in `InnReplacementActorBhv.AddHeroToParty`), perhaps only for Kingdoms; not tried. 2026-12-23: no swap, try it as it is first.
- **Who can be chosen:** the game's own list for this screen, minus anyone already in the party or dead (checked again before joining).
- **Messages:** `inn` carries `pickers` (one seat per empty place, 0 = anyone), `recruits` (`id`, `name`, `cls`, `icon`) and `joining` (hero id). `{type:"inn", verb:"about", hero}` is answered with `heroinfo` (path, skills, quirks); `{type:"inn", verb:"recruit", hero}` takes the hero (`seat` = who plays them, the host only); `{type:"inn", verb:"suggest", hero}` is a line for everyone, once per 5 s.
- **Log:** `party places: ...` when the places change, and `new hero ...` for each try.
- **How it joins:** `GameInnApi.Recruit` opens the game's own choice (`ToggleInnReplacementScreen`), clicks the matching hero there (`InnReplacementActorBhv.OnPointerClick`) and checks that they are in the party. It keeps trying for 8 s, then a notice says it did not work.

## Selling from the shared bag

`SellFeed` (game-free, `Coop/Hub/Selling.cs`) holds the rules; `GameSellApi` (`Adapter/Selling/`) talks to the game.

- **When:** exactly while the game buys (`PlayerItemInventory.GetIsSellingActive`: an Inn that buys, a road seller such as the Hoarder). Expeditions only.
- **Who may sell (closest existing rule: "anyone may give"):** the bag is shared, so anyone may sell any item that is in it. An item on a hero is not in the bag; its owner returns it first, as for giving. While the host has made spending host-only, only the host sells (guests still see the prices). Selling brings money in, so it does not go through the cart or its vote.
- **What the phone shows:** a price tag on every bag item the game would buy, a line "The Inn buys items from the bag" on the Bag tab, and on the item's card "Sells for 12 Relics" with a Sell button. Two taps: the first arms it ("Tap again to sell…", 5 s), the second sells. A stack sells whole (the game's own sell price for the stack, `SellCostDefinition.GetItemQty(qty)`); the card says so.
- **How it sells:** the bag slot's own discard (`PlayerInventoryItemBhv.OnDiscardItem`), which the game turns into a sale while selling is open; the game pays and plays its sound. The notice ("Quinn sold Bell for 12 Relics") uses what really left the bag and what really came in. If the bag is not on the Shared Screen, the phone is told to open it there once.
- **Exactly once:** a sell names the bag key, the stack size and the price the phone saw; it is checked again against the game at that moment and refused if anything changed. A double tap sells once.
- **Fail safe:** if reading what sells throws, every phone shows "The Shared Screen needs a click: Selling could not be read. Sell on the Shared Screen" instead of prices, and nothing can be sold from a phone until a read works again.
- Not sold from phones: currencies, items the game will not let go (`m_canDiscard` false), items that pay nothing or pay in something other than an item.

## Drop from bag (2026-12-24)

`DropFeed` (game-free, `Coop/Hub/Dropping.cs`) holds the rules; `GameDropApi` (`Adapter/Dropping/`) talks to the game. Works like the shopping cart; built and tested outside the game, not seen in the game yet.

- **One list for the table.** On the Bag tab, tap an item and "Add to Drop from bag": the whole stack goes in, minus and plus change how many. Anyone can add or take out anything. Nothing leaves the bag yet.
- **The vote:** more than half of the connected players press Drop (with two players: both). A player the host plays for has no say, as with the cart. Any change to the list starts the vote again, and a vote names the list it saw (`stamp`). So does a player who drops out, is played for or is removed: fewer votes are needed then, but only a press made after that drops anything. "Not yet" starts it over and keeps the list.
- **Where it shows:** the list on the Bag tab, a red "Drop" tag on the item, and once someone has voted a card on every other tab. The Shared Screen shows it only while someone has voted and the host has not (`DropOverlay`, bottom left, above the cart when that is open).
- **When:** on the road and at the Inn; right after a fight while the game shows the bag or the loot. In a fight or an encounter the list stays and the vote stops.
- **What cannot go:** money, items the game will not let go (`m_canDiscard` false), and the last trophy when the end of the expedition needs one. The card says why.
- **How:** the calls the bag slot's own discard makes (`RemoveItemAt` or `TakeItemQty`, `EventItemDiscarded`, the sound), smallest stack first. Never the button itself: while someone buys, that button sells. While a question is open or the host holds an item it waits, up to 20 s.

**Inn storage is not built:** the game only has it in Kingdoms (the storage button is `InventoryUiBhv.m_kingdomStorageButtonGO`, shown only when the game type is `KINGDOM`). This mod is Expeditions-only, so there is nothing to show.

## Screens (phone)

The Inn is a lobby with four rooms (Provisioner, Trainer, Wainwright, Inn items); everyone walks around on their own. Shops and the Altar are walls of pictures; the picked thing has one card (`#tip`) with its text and its action. `Pointers.Enter` shares which room each player is in: tags on the other phones, and a card on the Shared Screen (`CoopBridge.DrawRooms`) unless the same thing is open on the PC, where the coloured ring is drawn instead. The game has one pointer and opens one screen at a time, so a real split screen is not possible.

Inn items go through the Inn's own "use item" strip (`RestWidgetBhv`). Coach items are moved between the bag and the coach's slots.

**From the Bag tab (2026-12-21, version 1.0.3).** Reported: trinkets and combat items could be given from the bag at the Inn, Inn items and coach items could not, "and that's what threw us off"; the rooms that use them were only on the Play tab. The bag's card for such an item said "Used at the Inn." and nothing else. At the Inn that card now has one button, **Use it now** (Inn items) or **Put it on the coach** (coach items): it switches to Play, opens the Inn items room or the Wainwright, and picks that item (`innFromBag` in `script/loot-cards-inn.js`; the stack is found by the Inn's key, which is the bag's slot and item id, else by name). The use itself is the room's, unchanged. Away from the Inn the card says where the item is used, as before.

## Loot and the fight log

`LootFeed` / `GameLootApi`: every loot window opens on the phones ("Victory" after a fight). Anyone can take one thing or all of it, because the bag is shared. One player is enough to leave the rest behind: two taps on a phone, or the game's own close button. Arriving at the Inn, the travelogue uses the same page with only Continue: one press, from anyone, presses the game's own button, and every phone goes to the Inn's first page on Play. The request names what was on show, so a late press never throws away the next window's loot.

`HitLog` / `GameHits`: one log line per attack with damage, crits, misses, resists, healing, stress, tokens and deaths, from the game's own events. Written 1.2 s after the last event so it does not spoil the hit.

Inn items and buying clear the Shared Screen by themselves: `GameInnApi.ClearScreen` closes the open room (not over a game question, unconfirmed trainer picks or a screen that blocks closing). One press on Use keeps trying for 8 s; then a notice says what is in the way and nothing is spent.
