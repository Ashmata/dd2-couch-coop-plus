# Group decisions: when they happen and how they look

Status: design, from feedback after the fourth test session (2026-12-06): everyone must press Rest to leave the Inn; vote on mission select; vote at road forks; think through the rest and show it on the phone in a polished way. Built and played in the game; the rules were last changed after the play test of 2026-12-10. Where the design text and "Implementation notes" differ, the notes are what the mod does.

## Principles

1. **Two shapes only.** A **vote** (pick one of several; the most picks win, and the dice settle a tie: 2026-12-23) and a **ready check** (everyone presses the same button; nobody is outvoted). Players learn two screens, not ten.
2. **The host votes by playing normally.** When the host clicks a road, a choice or a button in the game itself, that click becomes the host's vote or "ready", not the final decision. The game waits for the others.
3. **The game waits; no hidden timers.** At a fork the coach stops until the vote is settled. Nothing is decided because someone was slow. **A vote waits for an away player until the host acts** (2026-12-11): a seated player who is quiet, asleep, disconnected or has closed the tab holds every group vote (fork, leave, abandon, expedition, the game's Yes/No questions, the dice and their tie rounds) until they are back and answer, or until the host presses "Play for Them" or Remove in F8. Why: someone can step away in real life while the others vote; if the host needs to move on, they take control in F8. It is never a dead end the host cannot see: the Shared Screen says "Waiting for Quinn (away): press F8 to play for them." and the bottom line of F8 says "The vote waits for Quinn, who is away. Play for Them or Remove lets the others go on." The one timer is the dice: after 45 s the dice of players who are present and simply not pressing roll by themselves. The die of a player who is away or played for is thrown by the host only ("Roll for Quinn"), on the first throw as after a tie, and never by a timer. **Every "everyone ready" follows the same rule** (2026-12-23, after a play test where the coach left ten seconds after the host's own phone dropped): setting out from the Inn, a retreat, choosing heroes, the Altar, leaving a road shop. A retreat question still goes away by itself after 30 seconds without everyone's answer. Quit and menu questions are the host's alone (see "Host-only questions").
4. **Picks are visible as they are made.** It is a co-op game: seeing "Quinn wants the left road" starts the conversation. The dice only appear when the options with the most picks are level once everyone has picked.
5. **The phone shows the decision; the Shared Screen shows the world.** The phone never redraws the map. It shows the options as cards with the game's own icons and words, and where each player stands.
6. **One decision at a time,** and it takes over the Play tab. Heroes and Bag stay reachable; a bar reminds you a decision is waiting.

## When each happens

| Moment | Shape | Notes |
|---|---|---|
| **Confession** at the start of a run (which expedition) | Vote | "Mission select". Each option shows its name and length. |
| Hero selection at the Crossroads | Draft, then ready check | Players take turns picking; each sets path and skills for their own heroes; everyone presses Ready to set out. (Later slice.) |
| **Road fork** | Vote | Coach stops at the fork. Options show the road type and what lies ahead if scouted. |
| **Arriving at a node with choices** (encounters, the Desperate Few, Oasis, cultists, dens) | Vote | Each option shows which hero proposes it and what it costs or gives. |
| Shrine of Reflection: which hero | Vote | That hero's owner then plays it. |
| Lair: continue or leave after a fight | Vote | |
| **Retreat** from a fight | Ready check, any "no" cancels | Any player can propose it. |
| Entering a stop | No decision | 2026-12-06: arriving at a stop never needs a group ready. |
| **Leaving a major stop**: the Inn, a Lair, a region's guardian fight, the Mountain | Ready check | 2026-12-06: only major stops. The coach does not move on until everyone is ready, so players can sort out heroes and loot first. |
| Leaving a simple stop: Shrine of Reflection, an ordinary fight, encounters, hospital, hoarder, and the rest | No decision | 2026-12-06. |
| **Rest at the Inn** (ending the evening) | Ready check | "Everyone must press Rest." |
| **Next region** when leaving the Inn | Vote | "Mission select" between regions. Options show the region, its modifier and goal. |
| **Embark** | Ready check | Irreversible; press and hold. |
| Replacement hero or Bounty Hunter offered | Vote on taking it; it goes to the player with fewer heroes | |
| Entering the Mountain / final boss | Ready check | |
| Abandon the run | Ready check, any "no" cancels | |
| Loot: take | No decision | Either player takes; items go to the shared bag. |
| Loot: discard to make room | "Drop from bag": more than half of the connected players, like the shopping cart | `DropFeed` |
| Buying, healing, mastery | No decision | Shared purse rules (or host-only spending). |
| Pause, options, save and quit | Host | |

## How it looks on the phone

**Vote card** (takes over the Play tab):
- A header with a small icon for the moment and a plain title: "Which road?", "What do we do here?", "Where to next?".
- One large card per option: the game's icon, the name, one line of consequence in plain words, and small tags (for example "Rough road: wheel damage", "Hospital ahead").
- For node choices, the proposing hero's portrait and name sit on the card ("Dismas suggests"), with "yours" marked.
- Tap a card to pick it; tap another to change your mind until it is settled. Your pick gets your colour and a tick.
- Each card shows the badges of the players who picked it, live. Under the cards: "Waiting for Quinn…" with their badge.
- When everyone agrees, the card pulses once and the screen says "Agreed" and returns to the game.

**Dice roll** (only for a tie at the top, see "Majority" below):
- The two options in dispute stay on screen. Each player gets one real twenty-sided die: every face carries its number, it is thrown, tumbles for 2.6 s and comes to rest with the rolled value's own face on top, upright, with the number also written under it. The dice stand in one row in seat order and keep their places for the whole roll. Highest wins: the winning die gets a crisp ring in the player's colour, the winning card lights up, the others dim. After a tie the tied players press "Roll again" on their phones (or the host on the Shared Screen when tied), and only the tied dice are thrown again. The die of a player who is away is thrown by the host only: "Roll for Quinn" on the Shared Screen and on the host's phone; until then it lies unthrown on a corner, dimmed.
- Every phone and the Shared Screen show the same throw of the same die: the same tumble, the same moment as far as the network allows, the same resting die (see "How the dice are drawn").
- Text for screen readers and reduced-motion: "You rolled 14, Quinn rolled 9. Your road wins."
- The same roll shows in a banner on the Shared Screen.

**Ready check**:
- A plain title: "Rest for the night?", "Set out?", "Retreat?".
- One large button for you ("Ready" / "Rest" / "Retreat"); once pressed it shows "You're ready" with an undo.
- A row of player badges with a tick or a waiting ring.
- For irreversible ones (Embark, abandon) the button is press-and-hold with a filling ring.
- For retreat and abandon there is also "No, keep going", which cancels it for everyone and says who declined.

**While a decision is open and you are on another tab:** a bar at the top, "Decision waiting: Which road?", that jumps back.

**At the Inn, hospital or hoarder** the Play tab shows a calm "At the Inn" card with what the party is doing and the "Rest" / "Done here" button, so a guest can say they are ready without the host asking.

## How it looks on the Shared Screen

A banner at the bottom centre in a fight (elsewhere only for a host without a phone, docs/host-panel.md): the question, a badge per player with a tick or ring, and the dice when they roll. The host sees their own click registered as "Your vote: left road. Waiting for Quinn."

## What the mod must do in the game

- Notice each moment (the game raises events for forks, story choices, Inn state, region selection, Embark).
- Read the options with their names, icons and consequences.
- Turn the host's native click into a vote instead of letting it through.
- Hold the coach at a fork, and hold Inn and node screens, until the decision is settled.
- Carry out the settled choice through the game's own controls, once.
- Fall back safely: if a decision cannot be read, the host decides as in the normal game and the overlay says so.

## Protocol sketch (`view.decision`)

```json
"decision": {
  "id": "d17", "v": 512, "shape": "vote", "moment": "fork",
  "title": "Which road?", "subtitle": "The coach waits at the fork.",
  "options": [ { "id": "0", "label": "Left road", "desc": "Rough road: wheel damage", "icon": "/icon/ui/road_rough.png",
                 "tags": [ { "text": "Hospital ahead", "tone": "good" } ], "proposedBy": null } ],
  "picks": [ { "seat": 1, "option": "0" } ],
  "yourPick": null, "waitingOn": [2],
  "state": "open",
  "result": null
}
```
- `shape`: `vote` or `ready`. `state`: `open`, `rolling`, `resolved`, `cancelled`.
- `result` when resolved: `{ "option": "0", "how": "agreed" | "dice" | "single" | "host", "winnerSeat": 1, "dice": [ { "rolls": [ { "seat": 1, "value": 14, "ago": 300 }, { "seat": 2, "value": 9, "ago": 300 } ] } ] }`. `ago` is how many ms ago that die was thrown when the view was made (also on the dice of `decision.dice` while the state is `roll` or `rolling`): the phone starts the tumble that far in, and shows the die at rest when it is 2600 or more.
- For `ready`: `"ready": [1]`, `"canDecline": true|false`, `"hold": true|false`, `"button": "Rest"`, and on cancel `"declinedBy": 2`.
- Controller to server: `vote { id, v, decision, option }`, `ready { id, v, decision, ready: true|false }`, `decline { id, v, decision }`, and `propose { id, kind: "retreat" | "rest" | "done" }` to start a ready check from the phone.

## Implementation notes (server)

What the server side really does, where the text above leaves room or was overtaken by later answers. Code: `src/Core/Session.Decisions.cs` (rules), `src/Plugin/Coop/Decisions/DecisionDirector.cs` (moments, words, game calls), `src/Plugin/Coop/CoopHub.cs` and `Coop/Hub/*.cs` (messages, view, banner). Tests: `tests/Core/GroupDecisionTests.cs`, `tests/Bridge/DecisionTests.cs`, `python3 tools/integration-smoke/run_smoke.py --only decisions`. Played in the game (play tests up to 2026-12-10).

Protocol, as built:
- `state` is `open`, `resolved` or `cancelled`. A split vote is `roll` first: no result is sent until every die is thrown by `{type:"roll", decision}` from a phone, Roll on the Shared Screen, or the host choosing again (gamepad); see "Who throws which die". Present players' dice roll by themselves after 45 s, and all dice when no guest is left. One round per press (play test 2026-12-10): a round that ends in a tie is sent as `rolling` with `dice` (the rounds thrown so far, `[{rolls:[{seat,value}]}]`) while it tumbles, then `roll` again with the same `dice` and `tied` (the seats that roll next). Only a tied player's `roll` throws the present tied players' dice of the next round, and the host's press those of tied players who are away or played for; nothing re-rolls by itself except the 45 s fallback. The last round is `resolved` with `result.how: "dice"` and every round in `result.dice`; the page animates the rounds it has not shown yet.
- `result.how` is `agreed`, `majority`, `dice`, `single` or `split` (the question needed everyone and the picks differed, so the answer is no). `host` is not used. `winnerSeat` is `null` for `agreed`. `result.text` is a sentence ("The coach takes the left road."; after a game refusal: "The game refused: <reason> The host decides on the Shared Screen.").
- Majority (2026-12-23): once every waited-for seat has picked, the option with the most picks wins (`how: "majority"`): 2 to 1, or 2-1-1 with four players. Nothing is settled early, so the last player still counts.
- Dice: only for a tie at the top (1-1, 1-1-1, 2-2, 1-1-1-1). One die per seat behind the level options, highest wins and that seat's option wins; only the seats tied at the top roll again (after 20 ties the lowest seat number wins).
- `decision.v` is set when the decision opens and never moves. A request with an older `v`, another decision's id, or for a decision that is already settled gets `stale` ("That decision is already settled.").
- A settled or cancelled decision stays in every view for 3 s (checked every frame, so 3.0 to about 3.05 s), or until the next decision opens, whichever is first.
- `picks` is live for everyone. `waitingOn` is `[]` once settled. A vote waits for every seat that exists (`Session.VoteSeats`, the one place that says so), connected or not, for as long as it takes; there is no timeout (play test 2026-12-10: one player alone had settled an abandon-run question, a Leave and a road, while the other's phone was quiet). Only the host ends the wait for an away seat: "Play for Them" takes the seat out of `waitingOn`, withdraws the pick or ready it had already given and makes the host answer for it (the host never rolls dice against a player who is not there); Remove frees the seat, so it drops out at once. The host's own phone being away changes nothing for the host: a click on the PC is the host's vote. Ready checks are different: they wait for present seats, plus a seat whose connection dropped less than `SessionOptions.ReadyGraceMs` (10 s) ago (`Session.HoldsReadyCheck`); played-for and removed seats never hold them.
- `ready` decisions always send `"result": null`; a declined one has `declinedBy`. A decision called off by the game (not by a player) has `state: "cancelled"`, no `declinedBy`, and an extra field `"why"` with the sentence.
- `proposedBy` is a hero id or `null`. `icon` is present only when the picture exists (`/icon/ui/<id>.png`).
- `moment` values: `fork`, `node`, `region`, `confession`, `lair`, `inn`, `embark`, `retreat`, `moveon`.
- `propose`: `rest` (at the Inn while it waits on the players) and `retreat` (in a fight). `done` is always refused (`invalidOption`, "That cannot be suggested here."); it is never in `canPropose`. A proposal while a decision is open: `busy`. Proposing makes the proposer ready.
- `place` is sent whenever the journey has been read: `kind` (`road`, `fork`, `node`, `inn`, `hospital`, `hoarder`, `embark`, `heroSelect`, `bossSelect`, `combat`), `title`, `lines` (at most 4), `canPropose`. In a fight: `kind: "combat"`, `canPropose: ["retreat"]`. Whether the game will accept a retreat is only known when it is tried.
- Results use the usual codes. Every request goes through the core's action log, so a re-sent id gets the first answer with `duplicate: true` and nothing runs twice. The new view reaches every seat before the sender's `result`.
- Outcome notices come from the core: "Agreed: Left road", "Dice: Ash 14, Quinn 9", "Quinn wins the roll: Right road", "Confirmed: Leave the Inn?", "Ash said no: Retreat?", "Quinn asks: Retreat?".

When each decision opens (only while at least one guest seat exists, connected or away: `Session.AnyGuestCounted`; a host alone gets the plain game: nothing opens, nothing is held, every native click passes). A phone that was already quiet when the question came up gets the vote like any other:

| Moment | Opens when | Settled -> one game call | Called off when |
|---|---|---|---|
| Fork, vote "Which road?" | fork open with 2 or more selectable signs | `TryChooseFork(id)` | the fork is no longer open ("The coach took a road on its own.") |
| Encounter, vote "What do we do here?" | 2 or more selectable options | `TryChooseNodeOption(heroId)` | the choice is gone |
| Confession, vote "Which expedition?" | 2 or more unlocked options | `TryChooseConfession(id)` then `TryConfirmConfession()` | the screen is gone |
| Region, settled from everyone's wishes ("Where to next?" on the Inn page); dice if they differ | everyone is ready to set out | `TrySelectRegion(index)` | the party is no longer at the Inn |
| Lair prompt, vote "Press on or leave?" | the prompt is up | `TryConfirmDialog(yes/no)` | the prompt is gone |
| Retreat, ready "Retreat?" (can be declined) | a seat proposes `retreat`, or the host presses the retreat button | `TryRetreat()` (tried every frame for up to 5 s: the game only takes it while a hero is choosing) | the fight is over |
| After a major fight, ready "Move on?" | **off by default**, see below | none: releasing the coach is the act | the party is no longer at that stop |

- A fight starting calls off any open decision except retreat and the Lair prompt ("A fight started.").
- No guest seat left while a decision is open (the host removed the last one), or every guest is played for: if the host has already answered, the host's answer stands (`how: "single"`); otherwise it is called off ("Nobody else is playing, so the host decides.") and the moment is the host's.
- The game refusing the settled choice: one try, a notice, the hold is released, and the host's clicks on that moment go straight to the game. It is not asked again for the same fork or encounter.
- A failed read of the journey keeps the last picture; it never calls a decision off.

Entering and leaving stops (owner's rule): nothing is ever asked for entering a stop. Leaving is asked only at the Inn, and, behind the option, after a major fight. No "done here" for hospital, hoarder, shrine, encounters or ordinary fights.

`ReadyAfterMajorFight` (`DecisionDirector`, default **false**): when a fight ends and the stop's node type is in `MajorNodeTypes` (`dungeon`, `guardian`, `mountain`, `boss`; a plain set, add or remove ids), every present seat must press "Ready" (`hold: false`, `canDecline: false`) and the coach is held meanwhile. If the Lair's own prompt is up, that vote is the question and "Move on?" is not asked as well. The host has no control in the game for this one: the panel needs a button calling `CoopHub.ReadyAsHost()`. Switch it on only after the hold has been seen to stop the coach in the game; the node type ids are the adapter's and must be checked against a real run (`JourneySnapshot.Place.NodeType`).

Holding the coach: `SetHold(Fork, true, ...)` when a fork vote (or "Move on?") opens and again every second; `SetHold(false)` the moment it is settled, called off or refused. Nothing else is held. If the hold does not stop the coach and the host steers onto a branch, the next read shows the fork closed and the vote is called off within a quarter of a second.

The host's clicks (`NativeInputGuard.NativeDecisionHandler` -> `CoopHub.OnNativeDecision(kind, optionId, dialogType)`):
- `Fork`, `NodeOption`, `Region`, `Confession`: the host's vote. If the hub has not opened the vote yet, it reads the journey at once, opens it and counts the click. Swallowed (true) while any decision is open, also for an option that is not on the cards; passed (false) when there is nothing to vote on, after a game refusal, or with one selectable option.
- `ConfessionConfirm`: swallowed while any decision is open.
- `LeaveInn`: the host's "Set out"; with no region wished for yet it opens the region screen. A `Region` click at the Inn is that player's wish.
- `Embark`, `Retreat`: the host's "ready"; `Retreat` starts the check if none is open.
- `DialogYes` / `DialogNo` with `"lair"`: the host's vote. With `"confirm"`: for dialog type `InnEmbark`, swallowed only while the director is about to answer it itself; for a yes/no dialog the phones are voting on, the host's vote (swallowed). While a different decision is open (or its dice are out), Yes on any dialog that also has a No is swallowed and the banner says "Finish the open vote first" for 2 s; No always passes. A notice with one button, and a dialog the journey read does not show, are passed.
- `Retreat` from the PC counts as the host's ready even when the host's own phone has gone quiet.
- Always passed while the adapter is replaying, and while no guest counts (see above).
- `NativeInputGuard.LastDecisionNotice` is fed with the banner line, for example "Which road? You: Left road. Waiting for Quinn."

**One ready-up (2026-12-08).** Every "is everyone ready?" on the phones is the same circle: hold until the ring is full, tap to undo (`readyCircle` in the page: Inn, hero selection, Altar, road shops, retreat). Checking out the cart stays a quick tap.

Leaving the Inn, step by step: (1) on the Inn page, in any order and changeable: rooms, cart, and each player's wish for the next region (`propose` `where:<index>`; `place.where`, `place.wishes`). The game is told nothing yet; (2) everyone holds "Set out" (`propose` `rest` / `unrest`; `place.resting`, `place.awake`). At least one wish is needed; who has none goes along. A wish that changes the set of wanted regions clears everyone's ready. Only a press leaves, never a phone dropping off: a player press, or the host's Play for Them or Remove for the last one missing; (3) the last one ready: the open room on the PC is closed (refused for unconfirmed trainer picks or a game question), the region is settled at once from the wishes of everyone who is ready and not played for, also when their phone has fallen asleep since (dice if wishes differ; "Play for Them" stays on), shown for 3 s, then `TryAdvanceInn()` and "yes" on the game's dialog; (4) the screen after the Inn (`StepEmbark`): no new relationships = `TryEmbark()` by itself after 2.5 s; otherwise they are revealed (`TryRevealRelationships`) and one Continue (`propose` `go`) from anyone, or the game's own button, goes on. Any refusal puts everyone back in the rooms with a notice.

Banner: while a decision is in the views, the host banner (`PanelModel.Banner`) is the decision line instead of the turn line: "Which road? You: not picked yet. Waiting for Quinn.", then "Which road? The coach takes the left road. (dice: Ash 14, Quinn 9)".

Differences from the design text and open ends:
- Hospital / hoarder "done here", hero draft, shrine hero vote, replacement hero, the Mountain's entry check and abandon run are not built.
- The host cannot say "No, keep going" to a retreat from the game itself. `CoopHub.DeclineAsHost()` exists for a panel button; until then only guests can decline.
- The page shows "Someone said no" for a ready check the game called off (cancelled with no `declinedBy`); the server's sentence is in `why` and in the notices.
- Encounter cards: `desc` is the party-side preview icons as text ("Loot 2, Stress 1"), foe-side previews are tags ("Foe: ..."); the game gives no better wording yet.
- Region cards use the adapter's names (type id in title case) and modifier text; the goal is a tag.
- Region re-vote: once a region is chosen, the host clicking a region on the Shared Screen starts a new vote.


## Dice on the Shared Screen (2026-12-06)

When picks differ, the dice roll on the game screen and the phones together, and **the game acts only after they have landed**: drum roll while they tumble (2.6 s, slowing down), the game's critical-hit sound as they land (no flash), 0.6 s of suspense before the winner is ringed and named, then 3.5 s on the result (1.5 s between tied rounds). Until then the coach hold is refreshed and native clicks are swallowed. If the moment disappears meanwhile (the coach passed the fork), nothing is done and a notice says why. If the guest leaves mid-roll, the result still counts. Code: `HostDice`, `DiceTrack`, `DiceOverlay`, `DecisionDirector.Handle` / `CarryOut`, `Session.KeepParty`.

### How the dice are drawn (2026-12-11)

One real d20 per player, drawn live on both screens from the same recipe; nothing is pre-recorded and no number is laid over a blank face afterwards.

- **The die.** A regular icosahedron numbered like common twenty-sided dice: opposite faces add up to 21, 20 is surrounded by 2, 8 and 14, 6 and 9 are underlined. One table says which number is on which face and which way its numeral points (`art/dice/d20_layout.py`); the bake, the page (`D20_FACES` in `script/dice.js`) and the plugin (`DiceTrack.FaceCorners`) all carry it.
- **The art.** `art/dice/bake_dice.py` (Blender) builds the die in aged bone with ink in the edges and each numeral cut and inked into its face, photographs every face straight on, and packs the twenty pictures into one sheet: `Web/page/assets/dice-faces.webp` for the page (40 KB) and `Coop/Panel/dice/faces.png` for the Shared Screen (681 KB; Unity cannot read WebP). Original art, nothing from the game.
- **Drawing.** Each face that looks at the viewer is its picture sheared onto its triangle (the view is straight down onto the table, so this is exact), darkened by how far the face is turned from the candle at the upper left. The page does this on a canvas (`drawDie`), the Shared Screen with `GUI.matrix` and `GUI.DrawTextureWithTexCoords` (`DiceOverlay.DrawDie`). Under the die lies a plain dark shadow. No glow, flash or halo anywhere: the winner gets one crisp ring in the player's colour, the others dim.
- **The throw.** Everything about a die's throw comes from its key, `decision id | round | seat | value` ("d12|0|2|17"; the Inn's roll uses "inn"): where it comes from, how far, how it spins and bounces. `DiceTrack.Make` / `At` and `diceThrow` / `dicePose` are the same sums line for line, with the same small random-number routine seeded from the key, and never use the clock or the device's own randomness. The die ends squarely on the rolled value: that face toward the viewer, numeral upright, in the middle of its slot. `tests/Bridge/DiceTrackTests.cs` and `tools/controller-mock/page_checks_decisions.py` hold the same list of poses, and both must give exactly those lines.
- **In step.** The Shared Screen plays a die from the moment it was thrown (`HostDice.Die.CastMs`); the host sends `ago` with every thrown die and each phone starts the same tumble that far in. A phone that joins or wakes after the tumble shows the die at rest.
- **Places.** One row in seat order on both screens; every die keeps its slot for the whole roll. A die not thrown yet lies on a corner (five faces round a point, no number on top), dimmed. After a tie only the tied dice are thrown again; the others stay where they landed, dimmed.
- **Less motion** (the phone's setting or the page's switch; `PanelSettings.ReducedMotion` on the Shared Screen): no tumble, the die lies at rest on its value at once.
- **Preview pictures:** `tools/controller-mock/dice_shots.py` makes them for the phone; `dice-01` to `dice-08` in `tools/panel-preview` for the Shared Screen.

## No dead ends (2026-12-08)

- **Host on a phone.** Once "This is my own phone" was pressed, the host's seat goes away like any other when that phone drops: a vote waits for it as for any other seat (see "Implementation notes"), and so does every "everyone ready". The host answers for it on the PC: Embark, Retreat or the shop's exit there is their Ready. A host at the PC is always present, as before.
- **Play for them.** A seat the host plays for is never waited for. Only something the player does ends it, not the phone's ping.
- **One option.** An encounter with a single choice is a card with one button; the first press from anyone goes on. The expedition (confession) is the exception: it decides the whole run, so even the single one of a new game (Denial) waits for every player.
- **Questions from the game** (`moment: "dialog"`): any other yes/no dialog opens as a card (abandon the run, discard, ...). While it is voted on, the host's click on the game's Yes or No is the host's vote, not the answer (play test 2026-12-10); a notice with only one button still goes straight to the game. A yes needs everyone; if the picks differ the answer is no, without dice and without a majority (`Session.OpenVote`, `unlessAll`). Leaving the Inn only says yes to the Inn's own dialog. A vote belongs to one question (dialog type, title and text): if the game shows another, the vote is called off and the new question gets its own; the answer is checked against the screen once more just before it is pressed.
- **Retreat?** goes away after 30 s unanswered; the same player can ask again after 20 s.
- **Road shops.** If the game's exit does not close the shop within 3 s, a notice says so.
- The phone's "F8 menu" button is only on the host's own phone.

## Fixes found in review (2026-12-11)

Holes in the rules above, found in review; each has a regression test in `tests/Bridge/DecisionTests.cs` ("holes found by the review of 2026-12-11") or `tests/Core/GroupDecisionTests.cs`.

- **Quiet phone.** Opening a vote and passing a host click now ask "does any guest count" (`Session.AnyGuestCounted`), not "is any guest connected".
- **No Yes past an open vote**, and no expedition signature either (see the host's clicks above).
- **A device that left while waiting.** A waiting request survives its connection closing (screen lock, Wi-Fi blip, closed tab): the phone's stored token resumes the same request when it is back, without asking again (2026-12-11). Meanwhile the host's list shows it as "Quinn (phone asleep)". Let Them In or "This is my own phone" still work while it is away: the seat is theirs and the phone walks straight in when it wakes. With no connection for 5 minutes (`CoopHub.PendingExpiresMs`) the request is dropped; the host can refuse it any time. Only for a request that expired or was refused does Accept answer "That device is no longer waiting." Backstop: once a second, any seat no connection holds is marked as Away, so the Shared Screen and F8 name it and tell the host what to press.
- **A removed player leaves nothing behind**: their "ready to set out", region wish and retreat pause do not pass to the next player who gets that seat number.
- **"Already handled"** is forgotten as soon as the game shows something else, also while no guest is there, so the next Lair prompt or expedition screen is voted on.
- **Missing hooks.** If a game update leaves one of the game's decision controls unhooked, the bottom line of F8 says "Group votes are off for: road forks, ... The host's click decides there. Update the mod." (`NativeInputGuard.VoteGapsLine`, words in `InputGuard/VoteGaps.cs`, `CoopHub.VoteGaps`).

Backstop, updated: the once-a-second check still marks a seat no connection holds as Away, so the banner and F8 name it; it no longer frees a vote.

## Rules chosen by the owner (2026-12-11)

| Question | Decision | Where it lives |
|---|---|---|
| How long an away player holds a vote | Until the host acts: "Play for Them" or Remove in F8. No timeout of any kind | `Session.VoteSeats` and `Session.WaitingOn` (`src/Core/Session.Decisions.cs`); the lines the host reads are `DecisionDirector.BannerLine` and `AwayHoldLine` |
| Dice and an away player | The host alone throws the die of a player who is away or played for, on the first throw as after a tie (see "Who throws which die") | `DecisionDirector.Roll`, `Cast`, `HostThrows`; `HostDice.Die.CastMs` |
| "Everyone ready" (Inn, retreat, heroes, Altar, road shops) | No timer: waits for every seat until the host presses Play for Them or Remove | `Session.VoteSeats`, `DecisionDirector.NotResting` and `LeaveIfLetGo`, `CampFeed.Counts` and `GoIfLetGo`, `InnFeed.StillShopping` |
| Menu and quit questions | The host's alone, never a vote, also while another vote is open | `DecisionDirector.HostOnlyDialogTypes`, `IsHostOnlyDialog`; the type comes from `GameJourneyApi.DialogTypeName` |
| Discarding the remaining loot | Unchanged: one player's press is enough | `LootFeed.cs`, the `leave` verb |

### Who throws which die (2026-12-11)

Every die has its own throw (`HostDice.Die.CastMs`); a round is thrown, and the roll goes on, once every die of it has been.

- **A present player's press** throws the dice of all players who are present: anyone's press on the first throw (also the host's, on the Shared Screen, the host's phone, or by choosing again on a gamepad), a tied player's after a tie. It never throws the die of a player who is away (quiet, asleep, disconnected) or played for.
- **The host's press** throws the present dice first if there are any the host may throw ("Roll the dice", after a tie "Roll again" when the host is tied). Otherwise it throws the dice of everyone who is away or played for, in one press: the button reads "Roll for Quinn" or "Roll for Quinn and Dana". This is the same control, and the same one press for all away players, on the first throw and after a tie. A host alone at the PC therefore presses twice: own die, then "Roll for ...".
- **The host is never "away" for the dice**: the host sits at the Shared Screen, also when their own phone is asleep, and a present guest's press throws the host's die on the first throw as before.
- **The 45 s fallback** throws only the dice of present players who are not pressing; the clock restarts after every press. An away player's die never rolls by itself.
- **The away player comes back** before the host rolls: their die is theirs again. They get their own Roll button, the host's button no longer says "Roll for" them, and the 45 s fallback applies to them.
- **A played-for player's** own press does nothing; the host rolls for them.
- **A player removed mid-roll** drops out at once: the vote is settled again from the other picks (`Session.RerollWithout`). If the others agree, that is the answer; otherwise the dice come out again without that player, and dice already thrown are void (notice: "Dana was removed, so the dice are rolled again without them."). A roll already thrown to the end stands.
- **Never invisible.** Shared Screen banner: "Which road? The picks differ. Anyone can press Roll. Dana is away: press Roll for them.", after the others have thrown "Which road? The picks differ. Dana is away: press Roll for them.", after a tie "Which road? Tie! Ash and Dana roll again. Dana is away: press Roll for them." F8's bottom line: "The dice wait for Dana, who is away. Press Roll for Dana on the Shared Screen." On the dice plate the button is replaced by "Waiting for Dana to roll." when the press is not the host's. Guests' phones: "Waiting for Dana (phone asleep?) to roll." and "The dice wait until they are back, or until the host presses Roll for them on the Shared Screen."

Protocol: while the state is `roll`, `held` lists the seats whose die still lies there and only the host can throw. When some dice of the round being thrown are already thrown, `dice` ends with that round holding only those dice, and `part: true` says so; `tied` (after a tie) lists the seats whose die still lies there.

### Host-only questions

The game gives each Yes/No dialog a type (`CommonUiBhv.ConfirmationDialogType`). These never open a vote, are never held, and the host's click goes straight through even while a vote is open:

- `AbandonRunMainMenu` (leave to the main menu), `AbandonRunExitGame` (leave to the desktop), `MainMenuExitGame` (quit from the main menu);
- an untyped dialog (`Default` or `HotkeyCloseable`) shown while the pause menu, the options or the main menu is open (`CommonUiBhv.IsPauseOrOptionsMenuActive`, `AtMainMenu`); the mod calls it `HostMenu`.

Still votes: `AbandonRun` (abandon the run), `DiscardItem`, `StagecoachUnequippable`, an untyped dialog anywhere else, and any type the mod does not know. The Inn's `InnEmbark` stays the "Set out" ready check.

Not yet seen in the game: which pause-menu button raises which type, and whether the pause menu still counts as open while its dialog is up.

### Remove in F8

Every guest seat in "Who's Here" has **Remove**; it asks "Remove Quinn? Their heroes go to you." with **Yes, Remove** / **Keep**. It is `hub.KickSeat(seat, forget: true)`: the seat is freed, its heroes go to the host, and the device needs Let Them In again. It replaces the old "Disconnect".
