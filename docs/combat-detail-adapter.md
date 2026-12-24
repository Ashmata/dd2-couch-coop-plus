# Combat detail adapter: inspector and skill preview (game side)

Code: `src/Plugin/Adapter/CombatDetail/` (`GameCombatDetailApi.cs`, `CombatDetailModels.cs`). Game types stay in `GameCombatDetailApi.cs`; `CombatDetailModels.cs` has no game or Unity types.

Written against the real game files (build 24911282). Every game call is a direct, compile-checked call, so names and types are confirmed by the compiler.

**Read-only.** This slice raises no game event, selects nothing, and changes no game or UI state. It only reads public members.

## How to call it

Unity main thread only. Nothing throws. `GameCombatDetailApi` (`internal static`) is the surface:

```csharp
bool GameCombatDetailApi.TryReadActorDetail(uint actorId, out ActorDetail detail, out string error);
bool GameCombatDetailApi.TryReadAllActorDetails(out List<ActorDetail> details, out string error);       // every actor in the fight
bool GameCombatDetailApi.TryPreview(uint actorId, string skillId, uint targetId, out SkillPreview preview, out string error);
bool GameCombatDetailApi.TryPreviewAll(uint actorId, out SkillPreviewBatch batch, out string error);    // acting hero only, 2 ms budget
```

`TryPreviewAll(actorId, budgetMs, …)` takes its own time budget (0 = no limit).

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

Cost: text is looked up once per id and remembered (cleared at the start of each fight).

## 2. Skill preview (`SkillPreview`)

`Source = "live"`: the numbers come from `QuerySkillPreview.Trigger(actorId, skillId, targetId)`, the same query the native skill bar makes when the mouse rests on a target (`CombatInterfaceBarUiBhv.SetStatPreviews`). `Source = "static"`: only the skill's tooltip text is available.

**Is the live preview side-effect free? Yes, as far as signatures and call sites can show:**
- The only listener for `QuerySkillPreview` in the whole assembly is `SkillCalculation.HandleQuerySkillPreview`.
- That handler references only: the query's own fields, `SkillCalculation.Input`'s constructor, a dictionary lookup in `m_PotentialResults`, the result's `ActorResults` / `PreviewOnlyActorResults` / `AffinityTickTriggerInstance` getters, and `List.Add` on the query's own list. No event trigger, no selection call, no container call.
- `m_PotentialResults` is filled earlier by the game itself, when it works out the acting hero's legal skills (`HandleEventActorControllerCalculatedValidSkills`), for every legal skill/target pair. So the preview is a table lookup, which is also why it is cheap.
- The native UI calls that trigger the highlights (`EventHighlightActorTrayToken`, `EventGuardingActorHighlight`, `EventActorHealthHealPreview`) live in the UI method, not in the query. This adapter does not call them.
- The scan follows direct references one level deep.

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

## Fight feed and totals

An earlier version of this slice also kept a fight feed and running totals per actor (`CombatFeed.cs`). That file left the mod in 1.0.4. The plain models `FeedEntry`, `FeedTarget`, `TallyLine` and `FightTally` are still in `CombatDetailModels.cs`, but nothing fills them. The fight log the phones show is written by `Adapter/GameHits.cs` and `Coop/HitLog.cs` (see `docs/inn-screens.md`).

## Startup self-check and log lines

Prefix `[Dd2CouchCoopPlus][detail]`. At startup: `hook check OK (N items)` or `hook check: … MISSING: …`. Errors are logged once each as `error (logged once) in <where>: …`.

## Assumptions

This list was written before the adapter first ran in the game. It is kept because these are the first things to look at when a game update changes how something behaves.

1. **Chances and resistances are fractions** (0.25 means 25%), so they are multiplied by 100. If a log line shows `crit=500%(raw 5)`, they are already percentages. The models keep the raw value beside each percentage.
2. **Rounding**: numbers are rounded to the nearest whole, halves up. The native bar may round down in places, which would show as an off-by-one in a damage range.
3. **Heal range** is base to base + range.
4. **Buff lines**: `GetDescriptionWithDuration` reads like the native buff tooltip, and the icon filter matches what the fight screen draws.
5. **Corpse tag** `corpse` marks corpses; `Size` is 2 for large enemies; rank numbers start where the native UI's do.
6. The live preview has no visible effect on the Shared Screen (expected from the scan; see section 2).
