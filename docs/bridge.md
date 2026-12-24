# The co-op bridge (combat, character sheets and the shared bag)

The bridge joins the rules core (`src/Core`), the game access (`src/Plugin/Adapter`, including `Adapter/Party` for sheets and the bag) and the web server (`src/Plugin/Web`). It lives in `src/Plugin/Coop/` and speaks `docs/protocol.md` to the controller page.

## Files

| File | Unity / game types? | Job |
|---|---|---|
| `Contracts.cs` | no | `IGameCombat`, `IGameParty`, `ICoopTransport`, host-panel read model |
| `JsonOut.cs` | no | small JSON writer; `TextClean.Plain` strips game markup |
| `TurnTracker.cs` | no | snapshots in, hero-action decisions in the core out |
| `CoopView.cs` | no | builds the per-seat `view` message (version 1 plus `manage`, `bag`, `sheet`) |
| `CoopHub.cs` | no | fields, construction, link key, the any-thread entry points; also `PendingDetail`, `SeatDetail`, `HubServerLink`. The rest of `CoopHub` is split by area into `Hub/*.cs` (partial class): |
| `Hub/MainThread.cs` | no | part of `CoopHub`: `Pump`, polling the game, combat details, looks, pointers, the map feed |
| `Hub/HostActions.cs` | no | part of `CoopHub`: host panel actions (accept, reject, claim), kick, who is connecting, Play for Them (`SetTakeover`) |
| `Hub/Connections.cs` | no | part of `CoopHub`: connection table, sealed transport, hello, join limits, closing |
| `Hub/Orders.cs` | no | part of `CoopHub`: orders and group decisions |
| `Hub/Management.cs` | no | part of `CoopHub`: hero sheets and the shared bag |
| `Hub/ViewsAndStatus.cs` | no | part of `CoopHub`: views, guard decision, status, panel model |
| `GameCombatAdapter.cs` | game | `IGameCombat` over `GameCombatApi`; orders wrapped in `NativeInputGuard.Trusted()` |
| `GamePartyAdapter.cs` | game | `IGameParty` over `GamePartyApi`; changes wrapped in `NativeInputGuard.Trusted()` |
| `Panel/RemotePanelPresenter.cs` | no | the Remote play section's words from `RemoteStatus` + hub facts |
| `Hub/Heroes.cs` | no | part of `CoopHub`: `hero` messages (pass on, ask, answer, withdraw) and their `heronote` reply |
| `Hub/HostPhoneSeats.cs` | no | part of `CoopHub`: the host phone's `playFor` and `remove` (same calls as the F8 panel) |
| `Hub/ScreenCards.cs` | no | part of `CoopHub`: sends `screens`, takes `screen` |
| `Screens/ScreenFeed.cs` | no | run end, tutorials, memories, hero death and "The Shared Screen needs a click"; rules for who may press |
| `Adapter/Screens/GameScreensApi.cs` | game | reads the results screen, tutorial pages and the Altar memory picker; presses their own buttons inside `NativeInputGuard.Trusted()` |
| `CoopBridge.cs` | Unity | the one `MonoBehaviour`: session, server, pump (`Start`, `Update`), ownership rule for the native-screen guard. The rest of `CoopBridge` is split by area into `Bridge/*.cs` (partial class): |
| `Bridge/RemotePlay.cs` | Unity | part of `CoopBridge`: remote play (`RemoteAccess`), routes, settings, typed code |
| `Bridge/PanelInput.cs` | Unity | part of `CoopBridge`: the click shield over the panel, panel keys, closing the panel |
| `Bridge/Shutdown.cs` | Unity | part of `CoopBridge`: stopping everything on Stop, destroy and quit |
| `Bridge/Drawing.cs` | Unity | part of `CoopBridge`: `OnGUI`, the themed host panel, banner, Inn rooms, dice and cart overlays, the panel's button actions |
| `Bridge/PlainPanel.cs` | Unity | part of `CoopBridge`: the plain fallback panel (Shift+F8) |

`Plugin.cs` attaches three parts, each on its own so one that fails leaves the others running: `Adapter.GameHooks` (guards on the mouse, travel events, start-up check in the log), `Coop.CoopBridge` (everything else) and `Coop.TitleScreen`. The first experiment's demo server lives on only in `tools/webhost-harness`.

## One frame

`CoopBridge.Update()` runs queued panel button presses, writes the remote library's waiting log lines, applies a changed remote status (allow-list, remote link), then `CoopHub.Pump()`:

1. Drain network events (the server's callbacks only enqueue; everything else is main thread).
2. `Session.Tick()` once a second.
3. Read the game if due: every 0.2 s in a fight, every 1 s outside, and at once when any game event arrived (`RequestPoll()`, wired to the same six events the probe listens to, through a second `GameCombatApi.Listeners` instance; `Adapter/` was not changed). A failed read keeps the previous picture.
4. `TurnTracker.Apply(snapshot)`.
5. Read the party (sheets and bag) if due: every 1 s outside a fight, every 3 s in one, at once when a fight begins or ends, and before and after every management change. A failed read keeps the previous picture but closes management.
6. Open or close management in the core, only when the answer changed.
7. Carry out at most one waiting management change (see "Management").
8. Tell the input guard: `NativeInputGuard.SetBlocked(blocked, reason)`. Management needs no guard: the host may use the native inventory at any time.
9. Send a fresh `view` to every seated connection that has not seen the current state.

## Connections: sealed transport, kick (protocol version 3)

Wire rules: `docs/protocol.md` ("Version 3" and "Implementation notes (server, v3)"). The game runs version 3 only: `CoopBridge` makes the server without a token, joins it to the hub with `HubServerLink.Wire`, and sets `AllowLegacyToken = false` (`docs/remote-wiring.md` describes the switch-over).

- **Two kinds of connection, one set of handlers.** The server reports each new connection with a `ClientInfo` (`Sealed`, socket address, `ViaProxy`, `DisplayRemote`). A sealed one (`/ws?kid=`) gets its own `SealedChannel` in the server role, made from the hub's link key. Sealing touches exactly two places: `Send(Conn, json)` on the way out and the top of `OnText` on the way in. `Hello`, `Ping`, `Act`, `Manage`, views and results see plain JSON and do not know the difference. A plain (version 1) connection has no channel and passes through unchanged.
- **Order.** The hub runs on one thread, so frames are sealed in the order they are sent; `Send` still seals and hands over under a per-connection lock, and the server's per-connection queue keeps that order on the wire. Frames are opened on the hub thread in arrival order (the server's callbacks only queue).
- **Handshake.** On open: sealed `hi` (`protocol` 3, `sid` = the channel's local id). A frame that does not open: close 1008, one log line per 5 s at most. No valid `hello` (opens, and `peer` equals our id) within 5 s: close 1008. Other messages before the `hello` are dropped. `welcome` carries `echo` = the client's id as the channel saw it.
- **Link key.** One 32-byte key per hub, so per game launch: `KeyText` (secret, the link fragment), `KeyId` (public), `IsKnownKeyId` (for the server, any thread), `BuildJoinUrl(base)`, `RotateKey()` (closes sealed connections; seats and tokens survive).
- **Joining.** PIN removed 2026-12-15 (Ashmata): the hub has no PIN and no wrong-PIN limits any more. Order in `Hello`: forgotten or refused token, `Reconnect`, then for a new device the waiting-list cap (8 waiting devices) and `RequestJoin`; the host's Accept decides.
- **Who is connecting.** `GetPendingDetails()` and `GetSeatDetails()` add `How` ("this PC", "home network", "internet (relay)", "internet (router)", "internet (own port forward)", "internet (direct)", "internet (proxy)", "unknown"; the way is taken from the Host the guest used, see `docs/remote-library.md`) and `From` (whole address at home, first half otherwise) to the panel's lists without touching `Contracts.cs`.
- **Kick.** `KickSeat(seat, forget)`: `bye`, close, seat Away, heroes stay with the seat. `forget` puts the device token on a hub-side list so it counts as unknown, and frees the seat (`Session.FreeSeat`: heroes go to the host), so the device, once accepted again, gets a clean seat instead of a second one.
- **Version 1.** `AllowLegacyToken` (the hub's default is true; the bridge sets it false). False: the server answers `/ws?t=` with 403 and the hub closes a plain connection that reaches it anyway.

Gaps in the core this had to work around (reported, `src/Core` not changed): there is no call to free a seat or to move a seat to a new device token, so a forgotten device that is accepted again gets a new seat while the old one stays Away with its heroes; and `RequestJoin` still wants the version 1 session token, which the hub passes itself.

## Group decisions (votes and ready checks)

Design and the full list of rules: `docs/group-decisions.md` (its "Implementation notes (server)" is the reference). Game side: `docs/journey-adapter.md`.

- **Parts.** `Decisions/IGameJourney.cs` (the journey without game types), `GameJourneyAdapter.cs` (forwards to `GameJourneyApi`, every action inside `NativeInputGuard.Trusted()`), `Decisions/DecisionDirector.cs` (game-free). `CoopHub` takes an optional `IGameJourney`; without one there is no director, no `decision` or `place` in views, and decision messages are answered `nothingToDecide`.
- **Each frame** (`CoopHub.Pump` -> `DecisionDirector.Update`, after the combat read): read the journey if due (every 0.25 s outside a fight, 1 s in one, at once when `ChangeTick` moved or a leave-the-Inn dialog is awaited); drop the afterglow; for an open decision: call it off if its moment is gone, else `ResolveIfComplete()` and carry out what comes back, refresh the coach hold every second; with nothing open and a guest connected: open the decision for the moment on screen; step the leave-the-Inn and retreat flows; rebuild the place card.
- **One decision at a time.** It lives in the core's party slot; the director keeps the words (title, cards, tags, button) and the moment it belongs to, keyed by the core's decision id.
- **Messages.** `vote`, `ready`, `decline`, `propose` -> `CoopHub.Decide` -> director -> `Session.Submit`. Views go out before the `result`.
- **Game calls.** Exactly one per settled decision (two for confession: choose, sign; two for leaving the Inn: Embark, then yes on the dialog). A refusal is told once and hands the moment to the host.
- **Host clicks.** `CoopBridge` sets `NativeInputGuard.NativeDecisionHandler` to `hub.OnNativeDecision(kind.ToString(), optionId, NativeInputGuard.DecisionDialogType)` and `LastDecisionNotice` to `hub.DecisionNotice`. For a later panel: `hub.ReadyAsHost()`, `hub.DeclineAsHost()`.
- **Stamp.** `DecisionDirector.Revision` is part of the view stamp, so a new place card or new card wording sends a view.
- **Banner.** A decision line replaces the turn line in `PanelModel.Banner` while a decision is in the views.
- **Option.** `hub.Decisions.ReadyAfterMajorFight` (off) and `MajorNodeTypes`.

## Turn tracking

A "situation key" = acting hero id + round + turn + the usable skill ids with their (sorted) targets + whether pass is usable. It exists only while the game is in its select state for a living, player-controlled hero.

- New key, nothing in flight: `OpenHeroAction` with every usable non-pass entry; `canPass` if a usable pass entry exists.
- Order accepted by the game: "in flight". A later snapshot with a different key (state left select, other actor, or same hero with new options) means it happened: `CompleteHeroAction(true)`. The same key still showing 2.0 s later means it did not: `CompleteHeroAction(false, "The game did not carry out that order. Try again.")`, and the same choice is open again.
- Key gone with nothing in flight (host used the mouse, hero died, fight over): `CloseHeroAction()`.
- Party hero ids first seen or changed: a notice. Heroes nobody was given stay with seat 1 (the core's own rule).

## Orders

`act` → `Session.Submit`. Only when the core hands back an `Instruction` is the game called, once. The single `result` for that id is sent after the game call returned: `ok`, or `failed` plus `CompleteHeroAction(false, reason)`. A re-sent id gets `failed` with `duplicate: true` from the core itself, which amends its stored answer on a failed completion; the hub's own memory of failed ids is gone.

## Management (sheets and the bag)

`CoopHub` takes an optional `IGameParty`. Without one (the combat-only tests) nothing below exists and views are plain version 1.

- **Open or closed.** Open when the latest party read says `ManageOpen` and the combat read says no fight; otherwise closed with a sentence: "In a fight", the party read's own `ManageWhy`, or "Heroes cannot be changed right now." when the party could not be read. The core is told only when the answer or the sentence changes, so `manage.v` moves only when management opens.
- **`manage` message** → `ActionRequest { Kind = HeroManage }` → `Session.Submit`. Any answer other than `Ok` is sent at once. `Ok` only queues the change in the core.
- **Carrying out.** Each frame the hub takes at most one change from `NextManageRequest()` and finishes it in the same frame, so changes from two seats run strictly in arrival order. Steps: refuse with "A fight started" if a fight is on or an order is in flight; read the party afresh; check `SkillsOpen` for skill verbs or `ItemsOpen` for item verbs (else `failed` with the why sentence); for `equipItem` find the bag key in the fresh read (else "That item is no longer in the bag"); call the game once; read the party again; `CompleteManage`; send views to everyone; then send the one `result` to the connection(s) of the seat that asked. Nobody connected: dropped.
- **Sentences.** Success: "Quinn switched Dismas's skills: +Wicked Slice" (or `-`), "Quinn equipped Sharpening Stone on Dismas", "Quinn returned Sharpening Stone to the bag". Names come from the fresh read, ids as fallback. The same sentence is the notice and the `result` message, and is written into the core's answer log so a re-sent id repeats it. Failure after a game call: "The game refused: <reason>", no notice.
- **Closing with changes waiting.** The hub drains the core's queue itself, answering each `failed` ("A fight started", or the closing reason), then calls `CloseManagement`.
- **Slots.** `slot` is 0-based. For a combat item the hub passes no slot to the adapter. `unequipItem` without a slot means 0.

### The view

- `heroes[]` is one list by hero id. In a fight the fight's rows come first by rank with the sheet attached; party heroes the fight does not list are appended. Outside a fight the rows come from the sheets (`rank` = party position + 1, or list order when the position is unknown).
- `manage`, `bag` and `sheet` follow `docs/protocol.md`. Text is stripped of markup; `desc` is cut at 300 characters. `icon` is added when the icon store has `skill/<id>` or `item/<id>` (`IconStore.Key`), for sheet skills, trinkets, the combat item, bag items and currencies.
- The party read is turned into one comparable string (`PartySnapshot.ToLines()`); when it changes, the view stamp goes up, so a change the host makes on the native screens reaches the controllers within a second.
- Size: a view over 60 000 bytes is rebuilt with `desc: ""` for skills that are not equipped, then also for bag items. Logged once. The level is remembered until the party read changes.

### Icons for sheets and items

- Item ids: `GamePartyApi.TryReadParty` already hands every item id it saw to `IconHarvester.RequestItems`, so the bridge adds nothing.
- Sheet skill ids: the harvester only accepts a fight picture (`Feed(CombatSnapshot)`: skills of the hero now choosing). Outside a fight `CoopHub.IconFeed()` therefore hands it a made-up picture of one party hero "choosing" with every skill on that hero's sheet, moving to the next hero that still lacks icons every 6 s, and the real picture again once nothing is missing or a fight starts. The made-up picture never reaches the turn tracker or the core. A cleaner way would be a small harvester call such as `RequestSkills(uint heroId, IEnumerable<string> skillIds)` beside `RequestItems`; `src/Plugin/Icons` was not the bridge's to change.

## Host panel (F8) and banner

Described in full in `docs/host-panel.md`. In short: a themed drawer on the left with two tabs (docs/host-panel-flow.md: needs you now and the status lines on top; Connect asks how friends join and guides them step by step; Players & Settings has Takeover, hero owners and every setting), a fight banner at the top centre while the drawer is hidden, and a "Remote play on" marker whenever remote play is on. Shift+F8 swaps to the plain fallback panel, which carries the same essentials. F8 is read from the Input System and from on-screen key events, with a 250 ms debounce. A drawing error in the themed panel falls back to the plain one; an error there switches drawing off and the bridge keeps running.

- **Links.** Every link comes from `hub.BuildJoinUrl(base)`: `http://<address>:<port>/#k=<key>`. The QR code, the address box and Copy link all use that same string. The remote link is built the same way from `RemoteStatus.BaseUrl` while remote play is on.
- **Remote play.** The bridge owns one `RemoteAccess`. Nothing on the network changes until the host presses Start. On each status change it replaces the server's remote allow-list. Stop, quit and destroy undo everything. Details and wording: `docs/host-panel.md`, "Remote play".
- **Ownership on the game's own screens.** Once the hub exists: `NativeInputGuard.HostMayManageHero = id => hub.Session.CanManage(Session.HostSeat, id)` (the owner, or the host while Play for Them is on for the owner's seat) and `OwnerNameForHero` = the owning seat's name. Both are cleared when the bridge stops. On an error the host is let through. The "Only change my own heroes" option is `NativeInputGuard.ManagementGuardEnabled`. The refusal text is drawn by `InputGuardProbe` (bottom-left).

Log prefixes: `[Dd2CouchCoopPlus][coop]`, `[panel]`, `[remote]`. The join link and its key are never logged; startup logs each address without the key, and the key's public id (`hub.KeyId`).

## Choices that go beyond, or differ from, the brief and protocol

1. **Top-level `view.v` is session version + combat revision**, not the bare session version. Hit points can change without any session change, and a page that skips views with an unchanged `v` would show old numbers. `turn.v` and `notices[].v` are still real session versions; `act.v` must be `turn.v`.
2. **`welcome` carries an extra `message` field** (why pending or rejected). Unknown fields are ignored by the protocol.
3. **Unknown device token = new join request**, not `rejected`. The session is new on every game launch, so every phone that played before would otherwise be stuck. A device the host refused stays `rejected` for the rest of the session.
4. **A corpse (or any non-hero) that is a legal target of the open choice is listed in `enemies`**, so the page can always draw every target. Otherwise corpses and dead enemies are left out.
5. **Entries with no targets are not offered.** `GameCombatApi.TryUseSkill` needs a target id, and every entry seen in game had one.
6. **A successful order adds a notice** ("Vann used Wicked Slice", "Vann passed").
7. **`heroes` includes dead party heroes** still in the fight's actor list (`alive: false`). `order` lists only ids present in `heroes` or `enemies`.
8. **The host seat has no browser controller** in normal use (its token is never shown). The host plays with the mouse and the panel.
9. Panel title is not bold and banner text is not centred by style: those enum types sit in a Unity module the plugin project does not reference, and the project file is not the bridge's to change.

10. **Management additions** are listed in `docs/protocol.md`, "Implementation notes (server)": `manage.itemsOpen` / `itemsWhy`, `qty` and `locked` on hero items, one `result` per `manage` sent only when the outcome is known.
11. **No host-side management UI.** The host uses the game's own screens; the panel only reports.

## Tests

```
"$DOTNET" test "$(wslpath -w tests/Bridge/Dd2CouchCoopPlus.Bridge.Tests.csproj)" -nologo
```

221 tests link the game-free files directly (including `Adapter/Party/PartySnapshot.cs`, `Crypto/`, `Remote/` and `Coop/Panel/RemotePanelPresenter.cs`) and use a fake transport, a scripted fake game, a scripted fake party and a fake clock. `ManageTests.cs` holds the 35 for sheets, bag and the `manage` message. `RemotePanelTests.cs` holds the 32 for the Remote play section's wording, the typed address and the link-length check against the QR encoder. `RemoteTests.cs` holds the 53 for version 3: `Rig(sealedLinks: true)` puts a `SealedLink` between the hub and the fake transport, which plays the page's end of the sealed channel, so the same assertions run over sealed and plain connections. `DecisionTests.cs` holds the 58 for group decisions, with a scripted journey (`FakeJourney`), scripted dice (`Rig.Dice.Rolls`) and the host's clicks made the way the input guard reports them (`hub.OnNativeDecision`).

The same rules against the real server, with a .NET WebSocket and a client-role `SealedChannel` (also Host / Origin allow-list, forwarded addresses, CSP, version 1 switch):

```
"$DOTNET" run --project "$(wslpath -w tools/webhost-harness/WebHostHarness.csproj)" -- --selftest
```
 `CoopBridge.cs`, `GameCombatAdapter.cs` and `GamePartyAdapter.cs` are not covered by tests.

## Only an in-game run can confirm

Screen cards and the host phone (2026-12-09, nothing has run in the game):

1. Run end: `IsGameResultsActive` is true while the results show, the card reads the outcome and score from `CampaignBhv.LastRunScore`, and pressing the results' `m_continueButton` from the phones moves on (it may be ignored while the score is still counting up; the card then stays and everyone presses Ready again).
2. Tutorials: a pop-up tutorial really opens the tutorial page that `IsTutorialArchiveDisplaying` reports, the words come from `tutorial_t<id>_title/_description`, and `TryCloseScreen()` closes it. Small tutorial toasts are not blocking and get no card. The words are written for a mouse and keyboard (`<mouse picture>[DRAG]`, `[SHIFT-<mouse picture>]`, `[I]`): `Coop/Screens/TutorialText.cs` rewrites each paragraph for phones (mouse pictures as words, key hints in quotes, other pictures kept as `[name]` for the page), so no stray brackets reach a phone (reported 2026-12-15; read from the game's text for all 117 tutorials, not yet seen on a phone).
3. Memories: the Altar's memory picker (`AltarMemorySelectionPanelBhv`) is read when open, the hero's id matches the one the session knows (if not, anyone may choose), and `AltarSelectMemoryBhv.SelectMemory()` picks it.
4. Hero death: the fight's actor list marks a dead hero `Alive = false` while still listed, so the owner's card and the notice appear once.
5. Host phone: Play for Them / Give Back and Remove on the player screen (Party in the footer) behave like the F8 panel.

Group decisions (nothing has run in the game; riskiest first):

1. **The hold stops the coach at a fork.** If it only blocks input and the coach coasts, the host can still steer onto a branch: the vote is then called off within a quarter of a second ("The coach took a road on its own.") and nothing else breaks, but forks cannot be voted on until another way to stop the coach is found. `ReadyAfterMajorFight` depends on the same hold and stays off until this is seen working.
2. **Leaving the Inn.** That `TryAdvanceInn()` brings up the game's dialog within 3 s, that the journey read reports it as a `confirm` dialog, that the guard reports its type as `InnEmbark`, and that "yes" really ends the Inn. A dialog the read misses ends in the "host can press Embark" notice; the host's next Embark click then starts a new ready check, which is harmless but a loop if it never works.
3. **Host steering into a branch** while the vote is open: what the fork read shows at that moment (`Open` false, a selected index) and how soon.
4. **Replaying the settled choice**: `TryChooseFork` after the hold is released, `TryChooseNodeOption`, `TrySelectRegion` with the region screen closed, the confession pair, the Lair prompt.
5. **Ids line up**: the guard's option ids against the journey read's (`ForkOption.Id`, `NodeOption.Id`, `RegionOption.Index`, `ConfessionOption.Id`). Compared on paper only.
6. **The guard's de-duplication** makes one held click one vote; a second click changes the host's pick.
7. **Retreat**: `TryRetreat` is accepted within the 5 s of retries once a hero is choosing; what the guard's own "block retreat on guest turns" does to the host's retreat click.
8. **Set out** with a shop open on the PC, with different region wishes, and with new relationships between heroes.
9. **Setting out**: the ready check opens as soon as that screen can be confirmed; whether that is too early while players are still arranging relationships.
10. **Node type ids** for major stops (`dungeon`, `guardian`, the mountain) and that the place read still names the stop when the fight has just ended.
11. **Cost** of reading the journey four times a second on the main thread.
12. **Banner** wording fits and the panel's banner parser shows it as plain text.

- The panel draws, scales and takes clicks at 1080p and 4K; F8 toggles exactly once; the QR code scans from the screen.
- Panel clicks do not also click the game underneath in a harmful way, and still work while the input guard is blocking.
- The guard itself blocks the host and lets plugin orders through (`Trusted()`).
- Real timing: how long the game stays in its select state after an accepted order (the 2 s allowance), and whether the situation key is stable from poll to poll (an unstable key would re-open the choice and make taps `stale`).
- Free actions, extra turns, forced skills, stunned heroes, a hero dying on its own turn, end of fight.
- Whether `CurrentTurn` changes between turns as assumed, and what dead heroes and corpses look like in the actor list (team, alive flag, names).
- Game events reach the second listener set; without them the bridge still works on the 0.2 s poll.
- A phone and a laptop together over Wi-Fi: join, accept, lock/unlock reconnect, Play for Them after closing the browser.
- A second `EventBus` reset mid-session: the bridge does not re-subscribe the way the probe does; polling covers it.

Management (nothing here has run in the game yet; `docs/experiments/s15-party-and-bag.md` is the adapter's own session):

- The party read is cheap enough once a second on the main thread (no hitch on the road or at the inn).
- The game's own "closed" reasons line up with the combat read: no moment where the party read says open while a fight is starting. The hub refuses in either case, so the worst outcome is a `failed` answer.
- A change from a phone shows on the native character sheet and bag, and a change on the native screens shows on the phone within a second.
- `Position` on the sheets is the front-to-back order (the view shows `rank` = position + 1 outside a fight) and hero ids are the same numbers the fight uses (ownership and the one-row-per-hero rule depend on it).
- Hero `DataId` on the sheets equals the fight's actor data id, so the same portrait address is used in and out of a fight.
- Sheet skill pictures really are found outside a fight through the made-up "choosing" picture, without log noise or a visible cost; item pictures appear after the bag has been opened once.
- Real view size with a full bag and four full sheets (the 60 KB trimming should never trigger in normal play).
- Wrapping management calls in `NativeInputGuard.Trusted()` has no side effect.
- The host panel's extra lines fit at 1080p with four heroes and several seats.
