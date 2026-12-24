# Journey adapter: forks, encounters, the Inn, run start, and the region map (game side)

> Since 1.0.4 the experiment components (`*Probe.cs`, their hotkeys and `CombatFeed.cs`) are gone from the mod. Their calls went straight to the `Game…Api` classes; what had to keep running (guards, travel events, coach hold, start-up check in the log) is in `src/Plugin/Adapter/GameHooks.cs`. Where this page names a probe, read the API class.

Code: `src/Plugin/Adapter/Journey/` (`GameJourneyApi.cs` events, hold, startup check and helpers, split by area into the partial files `GameJourneyApi.Read.cs` (gate, detail, timing, kept widgets), `GameJourneyApi.Fork.cs` (fork, node choice), `GameJourneyApi.Inn.cs` (Inn, region) and `GameJourneyApi.Screens.cs` (embark, confession, dialogs, retreat); `GameMapApi.cs` map and coach position, `JourneySnapshot.cs` plain models, `JourneyProbe.cs`, `JourneyInput.cs`). All game types for this slice stay in those `Game*Api*.cs` files. Picture lookups for `ui/<id>` are in `GameMapApi.FindUiSprite`, plugged into the icon harvester.

**State on 2026-12-06:** written and compiled against the real game files (build 24911282), 0 errors. Names and parameter types of every directly called member are confirmed by the compiler; private members are reached by reflection and checked by name at startup. **Nothing here has run in the game yet.** `docs/experiments/s16-journey.md` is the play session that settles it. Members were chosen from signatures and from which game methods reference which (call-site scan); no game code was read or copied, and the MIT reference project was not opened.

## How to call it

Unity main thread only. Nothing throws. `GameJourneyApi` and `GameMapApi` are `internal static`. `JourneyProbe` (a component on the plugin's host object) must exist: its `Update` keeps the event listeners subscribed and runs the hold timer.

```csharp
bool GameJourneyApi.TryReadJourney(out JourneySnapshot snap, out string error);   // about once a second
int  GameJourneyApi.ChangeTick;  string GameJourneyApi.LastEventName;             // "something changed": re-read when the tick moves
bool GameJourneyApi.SetHold(HoldKind.Fork, bool on, string reason);               // refresh every second while a fork vote is open
bool GameJourneyApi.IsHeld;      string GameJourneyApi.LastHoldError;
bool GameJourneyApi.IsReplaying;                                                  // for the input guard, see below

bool TryChooseFork(string optionId, out string error);
bool TryChooseNodeOption(string optionId, out string error);
bool TrySelectRegion(int index, out string error);      bool TryConfirmRegion(out string error);   bool TryOpenRegionSelect(out string error);
bool TryAdvanceInn(out string error);
bool TryEmbark(out string error);
bool TryChooseConfession(string id, out string error);  bool TryConfirmConfession(out string error);
bool TryConfirmDialog(bool yes, out string error);
bool TryRetreat(out string error);
string GameJourneyApi.LastActionNote;                                            // which native handler was called

bool GameMapApi.TryReadMap(out MapSnapshot map, out string error);                // when the signature changes
bool GameMapApi.TryReadMapSignature(out int signature);                           // cheap, about once a second
bool GameMapApi.TryReadCoachProgress(out CoachProgress p);                        // cheap, 5 times a second is fine
```

Every `Try...` checks first, changes nothing when a check fails, and calls the native handler exactly once. `error` is a sentence fit to show a player.

## Read model (`JourneySnapshot`)

- `Place`: `Kind` (road, fork, node, inn, hospital, hoarder, embark, heroSelect, bossSelect, combat, other), `Title`, `Lines`, `NodeType`.
- `Moment`: which decision is on screen now: `none`, `dialog`, `lair`, `nodeChoice`, `confession`, `fork`, `regionChoice`, `innPhase`, `embark` (checked in that order, top-most first). The matching object is filled: `Fork`, `NodeChoice`, `Region`, `Confession`, `Inn`, `Embark`, `Dialog`.
- `Inn` is filled whenever the party is at the Inn; `Region` whenever the Inn is waiting on the player, even with the region screen closed, so a region vote can run without the host opening that screen.

Place comes from `GameModeMgr.CurrentMode` (COMBAT, INN, DRIVING, EMBARK, HERO_SELECT), the battle state, `CommonUiBhv.IsStoryScreenActive`, and the node type remembered from `EventReachedNode` until `EventLeftNode` (HOSPITAL = hospital, STORE = hoarder).

## Moment by moment

For each: where the options come from, the native handler chain a host click goes through (for the guard builder), and the call that replays it.

### Fork in the road

Read: the road signs on screen, `FindObjectsOfType<RoadIndicatorUIBhv>()` with `IsTriggered()`. Per sign: option index (private `m_intersectionOptionIndex`), `m_nodeIndexInRow`, direction (private `m_indicatorDirection`: Left, Forward, Right, None), selectable (private `m_hoverable`). Node type and name only when `IsRevealed()` and private `m_revealed` are both true: `GetNodeType()`, name and description from `NodeType.m_roadIndicatorNameKey` / `m_roadIndicatorDescKey` through `Localization.TryGetString` (the sign's own keys). Road type only when the minimap link is revealed: `MinimapMgrBhv.GetCurrentMinimapRow().GetLink(m_fromNode, m_indicatorNode)` then `IsRevealed()` and `RouteDef.m_RouteType` (the same lookup the sign's `SetRouteDef` makes). Fork state from `EventIntersectionStateChanged` (ENTER, SLOW_DOWN, CHOICE_SELECTED, CHOICE_RESULT, EXIT); selected option from `EventRoadIntersectionOptionSelected`. `Fork.Id` changes at each ENTER. `Open` = state is ENTER or SLOW_DOWN and nothing selected.

Native click chain:
- Mouse: `RoadIndicatorUIBhv.OnPointerDown` / `OnPointerUp` set "held"; `RoadIndicatorUIBhv.Update` fills the ring and then calls **`RoadIndicatorUIBhv.OnClick()`**.
- Gamepad / keys: `RoadIndicatorUIBhv.HandleInputSelectionHeld` / `HandleInputSelection` (one input action per direction) call `InputSelectionHeld` / `InputSelectionCancel`; `Update` then calls the same **`OnClick()`**.
- `OnClick()` raises `EventRoadIntersectionOptionSelected(road, nodeIndexInRow, optionIndex, destination)`; `TriggerIntersectionBhv` and `MapMgrBhv` listen and send the coach down that road.
- Which option: the sign's private `m_intersectionOptionIndex` (equals `ForkOption.Id`).
- Intercept point: `RoadIndicatorUIBhv.OnClick`. To clear the sign's filled ring after swallowing a click: public `StopAndResetFillDirector()`.
- **A fork can also be taken with no click at all, by steering.** `TriggerIntersectionBhv` has "highlight the road the player seems to be taking" and the game raises `EventNodePathTaken` when the coach rolls onto a branch. There is no handler to intercept for that; the hold below is what prevents it.

Replay: `TryChooseFork(optionId)` releases the hold, then calls `OnClick()` on that sign and confirms the game raised the selection event.

What happens natively if nobody chooses (from names and call sites only, **needs an in-game answer**): entering the fork, the game calls `AVehicleControl.EnterIntersectionSlowdown()` and registers its own "may drive" test; the coach slows rather than stops, the sign nearest the coach's heading is highlighted as the assumed choice, and whichever branch the coach is steered onto is taken. No sign of a timer or a random auto-pick.

### Holding the coach

`SetHold(HoldKind.Fork, true, reason)` registers one delegate with `MapMgrBhv.GetVehicleControl().RegisterCanDriveDelegate(...)`, the hook the game's own loot window, character sheet, name editing and encounters use to stop driving. The delegate answers "no" until `Time.unscaledTime` passes a deadline 2.5 s ahead; each `SetHold(true)` pushes the deadline. If nobody refreshes, the answer returns to "yes" by itself, even if the plugin's components are gone, and `TickHold` (run by the probe every frame) takes the delegate off the coach. `SetHold(false)` releases at once. `TryChooseFork` releases before it clicks.

Known from call sites: that delegate is asked by `StageCoachVehicleControlBhv.IsPlayerInputEnabled`. So it blocks the **player's driving input**; whether a coach already rolling then stops, coasts, or keeps going (the "always move forward" setting) is the first thing the test must show.

Second lever, off by default: `GameJourneyApi.HoldSpeedCap = true` also calls `RegisterSpeedAdjustment(requester, 1000, 0)` (top speed zero) while held. It does not expire by itself (it is removed on release or when the hold runs out, both of which need the plugin alive), so it is only switched on by the probe's hold test, second half, to compare.

Nothing else is held: Inn, encounter and dialog screens wait on their own until a handler is called.

### Encounter choice (node with choices)

Read: `StoryScreenBhv` private `m_StoryChoiceButtons`. One option per hero: `StoryChoiceButtonBhv.ActorGuid` (= option id and `HeroId`), hero name from the actor library, the hero's line (private `m_barkString`), selectable (`Hoverable`, story state CHOOSE, nothing selected yet), preview icons as text from private `m_PlayerStoryChoicePreviews` / `m_EnemyStoryChoicePreviews` (`PreviewId`, `Value`, `ShowNumber`). Title from `EventStoryTriggered.m_TitleLocKey`; story state from `EventStoryStateChanged` (INACTIVE, START, CHOOSE, ALIGNMENT, EFFECT, SHOW_RESULT, APPLY_RESULT, APPLY_COST, END).

Native click chain:
- Mouse: `StoryChoiceButtonBhv.OnPointerDown` / `OnPointerUp` set `IsButtonHeld`; gamepad: `HandleInputInteract` does the same for the selected button.
- `StoryChoiceButtonBhv.Update` fills the hold ring and then calls private **`StoryChoiceButtonBhv.OnChoiceSelected()`**, which raises `EventSelectStoryChoice(storyType, actorGuid)`.
- Which option: the button's `ActorGuid`.
- Intercept point: `StoryChoiceButtonBhv.OnChoiceSelected`. (`OnPointerClick` is not the choice; it opens the hero's character sheet.)

Replay: `TryChooseNodeOption(heroId)` invokes `OnChoiceSelected()` on that hero's button (reflection, private) and confirms the event.

### The Inn

Read: `InnBhv.GetInnState()` (INACTIVE, PRELOAD, START, LOAD, SCORE, EFFECTS, ADD_QUIRKS, LOOT_COLLECT_RESULT, WAIT_TO_CLOSE_RESULTS, LOOT_ADD_RESULT, SAVE, **WAIT_ON_PLAYER**, END), `HasSelectedBiomeChoice()`, `GetCanEmbark()`, `InnPresentationBhv.HasSubScreensActive()`. Exit reminders: the game's own leave-dialog text from private `InnPresentationBhv.GetInnExitDescription()` (built from its `TryAddRoster...`, `TryAddHeroUpgradePoint...`, `TryAddStageCoachEquip...`, `TryAddStageCoachRepair...InnExitDescription` parts), split into lines.

**What "Rest" is in this build.** There is no Rest button and no Rest step. The Inn runs its arrival states by itself (score, effects, new quirks, loot), then sits in WAIT_ON_PLAYER, where store, mastery, storage, hiring and the stagecoach are sub screens opened freely in any order. The only way forward is the one big button, **Embark**:
1. No region chosen: the button is the greyed variant and a click opens the region screen (`OnDisabledEmbarkClick`).
2. Region chosen: `OnEmbark` shows the game's confirmation dialog, with the reminders above when there are any.
3. "Yes" on that dialog ends the Inn (`InnBhv.NextState()` or `CompleteInn()`), and the next region loads.

("Rest" in the game's code names means using Inn items on heroes: the rest widget. `OnEmbark` checks that the widget is not mid-animation.) So "everyone must press Rest to leave the Inn" maps onto a ready check on Embark.

Native click chain:
- Mouse: the Embark button calls **`InnPresentationBhv.OnEmbark()`**, or `OnDisabledEmbarkClick()` when no region is chosen. Gamepad / keys: `InnPresentationBhv.HandleInputEmbark` calls the same two.
- Then the dialog: `ConfirmationDialogBhv.OnConfirmPressed()` runs the confirm action, which calls `InnBhv.NextState()` / `CompleteInn()`.
- Intercept points: `InnPresentationBhv.OnEmbark` (start a ready check instead), or the dialog's `OnConfirmPressed` if the host should see the reminders first.

Replay: `TryAdvanceInn()` calls `OnEmbark()` (refused with "Choose the next region first" when `GetCanEmbark()` is false), then `TryConfirmDialog(true)` answers the dialog. `TryOpenRegionSelect()` calls `OnDisabledEmbarkClick()`.

### Next region (leaving the Inn)

Read: `InnBhv.GetBiomeChoices()`; per choice `m_BiomeGenerationData.GetBiomeType()` (type id; `Name` is that id in title case), goal id from `m_BiomeGoal`, modifier text from `BiomeDescription.GetBiomeModifierDescription(m_BiomeModifier)`, highlighted index `GetSelectedBiomeChoiceIndex()`, screen open `InnPresentationBhv.IsBiomeSelectScreenActive`. While the screen is open, `ScreenLines` holds every text line on that region's card as the game words it (the card is matched by `BiomeChoiceBhv` private `m_index`).

Native click chain:
- `BiomeChoiceBhv.OnPointerClick` (mouse) / `OnSubmit` (gamepad) call private `ClickAttempt()`, which calls `Select()`, which calls the callback **`SubScreenBiomeChoiceBhv.OnBiomeChoiceClick(int index)`**; that calls `SetSelectedBiome(index)` and so `InnBhv.SetSelectedBiomeChoiceIndex(index)`.
- Which option: the `int` argument.
- Intercept point: `SubScreenBiomeChoiceBhv.OnBiomeChoiceClick`.
- There is no separate confirm: the highlighted region becomes final when the Inn ends.

Replay: `TrySelectRegion(index)` calls `OnBiomeChoiceClick(index)` when the region screen is open, otherwise `InnBhv.SetSelectedBiomeChoiceIndex(index)`. `TryConfirmRegion()` only closes the region screen (`CloseActiveSubscreen`).

### Setting out at run start (Embark screen)

Read: game mode EMBARK and an active `EmbarkUiBhv`; `HasRelationshipsApplied`, `IsApplying`, private `m_exiting`.

Native click chain: mouse hold `EmbarkUiBhv.SetEmbarkHeld(bool)`, gamepad `HandleInputEmbark` then `SetInputEmbarkHeld(bool)`; `Update` fills the ring and calls **`EmbarkUiBhv.OnEmbark()`**; that may show a confirmation dialog, then `ExitEmbark()` calls `EmbarkControllerBhv.Embark`. `OnApplyAllRelationshipsButton()` is the other button on that screen (not replayed here).

Intercept point: `EmbarkUiBhv.OnEmbark`. Replay: `TryEmbark()`.

### Confession (which expedition)

Read: an active `BossSelectWidgetBhv` and its `SelectBossOptionBhv` children; id `GetBossDefinition().m_Id`, locked = private `m_buttonComponent` not interactable, selected = the widget's private `m_selectedOption`, text = the lines on the option as shown.

Native click chain: an option's button calls **`SelectBossOptionBhv.OnSelected()`**, which calls `BossSelectWidgetBhv.OnBossSelect(option)` (highlight only). The signature button calls **`BossSelectWidgetBhv.OnConfirm()`**, which raises `EventSelectBoss(bossDefinition)`.

Intercept points: `SelectBossOptionBhv.OnSelected` (which option: `GetBossDefinition().m_Id`) and `BossSelectWidgetBhv.OnConfirm`. Replay: `TryChooseConfession(id)`, `TryConfirmConfession()`.

### Lair prompt and other yes/no dialogs

Read: `CommonUiBhv.IsDungeonConfirmationDialogActive()` then the active `DungeonConfirmationDialogBhv` (kind `lair`); else `CommonUiBhv.IsConfirmationDialogActive` then the active `ConfirmationDialogBhv` (kind `confirm`): title from private `m_TitleText`, button labels from the text under private `m_AcceptBtn` / `m_DeclineBtn`, `Lines` = all text shown.

Native click chain:
- Lair: `DungeonConfirmationDialogBhv.OnAdvancePointerDown/Up`, `OnDeclinePointerDown/Up` (mouse), `HandleOnConfirmPressed` / `HandleOnExitPressed` (gamepad); `Update` fills the ring and calls **`OnConfirm()`** or **`OnDecline()`**.
- Generic: the buttons call **`ConfirmationDialogBhv.OnConfirmPressed()`** / **`OnDeclinePressed()`**; gamepad `HandleOnConfirmPressed` clicks the accept button.

Replay: `TryConfirmDialog(yes)`.

### Retreat

Native click chain: `BattleInfoUiBhv.OnRetreatDown` / `OnRetreatUp` (mouse), `HandleInputRetreat` (gamepad); `Update` fills the ring and calls **`BattleInfoUiBhv.ButtonFuncAttemptRetreat()`**, which calls `CombatBhv.AttemptRetreat`.

Intercept point: `BattleInfoUiBhv.ButtonFuncAttemptRetreat`. Replay: `TryRetreat()` (only in the battle's select state and when the retreat button is on screen; the game decides the rest).

## For the input guard builder

- Intercept the **bold** handlers above (they are where held clicks, plain clicks and gamepad input all end up).
- This adapter calls those same handlers to carry out a settled choice. While it does, **`GameJourneyApi.IsReplaying` is true**: let the call through.
- At a fork also block or ignore steering while a vote is open; the adapter's hold is meant to do that, but whether it is enough is test item 1.

## Events

`GameJourneyApi.TrySubscribe` (retried by the probe until the game's event bus exists) listens to: `EventIntersectionStateChanged`, `EventIntersectionCalculatedChoices`, `EventRoadIntersectionOptionSelected`, `EventNodePathTaken`, `EventStoryTriggered`, `EventStoryStateChanged`, `EventSelectStoryChoice`, `EventStoryEngageStateChanged`, `EventInnStateChanged`, `EventNextBiomeSelected`, `EventNextBiomeEmbarked`, `EventReachedNode`, `EventLeftNode`, `EventSelectBoss`, `EventMapStateChanged`, `EventTriggerScout`. Each adds one to `ChangeTick`, sets `LastEventName`, and logs `[Dd2CouchCoopPlus][journey] event <Name> <detail> (tick N)`. Set `GameJourneyApi.LogEvents = false` to silence the log lines. Handlers never throw into the game.

Not every change raises an event (a dialog opening, the region screen opening, the Confession screen). Read once a second as well.

## Map

`GameMapApi` reads the game's **minimap model**, not the world: `MapMgrBhv.GetMinimapMgr()`, `MinimapMgrBhv.GetMinimapRow(regionIndex, row)`, `MinimapRow.GetMinimapIcons()` / `GetLinks()`. That is the same data the native map screen draws, so it carries the native reveal state.

| `MapSnapshot` field | Game member |
|---|---|
| `RegionTypeId`, `RegionName` | static `MapMgrBhv.LoadedBiome` (name is the id in title case; the game's localised region name was not found as one call) |
| `RegionNumber`, `RegionTotal` | derived: `BiomeManager.BiomeCount` of `GetRunNumberOfTypicalBiomes() + BiomeOptionalCount`. **A guess**; the raw counters (`BiomeIndex`, `BiomeCount`, `BiomeOptionalCount`, `BiomeTypicalTotal`) are in the snapshot and the F3 log to correct it. |
| `Rows[].Nodes[]`: `Id` | `b<region>r<row>n<index in row>` |
| node `X`, `Y` | `MinimapIcon.GetPosition()`: the minimap's own layout units |
| node `Revealed`, `TypeId`, `Name`, `Icon` | `MinimapIcon.IsRevealed()`; only then `GetNodeType()` and the road-sign name; otherwise `unknown`, empty, null |
| node `State` | `current` = the party is at it (`ProgressInfo.IsAtNode()`, row, index); `visited` = `MinimapIcon.GetChosenState()` is CHOSEN; `reachable` = UPCOMING and connected forward from the party's node or the road's far end; else `unreachable` |
| `Links[]`: `From`, `To` | `MinimapLink.FromIcon`, `ApproachingIcon` |
| link `Revealed`, `RoadTypeId`, `RoadName`, `Icon` | `MinimapLink.IsRevealed()`; only then `RouteDef.m_RouteType` (safe, rough_patch, hazard, combat, gang_combat, oblivion_tear). `RoadName` is this project's wording, not game text. |
| link `Taken` | `MinimapLink.IsChosen()` |
| `AtNode` / `LinkFrom`, `LinkTo` | `MapMgrBhv.GetProgress()`; on a road, `MinimapMgrBhv.GetCurrentChosenLink()` |
| `RowsToEnd`, `DistanceText` | rows in the region minus the party's row; "N stops to the end of this region" (this project's wording) |
| `GoalLines` | `BiomeManager.CurrentBiomeGoal` (id in title case), `CurrentBiomeModifier` via `BiomeDescription.GetBiomeModifierDescription` |
| `Signature` | see below |

### Keeping hidden things hidden

- A node's type, name and icon leave the adapter only if `MinimapIcon.IsRevealed()` is true and the type is not the game's UNKNOWN. A road's type only if `MinimapLink.IsRevealed()` is true. If either test throws, the element stays hidden.
- The signature mixes in a type only for revealed elements, so it cannot be used to tell hidden types apart.
- Node pictures are asked for only for revealed types.
- What is exposed for hidden elements: that a node exists at a position, and which nodes are joined by a road. The native map draws those too (its "?" icons and plain links are created by `CreateUnknownNodeIcon`, `CreateUnchosenLink`, `CreateUnknownRouteTypeIcon`).
- Confidence: high that types and names stay hidden, because the test is the minimap's own. Two things only a look at the native map can confirm: that `IsRevealed()` means "type shown" for both icons and links, and that the native map shows every row this model holds (if it hides far rows entirely, the row list must be cut to match).
- Kill contracts, node sub-types, candle and doom markers are not exported.

### Coach position (`CoachProgress`)

| Field | Meaning | How sure |
|---|---|---|
| `AtNode`, `RowIndex`, `Index`, `BiomeIndex` | `ProgressInfo.IsAtNode()`, `GetRowIndex()`, `GetIndex()` (node index at a node, lane index on a road), `GetBiomeIndex()` | names are clear |
| `NodeId` | at a node: `b<region>r<row>n<index>` | assumes `GetIndex()` is the index in the row |
| `LinkFrom`, `LinkTo` | `MinimapMgrBhv.GetCurrentChosenLink()` ends | assumes the "current chosen link" is the road under the coach |
| `RowFraction` | `ProgressInfo.GetMinimapRatioBetweenRows()`: 0..1 from this row to the next, as the minimap uses it | name only |
| `RegionFraction` | `ProgressInfo.GetBiomeTravelRatio()`: 0..1 across the region | name only |
| `X`, `Y` | `MinimapMgrBhv.ToMinimapPosition(progress)`: **where the native minimap draws its own coach marker** (its `UpdateVehicleIcon` makes this call), in the same units as node `X`/`Y` | best number to draw with |
| `Speed`, `SpeedRatio`, `Motion` | `AVehicleControl.GetSpeed()`, `GetSpeedRatio()`; `moving` above 0.05, `reversing` below -0.05 if the game reports signed speed | units unknown |

No lane or steer offset is given. Cost: one struct from the map manager, one position, two floats; no text and no scene search.

### Change signature

`TryReadMapSignature` walks the same icons and links without building text and hashes: region index, row count, per node (revealed type or 0, chosen state), per link (revealed road type or 0, chosen state), and the party's node or row. It changes on a new region, a reveal (watchtower, scouting), a node or road becoming chosen, and arriving at or leaving a node. It does not change as the coach moves along a road. Read it once a second; fetch the full map when it differs.

### Pictures

Key `ui/<id>`, same store, cap and per-frame budget as other icons (`IconHarvester.RequestUi`, route `data:ui-sprite`):
- `node_<type>`: `MapMgrBhv.GetNodeIcon(nodeType)` (the road sign's icon).
- `road_<type>`: `MinimapMgrBhv.GetRouteTypeImage(routeType).sprite`.
- `region_<type>`: `InnPresentationBhv.BiomeChoiceSprites[biomeType]` (only while at the Inn).

Hero portraits for encounter options are the existing `hero/<data id>` icons.

## Reflection used

Private fields read: `RoadIndicatorUIBhv` (`m_intersectionOptionIndex`, `m_nodeIndexInRow`, `m_indicatorDirection`, `m_hoverable`, `m_revealed`, `m_fromNode`, `m_indicatorNode`); `StoryScreenBhv.m_StoryChoiceButtons`; `StoryChoiceButtonBhv` (`m_barkString`, `m_PlayerStoryChoicePreviews`, `m_EnemyStoryChoicePreviews`); `BiomeChoiceBhv.m_index`; `EmbarkUiBhv.m_exiting`; `BossSelectWidgetBhv` (`m_selectedOption`, `m_confirmClicked`); `SelectBossOptionBhv` (`m_buttonComponent`, `m_selected`); `ConfirmationDialogBhv` (`m_TitleText`, `m_AcceptBtn`, `m_DeclineBtn`); `BattleInfoUiBhv.m_RetreatButton`.

Private methods invoked: `StoryChoiceButtonBhv.OnChoiceSelected()` (the choice handler), `InnPresentationBhv.GetInnExitDescription()` (text only).

Static value lists read by name: `NodeType`, `RouteType`, `BiomeType` (to turn an icon id back into the game's value).

All are looked up once, cached, null-checked, and listed by the startup line `hook check OK (N items)` or `hook check: ... MISSING: ...`. A missing private member switches off only the field that needed it.

## Fields not filled

- Fork: nothing "scouted further along" beyond the sign's own node and road; candle and doom markers on the sign.
- Encounter: no body text (the screen has a title and the heroes' lines only); no cost or reward lines beyond the preview icons, which come through as the preview id in title case plus its number (the game's wording for them was not found); which options are dimmed for a reason other than "not selectable".
- Region: localised region name and goal sentence (ids in title case instead; `ScreenLines` has the game's wording while the region screen is open).
- Confession: length and description come only as the text lines on the option.
- Lair prompt: confirm and decline labels are fixed words ("Continue", "Leave"); the dialog's own text is in `Lines`.
- Map: the game's "leagues to the Inn" text; localised region name; lane or steer offset.

## Assumptions only a game run can confirm, riskiest first

1. **The hold stops the coach.** The "may drive" delegate gates player input; a rolling coach may coast or keep moving. The probe compares it with the speed cap. If neither holds it, the fork vote needs another mechanism.
2. **The delegate's meaning is "true = may drive".** If inverted, Shift+F3 does nothing and the coach is blocked forever only in the sense of 2.5 s; the log shows it at once.
3. **What the game does at a fork with no click** (slows and follows steering, as the names suggest).
4. **Calling `RoadIndicatorUIBhv.OnClick()` directly** is accepted without the hold ring having filled, and the coach then drives itself down that road.
5. **Calling `StoryChoiceButtonBhv.OnChoiceSelected()`** is accepted for every story type (the handler special-cases hero stories).
6. **`InnPresentationBhv.OnEmbark()` shows a dialog** and "yes" ends the Inn; and it behaves when a sub screen is open.
7. **Reveal state**: `IsRevealed()` on minimap icons and links matches what the native map shows; the native map shows all rows.
8. **Coach numbers** are smooth and never go backwards while driving forwards; `ToMinimapPosition` works when the minimap is closed.
9. **Region number** ("Region N of M").
10. Game mode names: EMBARK for the setting-out screen; which mode the Confession screen is in (the adapter looks for the widget in any mode except combat and the Inn).
11. Scraped text order: first line of a Confession option is its name; dialog label detection.
12. `OnBiomeChoiceClick(index)` updates the cards' look as a native click does.
13. Retreat through `ButtonFuncAttemptRetreat()` behaves like the held button.

## Read cost (2026-12-06 rewrite)

The first in-game run measured 23 to 31 ms per journey read, four times a second. The read now has two speeds:

- **Quick (gate):** game mode, the game's own open-screen flags, the event tick and a few Inn getters. No scene search. If nothing changed, the previous snapshot object is returned (`Version` unchanged). Target: well under 0.3 ms.
- **Full (detail):** runs when the gate changes, after any adapter action (`Invalidate`), after a failed read, every 0.5 s while a decision screen may be up and every 2 s otherwise. Widgets are kept while alive.
- **Fork signs** are searched for again until two searches in a row find the same signs (at least two), because a sign missed here would be missing from the vote.

F3 prints the rolling cost. A read over 8 ms logs a `SLOW READ` warning naming the slow part. These costs are not yet measured in the game.
Encounter preview icons are put into words by `PreviewText`; unknown ids are only tidied up, and `RawId` is kept.
