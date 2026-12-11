# Group decisions: when they happen and how they look

Status: design, from Ashmata's feedback after the fourth test session (2026-12-06): everyone must press Rest to leave the Inn; vote on mission select; vote at road forks; think through the rest and show it on the phone in a polished way. Not built yet.

## Principles

1. **Two shapes only.** A **vote** (pick one of several; a split is settled by the dice) and a **ready check** (everyone presses the same button; nobody is outvoted). Players learn two screens, not ten.
2. **The host votes by playing normally.** When the host clicks a road, a choice or a button in the game itself, that click becomes the host's vote or "ready", not the final decision. The game waits for the others.
3. **The game waits; no hidden timers.** At a fork the coach stops until the vote is settled. Nothing is decided because someone was slow. If a player is away (disconnected), they are not waited for.
4. **Picks are visible as they are made.** It is a co-op game: seeing "Quinn wants the left road" starts the conversation. The dice only appear when the picks still differ once everyone has picked.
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
| Entering a stop | No decision | Ashmata, 2026-12-06: arriving at a stop never needs a group ready. |
| **Leaving a major stop**: the Inn, a Lair, a region's guardian fight, the Mountain | Ready check | Ashmata, 2026-12-06: only major stops. The coach does not move on until everyone is ready, so players can sort out heroes and loot first. |
| Leaving a simple stop: Shrine of Reflection, an ordinary fight, encounters, hospital, hoarder, and the rest | No decision | Ashmata, 2026-12-06. |
| **Rest at the Inn** (ending the evening) | Ready check | "Everyone must press Rest." |
| **Next region** when leaving the Inn | Vote | "Mission select" between regions. Options show the region, its modifier and goal. |
| **Embark** | Ready check | Irreversible; press and hold. |
| Replacement hero or Bounty Hunter offered | Vote on taking it; it goes to the player with fewer heroes | |
| Entering the Mountain / final boss | Ready check | |
| Abandon the run | Ready check, any "no" cancels | |
| Loot: take | No decision | Either player takes; items go to the shared bag. |
| Loot: discard to make room | Ready check | |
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

**Dice roll** (only when picks differ):
- The two options in dispute stay on screen. Each player gets a die in their colour; they tumble for about a second and land. Highest wins; the winning card lights up; a tie rolls again with "Tie! Rolling again".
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

A banner at the top centre: the question, a badge per player with a tick or ring, and the dice when they roll. The host sees their own click registered as "Your vote: left road. Waiting for Quinn."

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
- `result` when resolved: `{ "option": "0", "how": "agreed" | "dice" | "single" | "host", "winnerSeat": 1, "dice": [ { "rolls": [ { "seat": 1, "value": 14 }, { "seat": 2, "value": 9 } ] } ] }`.
- For `ready`: `"ready": [1]`, `"canDecline": true|false`, `"hold": true|false`, `"button": "Rest"`, and on cancel `"declinedBy": 2`.
- Controller to server: `vote { id, v, decision, option }`, `ready { id, v, decision, ready: true|false }`, `decline { id, v, decision }`, and `propose { id, kind: "retreat" | "rest" | "done" }` to start a ready check from the phone.

## Implementation notes (server)

What the server side really does, where the text above leaves room or was overtaken by later answers. Code: `src/Core/Session.Decisions.cs` (rules), `src/Plugin/Coop/Decisions/DecisionDirector.cs` (moments, words, game calls), `src/Plugin/Coop/CoopHub.cs` and `Coop/Hub/*.cs` (messages, view, banner). Tests: `tests/Core/GroupDecisionTests.cs`, `tests/Bridge/DecisionTests.cs`, `python3 tools/integration-smoke/run_smoke.py --only decisions`. **Nothing here has run in the game yet.**

Protocol, as built:
- `state` is `open`, `resolved` or `cancelled`. A split vote is `roll` first: no result is sent until any one player sends `{type:"roll", decision}`, presses Roll on the Shared Screen, or the host chooses again (gamepad). It rolls by itself after 45 s or when no guest is left. Then it is `resolved` (never `rolling`) with `result.how: "dice"` and every round in `result.dice`; the page animates.
- `result.how` is `agreed`, `dice` or `single`. `host` is not used. `winnerSeat` is `null` for `agreed`. `result.text` is a sentence ("The coach takes the left road."; after a game refusal: "The game refused: <reason> The host decides on the Shared Screen.").
- Dice: one die per seat that voted, all voting seats roll when the picks differ, highest wins and that seat's option wins; only the seats tied at the top roll again (after 20 ties the lowest seat number wins).
- `decision.v` is set when the decision opens and never moves. A request with an older `v`, another decision's id, or for a decision that is already settled gets `stale` ("That decision is already settled.").
- A settled or cancelled decision stays in every view for 3 s (checked every frame, so 3.0 to about 3.05 s), or until the next decision opens, whichever is first.
- `picks` is live for everyone. `waitingOn` never lists away seats and is `[]` once settled.
- `ready` decisions always send `"result": null`; a declined one has `declinedBy`. A decision called off by the game (not by a player) has `state: "cancelled"`, no `declinedBy`, and an extra field `"why"` with the sentence.
- `proposedBy` is a hero id or `null`. `icon` is present only when the picture exists (`/icon/ui/<id>.png`).
- `moment` values: `fork`, `node`, `region`, `confession`, `lair`, `inn`, `embark`, `retreat`, `moveon`.
- `propose`: `rest` (at the Inn while it waits on the players) and `retreat` (in a fight). `done` is always refused (`invalidOption`, "That cannot be suggested here."); it is never in `canPropose`. A proposal while a decision is open: `busy`. Proposing makes the proposer ready.
- `place` is sent whenever the journey has been read: `kind` (`road`, `fork`, `node`, `inn`, `hospital`, `hoarder`, `embark`, `heroSelect`, `bossSelect`, `combat`), `title`, `lines` (at most 4), `canPropose`. In a fight: `kind: "combat"`, `canPropose: ["retreat"]`. Whether the game will accept a retreat is only known when it is tried.
- Results use the usual codes. Every request goes through the core's action log, so a re-sent id gets the first answer with `duplicate: true` and nothing runs twice. The new view reaches every seat before the sender's `result`.
- Outcome notices come from the core: "Agreed: Left road", "Dice: Ash 14, Quinn 9", "Quinn wins the roll: Right road", "Confirmed: Leave the Inn?", "Ash said no: Retreat?", "Quinn asks: Retreat?".

When each decision opens (only while at least one guest is connected; a host alone gets the plain game: nothing opens, nothing is held, every native click passes):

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
- All guests gone while a decision is open: if the host has already answered, the host's answer stands (`how: "single"`); otherwise it is called off ("Everyone else is away, so the host decides.") and the moment is the host's.
- The game refusing the settled choice: one try, a notice, the hold is released, and the host's clicks on that moment go straight to the game. It is not asked again for the same fork or encounter.
- A failed read of the journey keeps the last picture; it never calls a decision off.

Entering and leaving stops (owner's rule): nothing is ever asked for entering a stop. Leaving is asked only at the Inn, and, behind the option, after a major fight. No "done here" for hospital, hoarder, shrine, encounters or ordinary fights.

`ReadyAfterMajorFight` (`DecisionDirector`, default **false**): when a fight ends and the stop's node type is in `MajorNodeTypes` (`dungeon`, `guardian`, `mountain`, `boss`; a plain set, add or remove ids), every present seat must press "Ready" (`hold: false`, `canDecline: false`) and the coach is held meanwhile. If the Lair's own prompt is up, that vote is the question and "Move on?" is not asked as well. The host has no control in the game for this one: the panel needs a button calling `CoopHub.ReadyAsHost()`. Switch it on only after the hold has been seen to stop the coach in the game; the node type ids are the adapter's and must be checked against a real run (`JourneySnapshot.Place.NodeType`).

Holding the coach: `SetHold(Fork, true, ...)` when a fork vote (or "Move on?") opens and again every second; `SetHold(false)` the moment it is settled, called off or refused. Nothing else is held. If the hold does not stop the coach and the host steers onto a branch, the next read shows the fork closed and the vote is called off within a quarter of a second.

The host's clicks (`NativeInputGuard.NativeDecisionHandler` -> `CoopHub.OnNativeDecision(kind, optionId, dialogType)`):
- `Fork`, `NodeOption`, `Region`, `Confession`: the host's vote. If the hub has not opened the vote yet, it reads the journey at once, opens it and counts the click. Swallowed (true) while any decision is open, also for an option that is not on the cards; passed (false) when there is nothing to vote on, after a game refusal, or with one selectable option.
- `ConfessionConfirm`: swallowed while the confession vote is open.
- `LeaveInn`: the host's "Set out"; with no region wished for yet it opens the region screen. A `Region` click at the Inn is that player's wish.
- `Embark`, `Retreat`: the host's "ready"; `Retreat` starts the check if none is open.
- `DialogYes` / `DialogNo` with `"lair"`: the host's vote. With `"confirm"`: swallowed only for dialog type `InnEmbark` while the director is about to answer that dialog itself; every other dialog is passed.
- Always passed while the adapter is replaying, and while no guest is connected.
- `NativeInputGuard.LastDecisionNotice` is fed with the banner line, for example "Which road? You: Left road. Waiting for Quinn."

**One ready-up (Ashmata, 2026-12-08).** Every "is everyone ready?" on the phones is the same circle: hold until the ring is full, tap to undo (`readyCircle` in the page: Inn, hero selection, Altar, road shops, retreat). Checking out the cart stays a quick tap.

Leaving the Inn, step by step: (1) on the Inn page, in any order and changeable: rooms, cart, and each player's wish for the next region (`propose` `where:<index>`; `place.where`, `place.wishes`). The game is told nothing yet; (2) everyone holds "Set out" (`propose` `rest` / `unrest`; `place.resting`, `place.awake`). At least one wish is needed; who has none goes along. A wish that changes the set of wanted regions clears everyone's ready. Only a press leaves, never a phone dropping off; (3) the last one ready: the open room on the PC is closed (refused for unconfirmed trainer picks or a game question), the region is settled (dice if wishes differ), shown for 3 s, then `TryAdvanceInn()` and "yes" on the game's dialog; (4) the screen after the Inn (`StepEmbark`): no new relationships = `TryEmbark()` by itself after 2.5 s; otherwise they are revealed (`TryRevealRelationships`) and one Continue (`propose` `go`) from anyone, or the game's own button, goes on. Any refusal puts everyone back in the rooms with a notice.

Banner: while a decision is in the views, the host banner (`PanelModel.Banner`) is the decision line instead of the turn line: "Which road? You: not picked yet. Waiting for Quinn.", then "Which road? The coach takes the left road. (dice: Ash 14, Quinn 9)".

Differences from the design text and open ends:
- Hospital / hoarder "done here", hero draft, shrine hero vote, replacement hero, the Mountain's entry check, abandon run and loot discard are not built.
- The host cannot say "No, keep going" to a retreat from the game itself. `CoopHub.DeclineAsHost()` exists for a panel button; until then only guests can decline.
- The page shows "Someone said no" for a ready check the game called off (cancelled with no `declinedBy`); the server's sentence is in `why` and in the notices.
- Encounter cards: `desc` is the party-side preview icons as text ("Loot 2, Stress 1"), foe-side previews are tags ("Foe: ..."); the game gives no better wording yet.
- Region cards use the adapter's names (type id in title case) and modifier text; the goal is a tag.
- Region re-vote: once a region is chosen, the host clicking a region on the Shared Screen starts a new vote.


## Dice on the Shared Screen (Ashmata, 2026-12-06)

When picks differ, the dice roll on the game screen and the phones together, and **the game acts only after they have landed**: drum roll while they tumble (2 s, slowing down), 0.6 s of suspense, the game's critical-hit sound and a flash as the numbers appear, then 3.5 s on the result (1.5 s between tied rounds). Until then the coach hold is refreshed and native clicks are swallowed. If the moment disappears meanwhile (the coach passed the fork), nothing is done and a notice says why. If the guest leaves mid-roll, the result still counts. Code: `HostDice`, `DiceOverlay`, `DecisionDirector.Handle` / `CarryOut`, `Session.KeepParty`.

## No dead ends (review of 2026-12-08)

- **Host on a phone.** Once "This is my own phone" was pressed, the host's seat goes away like any other when that phone drops, and nobody waits for it (votes, ready checks, Set out, hero selection, road shops). A host at the PC is always present, as before.
- **Play for them.** A seat the host plays for is never waited for. Only something the player does ends it, not the phone's ping.
- **One option.** An encounter or expedition with a single choice is a card with one button; the first press from anyone goes on.
- **Questions from the game** (`moment: "dialog"`): any other yes/no dialog opens as a card. A click on the PC always wins ("Answered on the Shared Screen."). On the phones a yes needs everyone; if the picks differ the answer is no, without dice. Leaving the Inn only says yes to the Inn's own dialog.
- **Retreat?** goes away after 30 s unanswered; the same player can ask again after 20 s.
- **Road shops.** If the game's exit does not close the shop within 3 s, a notice says so.
- The phone's "F8 menu" button is only on the host's own phone.
