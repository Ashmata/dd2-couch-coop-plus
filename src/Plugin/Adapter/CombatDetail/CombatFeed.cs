using System;
using System.Collections.Generic;
using System.Text;
using Assets.Code.ActOut;
using Assets.Code.ActOut.Events;
using Assets.Code.Actor.Events;
using Assets.Code.Combat;
using Assets.Code.Combat.Events;
using Assets.Code.Dot.Events;
using Assets.Code.Effect;
using Assets.Code.Events;
using Assets.Code.Skill;
using Assets.Code.Skill.Events;
using Assets.Code.Token;
using Assets.Code.Token.Events;
using Assets.Code.Utils;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail
{
    /// <summary>
    /// Listens to the game's own result events and keeps (a) a short feed of what just happened and
    /// (b) running totals per actor. It only listens: it never raises an event and never changes game state.
    ///
    /// A skill's entry is held back until the game has finished applying it (tokens, deaths and Death's Door
    /// arrive a moment after the result), then published with its final wording. Published entries never change,
    /// and their ids only ever go up, so a caller can poll with <see cref="GetSince"/>.
    /// Unity main thread only.
    /// </summary>
    internal sealed class CombatFeed
    {
        public const int MaxEntries = 100;
        private const float PendingTimeoutSeconds = 4f;
        private const float LooseDelaySeconds = 0.3f;
        private const float DotWindowSeconds = 0.3f;

        private readonly List<FeedEntry> _entries = new List<FeedEntry>();
        private long _nextId = 1;

        // The skill being applied right now, and whatever happened while it was being applied.
        private FeedEntry _pending;
        private float _pendingAt;
        private readonly List<FeedEntry> _queued = new List<FeedEntry>();

        // Health and stress changes not explained by a skill yet (they may still turn out to be a DOT tick).
        private sealed class Loose
        {
            public float At;
            public uint ActorId;
            public int Hp, Stress;
            public bool DeathsDoor;
        }
        private readonly List<Loose> _loose = new List<Loose>();
        private readonly List<KeyValuePair<float, uint>> _recentDots = new List<KeyValuePair<float, uint>>();

        private readonly Dictionary<uint, TallyLine> _fight = new Dictionary<uint, TallyLine>();
        private readonly Dictionary<uint, TallyLine> _run = new Dictionary<uint, TallyLine>();
        private int _fightsSeen;
        private string _runId;

        private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();
        private readonly HashSet<uint> _known = new HashSet<uint>();
        private bool _knownReady;

        // ---------------------------------------------------------------- public surface (plain values only)

        public bool Subscribed { get; private set; }

        public long LastId => _nextId - 1;

        /// <summary>Entries newer than <paramref name="lastId"/>, oldest first. Pass 0 for everything kept (at most 100).</summary>
        public List<FeedEntry> GetSince(long lastId)
        {
            var list = new List<FeedEntry>();
            for (int i = 0; i < _entries.Count; i++) if (_entries[i].Id > lastId) list.Add(_entries[i]);
            return list;
        }

        public FightTally GetTally()
        {
            var t = new FightTally { FightsSeen = _fightsSeen };
            foreach (TallyLine l in _fight.Values) t.Fight.Add(l.Clone());
            foreach (TallyLine l in _run.Values) t.Run.Add(l.Clone());
            t.Fight.Sort(ByHeroThenId);
            t.Run.Sort(ByHeroThenId);
            return t;
        }

        private static int ByHeroThenId(TallyLine a, TallyLine b) =>
            a.IsHero != b.IsHero ? (a.IsHero ? -1 : 1) : a.ActorId.CompareTo(b.ActorId);

        /// <summary>Call once per frame: publishes anything that has waited long enough.</summary>
        public void Tick()
        {
            try
            {
                float now = Time.unscaledTime;
                if (_pending != null && now - _pendingAt > PendingTimeoutSeconds) Flush();
                FlushLoose(now, false);
            }
            catch (Exception e) { GameCombatDetailApi.LogErrorOnce("feed.tick", GameCombatDetailApi.Describe(e)); }
        }

        // ---------------------------------------------------------------- subscriptions

        private Action<EventSkillFinalizeResults> _final;
        private Action<EventBattleBegin> _begin;
        private Action<EventBattleStateChanged> _state;
        private Action<EventActorHealthDamage> _damage;
        private Action<EventActorHealthHeal> _heal;
        private Action<EventStressDamage> _stressUp;
        private Action<EventStressHeal> _stressDown;
        private Action<EventDotApplied> _dot;
        private Action<EventActorDeath> _death;
        private Action<EventActorSurviveDeathsDoor> _survive;
        private Action<EventActorOverstress> _overstress;
        private Action<EventActOutApplied> _actOut;
        private Action<EventTokenAdded> _tokenAdded;
        private Action<EventTokenRemoved> _tokenRemoved;
        private Action<EventSummonProcessed> _summon;

        public bool TrySubscribe(out string error)
        {
            error = null;
            if (Subscribed) return true;
            try
            {
                _final = OnFinal; _begin = OnBegin; _state = OnState; _damage = OnDamage; _heal = OnHeal;
                _stressUp = OnStressUp; _stressDown = OnStressDown; _dot = OnDot; _death = OnDeath; _survive = OnSurvive;
                _overstress = OnOverstress; _actOut = OnActOut; _tokenAdded = OnTokenAdded; _tokenRemoved = OnTokenRemoved; _summon = OnSummon;
                EventManager.AddListener(_final, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_begin, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_state, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_damage, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_heal, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_stressUp, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_stressDown, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_dot, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_death, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_survive, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_overstress, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_actOut, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_tokenAdded, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_tokenRemoved, false, EventManager.PRIORITY_VERY_LOW);
                EventManager.AddListener(_summon, false, EventManager.PRIORITY_VERY_LOW);
                Subscribed = true;
                return true;
            }
            catch (Exception e)
            {
                error = GameCombatDetailApi.Describe(e);
                Unsubscribe();
                return false;
            }
        }

        public void Unsubscribe()
        {
            Subscribed = false;
            bool bus = false;
            try { bus = Singleton<EventManager>.HasInstance(); } catch { }
            if (!bus) return; // the bus is already gone (game shutting down); nothing to remove from
            Q(() => { if (_final != null) EventManager.RemoveListener(_final); });
            Q(() => { if (_begin != null) EventManager.RemoveListener(_begin); });
            Q(() => { if (_state != null) EventManager.RemoveListener(_state); });
            Q(() => { if (_damage != null) EventManager.RemoveListener(_damage); });
            Q(() => { if (_heal != null) EventManager.RemoveListener(_heal); });
            Q(() => { if (_stressUp != null) EventManager.RemoveListener(_stressUp); });
            Q(() => { if (_stressDown != null) EventManager.RemoveListener(_stressDown); });
            Q(() => { if (_dot != null) EventManager.RemoveListener(_dot); });
            Q(() => { if (_death != null) EventManager.RemoveListener(_death); });
            Q(() => { if (_survive != null) EventManager.RemoveListener(_survive); });
            Q(() => { if (_overstress != null) EventManager.RemoveListener(_overstress); });
            Q(() => { if (_actOut != null) EventManager.RemoveListener(_actOut); });
            Q(() => { if (_tokenAdded != null) EventManager.RemoveListener(_tokenAdded); });
            Q(() => { if (_tokenRemoved != null) EventManager.RemoveListener(_tokenRemoved); });
            Q(() => { if (_summon != null) EventManager.RemoveListener(_summon); });
        }

        // ---------------------------------------------------------------- handlers (never let an exception reach the game)

        private void OnBegin(EventBattleBegin e) => Guarded("begin", () =>
        {
            Flush();
            FlushLoose(Time.unscaledTime, true);
            // A new fight (or a fight loaded from a save) starts its totals from zero.
            _fight.Clear();
            _fightsSeen++;
            _known.Clear();
            _knownReady = false;
            string run = GameCombatDetailApi.RunId();
            if (run != _runId) { _run.Clear(); _runId = run; }
            GameCombatDetailApi.ClearTextCaches();
        });

        private void OnState(EventBattleStateChanged e) => Guarded("state", () =>
        {
            BattleState to = e.m_ToBattleState;
            if (Is(to, BattleState.START_TURN))
            {
                Flush();
                uint actor = e.m_CurrentActorActorGuid;
                if (actor != 0) { Line(_fight, actor).Turns++; Line(_run, actor).Turns++; }
                CheckNewActors();
            }
            else if (Is(to, BattleState.IN_TURN_SELECT) || Is(to, BattleState.END_TURN) || Is(to, BattleState.AFTER_TURN) ||
                     Is(to, BattleState.BEFORE_TURN) || Is(to, BattleState.INACTIVE))
                Flush();
        });

        private void OnFinal(EventSkillFinalizeResults e) => Guarded("final", () =>
        {
            Flush();
            uint performer = e.PerformerGuid;
            string skillId = e.SkillId;
            var entry = new FeedEntry
            {
                Kind = "skill",
                Round = GameCombatDetailApi.CurrentRound(),
                ActorId = performer,
                ActorName = Name(performer),
                SkillId = skillId,
                SkillName = GameCombatDetailApi.SkillName(skillId)
            };
            ActorDataSkill data = null;
            GameCombatDetailApi.Quiet(() => data = GameCombatDetailApi.FindSkillData(skillId));
            if (data != null && data.IsPassSkill)
            {
                entry.Kind = "pass";
                entry.Text = entry.ActorName + " passes";
                Publish(entry);
                return;
            }
            var results = e.ActorResults;
            for (int i = 0; results != null && i < results.Count; i++) AddResult(entry, results[i]);
            SkillCalculation.ActorResult riposte = e.RiposteResult;
            if (riposte != null && !Contains(results, riposte)) AddResult(entry, riposte);
            _pending = entry;
            _pendingAt = Time.unscaledTime;
        });

        /// <summary>Copies one per-target result out of the game's result object (the game reuses those).</summary>
        private void AddResult(FeedEntry entry, SkillCalculation.ActorResult r)
        {
            if (r == null) return;
            SkillCalculation.ResultType type = r.m_Type;
            bool main = type == SkillCalculation.ResultType.TARGET;
            bool riposte = type == SkillCalculation.ResultType.RIPOSTE_TARGET;
            if (!main && !riposte && r.IsEmptyResult) return;

            bool landed = !r.IsMiss && !r.IsDodge;
            int damage = landed && r.IsDamaging ? GameCombatDetailApi.Whole(r.HealthDamage) : 0;
            int heal = landed && r.IsHealthHeal ? GameCombatDetailApi.Whole(r.HealthHeal) : 0;
            int stress = landed ? GameCombatDetailApi.Whole(r.StressDamage) - GameCombatDetailApi.Whole(r.StressHeal) : 0;
            bool crit = landed && (r.IsCrit || r.IsHealthHealCrit);

            string outcome;
            if (r.IsMiss) outcome = "miss";
            else if (r.IsDodge) outcome = "dodged";
            else if (riposte) outcome = "riposte";
            else if (!main) outcome = "effect";
            else if (r.IsBlocked) outcome = "blocked";
            else if (heal > 0) outcome = crit ? "crit-heal" : "heal";
            else if (crit) outcome = "crit";
            else if (r.IsHit && (damage > 0 || r.IsDamaging)) outcome = "hit";
            else outcome = "effect";

            uint targetId = r.m_TargetActorGuid;
            FeedTarget row = main || riposte ? null : FindTarget(entry, targetId);
            if (row == null)
            {
                row = new FeedTarget { Id = targetId, Name = Name(targetId), Outcome = outcome };
                entry.Targets.Add(row);
            }
            row.HpChange += heal - damage;
            row.StressChange += stress;
            row.Died |= r.IsKill;
            row.DeathsDoor |= r.IsEnteringDeathsDoor;

            // Totals go to whoever the game names as the performer of this result (the riposter for a riposte).
            uint by = r.m_PerformerActorGuid;
            if (by == 0) by = entry.ActorId;
            if (damage > 0) { Line(_fight, by).DamageDealt += damage; Line(_run, by).DamageDealt += damage; }
            if (heal > 0) { Line(_fight, by).HealingDone += heal; Line(_run, by).HealingDone += heal; }
            if (crit && main) { Line(_fight, by).Crits++; Line(_run, by).Crits++; }
        }

        private void OnDamage(EventActorHealthDamage e) => Guarded("damage", () =>
        {
            uint id = e.m_ActorGuid;
            int amount = GameCombatDetailApi.Whole(e.m_HealthDamage);
            if (amount > 0) { Line(_fight, id).DamageTaken += amount; Line(_run, id).DamageTaken += amount; }
            FeedTarget row = _pending != null ? FindTarget(_pending, id) : null;
            if (row != null)
            {
                row.DeathsDoor |= e.IsEnteringDeathsDoor;
                row.Died |= e.IsKill;
                return;
            }
            if (amount > 0) _loose.Add(new Loose { At = Time.unscaledTime, ActorId = id, Hp = -amount, DeathsDoor = e.IsEnteringDeathsDoor });
        });

        private void OnHeal(EventActorHealthHeal e) => Guarded("heal", () =>
        {
            uint id = e.m_ActorGuid;
            if (_pending != null && FindTarget(_pending, id) != null) return;
            int amount = GameCombatDetailApi.Whole(e.m_HealthHeal);
            if (amount > 0) _loose.Add(new Loose { At = Time.unscaledTime, ActorId = id, Hp = amount });
        });

        private void OnStressUp(EventStressDamage e) => Guarded("stressUp", () =>
        {
            int amount = GameCombatDetailApi.Whole(e.m_StressDamageAmount);
            if (amount <= 0) return;
            Line(_fight, e.m_ActorGuid).StressTaken += amount;
            Line(_run, e.m_ActorGuid).StressTaken += amount;
            LooseStress(e.m_ActorGuid, amount);
        });

        private void OnStressDown(EventStressHeal e) => Guarded("stressDown", () =>
        {
            int amount = GameCombatDetailApi.Whole(e.m_StressHealAmount);
            if (amount <= 0) return;
            Line(_fight, e.m_ActorGuid).StressHealed += amount;
            Line(_run, e.m_ActorGuid).StressHealed += amount;
            LooseStress(e.m_ActorGuid, -amount);
        });

        private void LooseStress(uint id, int change)
        {
            FeedTarget row = _pending != null ? FindTarget(_pending, id) : null;
            if (row != null)
            {
                // The skill result already carries the stress it causes; only fill it in when the result had none.
                if (row.StressChange == 0) row.StressChange = change;
                return;
            }
            _loose.Add(new Loose { At = Time.unscaledTime, ActorId = id, Stress = change });
        }

        private void OnDot(EventDotApplied e) => Guarded("dot", () =>
        {
            uint id = e.m_actorGuid;
            EffectApplyCombinedResult r = e.m_effectApplyCombinedResult;
            string kind = e.m_dotType;
            string dotName = GameCombatDetailApi.DotName(kind);
            int hp = 0, stress = 0;
            if (r != null)
            {
                int change = Math.Abs(GameCombatDetailApi.Whole(r.HealthChange));
                hp = r.IsHeal ? change : -change;
                stress = GameCombatDetailApi.Whole(r.StressChange);
            }
            string name = Name(id);
            var row = new FeedTarget { Id = id, Name = name, Outcome = "tick", HpChange = hp, StressChange = stress };
            string text;
            if (hp < 0) text = $"{name} takes {-hp} {dotName} damage";
            else if (hp > 0) text = $"{name} recovers {hp} from {dotName}";
            else if (stress != 0) text = $"{name}: {(stress > 0 ? "+" : "")}{stress} stress from {dotName}";
            else text = $"{name} is affected by {dotName}";
            if (hp != 0 && stress != 0) text += $" ({(stress > 0 ? "+" : "")}{stress} stress)";
            var entry = new FeedEntry { Kind = "dot", Round = GameCombatDetailApi.CurrentRound(), ActorId = id, ActorName = name, SkillId = kind, SkillName = dotName, Text = text };
            entry.Targets.Add(row);
            float now = Time.unscaledTime;
            _recentDots.Add(new KeyValuePair<float, uint>(now, id));
            if (_recentDots.Count > 32) _recentDots.RemoveAt(0);
            Add(entry);
        });

        private void OnDeath(EventActorDeath e) => Guarded("death", () =>
        {
            uint dying = e.m_DyingActorGuid;
            var killers = e.m_KillingActorGuids;
            uint killer = 0;
            for (int i = 0; killers != null && i < killers.Count; i++)
            {
                uint k = killers[i];
                if (k == 0 || k == dying) continue;
                if (killer == 0) killer = k;
                Line(_fight, k).Kills++;
                Line(_run, k).Kills++;
            }
            FeedTarget row = _pending != null ? FindTarget(_pending, dying) : null;
            if (row != null) row.Died = true;
            string name = Name(dying);
            string killerName = killer != 0 ? Name(killer) : null;
            var entry = new FeedEntry
            {
                Kind = "death",
                Round = GameCombatDetailApi.CurrentRound(),
                ActorId = killer,
                ActorName = killerName,
                Text = killerName != null ? $"{killerName} kills {name}" : $"{name} dies"
            };
            entry.Targets.Add(new FeedTarget { Id = dying, Name = name, Outcome = "death", Died = true });
            Add(entry);
        });

        private void OnSurvive(EventActorSurviveDeathsDoor e) => Guarded("survive", () =>
        {
            string name = Name(e.m_ActorGuid);
            var entry = new FeedEntry { Kind = "deathsdoor-survived", Round = GameCombatDetailApi.CurrentRound(), ActorId = e.m_ActorGuid, ActorName = name, Text = $"{name} survives a deathblow at Death's Door" };
            entry.Targets.Add(new FeedTarget { Id = e.m_ActorGuid, Name = name, Outcome = "survived", DeathsDoor = true });
            Add(entry);
        });

        private void OnOverstress(EventActorOverstress e) => Guarded("overstress", () =>
        {
            bool good = e.m_OverstressDefinition != null && e.m_OverstressDefinition.IsPositive;
            string name = Name(e.m_ActorGuid);
            var entry = new FeedEntry
            {
                Kind = good ? "resolute" : "meltdown",
                Round = GameCombatDetailApi.CurrentRound(),
                ActorId = e.m_ActorGuid,
                ActorName = name,
                SkillId = e.m_OverstressDefinition?.m_Id,
                Text = good ? $"{name} is Resolute!" : $"{name} has a Meltdown!"
            };
            entry.Targets.Add(new FeedTarget { Id = e.m_ActorGuid, Name = name, Outcome = entry.Kind });
            Add(entry);
        });

        private void OnActOut(EventActOutApplied e) => Guarded("actOut", () =>
        {
            ActOutDefinition def = e.m_SourceActOut?.Definition;
            string id = def?.m_Id;
            string what = GameCombatDetailApi.Title(!string.IsNullOrEmpty(def?.m_DisplayType) ? def.m_DisplayType : id);
            string name = Name(e.m_PerformerActorGuid);
            uint targetId = e.m_TargetActorGuid;
            bool other = targetId != 0 && targetId != e.m_PerformerActorGuid && GameCombatDetailApi.FindActor(targetId) != null;
            string targetName = other ? Name(targetId) : null;
            var sb = new StringBuilder(name).Append(" acts out");
            if (other) sb.Append(" at ").Append(targetName);
            if (!string.IsNullOrEmpty(what)) sb.Append(" (").Append(what).Append(')');
            var entry = new FeedEntry { Kind = "actout", Round = GameCombatDetailApi.CurrentRound(), ActorId = e.m_PerformerActorGuid, ActorName = name, SkillId = id, SkillName = what, Text = sb.ToString() };
            if (other) entry.Targets.Add(new FeedTarget { Id = targetId, Name = targetName, Outcome = "actout" });
            Add(entry);
        });

        private void OnTokenAdded(EventTokenAdded e) => Guarded("tokenAdded", () =>
        {
            if (_pending == null || !e.m_IsUiValid) return;
            TokenDefinition def = GameCombatDetailApi.FindToken(e.m_TokenId);
            if (def != null && def.IsHidden) return;
            FeedTarget row = RowFor(e.m_ActorGuid);
            if (row == null) return;
            string name = GameCombatDetailApi.TokenName(e.m_TokenId);
            row.TokensGained.Add(e.m_AddAmount > 1 ? name + " x" + e.m_AddAmount : name);
        });

        private void OnTokenRemoved(EventTokenRemoved e) => Guarded("tokenRemoved", () =>
        {
            if (_pending == null || e.Actor == null || e.Token == null || e.Token.IsHidden) return;
            FeedTarget row = RowFor(e.Actor.ActorGuid);
            if (row == null) return;
            row.TokensLost.Add(GameCombatDetailApi.TokenName(e.Token.Id));
        });

        private void OnSummon(EventSummonProcessed e) => Guarded("summon", CheckNewActors);

        // ---------------------------------------------------------------- assembling

        /// <summary>The pending skill's row for this actor; the performer gets a "self" row on first need.</summary>
        private FeedTarget RowFor(uint actorId)
        {
            FeedTarget row = FindTarget(_pending, actorId);
            if (row != null || actorId != _pending.ActorId) return row;
            row = new FeedTarget { Id = actorId, Name = _pending.ActorName, Outcome = "self" };
            _pending.Targets.Add(row);
            return row;
        }

        private void CheckNewActors()
        {
            if (!GameCombatDetailApi.InFight()) return;
            List<uint> ids = GameCombatDetailApi.CurrentActorIds();
            if (ids.Count == 0) return;
            bool first = !_knownReady;
            foreach (uint id in ids)
            {
                if (!_known.Add(id)) continue;
                string name = Name(id);
                if (first || GameCombatDetailApi.IsHero(id)) continue;
                var entry = new FeedEntry { Kind = "reinforcement", Round = GameCombatDetailApi.CurrentRound(), ActorId = id, ActorName = name, Text = $"{name} joins the fight" };
                entry.Targets.Add(new FeedTarget { Id = id, Name = name, Outcome = "joined" });
                Add(entry);
            }
            _knownReady = true;
        }

        private void Add(FeedEntry entry)
        {
            if (_pending != null) _queued.Add(entry); else Publish(entry);
        }

        private void Flush()
        {
            if (_pending == null) return;
            FeedEntry entry = _pending;
            _pending = null;
            entry.Text = SkillText(entry);
            Publish(entry);
            for (int i = 0; i < _queued.Count; i++) Publish(_queued[i]);
            _queued.Clear();
        }

        private void FlushLoose(float now, bool force)
        {
            if (_loose.Count == 0) return;
            for (int i = 0; i < _loose.Count; )
            {
                Loose l = _loose[i];
                if (!force && now - l.At < LooseDelaySeconds) { i++; continue; }
                _loose.RemoveAt(i);
                if (ExplainedByDot(l)) continue;
                string name = Name(l.ActorId);
                string kind, text;
                if (l.Hp < 0) { kind = "damage"; text = $"{name} takes {-l.Hp} damage" + (l.DeathsDoor ? " and is at Death's Door" : ""); }
                else if (l.Hp > 0) { kind = "heal"; text = $"{name} recovers {l.Hp}"; }
                else if (l.Stress > 0) { kind = "stress"; text = $"{name}: +{l.Stress} stress"; }
                else if (l.Stress < 0) { kind = "stress"; text = $"{name}: {l.Stress} stress"; }
                else continue;
                var entry = new FeedEntry { Kind = kind, Round = GameCombatDetailApi.CurrentRound(), ActorId = l.ActorId, ActorName = name, Text = text };
                entry.Targets.Add(new FeedTarget { Id = l.ActorId, Name = name, Outcome = kind, HpChange = l.Hp, StressChange = l.Stress, DeathsDoor = l.DeathsDoor });
                Add(entry);
            }
        }

        private bool ExplainedByDot(Loose l)
        {
            for (int i = 0; i < _recentDots.Count; i++)
                if (_recentDots[i].Value == l.ActorId && Math.Abs(_recentDots[i].Key - l.At) <= DotWindowSeconds) return true;
            return false;
        }

        private void Publish(FeedEntry entry)
        {
            entry.Id = _nextId++;
            _entries.Add(entry);
            if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
        }

        /// <summary>"Vann crits Lost Soul with Wicked Slice for 11".</summary>
        private static string SkillText(FeedEntry e)
        {
            string actor = e.ActorName ?? "Someone";
            string skill = string.IsNullOrEmpty(e.SkillName) ? e.SkillId : e.SkillName;
            var sb = new StringBuilder();
            int shown = 0;
            foreach (FeedTarget t in e.Targets)
            {
                if (t.Outcome == "self" || t.Outcome == "riposte" || t.Outcome == "effect") continue;
                if (shown++ > 0) sb.Append("; ");
                bool self = t.Id == e.ActorId;
                string who = self ? "self" : t.Name;
                switch (t.Outcome)
                {
                    case "miss": sb.Append(actor).Append(" misses ").Append(who).Append(" with ").Append(skill); break;
                    case "dodged": sb.Append(who).Append(" dodges ").Append(actor).Append("'s ").Append(skill); break;
                    case "blocked": sb.Append(actor).Append(" hits ").Append(who).Append(" with ").Append(skill).Append(" (blocked) for ").Append(-t.HpChange); break;
                    case "crit": sb.Append(actor).Append(" crits ").Append(who).Append(" with ").Append(skill).Append(" for ").Append(-t.HpChange); break;
                    case "hit": sb.Append(actor).Append(" hits ").Append(who).Append(" with ").Append(skill).Append(" for ").Append(-t.HpChange); break;
                    case "heal": sb.Append(actor).Append(" heals ").Append(who).Append(" with ").Append(skill).Append(" for ").Append(t.HpChange); break;
                    case "crit-heal": sb.Append(actor).Append(" crit-heals ").Append(who).Append(" with ").Append(skill).Append(" for ").Append(t.HpChange); break;
                    default: sb.Append(actor).Append(" uses ").Append(skill).Append(" on ").Append(who); break;
                }
                AppendExtras(sb, t);
            }
            if (shown == 0) sb.Append(actor).Append(" uses ").Append(skill);
            foreach (FeedTarget t in e.Targets)
            {
                if (t.Outcome == "self")
                {
                    var extra = new StringBuilder();
                    AppendExtras(extra, t);
                    if (extra.Length > 0) sb.Append("; ").Append(actor).Append(':').Append(extra);
                }
                else if (t.Outcome == "riposte")
                {
                    sb.Append("; ").Append(t.Name).Append(" is riposted");
                    if (t.HpChange < 0) sb.Append(" for ").Append(-t.HpChange);
                    AppendExtras(sb, t);
                }
                else if (t.Outcome == "effect" && shown > 0)
                {
                    var extra = new StringBuilder();
                    if (t.HpChange < 0) extra.Append(" takes ").Append(-t.HpChange);
                    else if (t.HpChange > 0) extra.Append(" recovers ").Append(t.HpChange);
                    AppendExtras(extra, t);
                    if (extra.Length > 0) sb.Append("; ").Append(t.Name).Append(':').Append(extra);
                }
            }
            return sb.ToString();
        }

        private static void AppendExtras(StringBuilder sb, FeedTarget t)
        {
            if (t.StressChange != 0) sb.Append(t.StressChange > 0 ? " (+" : " (").Append(t.StressChange).Append(" stress)");
            if (t.TokensGained.Count > 0) sb.Append(" +[").Append(string.Join(", ", t.TokensGained)).Append(']');
            if (t.TokensLost.Count > 0) sb.Append(" -[").Append(string.Join(", ", t.TokensLost)).Append(']');
            if (t.Died) sb.Append(" (killed)");
            else if (t.DeathsDoor) sb.Append(" (Death's Door)");
        }

        // ---------------------------------------------------------------- small helpers

        private static FeedTarget FindTarget(FeedEntry entry, uint id)
        {
            for (int i = 0; i < entry.Targets.Count; i++) if (entry.Targets[i].Id == id) return entry.Targets[i];
            return null;
        }

        private static bool Contains(IReadOnlyList<SkillCalculation.ActorResult> list, SkillCalculation.ActorResult item)
        {
            for (int i = 0; list != null && i < list.Count; i++) if (ReferenceEquals(list[i], item)) return true;
            return false;
        }

        private static bool Is(BattleState a, BattleState b) =>
            a != null && b != null && (ReferenceEquals(a, b) || a.GetName() == b.GetName());

        /// <summary>An actor's name, remembered so it is still known after the game lets go of a dead actor.</summary>
        private string Name(uint id)
        {
            if (id == 0) return "Someone";
            string name = GameCombatDetailApi.ActorName(id);
            if (name != null) { _names[id] = name; return name; }
            if (_names.Count > 400) _names.Clear();
            return _names.TryGetValue(id, out name) ? name : "#" + id;
        }

        private TallyLine Line(Dictionary<uint, TallyLine> into, uint id)
        {
            TallyLine line;
            if (into.TryGetValue(id, out line))
            {
                if (line.Name == null || line.Name.StartsWith("#")) line.Name = Name(id);
                return line;
            }
            line = new TallyLine { ActorId = id, Name = Name(id), IsHero = GameCombatDetailApi.IsHero(id) };
            into[id] = line;
            return line;
        }

        private static void Q(Action a)
        {
            try { a(); } catch (Exception e) { GameCombatDetailApi.LogErrorOnce("feed.unsubscribe", GameCombatDetailApi.Describe(e)); }
        }

        private static void Guarded(string key, Action a)
        {
            try { a(); } catch (Exception e) { GameCombatDetailApi.LogErrorOnce("feed." + key, GameCombatDetailApi.Describe(e)); }
        }
    }
}
