using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Actor;
using Assets.Code.Actor.ActorController;
using Assets.Code.Actor.Events;
using Assets.Code.Combat;
using Assets.Code.Combat.Events;
using Assets.Code.Combat.Presentation.Queries;
using Assets.Code.Combat.Queries;
using Assets.Code.Events;
using Assets.Code.Game;
using Assets.Code.Library;
using Assets.Code.Skill;
using Assets.Code.Skill.Events;
using Assets.Code.UI.Queries;
using Assets.Code.Utils;
using Assets.Code.Utils.Serialization;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>
    /// The only place that talks to the game's combat code. Everything is a direct, compile-checked call to
    /// public game members; reflection is used only by <see cref="RunHookCheck"/> to report missing names.
    /// Must be called from Unity's main thread. Nothing here throws to the caller.
    /// </summary>
    internal static class GameCombatApi
    {
        private static readonly HashSet<string> s_loggedErrors = new HashSet<string>();

        // ---------------------------------------------------------------- read

        public static bool TryReadSnapshot(out CombatSnapshot snapshot, out string error)
        {
            snapshot = new CombatSnapshot();
            error = null;
            try
            {
                ReadSnapshotCore(snapshot);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryReadSnapshot", error);
                return false;
            }
        }

        private static void ReadSnapshotCore(CombatSnapshot s)
        {
            Soft(s, "gameMode", () => s.GameMode = ReadGameModeName());

            CombatBhv combat = GetCombat();
            if (combat == null)
            {
                s.BattleState = "(no CombatBhv)";
                return;
            }

            BattleState state = combat.CurrentBattleState;
            s.BattleState = StateName(state);
            s.IsSelectState = IsSelect(state);
            Soft(s, "battleRunning", () => s.IsBattleRunning = combat.IsBattleRunning);

            // The battle state machine is the authority: any state other than INACTIVE means a fight exists.
            // The game mode is recorded next to it as evidence rather than used as a gate.
            s.InCombat = state != null && !ReferenceEquals(state, BattleState.INACTIVE) && StateName(state) != NameOf(BattleState.INACTIVE);
            if (!s.InCombat) return;
            if (s.GameMode != null && s.GameMode != NameOf(GameModeType.COMBAT))
                s.Warnings.Add($"battle state is active but game mode is {s.GameMode}, not {NameOf(GameModeType.COMBAT)}");

            Soft(s, "round", () => { s.Round = combat.CurrentRound; s.Turn = combat.CurrentTurn; });
            Soft(s, "freeAction", () => s.IsInFreeAction = combat.IsInFreeAction);
            Soft(s, "presenting", () => { var q = QueryIsCombatPresenting.Trigger(); if (q != null) s.IsPresenting = q.m_IsCombatPresenting; });
            s.CurrentActorId = combat.GetCurrentActorGuid();

            Soft(s, "actors", () =>
            {
                var q = QueryCurrentActors.Trigger();
                var ids = q?.m_CurrentActorGuids;
                if (ids == null) { s.Warnings.Add("QueryCurrentActors returned no list"); return; }
                // Copy first: the game may reuse the list behind a query object.
                foreach (uint id in new List<uint>(ids))
                {
                    ActorInstance actor = FindActor(id);
                    if (actor == null) { s.Warnings.Add($"actor {id} is in the fight but not in the actor library"); continue; }
                    s.Actors.Add(ReadActor(actor));
                }
            });

            Soft(s, "turnOrder", () =>
            {
                var q = QueryTurnOrder.Trigger(true);
                if (q?.m_RemainingTurnOrder != null) s.TurnOrderIds.AddRange(q.m_RemainingTurnOrder);
            });

            ActorInstance current = s.CurrentActorId != LibraryActors.INVALID_ACTOR_GUID ? FindActor(s.CurrentActorId) : null;
            ActorControllerBase controller = current?.Controller;
            s.CurrentActorIsPlayerControlled = controller != null && controller.m_ActorControllerType == ActorControllerType.INPUT;
            if (s.CurrentActorIsPlayerControlled && s.IsSelectState)
                Soft(s, "skills", () => ReadSkills(current, controller, s.Skills));
        }

        private static ActorSnapshot ReadActor(ActorInstance actor)
        {
            var a = new ActorSnapshot { Id = actor.ActorGuid };
            Quiet(() => a.DataId = actor.ActorDataId);
            Quiet(() => a.ClassName = ActorDescription.GetClassName(actor));
            Quiet(() => a.Name = actor.ActorName);
            Quiet(() => a.Team = actor.TeamIndex);
            Quiet(() => a.Position = actor.TeamPosition);
            Quiet(() => a.Rank = actor.GetIsRankSet() ? actor.GetFrontRank() : -1);
            Quiet(() => a.Size = Math.Max(1, Math.Min(4, actor.Size)));
            Quiet(() => a.Alive = actor.IsLiving);
            Quiet(() => { a.Hp = actor.HpRounded; a.HpMax = actor.CurrentHpMax; });
            Quiet(() => { if (actor.GetIsStressEnabled()) a.Stress = actor.Stress; });
            Quiet(() => a.InParty = actor.IsInParty);
            Quiet(() => a.Controller = actor.Controller != null ? actor.Controller.m_ActorControllerType.ToString() : "none");
            return a;
        }

        private static void ReadSkills(ActorInstance actor, ActorControllerBase controller, List<SkillSnapshot> into)
        {
            var entries = controller.GetValidSkillTargetEntries();
            if (entries == null) return;
            SkillKinds kinds = ReadSkillKinds(actor, controller);
            for (int i = 0; i < entries.Count; i++)
            {
                SkillTargetEntry e = entries[i];
                if (e == null) continue;
                var sk = new SkillSnapshot { SkillId = e.m_SkillId, Forced = e.m_IsForcedSkill, Valid = e.IsValid };
                Quiet(() => sk.Validity = e.ValidityType?.GetName());
                if (e.m_ValidTargetActorGuids != null) sk.TargetIds.AddRange(e.m_ValidTargetActorGuids);
                sk.IsPass = kinds.Pass.Contains(sk.SkillId);
                sk.IsMove = kinds.Move.Contains(sk.SkillId);
                sk.IsCombatItem = kinds.Item.Contains(sk.SkillId);
                Quiet(() => sk.DisplayName = SkillDescription.GetNameText(sk.SkillId));
                into.Add(sk);
            }
        }

        private sealed class SkillKinds
        {
            public readonly HashSet<string> Pass = new HashSet<string>();
            public readonly HashSet<string> Move = new HashSet<string>();
            public readonly HashSet<string> Item = new HashSet<string>();
        }

        /// <summary>
        /// Works out which skill ids are the hero's pass, move and combat-item skills without loading skill data:
        /// asks the hero for its equipped skill ids with and without move/pass included and compares the lists.
        /// </summary>
        private static SkillKinds ReadSkillKinds(ActorInstance actor, ActorControllerBase controller)
        {
            var kinds = new SkillKinds();
            Quiet(() =>
            {
                SkillType type = controller.GetCurrentTurnType()?.m_SkillType ?? SkillType.TURN;
                // Each result is copied before the next call in case the game hands back a shared list.
                var plain = ToSet(actor.GetEquippedCombatSkillIds(type, false, false));
                var withMove = ToSet(actor.GetEquippedCombatSkillIds(type, true, false));
                var withPass = ToSet(actor.GetEquippedCombatSkillIds(type, false, true));
                withMove.ExceptWith(plain);
                withPass.ExceptWith(plain);
                kinds.Move.UnionWith(withMove);
                kinds.Pass.UnionWith(withPass);
            });
            Quiet(() => kinds.Item.UnionWith(ToSet(actor.GetCombatSkillInventoryIds())));
            return kinds;
        }

        /// <summary>Flags of the skill the game currently has selected for this actor (read straight from skill data).</summary>
        public static string DescribeSelectedSkill(uint actorId)
        {
            try
            {
                ActorInstance actor = FindActor(actorId);
                if (actor == null) return "(actor not found)";
                ActorDataSkill skill = actor.GetSelectedSkill();
                if (skill == null) return "(no skill selected)";
                string tags = skill.m_Tags != null ? string.Join("|", skill.m_Tags) : "";
                return $"id={skill.Id} isPass={skill.IsPassSkill} isMove={skill.IsMoveSkill} isItem={skill.IsItemSkill} " +
                       $"freeAction={skill.m_IsFreeAction} friendly={skill.m_IsFriendly} tags=[{tags}]";
            }
            catch (Exception e) { return "(error: " + Describe(e) + ")"; }
        }

        /// <summary>All actors the game currently holds (party heroes included), for the save/reload id comparison.</summary>
        public static bool TryReadAllActors(out List<ActorSnapshot> actors, out string runId, out string error)
        {
            actors = new List<ActorSnapshot>();
            runId = null;
            error = null;
            try
            {
                try { runId = SaveUtils.GetRunGuid().ToString(); }
                catch (Exception e) { runId = "(unavailable: " + e.GetType().Name + ")"; }

                Library<uint, ActorInstance> lib = GetActorLibrary();
                if (lib == null) { error = "actor library not loaded yet (still on the main menu?)"; return false; }
                var all = lib.GetLibraryElements();
                if (all != null)
                    for (int i = 0; i < all.Count; i++)
                        if (all[i] != null) actors.Add(ReadActor(all[i]));
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryReadAllActors", error);
                return false;
            }
        }

        // ---------------------------------------------------------------- act

        /// <summary>Skill-data flags of the skill most recently accepted by the game in <see cref="TryUseSkill"/> (evidence only).</summary>
        public static string LastSelectedSkillInfo { get; private set; }

        /// <summary>
        /// Asks the game to perform one skill the same way its own skill bar does: raise "skill selected",
        /// check the game accepted it, then raise "target picked". Does nothing unless every check passes.
        /// </summary>
        public static bool TryUseSkill(uint actorId, string skillId, uint targetId, out string error)
        {
            error = null;
            LastSelectedSkillInfo = null;
            try
            {
                if (!ValidateTurn(actorId, out ActorInstance actor, out ActorControllerBase controller, out error)) return false;
                if (string.IsNullOrEmpty(skillId)) { error = "no skill id given"; return false; }
                if (!controller.GetIsValidSkill(skillId)) { error = $"skill '{skillId}' is not usable by actor {actorId} right now"; return false; }
                if (!controller.GetIsValidSkillTarget(skillId, targetId)) { error = $"actor {targetId} is not a legal target for '{skillId}'"; return false; }
                if (!EntryAllows(controller, skillId, targetId)) { error = $"'{skillId}' -> {targetId} is not in the game's legal skill/target list"; return false; }

                // It may be selected already: the player looked at it on a controller (TryHighlightSkill) or the host clicked it.
                if (!string.Equals(actor.GetSelectedSkillId(), skillId, StringComparison.Ordinal))
                    EventSkillSelectionChanged.Trigger(true, actorId, skillId, true, false);
                string selected = actor.GetSelectedSkillId();
                if (!string.Equals(selected, skillId, StringComparison.Ordinal))
                {
                    error = $"the game did not accept the skill selection (asked '{skillId}', game has '{selected ?? "null"}'); target was NOT sent";
                    return false;
                }
                // Captured here because the game may clear the selection as soon as the target is sent.
                LastSelectedSkillInfo = DescribeSelectedSkill(actorId);
                EventSelectActor.Trigger(targetId, true);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryUseSkill", error);
                return false;
            }
        }

        private static Assets.Code.UI.CombatActorHitboxBhv s_hovered;

        /// <summary>Rests the "mouse" on an actor in the fight (same handler as the real one), so the Shared Screen shows the preview for it. 0 = take it off.</summary>
        public static bool TryHoverActor(uint targetId, out string error)
        {
            error = null;
            try
            {
                var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
                Assets.Code.UI.CombatActorHitboxBhv old = s_hovered;
                s_hovered = null;
                if (old != null) old.OnPointerExit(pointer);
                if (targetId == 0) return true;
                // A scene search, but only when a player taps a target.
                foreach (Assets.Code.UI.CombatActorHitboxBhv box in UnityEngine.Object.FindObjectsOfType<Assets.Code.UI.CombatActorHitboxBhv>())
                {
                    ActorBhv actor = box == null ? null : s_hitboxActor.GetValue(box) as ActorBhv;
                    if (actor == null || actor.GetActorGuid() != targetId) continue;
                    box.OnPointerEnter(pointer);
                    s_hovered = box;
                    return true;
                }
                error = "that target is not on screen";
                return false;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryHoverActor", error);
                return false;
            }
        }

        private static readonly System.Reflection.FieldInfo s_hitboxActor = typeof(Assets.Code.UI.CombatActorHitboxBhv).GetField("m_CachedActorBhv",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        /// <summary>
        /// The first half of <see cref="TryUseSkill"/> only: raises "skill selected" so the Shared Screen names the skill and
        /// marks who it can reach. No target is sent, so nothing is used. Pass is never selected this way.
        /// </summary>
        public static bool TryHighlightSkill(uint actorId, string skillId, out string error)
        {
            error = null;
            try
            {
                if (!ValidateTurn(actorId, out ActorInstance actor, out ActorControllerBase controller, out error)) return false;
                if (string.IsNullOrEmpty(skillId) || !controller.GetIsValidSkill(skillId)) { error = "that skill is not usable right now"; return false; }
                if (ReadSkillKinds(actor, controller).Pass.Contains(skillId)) { error = "pass is not highlighted"; return false; }
                if (!string.Equals(actor.GetSelectedSkillId(), skillId, StringComparison.Ordinal))
                    EventSkillSelectionChanged.Trigger(true, actorId, skillId, true, false);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryHighlightSkill", error);
                return false;
            }
        }

        /// <summary>The skill selected on the Shared Screen for the hero whose turn it is; "" = none, null = cannot tell right now.</summary>
        public static string SelectedSkill(uint actorId)
        {
            try { return ValidateTurn(actorId, out ActorInstance actor, out _, out _) ? actor.GetSelectedSkillId() ?? "" : null; }
            catch (Exception e) { LogErrorOnce("SelectedSkill", Describe(e)); return null; }
        }

        /// <summary>
        /// Passes the turn. Preferred route is the hero's own pass skill (so game rules that forbid passing still apply).
        /// Only if no pass skill can be identified at all does it fall back to the game's "battle pass" event.
        /// </summary>
        public static bool TryPass(uint actorId, out string error) => TryPass(actorId, out error, out _);

        public static bool TryPass(uint actorId, out string error, out string route)
        {
            error = null;
            route = null;
            try
            {
                if (!ValidateTurn(actorId, out ActorInstance actor, out ActorControllerBase controller, out error)) return false;

                SkillKinds kinds = ReadSkillKinds(actor, controller);
                if (kinds.Pass.Count > 0)
                {
                    var entries = controller.GetValidSkillTargetEntries();
                    for (int i = 0; entries != null && i < entries.Count; i++)
                    {
                        SkillTargetEntry e = entries[i];
                        if (e == null || !kinds.Pass.Contains(e.m_SkillId) || !e.IsValid) continue;
                        var targets = e.m_ValidTargetActorGuids;
                        if (targets == null || targets.Count == 0) continue;
                        uint target = Contains(targets, actorId) ? actorId : targets[0];
                        route = $"pass skill '{e.m_SkillId}' on {target}";
                        return TryUseSkill(actorId, e.m_SkillId, target, out error);
                    }
                    error = "this hero has a pass skill but the game says it is not usable right now (passing may be blocked)";
                    return false;
                }

                route = "EventBattlePass fallback (no pass skill could be identified)";
                EventBattlePass.Trigger(actorId);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryPass", error);
                return false;
            }
        }

        private static bool ValidateTurn(uint actorId, out ActorInstance actor, out ActorControllerBase controller, out string error)
        {
            actor = null;
            controller = null;
            error = null;
            CombatBhv combat = GetCombat();
            if (combat == null) { error = "not in combat (no combat object)"; return false; }
            BattleState state = combat.CurrentBattleState;
            if (!IsSelect(state)) { error = $"the game is not waiting for a choice (battle state {StateName(state)})"; return false; }
            if (actorId == LibraryActors.INVALID_ACTOR_GUID) { error = "no actor id given"; return false; }
            uint current = combat.GetCurrentActorGuid();
            if (current != actorId) { error = $"actor {actorId} is not the one acting (current is {current})"; return false; }
            actor = FindActor(actorId);
            if (actor == null) { error = $"actor {actorId} not found"; return false; }
            if (!actor.IsLiving) { error = $"actor {actorId} is not alive"; return false; }
            controller = actor.Controller;
            if (controller == null || controller.m_ActorControllerType != ActorControllerType.INPUT)
            {
                error = $"actor {actorId} is not player controlled";
                return false;
            }
            return true;
        }

        private static bool EntryAllows(ActorControllerBase controller, string skillId, uint targetId)
        {
            var entries = controller.GetValidSkillTargetEntries();
            for (int i = 0; entries != null && i < entries.Count; i++)
            {
                SkillTargetEntry e = entries[i];
                if (e != null && e.IsValid && e.m_SkillId == skillId && Contains(e.m_ValidTargetActorGuids, targetId)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- events

        public static bool EventBusReady()
        {
            try { return Singleton<EventManager>.HasInstance(); }
            catch (Exception e) { LogErrorOnce("EventBusReady", Describe(e)); return false; }
        }

        public static string PollBattleStateName()
        {
            try
            {
                CombatBhv combat = GetCombat();
                return combat == null ? null : StateName(combat.CurrentBattleState);
            }
            catch (Exception e) { LogErrorOnce("PollBattleStateName", Describe(e)); return null; }
        }

        public static bool IsSelectStateName(string name) => name != null && name == NameOf(BattleState.IN_TURN_SELECT);

        /// <summary>Game-event subscriptions for the probe. Callbacks get plain values only.</summary>
        public sealed class Listeners
        {
            public Action<string, string, uint, int> StateChangedCb; // from, to, current actor id, team index
            public Action<int, bool> BeginCb;                         // battle index, loaded from save
            public Action<string> ResultCb;                           // one-line description
            public Action<int> RoundCb;
            public Action<uint, string, string> FinalizedCb;           // performer id, skill id, target ids
            public Action<string> InputCb;                      // SKILL_SELECT / ACTOR_SELECT

            private Action<EventBattleStateChanged> _state;
            private Action<EventBattleBegin> _begin;
            private Action<EventBattleResult> _result;
            private Action<EventBattleStartRound> _round;
            private Action<EventSkillFinalizeResults> _final;
            private Action<EventCombatInputStateChanged> _input;

            private object _bus; // the game's event bus we listen on; a new one means listening again

            public bool Subscribed
            {
                get
                {
                    try { return _bus != null && Singleton<EventManager>.HasInstance() && ReferenceEquals(_bus, Singleton<EventManager>.Instance); }
                    catch { return false; }
                }
            }

            public bool TrySubscribe(out string error)
            {
                error = null;
                if (Subscribed) return true;
                try
                {
                    _state = OnState; _begin = OnBegin; _result = OnResult; _round = OnRound; _final = OnFinal; _input = OnInput;
                    EventManager.AddListener(_state, false, EventManager.PRIORITY_VERY_LOW);
                    EventManager.AddListener(_begin, false, EventManager.PRIORITY_VERY_LOW);
                    EventManager.AddListener(_result, false, EventManager.PRIORITY_VERY_LOW);
                    EventManager.AddListener(_round, false, EventManager.PRIORITY_VERY_LOW);
                    EventManager.AddListener(_final, false, EventManager.PRIORITY_VERY_LOW);
                    EventManager.AddListener(_input, false, EventManager.PRIORITY_VERY_LOW);
                    _bus = Singleton<EventManager>.Instance;
                    return true;
                }
                catch (Exception e)
                {
                    error = Describe(e);
                    Unsubscribe();
                    return false;
                }
            }

            public void Unsubscribe()
            {
                _bus = null;
                if (!EventBusReady()) return; // the bus is already gone (game shutting down); nothing to remove from
                Quiet(() => { if (_state != null) EventManager.RemoveListener(_state); });
                Quiet(() => { if (_begin != null) EventManager.RemoveListener(_begin); });
                Quiet(() => { if (_result != null) EventManager.RemoveListener(_result); });
                Quiet(() => { if (_round != null) EventManager.RemoveListener(_round); });
                Quiet(() => { if (_final != null) EventManager.RemoveListener(_final); });
                Quiet(() => { if (_input != null) EventManager.RemoveListener(_input); });
            }

            // Handlers never let an exception escape into the game's event dispatch.
            private void OnState(EventBattleStateChanged e) => Guarded("OnState", () =>
                StateChangedCb?.Invoke(StateName(e.m_FromBattleState), StateName(e.m_ToBattleState), e.m_CurrentActorActorGuid, e.m_CurrentActorTeamIndex));

            private void OnBegin(EventBattleBegin e) => Guarded("OnBegin", () => BeginCb?.Invoke(e.m_battleIndex, e.m_IsLoad));

            private void OnResult(EventBattleResult e) => Guarded("OnResult", () =>
            {
                BattleResult r = e.m_BattleResult;
                ResultCb?.Invoke(r == null ? "(no result object)"
                    : $"fightComplete={r.IsFightComplete} sequenceComplete={r.IsBattleSequenceComplete} retreat={r.m_IsRetreat} forceEnd={r.m_IsForceEnd} hasNextBattle={r.HasNextBattle}");
            });

            private void OnRound(EventBattleStartRound e) => Guarded("OnRound", () => RoundCb?.Invoke(e.m_Round));

            private void OnFinal(EventSkillFinalizeResults e) => Guarded("OnFinal", () =>
            {
                var targets = e.TargetGuids;
                FinalizedCb?.Invoke(e.PerformerGuid, e.SkillId, targets == null ? "" : string.Join(",", targets));
            });

            private void OnInput(EventCombatInputStateChanged e) => Guarded("OnInput", () => InputCb?.Invoke(e.InputState.ToString()));

            private static void Guarded(string key, Action a)
            {
                try { a(); } catch (Exception ex) { LogErrorOnce("listener." + key, Describe(ex)); }
            }
        }

        // ---------------------------------------------------------------- startup check

        /// <summary>
        /// Looks up, by name, every game member this file binds to and logs the result once.
        /// This is the only reflection in the adapter and it only reads names; it never invokes anything.
        /// </summary>
        public static void RunHookCheck(Action<string> info, Action<string> warn)
        {
            int ok = 0;
            var missing = new List<string>();
            void Check(Type t, params string[] members)
            {
                foreach (string m in members)
                {
                    try
                    {
                        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                        var found = t.GetMember(m, all);
                        if (found != null && found.Length > 0) ok++; else missing.Add(t.Name + "." + m);
                    }
                    catch (Exception e) { missing.Add(t.Name + "." + m + " (" + e.GetType().Name + ")"); }
                }
            }
            try
            {
                Check(typeof(SingletonMonoBehaviour<CombatBhv>), "HasInstance", "Instance");
                Check(typeof(CombatBhv), "CurrentBattleState", "IsBattleRunning", "IsInFreeAction", "CurrentRound", "CurrentTurn", "GetCurrentActorGuid");
                Check(typeof(BattleState), "IN_TURN_SELECT", "INACTIVE", "GetName");
                Check(typeof(Singleton<GameModeMgr>), "HasInstance");
                Check(typeof(GameModeMgr), "CurrentMode");
                Check(typeof(GameModeType), "COMBAT");
                Check(typeof(SingletonMonoBehaviour<Library<uint, ActorInstance>>), "HasInstance", "Instance");
                Check(typeof(Library<uint, ActorInstance>), "TryGetLibraryElement", "GetLibraryElements");
                Check(typeof(LibraryActors), "INVALID_ACTOR_GUID");
                Check(typeof(ActorInstance), "ActorGuid", "ActorDataId", "ActorName", "TeamIndex", "TeamPosition", "GetIsRankSet", "GetFrontRank",
                    "IsLiving", "HpRounded", "CurrentHpMax", "GetIsStressEnabled", "Stress", "IsInParty", "Controller",
                    "GetSelectedSkillId", "GetSelectedSkill", "GetEquippedCombatSkillIds", "GetCombatSkillInventoryIds");
                Check(typeof(ActorDescription), "GetClassName");
                Check(typeof(ActorControllerBase), "m_ActorControllerType", "GetValidSkillTargetEntries", "GetIsValidSkill", "GetIsValidSkillTarget", "GetCurrentTurnType");
                Check(typeof(ActorControllerType), "INPUT");
                Check(typeof(SkillTargetEntry), "m_SkillId", "m_IsForcedSkill", "m_ValidTargetActorGuids", "IsValid", "ValidityType");
                Check(typeof(BattleTurnType), "m_SkillType");
                Check(typeof(SkillType), "TURN");
                Check(typeof(ActorDataSkill), "Id", "IsPassSkill", "IsMoveSkill", "IsItemSkill", "m_IsFreeAction", "m_IsFriendly", "m_Tags");
                Check(typeof(SkillDescription), "GetNameText");
                Check(typeof(QueryCurrentActors), "Trigger", "m_CurrentActorGuids");
                Check(typeof(QueryTurnOrder), "Trigger", "m_RemainingTurnOrder");
                Check(typeof(QueryIsCombatPresenting), "Trigger", "m_IsCombatPresenting");
                Check(typeof(EventSkillSelectionChanged), "Trigger");
                Check(typeof(EventSelectActor), "Trigger");
                Check(typeof(EventBattlePass), "Trigger");
                Check(typeof(Singleton<EventManager>), "HasInstance");
                Check(typeof(EventManager), "AddListener", "RemoveListener", "PRIORITY_VERY_LOW");
                Check(typeof(EventBattleStateChanged), "m_FromBattleState", "m_ToBattleState", "m_CurrentActorActorGuid", "m_CurrentActorTeamIndex");
                Check(typeof(EventBattleBegin), "m_battleIndex", "m_IsLoad");
                Check(typeof(EventBattleResult), "m_BattleResult");
                Check(typeof(BattleResult), "IsFightComplete", "IsBattleSequenceComplete", "HasNextBattle", "m_IsRetreat", "m_IsForceEnd");
                Check(typeof(EventBattleStartRound), "m_Round");
                Check(typeof(EventSkillFinalizeResults), "PerformerGuid", "SkillId", "TargetGuids");
                Check(typeof(EventCombatInputStateChanged), "InputState");
                Check(typeof(SaveUtils), "GetRunGuid");
            }
            catch (Exception e)
            {
                warn("hook check FAILED to run: " + Describe(e) + " (a game type this plugin was built against is gone; rebuild against this game version)");
                return;
            }
            if (missing.Count == 0) info($"hook check OK ({ok} items)");
            else warn($"hook check: {ok} OK, {missing.Count} MISSING: {string.Join(", ", missing)}");
        }

        // ---------------------------------------------------------------- small helpers

        private static CombatBhv GetCombat()
        {
            return SingletonMonoBehaviour<CombatBhv>.HasInstance(false) ? SingletonMonoBehaviour<CombatBhv>.Instance : null;
        }

        private static Library<uint, ActorInstance> GetActorLibrary()
        {
            return SingletonMonoBehaviour<Library<uint, ActorInstance>>.HasInstance(false)
                ? SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance
                : null;
        }

        private static ActorInstance FindActor(uint id)
        {
            Library<uint, ActorInstance> lib = GetActorLibrary();
            if (lib == null) return null;
            return lib.TryGetLibraryElement(id, out ActorInstance actor) ? actor : null;
        }

        private static string ReadGameModeName()
        {
            if (!Singleton<GameModeMgr>.HasInstance()) return null;
            return NameOf(GameModeMgr.CurrentMode); // static property on this build
        }

        private static bool IsSelect(BattleState state)
        {
            return state != null && (ReferenceEquals(state, BattleState.IN_TURN_SELECT) || StateName(state) == NameOf(BattleState.IN_TURN_SELECT));
        }

        private static string StateName(BattleState state) => state == null ? "null" : state.GetName();

        private static string NameOf(GameModeType mode) => mode?.GetName();

        private static string NameOf(BattleState state) => state?.GetName();

        private static HashSet<string> ToSet(IReadOnlyList<string> list)
        {
            var set = new HashSet<string>();
            for (int i = 0; list != null && i < list.Count; i++) if (list[i] != null) set.Add(list[i]);
            return set;
        }

        private static bool Contains(IReadOnlyList<uint> list, uint value)
        {
            for (int i = 0; list != null && i < list.Count; i++) if (list[i] == value) return true;
            return false;
        }

        /// <summary>Runs one read step; a failure becomes a snapshot warning and a once-only log line.</summary>
        private static void Soft(CombatSnapshot s, string what, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                string msg = what + ": " + Describe(e);
                s.Warnings.Add(msg);
                LogErrorOnce("read." + what, msg);
            }
        }

        /// <summary>Runs one optional read; a failure leaves the default value and is logged once per distinct error.</summary>
        private static void Quiet(Action read)
        {
            try { read(); }
            catch (Exception e) { LogErrorOnce("quiet", Describe(e)); }
        }

        private static string Describe(Exception e)
        {
            string where = null;
            try { where = e.TargetSite != null ? e.TargetSite.DeclaringType?.Name + "." + e.TargetSite.Name : null; } catch { }
            return e.GetType().Name + ": " + e.Message + (where != null ? " @ " + where : "");
        }

        private static void LogErrorOnce(string key, string message)
        {
            if (!s_loggedErrors.Add(key + "|" + message)) return;
            if (s_loggedErrors.Count > 200) return; // keep the log bounded if something goes badly wrong
            Plugin.Log?.LogWarning($"{GameHooks.CombatPrefix} error (logged once) in {key}: {message}");
        }
    }
}
