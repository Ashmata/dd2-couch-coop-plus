# Party adapter: character sheets and the shared bag (game side)

> Since 1.0.4 the experiment components (`*Probe.cs`, their hotkeys and `CombatFeed.cs`) are gone from the mod. Their calls went straight to the `Game…Api` classes; what had to keep running (guards, travel events, coach hold, start-up check in the log) is in `src/Plugin/Adapter/GameHooks.cs`. Where this page names a probe, read the API class.

Code: `src/Plugin/Adapter/Party/` (`GamePartyApi.cs`, `PartySnapshot.cs`, `PartyProbe.cs`, `PartyInput.cs`). All game types for this slice stay in `GamePartyApi.cs`; item pictures are in `src/Plugin/Icons/`.

**State on 2026-12-06:** written and compiled against the real game files (build 24911282), 0 errors. Every game call is a direct, compile-checked call, so names and parameter types are confirmed; **behaviour has not run inside the game yet.** `docs/experiments/s15-party-and-bag.md` is the one play session that settles it.

## How to call it

Unity main thread only. Nothing throws. `GamePartyApi` is `internal static`; `PartyProbe` (a component on the plugin's host object) exposes the same four calls as public instance methods.

```csharp
bool GamePartyApi.TryReadParty(out PartySnapshot snap, out string error);
bool GamePartyApi.TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error);
bool GamePartyApi.TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error);
bool GamePartyApi.TryUnequipToBag(uint heroId, string what /* "trinket" | "combat" */, int slot, out string error);
string GamePartyApi.LastActionNote;   // what the last successful action did, for the log
```

- `error` is a plain sentence fit to show a player ("The bag is full", "That skill is locked and cannot be changed", "In a fight").
- Each action checks everything first and changes nothing when a check fails. Two exceptions are spelled out under "Replace" below.
- `TryReadParty` is meant to be called about once a second. Names and descriptions are looked up once per id and remembered; skill descriptions are forgotten after any successful change.
- `PartySnapshot.cs` has no game or Unity types, so it can be linked into the test project like `CombatSnapshot.cs`.

## Read model (`PartySnapshot`) and where each value comes from

| Field | Game member |
|---|---|
| `ManageOpen`, `SkillsOpen`, `ItemsOpen`, `ManageWhy`, `ItemsWhy`, `GameMode`, `GameType` | See "When changes are allowed" |
| `Heroes` (order as the game returns it) | `GameTypeMgr.RosterManager.GetPartyActors()` |
| hero `Id`, `DataId`, `Name`, `ClassName`, `Alive`, `Position`, `Hp`, `HpMax`, `Stress` | `ActorInstance.ActorGuid`, `ActorDataId`, `ActorName`, `ActorDescription.GetClassName`, `IsLiving`, `TeamPosition`, `HpRounded`, `CurrentHpMax`, `GetIsStressEnabled` + `Stress` |
| `PathName` | `ActorPathDescription.GetNameString(actor.ActorDataPath, actor.ActorDataClass.m_LocalizationGender, false)` |
| `Stats`: `speed` | `actor.GetClampedStatValue(ActorStatType.SPEED)` |
| `Stats`: `resist.<kind>` | kinds from `actor.GetSubstatKeys(ActorStatType.RESISTANCE)`; `Raw` from `GetClampedStatValue(RESISTANCE, kind)`; `Value` is the game's own wording from `ActorDescription.GetActorStatTypeString(actor, RESISTANCE, true, kind)` |
| `Quirks` | `actor.QuirkContainer.GetInstances()` (hidden ones skipped); `Definition.Id`, `IsPositive`; `QuirkDescription.GetNameString(def, actor, false)`, `GetDescriptionString(def, actor)` |
| `Skills` (all the hero has) | `actor.GetUnlockedCharacterSheetCombatSkillIds()` (the list the native sheet shows) |
| skill `Equipped` | `actor.GetEquippedCharacterSheetCombatSkillIds()` |
| skill `Mastered` | `actor.GetUpgradedCombatSkillIds()` or `SkillInstance.GetIsUpgraded()` |
| skill `Locked` | `!actor.GetCombatSkillInstance(id).GetCanChangeEquip(heroId, !equipped)` (the test the game's own equip method makes) |
| skill `Name`, `Description` | `SkillDescription.GetNameText(id)`; `SkillDescription.GetResultStringsByTargetType(skillData, false, heroId)` joined with "; " (the call the skill tooltip uses), skill data from `Library<string, ActorDataSkill>` |
| `SkillSlots` | `actor.ActorDataClass.m_EquippedCombatSkillLimit` |
| `TrinketSlots`, `Trinkets[]` (null = empty) | `actor.GetTrinketInventory()`: `GetNumberOfTotalSlots()`, `GetItemOrDefault(i)` |
| `CombatSlots`, `CombatItems[]`, `CombatItem` (first slot) | `actor.GetCombatSkillInventory()`, same calls |
| item `CannotUnequip` | `ItemDefinition.m_IsUnequipInvalid` |
| `Bag.Capacity`, `Bag.Used` | `GameTypeMgr.PlayerInventory.InventoryLimit`, `.GetNumberOfFilledSlots()` (the two numbers the game's slot counter shows) |
| `Bag.Items` | `PlayerInventory.GetItems()`, valid entries only (`ItemUtils.IsValid`) |
| item `Key` | bag: `<slot index>:<item id>`; hero: `t<slot>:<id>` or `c<slot>:<id>` |
| item `Id`, `Quantity`, `Kind` | `ItemDefinition.m_id`, `GetQty()`, `ItemDefinition.m_type` (TRINKET = trinket, COMBAT = combat, REST = inn, STAGE_COACH_UPGRADE = stagecoach, anything else = other) |
| item `Name`, `Description` | `ItemDescription.GetTitle(def, 1)`; `ItemDescription.GetDescription(item, true, false, false, true)` (tooltip text without title, sell and discard lines) |
| item `UsableBy` (bag trinkets and combat items) | per living party hero: trinket `TrinketItemInventory.GetIsItemEquipType(def) && GetCanEquip(def, true, true)`; combat `def.IsUsedInCombat() && CombatItemInventory.GetCanEquip(def)`. Slot room is not part of it. |
| `Bag.Currencies` | bag entries whose type is `ItemType.CURRENCY`, summed per id |

All text is plain: picture tags become `[name]`, other markup is removed, whitespace collapsed, at most 300 characters.

### Protocol version 2 fields this cannot fill yet

- **Mastery points and candles** as currencies: only currencies that are items in the bag are listed (relics, baubles and whatever else the run holds as an item). Mastery points and candles are not bag items in the signatures read; where they live was not looked up. F4 in the game shows exactly what does come through.
- **`stats`** has speed and resistances only. Health and stress are top-level hero fields. Damage and crit belong to skills, not the hero.
- **Whether currencies use bag slots** is unknown, so `Used`/`Capacity` are reported exactly as the game counts them and currencies are simply left out of `Items`.
- **Icons** are not part of the snapshot. The view builder adds `icon` when `IconStore.Has("item/<safe id>")`, the same way as for skills (`IconStore.Key("item", id)`; kind constant `IconHarvester.Item`).

## When changes are allowed

Decided from the game state the native screens themselves test (found by call-site scan):

- The native skill button (`CharacterSheetSkillButtonBhv.OnClick`) tests `GameModeMgr` for `COMBAT`.
- The native trinket and combat item slots (`TrinketInventoryItemBhv` / `CombatInventoryItemBhv` `.AcceptsItem`, `.OnTryAutoTransfer`, `.CanOpenPlayerInventory`) test `COMBAT`, `HERO_SELECT`, `ALTAR_OF_HOPE`, and the story, inn-storage and hero-replacement screens.

This adapter is deliberately stricter:

| Situation | Result |
|---|---|
| No run, or `GameTypeMgr.IsGameTypeStarted` false | closed: "No expedition is running" |
| Game type `KINGDOM` | closed: "Kingdoms mode is not supported" (its inn-storage rules are not handled) |
| Battle state not `INACTIVE`, or game mode `COMBAT` | closed: "In a fight" |
| Game mode other than `DRIVING` or `INN` | closed: "Not available right now (game mode X)" |
| `DRIVING` or `INN` | `SkillsOpen = true`, `ItemsOpen = true` |
| ... and a story screen, the inn storage, or the hero-replacement screen is up (`CommonUiBhv.IsStoryScreenActive`, `IsInnStorageActive`, `IsInnHeroReplacementScreenActive()`) | `ItemsOpen = false` with `ItemsWhy`; skills stay open |

`ManageOpen` equals `SkillsOpen`. `ManageWhy` carries the reason for whatever is closed. Every action re-checks the gate itself, so a stale view cannot slip a change into a fight.

## Actions

### `TrySetSkillEquipped`

Checks: skills open; hero in the party and alive; the skill is on the hero's sheet list; it is not already in the asked state; `SkillInstance.GetCanChangeEquip` allows it; for equip, fewer than `SkillSlots` equipped (heroes with more than one form skip this count, because the game counts per form; the game decides and the result is checked).

Does: `actor.SetCombatSkillEquipped(skillId, equipped, refreshStats: true)`, the call `CharacterSheetSkillButtonBhv.OnClick` makes. Then confirms with `actor.GetCombatSkillEquipped(skillId)`; if the game did not take it, returns false.

Native screen: the game method itself raises `EventActorChangeSkillEquipped`, which the native skill buttons listen to. Nothing extra is raised.

### `TryUnequipToBag`

Checks: items open; hero; `what` is `trinket` or `combat`; slot exists and holds an item; `m_IsUnequipInvalid` is false; `PlayerInventory.CanAdd(def, qty)`.

Does: `heroInventory.TakeItemQty(slot, qty)` then `PlayerInventory.AddItems(def, qty, false)`: the calls `TrinketInventoryItemBhv.OnTryAutoTransfer` / `CombatInventoryItemBhv.OnTryAutoTransfer` make when the slot is clicked. Confirms the bag count went up by `qty`.

### `TryEquipFromBag`

Checks: items open; hero; `bagKey` still names that item in that bag slot (otherwise "no longer in that bag slot"); kind is trinket or combat; the game says this hero may use it (same test as `UsableBy`); slot exists if given.

- **Trinket, free slot:** `dest.CanAdd(def, 1)`; then `bag.TakeItemQty(index, 1)` and `trinketInventory.AddItems(def, 1, false)`, the calls `PlayerInventoryItemBhv.TryAutoTransferTrinket` makes. The game puts it in its first free slot; a named empty `slot` is not honoured as a position.
- **Combat item:** quantity from `combatInventory.GetPossibleQtyToAdd(def, stackQty)`; then `bag.TakeItemQty(index, qty)` and `actor.AddCombatSkillInventoryItem(def, qty)`, the calls `PlayerInventoryItemBhv.TryAutoTransferCombatItem` makes. With no `slot`, slot 0 is meant. The same item already in the slot is topped up.
- **Replace (named slot holds a different item):** the old item must be removable and `bag.CanAdd(old)` must be true (otherwise "The bag is full ..." and nothing happens). Then the old item goes to the bag exactly as in `TryUnequipToBag`, the wanted stack is found again in the bag, and the equip proceeds. A full bag therefore refuses a one-for-one swap that dragging on the Shared Screen would allow; the game's own swap call (`ItemInventory.SwapItems(source, sourceIndex, index, isPurchase)`) was left alone because its argument meaning cannot be confirmed without a test.
- The two cases that can end half done, both reported in `error` and `LastActionNote`: after the old item went back, the game no longer accepts the new one; or the count check after the move does not add up. Neither is expected.

Native screen, for both item actions: the inventories send their own quantity and slot events (`EventInventoryItemQtyChange`, `EventInventorySlotsChanged`), which the native slot containers, the character sheet and the slot counter listen to. On top, the adapter raises `EventInventoryItemSwapped.Trigger(def, from, to)`, the event the native drag-and-drop (`InventoryItemBhv.DefaultSwap`) raises (hero ribbon, slot counter, inventory screen), and calls `CommonUiBhv.TryRefreshPlayerInventory()` when the bag window is open.

No item effect is applied by this code. Stat changes come from the game's own inventories reacting to the move.

## Item pictures

`TryReadParty` hands every item id it saw (bag, equipped, currencies) to `IconHarvester.RequestItems`. The existing harvester looks for them under the same budget as other icons (2 lookups per frame, none while an order is in flight), key `item/<id>`:

1. `ui:item-slot`: an item slot on screen showing that item, then the game's own `InventoryItemBhv.ItemImage`.
2. `data:loaded-prefab`: `InventoryUiUtils.IsItemIconLoaded(def)` then `GetItemIconPrefab(def)`, then the largest picture inside. If the game has not loaded the picture, the mod asks the game's own loader for it (`GameIconSources.LoadIcon`, one load per item) and answers "its icon prefab is being loaded".

**While a load we started is running, the harvester looks again every 0.15 s** (`LoadRetrySeconds`, for at most 8 s, `LoadWaitSeconds`; after that the usual 5 s and 30 s pace). Fixed 2026-12-21, version 1.0.3. Ashmata's report: "at the victory screen icons still load slowly and are left with just a letter". Cause, read from the game's log of that session: every new item's first look answered "its icon prefab is being loaded", which the harvester counted as a failure and waited the full 5 s (`RetrySeconds`) before looking again, although the load takes a few frames. So the spoils after every fight, and a shop's whole shelf, showed letters for five seconds or more. The log line `FAILED item/…` is no longer written for this case. Not yet measured in the game: how long a picture now takes to reach a phone.

Item art is a prefab, not a single sprite, so a picture is there at once only for items the game has already shown; others arrive a moment later. Existing skill and portrait behaviour is unchanged. `IconHarvester.ReportItemsNow` (used by F4) logs every route for every item.

## Reflection

None for data or actions. `RunHookCheck` looks up member names once at startup and logs `hook check OK (N items)` or the missing names.

## Assumptions only a game run can confirm

1. Game mode is `DRIVING` on the road outside a fight, and something else on loot and result screens.
2. `SetCombatSkillEquipped(..., refreshStats: true)` behaves like the native click (the native call's third argument is a constant not visible in signatures).
3. `GetCanEquip(def, true, true)` is the right strictness for "this hero may use this trinket" (class rule and no duplicate).
4. Index `i` of `GetItems()` is the slot index `TakeItemQty(i, ...)` expects.
5. The resistance wording from the game reads well as a value; `Raw` is logged beside it.
6. `GetResultStringsByTargetType` gives a useful one-paragraph skill description.
7. The native screens redraw after a remote change (the reason for the events above).
8. `InventoryItemBhv.ItemImage` or the largest picture in the icon prefab is the item's picture, not a frame or glow.
9. Hero order from `GetPartyActors()`; `Position` is logged so rank order can be derived if needed.

## Risks

- A half-done replace (above). Kept to cases where the game changes its mind between two calls.
- The gate is stricter than the game (loot screen, embark and results are closed). Easy to widen once the mode names are seen in a log.
- Text caches hold item and quirk wording per id for the session; a description that depends on run state would go stale.
- A game update that renames a member breaks the build, not the running plugin; the startup hook check names what moved.
