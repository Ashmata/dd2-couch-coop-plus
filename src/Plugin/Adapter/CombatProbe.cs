using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>
    /// Experiment S1/S2/S5/S6: read combat state and make the game perform one normal action from a hotkey.
    /// F9 snapshot, F10 use a skill, Shift+F10 choose which skill, F11 pass, F12 list actor ids.
    /// See docs/experiments/s1-s2-combat-probe.md. No Harmony patches; nothing here touches saves.
    /// </summary>
    public class CombatProbe : MonoBehaviour
    {
        internal const string Prefix = "[Dd2CouchCoopPlus][probe]";

        private const float VerboseWatchSeconds = 5f;
        private const float MaxWatchSeconds = 45f;
        private const float SubscribeRetrySeconds = 2f;

        private readonly GameCombatApi.Listeners _listeners = new GameCombatApi.Listeners();
        private float _nextSubscribeTry;
        private bool _subscribeFailureLogged;
        private bool _firstUpdateLogged;

        private string _polledState;
        private int _stateEvents;
        private int _stateEventsAtLastPollChange;
        private int _missedByListener;

        /// <summary>-1 = automatic (first legal skill that is not a pass); otherwise index into the legal-skill list.</summary>
        private int _skillChoice = -1;

        private Watch _watch;

        private sealed class Watch
        {
            public string Label;
            public uint ActorId;
            public float Started;
            public bool LeftSelect;
            public bool VerboseEnded;
            public int FinalizeForActor;
            public int FinalizeOther;
        }

        // ---------------------------------------------------------------- public surface for later layers

        public bool TryReadSnapshot(out CombatSnapshot snapshot, out string error) => GameCombatApi.TryReadSnapshot(out snapshot, out error);

        public bool TryUseSkill(uint actorId, string skillId, uint targetId, out string error) => GameCombatApi.TryUseSkill(actorId, skillId, targetId, out error);

        public bool TryPass(uint actorId, out string error) => GameCombatApi.TryPass(actorId, out error);

        // ---------------------------------------------------------------- Unity lifecycle

        private void Awake()
        {
            _listeners.StateChangedCb = OnBattleStateChanged;
            _listeners.BeginCb = (index, isLoad) => Say($"event BattleBegin battleIndex={index} loadedFromSave={isLoad}");
            _listeners.ResultCb = text => Say("event BattleResult " + text);
            _listeners.RoundCb = round => Say($"event BattleStartRound round={round}");
            _listeners.FinalizedCb = OnSkillFinalized;
            _listeners.InputCb = state => Say("event CombatInputStateChanged " + state);

            try { GameCombatApi.RunHookCheck(Say, Warn); }
            catch (Exception e) { Warn("hook check could not run: " + e.GetType().Name + ": " + e.Message); }
            Say("ready. Keys: F9 snapshot | F10 use skill | Shift+F10 choose skill | F11 pass | F12 list actor ids");
        }

        private void OnDestroy()
        {
            try { _listeners.Unsubscribe(); } catch { }
        }

        private void Update()
        {
            try
            {
                if (!_firstUpdateLogged)
                {
                    _firstUpdateLogged = true;
                    Say("Update is running (the plugin object is alive)");
                }
                EnsureSubscribed();
                PollState();
                TickWatch();
                HandleKeys();
            }
            catch (Exception e)
            {
                WarnOnce("Update: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ---------------------------------------------------------------- listening

        private void EnsureSubscribed()
        {
            if (_listeners.Subscribed || Time.unscaledTime < _nextSubscribeTry) return;
            _nextSubscribeTry = Time.unscaledTime + SubscribeRetrySeconds;
            if (!GameCombatApi.EventBusReady()) return; // the game's event bus does not exist yet this early
            if (_listeners.TrySubscribe(out string error))
            {
                Say("listening to game events (battle state, begin, result, round, skill finalize, input state)");
            }
            else if (!_subscribeFailureLogged)
            {
                _subscribeFailureLogged = true;
                Warn("could not subscribe to game events, falling back to polling once per frame: " + error);
            }
        }

        /// <summary>Once per frame: tracks the battle state for the action watch, and covers for the listener if it is not working.</summary>
        private void PollState()
        {
            string now = GameCombatApi.PollBattleStateName();
            if (now == _polledState) return;
            string before = _polledState;
            _polledState = now;

            if (!_listeners.Subscribed)
            {
                Say($"[poll] state {before ?? "(none)"} -> {now ?? "(none)"}");
            }
            else if (before != null && now != null)
            {
                // The listener should have reported at least one change since the previous polled change.
                if (_stateEvents == _stateEventsAtLastPollChange && ++_missedByListener == 3)
                {
                    Warn("battle state changed 3 times without a game event reaching the listener; re-subscribing (the game may have reset its event bus)");
                    _missedByListener = 0;
                    _listeners.Unsubscribe();
                    _nextSubscribeTry = 0f;
                }
            }
            _stateEventsAtLastPollChange = _stateEvents;

            if (_watch != null && now != null && !GameCombatApi.IsSelectStateName(now)) _watch.LeftSelect = true;
        }

        private void OnBattleStateChanged(string from, string to, uint actorId, int teamIndex)
        {
            _stateEvents++;
            _missedByListener = 0;
            if (_watch != null && !GameCombatApi.IsSelectStateName(to)) _watch.LeftSelect = true;
            Say($"event BattleStateChanged {from} -> {to} currentActor={actorId} team={teamIndex}");
        }

        private void OnSkillFinalized(uint performerId, string skillId, string targetIds)
        {
            if (_watch != null)
            {
                if (performerId == _watch.ActorId) _watch.FinalizeForActor++; else _watch.FinalizeOther++;
            }
            Say($"event SkillFinalizeResults performer={performerId} skill={skillId} targets=[{targetIds}]");
        }

        // ---------------------------------------------------------------- action watch

        private void StartWatch(string label, uint actorId)
        {
            _watch = new Watch { Label = label, ActorId = actorId, Started = Time.unscaledTime };
        }

        private void TickWatch()
        {
            Watch w = _watch;
            if (w == null) return;
            float elapsed = Time.unscaledTime - w.Started;
            bool backInSelect = w.LeftSelect && GameCombatApi.IsSelectStateName(_polledState);

            if (backInSelect)
            {
                FinishWatch(w, $"control is back in a select state after {elapsed:0.0}s");
                return;
            }
            if (!w.VerboseEnded && elapsed >= VerboseWatchSeconds)
            {
                w.VerboseEnded = true;
                if (!w.LeftSelect && w.FinalizeForActor == 0)
                {
                    FinishWatch(w, $"the battle state never left the select state within {VerboseWatchSeconds:0}s and no skill result event arrived");
                    return;
                }
                Say($"{w.Label}: {VerboseWatchSeconds:0}s passed, state now {_polledState ?? "(none)"}; still waiting for the next select state");
            }
            if (elapsed >= MaxWatchSeconds) FinishWatch(w, $"gave up waiting for a select state after {MaxWatchSeconds:0}s");
        }

        private void FinishWatch(Watch w, string why)
        {
            _watch = null;
            Say($"{w.Label}: {why}. AFTER snapshot follows.");
            LogSnapshot();
            string counted = _listeners.Subscribed
                ? $"skill result events for actor {w.ActorId}: {w.FinalizeForActor} (expect exactly 1), for other actors meanwhile: {w.FinalizeOther}"
                : "skill result events: not counted (event listener is not active)";
            string verdict;
            if (!_listeners.Subscribed) verdict = w.LeftSelect ? "UNCLEAR (state moved, but results were not counted)" : "NO ACTION SEEN";
            else if (w.FinalizeForActor == 1) verdict = "ONE ACTION SEEN";
            else if (w.FinalizeForActor == 0) verdict = w.LeftSelect ? "UNCLEAR (state moved but no skill result event; normal for a pass)" : "NO ACTION SEEN";
            else verdict = "MORE THAN ONE ACTION SEEN";
            Say($"RESULT {w.Label}: {verdict}; leftSelectState={w.LeftSelect}; {counted}");
        }

        // ---------------------------------------------------------------- hotkeys

        private void HandleKeys()
        {
            bool f9 = ProbeInput.Down(ProbeKey.F9);
            bool f10 = ProbeInput.Down(ProbeKey.F10);
            bool f11 = ProbeInput.Down(ProbeKey.F11);
            bool f12 = ProbeInput.Down(ProbeKey.F12);
            if (!(f9 || f10 || f11 || f12)) return;
            bool shift = ProbeInput.ShiftHeld();

            if (f9) { Say("F9 pressed: snapshot. " + ProbeInput.Status); LogSnapshot(); }
            if (f10 && shift) CycleSkillChoice();
            else if (f10) UseChosenSkill();
            if (f11) PassTurn();
            if (f12) LogActorIds();
        }

        private CombatSnapshot LogSnapshot()
        {
            if (!TryReadSnapshot(out CombatSnapshot snap, out string error))
            {
                Warn("snapshot FAILED: " + error);
                return null;
            }
            foreach (string line in snap.ToLines()) Say(line);
            return snap;
        }

        private static List<SkillSnapshot> LegalSkills(CombatSnapshot snap)
        {
            var legal = new List<SkillSnapshot>();
            foreach (SkillSnapshot s in snap.Skills) if (s.IsLegal) legal.Add(s);
            return legal;
        }

        private SkillSnapshot PickSkill(List<SkillSnapshot> legal, out string how)
        {
            how = null;
            if (legal.Count == 0) return null;
            if (_skillChoice >= 0)
            {
                int i = _skillChoice % legal.Count;
                how = $"chosen with Shift+F10: legal skill #{i} of {legal.Count}";
                return legal[i];
            }
            foreach (SkillSnapshot s in legal)
                if (!s.IsPass) { how = "automatic: first legal skill that is not a pass"; return s; }
            return null;
        }

        private bool ReadyForAction(string key, out CombatSnapshot snap)
        {
            snap = null;
            if (_watch != null)
            {
                Say($"{key} ignored: still watching the previous action ({_watch.Label})");
                return false;
            }
            if (!TryReadSnapshot(out snap, out string error)) { Warn($"{key}: snapshot FAILED, nothing done: {error}"); return false; }
            if (!snap.InCombat) { Say($"{key}: not in combat (game mode {snap.GameMode ?? "?"}, state {snap.BattleState ?? "?"}); nothing done"); return false; }
            if (!snap.IsSelectState) { Say($"{key}: the game is not waiting for a choice (state {snap.BattleState}); nothing done"); return false; }
            if (!snap.CurrentActorIsPlayerControlled) { Say($"{key}: current actor {snap.CurrentActorId} is not a player hero; nothing done"); return false; }
            return true;
        }

        private void CycleSkillChoice()
        {
            if (!TryReadSnapshot(out CombatSnapshot snap, out string error)) { Warn("Shift+F10: snapshot FAILED: " + error); return; }
            List<SkillSnapshot> legal = LegalSkills(snap);
            if (legal.Count == 0)
            {
                _skillChoice = -1;
                Say("Shift+F10: no legal skills listed right now (wait for a hero's turn); choice reset to automatic");
                return;
            }
            _skillChoice = _skillChoice + 1 >= legal.Count ? -1 : _skillChoice + 1;
            for (int i = 0; i < legal.Count; i++) Say($"  legal[{i}]{(i == _skillChoice ? " <== F10 will use this" : "")} {legal[i]}");
            SkillSnapshot pick = PickSkill(legal, out string how);
            Say(pick == null
                ? "Shift+F10: choice = automatic, but there is no non-pass legal skill right now"
                : $"Shift+F10: F10 will use skill id={pick.SkillId} name=\"{pick.DisplayName}\" on target {pick.TargetIds[0]} ({how})");
        }

        private void UseChosenSkill()
        {
            Say("F10 pressed: use one skill. BEFORE snapshot follows.");
            if (!ReadyForAction("F10", out CombatSnapshot snap)) return;
            foreach (string line in snap.ToLines()) Say(line);

            SkillSnapshot pick = PickSkill(LegalSkills(snap), out string how);
            if (pick == null) { Say("F10: no legal non-pass skill with a target right now; nothing done"); return; }
            uint actor = snap.CurrentActorId;
            uint target = pick.TargetIds[0];
            Say($"F10: asking the game: actor {actor} uses skill id={pick.SkillId} name=\"{pick.DisplayName}\" on target {target} ({how}); state before={snap.BattleState}");

            // The watch starts first: the game may change state and report the result before the call returns.
            StartWatch($"F10 skill '{pick.SkillId}'", actor);
            if (TryUseSkill(actor, pick.SkillId, target, out string error))
            {
                Say($"F10: selection check OK, the game accepted skill '{pick.SkillId}' and the target was sent. Skill data: {GameCombatApi.LastSelectedSkillInfo}");
            }
            else
            {
                _watch = null;
                Warn("F10: REFUSED, nothing more was sent: " + error);
            }
        }

        private void PassTurn()
        {
            Say("F11 pressed: pass the turn.");
            if (!ReadyForAction("F11", out CombatSnapshot snap)) return;
            uint actor = snap.CurrentActorId;
            Say($"F11: asking the game: actor {actor} passes; state before={snap.BattleState}");
            StartWatch("F11 pass", actor);
            if (GameCombatApi.TryPass(actor, out string error, out string route))
            {
                Say($"F11: pass sent via {route}. Skill data: {GameCombatApi.LastSelectedSkillInfo ?? "(n/a)"}");
            }
            else
            {
                _watch = null;
                Warn($"F11: REFUSED{(route != null ? " (route: " + route + ")" : "")}: {error}");
            }
        }

        private void LogActorIds()
        {
            Say("F12 pressed: actor id list (for the save/quit/Continue comparison).");
            if (!GameCombatApi.TryReadAllActors(out List<ActorSnapshot> actors, out string runId, out string error))
            {
                Warn("F12: could not list actors: " + error);
                return;
            }
            Say($"IDS runId={runId} actorCount={actors.Count}");
            var party = new List<string>();
            actors.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (ActorSnapshot a in actors)
            {
                Say($"IDS actor id={a.Id} dataId={a.DataId ?? "?"} class=\"{a.ClassName ?? "?"}\" name=\"{a.Name ?? ""}\" inParty={a.InParty} team={a.Team} pos={a.Position}");
                if (a.InParty) party.Add($"{a.Id}={a.DataId}");
            }
            // One compact line that should be identical before and after save/quit/Continue.
            Say($"IDS-PARTY runId={runId} {(party.Count == 0 ? "(no party members found)" : string.Join(" ", party))}");
        }

        // ---------------------------------------------------------------- logging

        private readonly HashSet<string> _warnedOnce = new HashSet<string>();

        private static void Say(string message) => Plugin.Log?.LogInfo($"{Prefix} {message}");

        private static void Warn(string message) => Plugin.Log?.LogWarning($"{Prefix} {message}");

        private void WarnOnce(string message)
        {
            if (_warnedOnce.Count < 100 && _warnedOnce.Add(message)) Warn(message + " (logged once)");
        }
    }
}
