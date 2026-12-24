# Combat detail adapter: inspector, skill preview, fight feed and totals (game side)

> Since 1.0.4 the experiment components (`*Probe.cs`, their hotkeys and `CombatFeed.cs`) are gone from the mod. Their calls went straight to the `Game…Api` classes; what had to keep running (guards, travel events, coach hold, start-up check in the log) is in `src/Plugin/Adapter/GameHooks.cs`. Where this page names a probe, read the API class.

Code: `src/Plugin/Adapter/CombatDetail/` (`GameCombatDetailApi.cs`, `CombatFeed.cs`, `CombatDetailModels.cs`, `CombatDetailProbe.cs`, `DetailInput.cs`). Game types stay in `GameCombatDetailApi.cs` and `CombatFeed.cs`; `CombatDetailModels.cs` has no game or Unity types.

**State on 2026-12-06:** written and compiled against the real game files (build 24911282), 0 errors, 0 warnings. Every game call is a direct, compile-checked call, so names and types are confirmed. **Nothing here has run inside the game yet.** Tester steps: `docs/experiments/s17-combat-detail.md`.

**Read-only.** This slice raises no game event, selects nothing, and changes no game or UI state. It only reads public members and listens to events.

**Not wired in yet.** One line has to be added to `Plugin.cs` (see "What the owner of `Plugin.cs` must add").

## How to call it

Unity main thread only. Nothing throws. `CombatDetailProbe` (a component on the plugin's host object) is the public surface:

```csharp
bool TryReadActorDetail(uint actorId, out ActorDetail detail, out string error);
bool TryReadAllActorDetails(out List<ActorDetail> details, out string error);       // every actor in the fight
bool TryPreview(uint actorId, string skillId, uint targetId, out SkillPreview preview, out string error);
bool TryPreviewAll(uint actorId, out SkillPreviewBatch batch, out string error);    // acting hero only, 2 ms budget
List<FeedEntry> GetFeedSince(long lastId);   // oldest first; ids only go up; last 100 kept
long LastFeedId;
FightTally GetTally();
```

`GameCombatDetailApi` (internal static) has the same reads plus `TryPreviewAll(actorId, budgetMs, …)` (0 = no limit).

## 1. Actor detail (`ActorDetail`)

Modelled on the game's own enemy inspect view (`AcademicViewUiBhv.Populate`) and the enemy bar (`CombatInterfaceBarUiBhv.SetEnemyStatsFromTarget`); the members each of them reads were listed with the signature tool's call-site scan and the same ones are used here.

| Field | Game member |
|---|---|
| `Id`, `DataId`, `Name`, `ClassName`, `Team`, `IsHero` | `ActorInstance.ActorGuid`, `ActorDataId`, `ActorName`, `ActorDescription.GetClassName`, `TeamIndex`, `IsInParty` |
| `Rank`, `Ranks`, `Size` | `GetIsRankSet`, `GetFrontRank`, `GetBackRank`, `Size` (rank numbers exactly as the game gives them) |
| `Hp`, `HpMax` | `DisplayedHp`, `DisplayedHpMax` (what the native bars read) |
| `Stress`, `StressMax` (heroes only) | `GetIsStressEnabled`, `Stress`, `StressMax` |
| `DeathsDoor`, `Alive`, `Corpse` | `GetIsStatusActive(ActorStatusType.DEATHS_DOOR)`, `IsLiving`, `ActorDataClass.ContainsTag(CommonActorTags.TAG_CORPSE)` |
| `Speed` | `GetClampedStatValue(ActorStatType.SPEED)` |
| `Resistances` | `GetSubstatKeys(RESISTANCE)`, `GetClampedStatValue(RESISTANCE, key)`, text from `ActorDescription.GetActorStatTypeString` (same as the party sheet) |
| `Tokens` (stacked by id) | `TokenContainer.GetVisibleInstances()`, skipping `IsHidden`; name `TokenDescription.GetUnglyphedNameString`, text `TokenDescription.GetDescription(def)`, `IsPositive`, `IsNegative` |
| `Dots` (one line per kind) | `DotContainer.GetVisibleInstances()`; kind `DotDefinition.m_Type`; amount = sum of `DotDescription.GetDotMagnitude`; turns = longest `GetDurationAmount()`; name `GetUnglyphedName`; text `GetDescriptionWithDuration`; `IsHoT` |
| `Buffs`, `Debuffs` | `BuffContainer.GetVisibleInstances()`, only `m_IsVisible` and `IsEligibleToShowAsBuffCombatUi` / `…DebuffCombatUi`; text `BuffDescription.GetDescriptionWithDuration` |
| `Skills` (enemies only) | `GetEquippedCombatSkillIds` for `TURN`, `START_ROUND`, `END_ROUND`; kept only if `m_IsTokenViewVisible` and not pass, move or item; variants (`MatchingSkillIds`) listed once; text `SkillDescription.GetTokensAndDotsByTargetType` and `GetTokenIgnoreDescriptions` |

Fairness, as built:
- Hidden tokens, hidden DOTs and invisible buffs are skipped.
- **An enemy skill the player has not seen yet** (`PlayerCollectionMgr.SaveInstance.HasSeenSkill(id)` false, the same test the native view passes to its skill rows) is returned with `Seen = false` and **no id, name or text**. If the collection cannot be read, every skill is treated as unseen.
- Enemy skill lines carry no damage numbers, because the native enemy view's skill rows do not ask for them.
- Buffs that are not drawn as a buff or debuff icon in the fight (trinket, path and quirk stat changes) are left out; they are on the character sheet (`docs/party-adapter.md`).

Cost: text is looked up once per id and remembered (cleared at the start of each fight). The probe logs the first and the repeat cost of reading every actor.

## 2. Skill preview (`SkillPreview`)

`Source = "live"`: the numbers come from `QuerySkillPreview.Trigger(actorId, skillId, targetId)`, the same query the native skill bar makes when the mouse rests on a target (`CombatInterfaceBarUiBhv.SetStatPreviews`). `Source = "static"`: only the skill's tooltip text is available.

**Is the live preview side-effect free? Yes, as far as signatures and call sites can show:**
- The only listener for `QuerySkillPreview` in the whole assembly is `SkillCalculation.HandleQuerySkillPreview`.
- That handler references only: the query's own fields, `SkillCalculation.Input`'s constructor, a dictionary lookup in `m_PotentialResults`, the result's `ActorResults` / `PreviewOnlyActorResults` / `AffinityTickTriggerInstance` getters, and `List.Add` on the query's own list. No event trigger, no selection call, no container call.
- `m_PotentialResults` is filled earlier by the game itself, when it works out the acting hero's legal skills (`HandleEventActorControllerCalculatedValidSkills`), for every legal skill/target pair. So the preview is a table lookup, which is also why it is cheap.
- The native UI calls that trigger the highlights (`EventHighlightActorTrayToken`, `EventGuardingActorHighlight`, `EventActorHealthHealPreview`) live in the UI method, not in the query. This adapter does not call them.
- The scan follows direct references one level deep. An in-game check (step 6 of the tester steps: nothing on screen changes when Shift+F2 is pressed) closes the gap.

Consequence: live numbers exist **only for the acting hero's currently legal skill/target pairs**. Anything else (another hero, an unusable skill, an illegal target) comes back `static`. Nothing is selected to force a live preview.

| Field | Source |
|---|---|
| `Main` / `Others` parts: `HitShown`, `HitPercent`, `DamageShown`, `DamageLow`-`DamageHigh`, `CritShown`, `CritPercent`, `CritDamage` | `SkillPreview.m_IsToHitValid`, `m_ToHitChance`, `m_IsDamageValid`, `m_DamageLow`, `m_DamageHigh`, `m_IsCritValid`, `m_CritChance`, `m_CritDamage` |
| `HealShown`, `HealLow`-`HealHigh` | `m_IsHealValid` and not `m_HideHealPreview`; `m_TargetHealthHealBase`, base + `m_TargetHealthHealRange` |
| `PerformerTokensUsed`, `TargetTokensUsed`, `GuardTokensUsed`, `TargetTokensRemoved` (display names) | `PerformerAttemptedTokenConsumeIds`, `TargetAttemptedTokenConsumeIds`, `GuardAttemptedTokenConsumeIds`, `TargetTokenRemoveIds` (the tokens the native preview highlights: Dodge, Block, Blind, Crit and so on) |
| `TargetResists` | `TargetResists` with `TargetResistanceStatValues` (the resistances the native bar highlights for this skill) |
| `GuardedById`, `GuardedByName` | `m_GuardingActorGuid` |
| `WillBeRiposted` | a part of kind `riposte` is present (`ResultType.RIPOSTE_TARGET`) |
| part `Kind` | `m_ResultType`: `target`, `riposte`, `actout`, `additional` |
| `EffectLines` | `SkillDescription.GetResultStringsByTargetType(skill, false, actorId)`: the tooltip's lines, including movement, tokens and DOTs |
| `StaticDamageCrit` | `SkillDescription.GetDamageCritString(skill)` |
| `IsFreeAction`, `IsFriendly`, `Cooldown` | `ActorDataSkill.m_IsFreeAction`, `m_IsFriendly`, `m_Cooldown` |
| `CooldownLeft`, `UsesLeft`, `ItemCount` | `ActorInstance.GetRemainingSkillCooldown`, `GetRemainingSkillLimitUses` (when `m_Limit > 0`), `GetItemCountFromSkillId` (item skills) |
| `LaunchRanks`, `TargetRanks` | `SkillDescription.TryGetRankInfo(skill, 4, …)` |

DD2 has no accuracy stat: a hit chance appears only when a token makes the hit uncertain, so `HitShown` is usually false. How the native preview shows "blocked" or "dodge" is by highlighting the token; here that is the token's name in `TargetTokensUsed`.

`TryPreviewAll` walks `Controller.GetValidSkillTargetEntries()` of the acting actor and stops when 2 ms are used up (`Partial = true`, `Skipped` counts the rest). The first call in a fight pays for the text lookups and may go partial; later calls should fit.

## 3. Fight feed (`FeedEntry`)

`CombatFeed` listens (lowest priority) and never raises anything.

| Entry `Kind` | Event | What is read |
|---|---|---|
| `skill` | `EventSkillFinalizeResults` | `PerformerGuid`, `SkillId`, each `ActorResults` item: `m_Type`, `m_TargetActorGuid`, `m_PerformerActorGuid`, `IsMiss`, `IsDodge`, `IsBlocked`, `IsCrit`, `IsHit`, `IsDamaging`, `HealthDamage`, `IsHealthHeal`, `IsHealthHealCrit`, `HealthHeal`, `StressDamage`, `StressHeal`, `IsKill`, `IsEnteringDeathsDoor`; plus `RiposteResult` |
| `pass` | same, when the skill is the pass skill | |
| tokens on a `skill` entry | `EventTokenAdded` (only `m_IsUiValid`), `EventTokenRemoved` | attached to the target's row, or to a `self` row for the performer |
| `dot` | `EventDotApplied` | `m_actorGuid`, `m_dotType`, `EffectApplyCombinedResult.HealthChange`, `StressChange`, `IsHeal` |
| `death` | `EventActorDeath` | `m_DyingActorGuid`, `m_KillingActorGuids` |
| `deathsdoor-survived` | `EventActorSurviveDeathsDoor` | `m_ActorGuid` |
| `meltdown` / `resolute` | `EventActorOverstress` | `m_OverstressDefinition.IsPositive`, `m_Id` |
| `actout` | `EventActOutApplied` | performer, target, `m_SourceActOut.Definition.m_DisplayType` / `m_Id` |
| `reinforcement` | `EventSummonProcessed`, and every turn start | new non-hero ids in `QueryCurrentActors` compared with the ids known at the first turn |
| `damage`, `heal`, `stress` | `EventActorHealthDamage`, `EventActorHealthHeal`, `EventStressDamage`, `EventStressHeal` | fallback for changes no skill and no DOT explains (waits 0.3 s to see whether a DOT tick claims it) |

Target `Outcome`: `hit`, `crit`, `miss`, `dodged`, `blocked`, `heal`, `crit-heal`, `effect`, `riposte`, `self`, `tick`, `death`, `survived`, `joined`.

How a skill entry is put together: the result event arrives before the game applies it, so the entry is **held back** while the tokens, deaths and Death's Door of that skill arrive, and is published (with its sentence) when the fight moves on (`START_TURN`, `IN_TURN_SELECT`, `END_TURN`, `AFTER_TURN`, `BEFORE_TURN`, `INACTIVE`), when the next skill result arrives, or after 4 s. Anything else that happens meanwhile is published right after it, in order. Published entries never change. Expect a skill to reach the feed roughly when its animation ends.

Not in the feed: tokens gained outside a skill (round-start tokens and the like), buffs applied, movement (the result object has a move amount but it was left out of this pass).

## 4. Totals (`FightTally`)

One `TallyLine` per actor (heroes first; enemies are kept too, `IsHero` tells them apart), for the current fight and for the run.

| Field | Counted from |
|---|---|
| `DamageDealt`, `HealingDone` | skill results (`HealthDamage`, `HealthHeal`), credited to the result's performer (the riposter for a riposte) |
| `Crits` | main-target results with `IsCrit` or `IsHealthHealCrit` |
| `Kills` | `EventActorDeath.m_KillingActorGuids` (so DOT kills count if the game credits them) |
| `DamageTaken` | every `EventActorHealthDamage`, whatever the cause |
| `StressTaken`, `StressHealed` | every `EventStressDamage` / `EventStressHeal` |
| `Turns` | every change to `START_TURN` for that actor |

Reset rules:
- **Fight totals** start from zero at every `EventBattleBegin`, including a fight loaded from a save (what happened before the save is not known).
- **Run totals** start from zero when the plugin starts and when the run id (`SaveUtils.GetRunGuid()`) is different at the start of a fight. They are not saved: quitting the game loses them.
- DOT damage is counted as taken by the victim but **not** credited as dealt by whoever applied it (the tick event does not name them).
- Damage and healing dealt are counted when the game finalises the result, a moment before it is applied.

## What the owner of `Plugin.cs` must add

```csharp
host.AddComponent<Adapter.CombatDetail.CombatDetailProbe>();
```

No new assembly reference is needed. No icon files were touched.

Follow-up for icons (not needed to compile): token pictures under keys `token/<id>` (the game's `ResourceDatabaseTokens` → `ResourceToken.m_TokenSprite`, the lookup the native view uses) and DOT pictures under `dot/<kind>` (`ResourceDot.m_DotSprite`). `TokenLine.Id` and `DotLine.Kind` are the ids to key on.

## Startup self-check and log lines

Prefix `[Dd2CouchCoopPlus][detail]`. At startup: `hook check OK (N items)` or `hook check: … MISSING: …`, then `ready. Keys: …`, then (once the game's event bus exists) `fight feed listening to game events`. Errors are logged once each as `error (logged once) in <where>: …`.

## Assumptions only a run in the game can confirm (riskiest first)

1. **Chances and resistances are fractions** (0.25 means 25%), so they are multiplied by 100. If the log shows `crit=500%(raw 5)`, they are already percentages. The raw value is logged next to each.
2. **Skill results at `EventSkillFinalizeResults` equal what is then applied** (damage after Block, heal amounts), and a riposte's result names the riposter as performer.
3. **Rounding**: numbers are rounded to the nearest whole, halves up. The native bar may round down in places, which would show as an off-by-one in a damage range.
4. **Heal range** is base to base + range.
5. **Event order**: the token, death and Death's Door events of a skill arrive before the fight moves to the next turn. If not, they are missing from that skill's sentence (the separate `death` entry still appears).
6. **`EventDotApplied` and the health event of the same tick are less than 0.3 s apart**; otherwise a tick also shows as a plain `damage` entry.
7. **Sign of DOT stress** (`StressChange` positive = stress gained) and that a DOT tick's `HealthChange` is the amount shown.
8. **Buff lines**: `GetDescriptionWithDuration` reads like the native buff tooltip, and the icon filter matches what the fight screen draws.
9. **Corpse tag** `corpse` marks corpses; `Size` is 2 for large enemies; rank numbers start where the native UI's do.
10. **`m_IsUiValid`** is the right test for "the player sees this token being added".
11. The live preview has no visible effect on the Shared Screen (expected from the scan; see section 2).
