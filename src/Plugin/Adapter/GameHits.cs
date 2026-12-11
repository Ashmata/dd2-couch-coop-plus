using System;
using System.Collections.Generic;
using Assets.Code.Actor.Events;
using Assets.Code.Combat.Events;
using Assets.Code.Dot.Events;
using Assets.Code.Events;
using Assets.Code.Game;
using Assets.Code.Skill;
using Assets.Code.Skill.Events;
using Assets.Code.Source;
using Assets.Code.Token.Events;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>Listens to what the game announces during a fight and hands it to the log. Reads only; nothing escapes into the game.</summary>
    internal sealed class GameHits
    {
        private readonly HitLog _log;
        private readonly Func<long> _now;
        private readonly List<Action> _off = new List<Action>();
        private readonly HashSet<string> _failed = new HashSet<string>();
        private bool _on;

        public GameHits(HitLog log, Func<long> now) { _log = log; _now = now; }

        public void Update()
        {
            if (!_on && GameJourneyApi.Subscribed) { _on = true; Start(); } // the game's event system is up
            _log.Update(_now());
        }

        public void Stop()
        {
            foreach (Action a in _off) try { a(); } catch { }
            _off.Clear();
        }

        private void On<T>(Action<T> work, int priority) where T : EventBase
        {
            Action<T> safe = e =>
            {
                try { if (Singleton<GameModeMgr>.HasInstance() && ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.COMBAT)) work(e); }
                catch (Exception x) { if (_failed.Add(typeof(T).Name)) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][hits] " + typeof(T).Name + " failed (logged once): " + x.GetType().Name + " " + x.Message); }
            };
            try
            {
                EventManager.AddListener(safe, false, priority);
                _off.Add(() => EventManager.RemoveListener(safe));
            }
            catch (Exception x) { Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][hits] no " + typeof(T).Name + ": " + x.GetType().Name); }
        }

        private static string Name(uint id) { return GameCombatDetailApi.ActorName(id); }
        private static string Whole(float n) { return Math.Max(1, (int)Math.Round(n)).ToString(); }

        private void Add(uint actor, string text, SourceType source) { _log.Part(Name(actor), text, source != null && ReferenceEquals(source, SourceType.DOT), _now()); }

        private void Start()
        {
            // First in line, so the skill is known before the damage it does.
            On<EventSkillFinalizeResults>(e =>
            {
                string skill = GameCombatDetailApi.SkillName(e.SkillId);
                if (skill == e.SkillId) skill = null; // no name in the game's texts
                string who = Name(e.PerformerGuid);
                if (who == null) return;
                _log.Skill(who, skill, _now());
                foreach (SkillCalculation.ActorResult r in e.ActorResults)
                    if (r.IsDodge) Add(r.m_TargetActorGuid, "dodged", null);
                    else if (r.IsMiss) Add(r.m_TargetActorGuid, "was missed", null);
            }, EventManager.PRIORITY_VERY_HIGH);
            int last = EventManager.PRIORITY_VERY_LOW;
            On<EventActorHealthDamage>(e =>
            {
                bool dot = ReferenceEquals(e.m_SourceType, SourceType.DOT);
                Add(e.m_ActorGuid, (e.m_HealthDamage < 0.5f ? "no" : Whole(e.m_HealthDamage)) + " damage" + (e.m_IsCrit ? " (crit)" : dot ? " over time" : ""), e.m_SourceType);
                if (e.IsEnteringDeathsDoor) Add(e.m_ActorGuid, "at Death's Door", e.m_SourceType);
            }, last);
            On<EventActorHealthHeal>(e => { if (e.m_HealthChange >= 0.5f) Add(e.m_ActorGuid, "healed " + Whole(e.m_HealthChange) + (e.m_IsCrit ? " (crit)" : ""), e.m_SourceType); }, last);
            On<EventStressDamage>(e => { if (e.m_StressDamageAmount >= 0.5f) Add(e.m_ActorGuid, "+" + Whole(e.m_StressDamageAmount) + " stress", e.m_SourceType); }, last);
            On<EventStressHeal>(e => { if (e.m_StressHealAmount >= 0.5f) Add(e.m_ActorGuid, "-" + Whole(e.m_StressHealAmount) + " stress", e.m_SourceType); }, last);
            On<EventActorResist>(e => { if (e.m_IsPopTextValid) Add(e.m_TargetActorGuid, (e.m_IsAlwaysResist ? "immune to " : "resisted ") + GameMapApi.Title(e.m_ResistId), null); }, last);
            On<EventTokenAdded>(e => { if (e.m_IsPopTextValid && e.m_AddAmount > 0) Add(e.m_ActorGuid, "gets " + GameCombatDetailApi.TokenName(e.m_TokenId) + (e.m_AddAmount > 1 ? " x" + e.m_AddAmount : ""), null); }, last);
            On<EventDotAdded>(e => { if (e.m_Actor != null && e.m_DotDefinition != null) Add(e.m_Actor.ActorGuid, "gets " + GameCombatDetailApi.DotName(e.m_DotDefinition.m_Type), null); }, last);
            // A meltdown (a bad overstress; a good one is Resolute). Hooked like the rest: a failure is logged once and skipped.
            On<EventActorOverstress>(e =>
            {
                if (e.m_OverstressDefinition == null || e.m_OverstressDefinition.IsPositive) return;
                _log.Meltdown(Name(e.m_ActorGuid), _now());
            }, last);
            On<EventActorSurviveDeathsDoor>(e => Add(e.m_ActorGuid, "survived Death's Door", e.m_SourceType), last);
            // First again: the name is gone once the game has cleared the dead away.
            On<EventActorDeath>(e => Add(e.m_DyingActorGuid, "died", e.m_SourceType), EventManager.PRIORITY_VERY_HIGH);
        }
    }
}
