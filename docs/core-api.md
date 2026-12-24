# Rules core API (for the integrator)

`src/Core` is the game-free, network-free rules core: it decides who may do what and hands each game action to the caller exactly once. netstandard2.0, no dependencies, no I/O, no threads, no timers. **All calls must come from one thread.**

Main files: `Types.cs` (every public type), `Session.cs` (seats), `Session.Heroes.cs` (who plays which hero), `Session.Decisions.cs` (requests, decisions, purse), `Session.Manage.cs` (hero management), `Session.View.cs` (snapshots). The table extras added 2026-12-09 (see "Table extras" below) live in `AddonTypes.cs`, `Session.Signals.cs`, `Session.Dibs.cs`, and `Session.Wishlist.cs`.

## Setup

```csharp
var session = new Session(new CryptoRandom(), new StopwatchClock());   // optional SessionOptions
session.CreateHostSeat("Ash");            // seat 1, no approval; returns its seat token
string qrSecret = session.SessionToken;   // goes in the QR code
```

`IRandom` (dice + tokens) and `IClock` are injectable; tests use scripted fakes. Dice only ever come from `IRandom`, never the game's RNG.

## Seats

| Call | When | Result |
|---|---|---|
| `RequestJoin(sessionToken, name)` | new device scanned the code | `Pending` + `PendingId` + `Token` (device stores the token now) |
| `PendingJoins()` | draw the "accept?" prompt | list of id + name |
| `ApproveSeat(1, pendingId)` / `RejectPending(1, pendingId)` | host pressed accept / refuse | `Seated` with seat number |
| `Reconnect(token)` | every (re)connect with a stored token | `Seated` (same seat), `Pending`, or `Rejected` |
| `Touch(seat)` | every ping | marks Connected |
| `MarkAway(seat)` | socket closed | Away at once |
| `Tick()` | regularly (e.g. once a second) | marks Away after 15 s silence; `true` if something changed |
| `Rename(seat, name)` | | trimmed, max 24 chars |
| `FreeSeat(1, seat)` | host removed a device for good | seat and token gone; its heroes go to the host; its pick/ready in an open party decision is withdrawn (then call `ResolveIfComplete()`); its waiting purse requests, suggestions and hero changes are dropped, and so are its table extras (signals sent by or to it, rate limit, dibs, wishlist); anything already handed to the game stays until completed. A device accepted later gets a clean seat (often the same number). Not for seat 1: `InvalidOption`; a non-host caller gets `NotYours`. |

Seats stay until `FreeSeat`. Seat 1 (host) never goes Away by default (`SessionOptions.HostAlwaysPresent`), because the host is at the Shared Screen.

## Ownership (host only: pass the acting seat, the core refuses non-hosts)

Code: `Session.Heroes.cs`. Everyone may use the calls that take an acting seat; the core decides what that seat may do.

- `AssignHero(1, heroId, seat)` (host only): refused with `Busy` while that hero has an open action decision, or a management request queued or being executed. Records no previous owner (used when heroes are first dealt out).
- `OwnerOf(heroId)`: unassigned heroes belong to seat 1.
- `MoveHero(actingSeat, hero, toSeat)`: the owner passes on their own hero, the host moves any. A hero waiting for an order goes over at once and the new owner gives it. While it is acting (`NoteTurn(heroId)`) or busy, the move is kept and settled afterwards (`SessionView.HeroMoves`; `ByHost`: only the host can take it back). The old owner is remembered (`HeroesBefore`), so a returning player can ask for the hero back.
- `AskForHero(seat, hero)`, `AnswerAsk(seat, askId, yes)`, `WithdrawAsk`: the hero's player answers; the host answers while that player is away. After a No, or after taking it back, the same question rests for `AskAgainMs` (30 s). Open questions are in `SessionView.HeroAsks`.
- `FreeSeat` drops that seat's moves and questions. `NewExpedition()` (while heroes are being chosen) forgets previous owners and losses.
- `NoteParty(heroIds)` (adapter, every time the party it reads changes; living heroes): a hero not seen before that joins a party already known goes to the player who lost one, oldest loss first; with no loss it goes to `SeatWithFewestHeroes(party)` (the host or a connected guest; a tie goes to the lowest seat). At a hero's shrine only one hero fights, so the adapter does not report that fight as the party.
- `PickersFor(places)`: which seats choose a new hero for the empty places at the Inn (the player who lost one; the host while that player is away; 0 = anyone, for a loss nobody saw). `PlaceNewHero(hero, seat, name, places, by)` gives the chosen hero to that player, or to the host if the player was removed meanwhile. Also right when `NoteParty` saw the hero first.
- `NoteDelay(seat, ms)`: the phone's own measured round trip; `SeatView.Slow` from 400 ms, fine again below 250.
- `SetTakeover(1, seat, on)`: host may act for that seat's heroes. Cleared automatically when that seat reconnects or sends a request, except when it gives a hero away (`SessionOptions.AutoClearTakeoverOnReturn`).
- `CanAct(seat, heroId)`: use this to decide whether to block the host's native input on a guest's turn.
- `SetSpendingMode(1, Shared | HostOnly)`.

## Feeding controller requests

Resolve the seat token to a seat number yourself (via `Reconnect` at connect time), then:

```csharp
ActionResult r = session.Submit(new ActionRequest {
    Seat = seat, ActionId = msg.id, BasedOnVersion = msg.version,
    Kind = ActionKind.HeroSkill, HeroId = 20, SkillId = "smite", TargetId = 101 });
// send r.Code + r.Message back to that controller
if (r.Instruction != null) Perform(r.Instruction);   // exactly once, ever
```

- `r.Code`: `Ok`, `Stale`, `NotYours`, `NothingToDecide`, `InvalidOption`, `Busy`, `BadRequest`, and `Failed` (only on a repeated `ActionId`, see below). `r.Message` is a sentence fit to show the player.
- **Exactly once:** a repeated `ActionId` from the same seat (last 64 remembered) returns the original code and message with `Duplicate = true` and **no** `Instruction`. Nothing runs twice. Only act on `Instruction`, never on `Code == Ok` alone.
- **A repeat reports the final outcome:** `Ok` at `Submit` time only means "accepted". If the game later refuses, the stored answer is amended, and a repeated `ActionId` then returns `Failed` with the refusal sentence. This happens by itself in `CompleteHeroAction(false, msg)`, `CompletePurse(false, msg)` and `CompleteManage(false, msg)`, and for purse or management requests dropped unexecuted by `ClosePurse()` / `OpenPurse()` / `CloseManagement()`. An accepted suggestion that fails amends the suggesting guest's answer. For outcomes the core cannot see, call `AmendResult(seat, actionId, code, message)` (returns `false` if that seat's log no longer holds the id). The adapter needs no memory of failed ids of its own.
- **Stale:** `BasedOnVersion` is compared with the version at which the relevant decision was opened, so unrelated changes (a notice, the partner's vote) do not invalidate a tap.

| `Kind` | Fields | Possible `Instruction` |
|---|---|---|
| `HeroSkill` | `HeroId`, `SkillId`, `TargetId` (null if the skill takes no target) | `ExecuteHeroAction` |
| `HeroPass` | `HeroId` | `ExecuteHeroAction` with `Pass = true` |
| `VotePick` | `OptionId` | `ApplyVote` when this pick completes the vote |
| `ConfirmReady` / `ConfirmUnready` / `ConfirmDecline` | none | `ConfirmCompleted` / `ConfirmCancelled` |
| `PurseRequest` | `PurseKind`, `ItemKey`, `Label`, `Cost`, `Currency` | none (see purse) |
| `HeroManage` | `HeroId`, `ManageVerb`, plus per verb (see management) | none (see management) |

## Opening decisions (adapter side)

**Hero action** (one slot):
- `OpenHeroAction(heroId, options, canPass)` when the game wants an order. Each `HeroOption` = skill id + legal target ids (empty = no target). Opening replaces the previous one, so free actions and extra turns are just another `OpenHeroAction`.
- After performing an `ExecuteHeroAction` instruction call `CompleteHeroAction(true)` (closes it) or `CompleteHeroAction(false, "why")` (re-opens the same decision so the player can retry). Until then every other request gets `Busy`.
- `CloseHeroAction()` if the turn ended another way (native input, death, combat over).

**Party decision** (one slot, a vote *or* a both-confirm; opening one replaces the other):
- `OpenVote(title, options, sides = 0)`: resolves as soon as every seat has picked, connected or not. A seat the host plays for is not asked. Same picks = `Unanimous`. Different picks = `Dice`: every voting seat rolls d20, highest wins, tied seats re-roll (max 20 re-rolls, then lowest seat). `Instruction.Party` holds `OptionId`, `WinningSeat`, `Picks` and every `DiceRound` for the UI.
- `ResolveVoteNow()` when time is up (coach reached the fork): one pick stands (`SinglePick`), the most picks win (`Majority`), a tie at the top rolls (`Dice`), no picks returns `Code == NoPick` with no instruction: fall back to the host.
- `OpenConfirm(title, declineCancels)`: completes when every seat, including the host, is ready, connected or not. A seat the host plays for is not asked. Never dice. With `declineCancels` (retreat) any seat's decline yields `ConfirmCancelled`.
- `ResolveIfComplete()`: call every frame. If the seat being waited on was removed or is now played by the host, it resolves and returns the instruction; otherwise `Waiting` and nothing changes.
- A resolved decision stays in the view (with its result and dice) until `CloseParty()` or the next open.

**Purse** (strict queue):
- `OpenPurse(context)` when a spending screen appears, `ClosePurse()` when it goes (drops waiting requests and suggestions).
- Poll `NextPurseRequest()`: returns one request, then `null` until you call `CompletePurse(ok, message)`. Do the game's own affordability check when executing; because requests never overlap, two simultaneous purchases cannot overspend. The outcome is published as a notice.
- In `HostOnly` mode a guest request becomes a suggestion (host's view only): `AcceptSuggestion(1, id)` queues it as a host request (`SuggestedBySeat` set), `DismissSuggestion(1, id)` drops it.
- The core does not track balances.

### Group decisions: what was added to the party slot

Used by `DecisionDirector` (`docs/group-decisions.md`, "Implementation notes (server)"). The older calls above are unchanged.

- **Live picks.** `PartyView.Picks` lists who picked what while a vote is still open (`SessionOptions.LivePicks`, default true; false restores "who, not what, until settled"). `PickedSeats` and `ReadySeats` are as before.
- **Naming the decision.** `ActionRequest.DecisionId` (0 = whichever is open). A request naming another decision is `Stale`; one naming a decision that is settled but still shown is `Stale`, "That decision is already settled." With 0 the old answers apply (`NothingToDecide`).
- **Propose.** `ActionKind.ConfirmPropose` with `Title` and `DeclineCancels`: opens a ready check with the sender ready. `Busy` while a party decision is open, `InvalidOption` without a title. If the sender is the only seat to wait for, the answer carries `ConfirmCompleted` at once. Like every request it is remembered by `ActionId`.
- **Afterglow.** A settled, declined or cancelled decision stays in the views for `SessionOptions.PartyRetainMs` (3000; 0 or less = until `CloseParty` or the next open), then goes on `Tick()` or `ExpireResolvedParty()` (call that one every frame for a finer step). Opening a new decision replaces it at once.
- **Calling off.** `CancelParty(reason)`: the decision stays visible with `Result.Outcome == Cancelled` and `Result.Reason`, the reason is published as a notice. False if nothing was open.
- **Asking.** `PartyOpen` (open and not settled), `PartyDecisionId` (open or still shown, else 0), `AnyGuestPresent` (connected), `AnyGuestCounted` (a guest who gets a say, connected or not).
- **Away seats** are waited for, without a time limit, until they are back or the host presses Play for Them or Remove. With only the host seated a vote settles on the host's pick (`SinglePick`), a ready check on the host's ready. The core does not settle by itself when a seat is removed or taken over: call `ResolveIfComplete()` (the director does, every frame).
- **Dice** (unchanged, now pinned by tests): one die per seat that picked; highest wins and its option wins; only the seats tied at the top roll again.
- **Answers the adapter gives itself.** `Recall(seat, actionId)` returns the stored answer (marked `Duplicate`) or null; `Remember(seat, actionId, code, message)` stores one. For requests that never reach `Submit` (a proposal the adapter refuses or turns into something else), so a re-sent id still changes nothing.

## Management (players change their own heroes)

Skills and equipment outside a fight. The core checks **who** may change a hero and runs the changes strictly one at a time; it does not model items, slots or the bag. The game's own rules (bag full, item gone, class restriction) are checked by the adapter when it executes.

- `OpenManagement()` when the game allows loadout changes: bumps the version and records it as `ManageVersion`. Already open = no-op, no bump. `CloseManagement(why)` when it stops (`why` = sentence for the players, e.g. "In a fight"): requests not yet handed out are dropped, one already handed out stays until completed. Management starts closed.
- `OpenHeroAction` does **not** close management; the adapter decides. As a safety net, requests get `Busy` while any hero action is open or in flight.
- Request: `Kind = HeroManage`, `HeroId`, `BasedOnVersion` = the view's `Manage.Version`, `ManageVerb` and:

| `ManageVerb` | Fields |
|---|---|
| `EquipSkill` / `UnequipSkill` | `SkillId` |
| `EquipItem` | `ItemKey` (the bag key), optional `Slot` |
| `UnequipItem` | `SlotKind` (`"trinket"` or `"combat"`), optional `Slot` |

- `Submit` checks in this order: bad shape -> `BadRequest` (not remembered, so a corrected request may reuse the id); repeated `ActionId` -> stored answer; closed -> `NothingToDecide` with the `why` sentence; `BasedOnVersion` older than `ManageVersion` -> `Stale`; `!CanAct(seat, heroId)` -> `NotYours`; hero action open -> `Busy`; 16 already waiting (`Session.MaxManageQueue`) -> `Busy`; else `Ok`, queued in arrival order. Never an `Instruction`.
- Poll `NextManageRequest()`: returns one `ManageRequest` (`Seat`, `HeroId`, `Verb`, `SkillId`, `ItemKey`, `Slot`, `SlotKind`, `ActionId`; fields the verb does not use are null), then `null` until `CompleteManage(ok, message)`.
  - `CompleteManage(true, "Quinn equipped Sharpening Stone")`: `message` is published as the notice, word for word (none if empty).
  - `CompleteManage(false, "The bag is full")`: no public notice; the sender gets `Failed` + that sentence when it repeats its `ActionId`. Both bump the version.
- The host may manage a seat's heroes while Play for Them is on for it (`CanManage(seat, heroId)`, same rule as `CanAct`); it clears when that seat returns, as for actions. A seat going Away keeps its queued requests. `Seat` on the request is who asked (the host, under takeover).
- View: `SessionView.Manage` = `Open`, `Version`, `Why` (null while open), `InFlight` (`Seat`, `HeroId`, `Verb`, or null), `QueuedCount`, `YouMayManage` (assigned hero ids this seat may change; not filtered by `Open`; for unassigned heroes ask `CanManage`).

## Table extras (added 2026-12-09)

Signals, dibs and wishlists. None of them ever acts in the game by itself. Plan ahead (choosing a hero's skill and target before its turn) was taken out on 2026-12-10: it added complications for little use. Git history keeps it. Wire format: `docs/protocol-addons.md`. All refusals are ordinary `ActionResult`s; "not seated" is always `NotYours`. They move `ExtrasRevision`, **not** `Version`, so resend dibs and wishlists when `ExtrasRevision` changes; signals are delivered by cursor.

| Call | Notes |
|---|---|
| `SendSignal(SignalRequest r, out Signal sent)` | `Kind` = `Target` (needs `TargetId`, optional `HeroId`), `Skill` (needs `HeroId` + `SkillId`, optional `TargetId`) or `React` (`Reaction` from `Session.Reactions`: nice, careful, wait, go, help, thanks). `ToSeat` 0 = everyone; otherwise another seated seat (all phones still see it). `Ok` puts the stored signal (with `Id`, `FromSeat`, `AtMs`) in `sent`. `InvalidOption` for bad shape, unknown reaction or bad addressee; `Busy` past 3 signals in 5 s per seat (`SignalBurst`, `SignalWindowMs`). Counts as presence. |
| `SignalsAfter(afterId)`, `LastSignalId` | Delivery cursor: signals newer than the id, oldest first. Only the last 16 are kept (`MaxSignals`). `LastSignalId` is 0 before the first. |
| `CallDibs(seat, itemKey, on)` | Flag (on) or withdraw (off) a bag item. Never blocks anyone. `InvalidOption` for a bad key or (once `NoteBag` has been fed) an item not in the bag; `Busy` past 32 per seat (`MaxDibsPerSeat`). Calling twice changes nothing; a second seat's message names who called it first. |
| `NoteBag(keys, sameItem = null)` | After every bag read. Dibs on items gone are dropped; with `sameItem` (key -> what the item is) a dibs follows its item to its one new key. True if dibs changed. |
| `Dibs()` | `DibsView` list (`ItemKey`, `Seats` in call order), in the order dibs were first called. |
| `SetWish(seat, trinketId, on, label = null)` | Add or remove a trinket id; `label` is an optional display name (max 64 chars); adding again only updates the label. `InvalidOption` for a bad id or label, `Busy` past 24 (`MaxWishes`). |
| `Wishlists()`, `WhoWishes(trinketId)` | Non-empty lists by seat (`WishlistView`: `Seat`, `Items`, `Labels` in the same order) / seats wanting one trinket, lowest first. |
| `ClearWishlists()` | A new run started: every list emptied. |
| `ExtrasRevision` | Goes up whenever dibs or wishlists change. |

`FreeSeat` forgets the seat's signals, dibs and wishlist.

## Reading views

`SessionView v = session.GetViewFor(seat)` returns a fresh plain-object snapshot: `Version`, `Seats`, `Ownership`, `HeroAction` (with `YouMayAct`), `Party` (who has picked but not what until resolved, then `Result` with picks and dice rounds; `WaitingOnSeats`; `YourPick`), `Purse` (in-flight + queue, `YouMayBuy`), `Manage` (see management), `Suggestions` (host only), `Notices` (last 20, each with the version it appeared at). Serialise it yourself.

Send a new view to every seat whenever `session.Version` changed since the last send, and on every reconnect. `AddNotice(text)` is public for adapter-side messages ("Quinn's hero was moved").

## Tests

```
"$DOTNET" test "$(wslpath -w tests/Core/Dd2CouchCoopPlus.Core.Tests.csproj)" -nologo
```
