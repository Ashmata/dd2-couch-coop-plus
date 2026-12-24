# Protocol: table extras (signals, dibs, wishlist)

Messages added on top of `docs/protocol.md`. Same connection, same JSON-per-frame rules; phones must ignore
message types they do not know. None of these ever acts in the game by itself, and none of them moves the view's
`v` unless noted, so they cost no full view resend.

Server side built and tested outside the game (Core: `src/Core/Session.Signals.cs` and neighbours; hub:
`src/Plugin/Coop/Hub/`). The phone page does not use them yet.

Every refusal or acknowledgement of a phone request below is:

```json
{"type":"addonnote","about":"signal","ok":false,"text":"Easy there: wait a moment before the next one."}
```

`about` is the request type it answers (`signal`, `dibs`, `wish`, `sell`); `text` is a sentence fit to show.

## Signals: pings, suggestions, reactions (dd2-42)

Phone -> server:

```json
{"type":"signal","kind":"skill","to":1,"hero":269,"skill":"slice","target":280}
{"type":"signal","kind":"target","target":280,"hero":269}
{"type":"signal","kind":"react","react":"careful"}
```

| field | |
|---|---|
| `kind` | `target` (needs `target`; `hero` optional: who should hit it), `skill` (needs `hero` + `skill`; `target` optional), `react` (needs `react`) |
| `to` | seat it is meant for; leave out or `0` = everyone. Not your own seat, not an empty seat. |
| `react` | one of `nice`, `careful`, `wait`, `go`, `help`, `thanks` (`Session.Reactions`); the page picks its own words or icons |

Rate limit per seat: 3 signals per 5 seconds (`Session.SignalBurst`, `SignalWindowMs`); more get
`addonnote ok:false`. Freeing a seat forgets its rate limit and every signal it sent or was sent.

Server -> every other seat's phones (not the sender's), once per signal:

```json
{"type":"signal","id":7,"from":2,"fromName":"Quinn","to":1,"kind":"skill","hero":269,"skill":"slice","target":280,
 "text":"Quinn suggests Dismas uses Wicked Slice on Cultist"}
```

`hero`, `skill`, `target`, `react` appear only when set. `text` is ready to show ("Ash: Careful!", "Ash: Vann, hit
Lost Soul"). Suggested idea for the page: a toast; when `to` is your seat, also outline the suggested skill and
target on your turn card.

**Missed signals after a reconnect.** A phone that comes back to its seat with its stored token gets, right after its
`view`, the signals of the last 30 seconds (`CoopHub.MissedSignalMs`) that were meant for it and never delivered to it,
once each, oldest first, with two more fields: `"missed":true` and `"ago"` (whole seconds). Its own signals and
anything from before the device was first seated are never sent. The hub counts a signal as delivered once it was
written to one of the seat's connections; a line that died silently swallowed those. To cover that, the page may send
`"signalSeen":<newest signal id it showed>` in its `hello` (a number; absent = let the hub decide). A number higher
than any signal sent is ignored. Only the last 16 signals are kept at all.

Page side (built 2026-12-10, `wt/page2`): the page keeps the ids it showed in `sessionStorage` (`dd2ss.sig`, last 32,
per link key id) and sends the newest as `signalSeen` (not on the watch link). A `missed` signal shows as a quieter toast
("Host: Careful! · 12 s ago": dim, no animation; toasts never sound or buzz); a `missed` id already shown is skipped.
Live signals always show. Checked in `check_page.py` ("missed pings").

**Shared Screen.** A ping is a comic speech bubble above the sender's hero (Ashmata, 2026-12-23;
`Panel/PingBubbles.cs`), for 3 seconds (`SignalLineMs`), then a 0.6 s fade (`Panel/PingFade.cs`). The hub gives the
words as the player would say them ("Vann, hit Cultist!") and picks the hero: the one whose turn it is if it is the
sender's, else their frontmost living one (`CoopHub.Speeches`). One bubble per player; overlapping ones stack; none is
drawn over an open game tooltip or while F8 is open. It works in fights and at encounters (`GameMarks.TryHero`). In a
fight, a sender with no living hero gets the old line ("Quinn: Help!", `SignalLine`) in the bottom right corner
instead, and so does the plain panel. On screens where no heroes stand, only the phones show the ping.

## Dibs on loot (dd2-47)

Phone -> server: `{"type":"dibs","item":"3:trinket_sharpening_stone","on":true}` (`on:false` withdraws). `item` is
the bag item's `key` from the view. Answer `addonnote` (`about:"dibs"`): refused when the item is no longer in the
bag or the seat already has 32 dibs. Calling dibs on an item someone else called is fine: the text says who was first.
Dibs never reserve, block or move anything.

Server -> every phone, whenever the dibs change (and once after connecting):

```json
{"type":"dibs","items":[{"key":"3:trinket_sharpening_stone","id":"trinket_sharpening_stone","name":"Sharpening Stone",
  "seats":[2,1],"names":["Quinn","Ash"],"yours":false}]}
```

`seats`/`names`: who called it, first caller first. `yours`: this seat is one of them. `name` is missing if the item
is not in the latest bag read. A dibs goes away when its item leaves the bag (taken, equipped, sold, used) or when
its seat is freed. Bag keys are "slot:itemId"; if an item only changes slot, its dibs follows it when that is
unambiguous (exactly one new copy of it appeared), otherwise the dibs goes.

## Wishlist (dd2-53)

Phone -> server: `{"type":"wish","item":"trinket_sharpening_stone","name":"Sharpening Stone","on":true}`
(`on:false` removes). `item` is the trinket's item id, the same as a shop offer's `itemId`; `name` is optional
(shown to the partner; tags are stripped, max 64 characters). Answer `addonnote` (`about:"wish"`); refused past 24
wishes.

Server -> every phone, whenever any wishlist changes (and once after connecting):

```json
{"type":"wishlist","lists":[{"seat":2,"name":"Quinn","yours":false,
  "items":[{"id":"trinket_sharpening_stone","name":"Sharpening Stone"}]}]}
```

Only seats with a non-empty list appear. Suggested idea for the page: in the shop, mark offers whose `itemId` is on
a partner's list ("Quinn wants this"). Lists last the run: they are emptied when hero selection for a new run opens
(the same moment the Inn's shares reset), and a seat's list goes when the seat is freed.

## Plan ahead: removed

Plan ahead (choosing a hero's skill and target before its turn, dd2-45) was taken out on 2026-12-10 at Ashmata's request: it added complications for little use. Git history keeps it. The `plan` and `plans` messages are gone; a phone that still sends `plan` gets no answer.

## Selling from the shared bag (dd2-67)

Unlike the other extras, a sale acts in the game. Hub: `src/Plugin/Coop/Hub/Selling.cs` (`SellFeed`); game: `Adapter/Selling/GameSellApi.cs`.

Server -> every phone, whenever what that seat sees changed:

```json
{"type":"selling","open":true,"where":"inn","may":true,"stuck":false,"why":"",
 "items":[{"key":"0:trinket_bell","id":"trinket_bell","qty":1,"price":12,"cur":"relics","money":"Relics"}]}
{"type":"selling","open":false}
```

| field | |
|---|---|
| `open` | the game buys right now |
| `where` | `inn` or `shop` (a road seller), for the words only |
| `may` | this seat may sell: everyone, except guests while spending is host-only |
| `why` | why not (`may` false), else `""` |
| `stuck` | reading failed: no items, `title` is "The Shared Screen needs a click", `why` says to sell on the Shared Screen |
| `items[]` | bag stacks the game would buy: `key` as in the view's bag, `qty`, `price` for the whole stack, `cur` the currency's item id, `money` its name |

Phone -> server: `{"type":"sell","key":"0:trinket_bell","qty":1,"price":12}`. Answer `addonnote` with `about:"sell"`;
`ok:true` text is the notice everyone sees ("Quinn sold Bell for 12 Relics"). Refusals: "Nobody is buying here",
"That item is no longer in the bag", "That stack changed. Look again before selling", "The price changed. Look again
before selling", the host-only `why`, the stuck `why`, or the game's own refusal ("The game is asking something on the
Shared Screen", "The bag is not on the Shared Screen. Open it there once, then sell again").

## Freeing a seat

`Session.FreeSeat` (the host phone's Remove, the panel's Remove) drops that seat's signals and rate limit, dibs,
wishlist. A device accepted later into the same seat number starts clean.

## Core calls (for the integrator)

| Call | |
|---|---|
| `SendSignal(SignalRequest, out Signal)` | `Ok` + stored signal; `NotYours`, `InvalidOption`, `Busy` (rate limit). No version bump. |
| `SignalsAfter(id)`, `LastSignalId` | delivery cursor; the last 16 are kept |
| `CallDibs(seat, itemKey, on)` | `NotYours`, `InvalidOption` (not in the bag), `Busy` (32 per seat). No version bump; `ExtrasRevision` moves. |
| `NoteBag(keys, sameItem)` | after every bag read; drops dibs on items gone, follows a moved item; true if changed |
| `Dibs()` | items with dibs, seats in call order |
| `ExtrasRevision` | goes up when dibs or wishlists change |
| `SetWish(seat, trinketId, on, label)` | `NotYours`, `InvalidOption`, `Busy` (24). No version bump. |
| `Wishlists()`, `WhoWishes(trinketId)` | non-empty lists by seat / seats wanting one trinket |
| `ClearWishlists()` | new run |

Dibs and wishlists move `ExtrasRevision`, not `Version`.
