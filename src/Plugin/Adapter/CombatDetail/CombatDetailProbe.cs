using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail
{
    /// <summary>
    /// Experiment S17: read-only combat detail for the phone controller.
    /// F2 log every actor's detail | Shift+F2 log previews for every legal skill/target of the acting hero |
    /// Ctrl+F2 dump the last 20 feed entries and the totals. See docs/experiments/s17-combat-detail.md.
    /// No Harmony patches. Nothing here raises a game event or changes game state.
    /// </summary>
    public class CombatDetailProbe : MonoBehaviour
    {
        private const string Prefix = GameCombatDetailApi.Prefix;
        private const float SubscribeRetrySeconds = 2f;

        private readonly CombatFeed _feed = new CombatFeed();
        private float _nextSubscribeTry;
        private bool _subscribeFailureLogged;

        // ---------------------------------------------------------------- public surface for later layers (plain values only)

        public bool TryReadActorDetail(uint actorId, out ActorDetail detail, out string error) =>
            GameCombatDetailApi.TryReadActorDetail(actorId, out detail, out error);

        public bool TryReadAllActorDetails(out List<ActorDetail> details, out string error) =>
            GameCombatDetailApi.TryReadAllActorDetails(out details, out error);

        public bool TryPreview(uint actorId, string skillId, uint targetId, out SkillPreview preview, out string error) =>
            GameCombatDetailApi.TryPreview(actorId, skillId, targetId, out preview, out error);

        public bool TryPreviewAll(uint actorId, out SkillPreviewBatch batch, out string error) =>
            GameCombatDetailApi.TryPreviewAll(actorId, out batch, out error);

        /// <summary>Feed entries newer than <paramref name="lastId"/>, oldest first (at most the last 100 are kept).</summary>
        public List<FeedEntry> GetFeedSince(long lastId) => _feed.GetSince(lastId);

        public long LastFeedId => _feed.LastId;

        public FightTally GetTally() => _feed.GetTally();

        // ---------------------------------------------------------------- Unity lifecycle

        private void Awake()
        {
            try { GameCombatDetailApi.RunHookCheck(Say, Warn); }
            catch (Exception e) { Warn("hook check could not run: " + e.GetType().Name + ": " + e.Message); }
            Say("ready. Keys: F2 log actor detail | Shift+F2 log skill previews of the acting hero | Ctrl+F2 dump fight feed and totals");
        }

        private void Update()
        {
            try
            {
                if (!_feed.Subscribed && Time.unscaledTime >= _nextSubscribeTry)
                {
                    _nextSubscribeTry = Time.unscaledTime + SubscribeRetrySeconds;
                    if (GameCombatApi.EventBusReady())
                    {
                        if (_feed.TrySubscribe(out string error)) Say("fight feed listening to game events");
                        else if (!_subscribeFailureLogged) { _subscribeFailureLogged = true; Warn("fight feed could not subscribe (will keep trying): " + error); }
                    }
                }
                _feed.Tick();

                if (!DetailInput.F2Down()) return;
                if (DetailInput.AltHeld()) return;
                bool shift = DetailInput.ShiftHeld(), ctrl = DetailInput.CtrlHeld();
                if (shift && ctrl) { Say("Shift+Ctrl+F2 does nothing. Use F2, Shift+F2 or Ctrl+F2."); return; }
                if (shift) LogPreviews();
                else if (ctrl) LogFeed();
                else LogActors();
            }
            catch (Exception e) { Warn("probe error (ignored): " + e.GetType().Name + ": " + e.Message); }
        }

        private void OnDestroy()
        {
            try { _feed.Unsubscribe(); } catch { }
        }

        // ---------------------------------------------------------------- F2

        private void LogActors()
        {
            Say("F2 pressed: detail of every actor in the fight follows.");
            float started = Time.realtimeSinceStartup;
            if (!GameCombatDetailApi.TryReadAllActorDetails(out List<ActorDetail> details, out string error)) { Warn("F2: READ FAILED: " + error); return; }
            float firstMs = (Time.realtimeSinceStartup - started) * 1000f;
            // Second read shows the steady cost once the texts are cached.
            started = Time.realtimeSinceStartup;
            GameCombatDetailApi.TryReadAllActorDetails(out _, out _);
            float secondMs = (Time.realtimeSinceStartup - started) * 1000f;
            foreach (ActorDetail d in details)
                foreach (string line in d.ToLines()) Say(line);
            Say($"F2: {details.Count} actor(s); first read {firstMs:0.00} ms, repeat read {secondMs:0.00} ms");
        }

        // ---------------------------------------------------------------- Shift+F2

        private void LogPreviews()
        {
            uint actorId = GameCombatDetailApi.CurrentActorId();
            Say($"Shift+F2 pressed: previews for every legal skill/target of the acting actor {actorId} follow.");
            // First with the normal budget (what the bridge will get), then without a limit so every pair is logged.
            if (!GameCombatDetailApi.TryPreviewAll(actorId, out SkillPreviewBatch budgeted, out string error)) { Warn("Shift+F2: " + error); return; }
            Say($"Shift+F2: with the {GameCombatDetailApi.DefaultBudgetMs:0.#} ms budget: {budgeted.Previews.Count} preview(s), partial={budgeted.Partial}, skipped={budgeted.Skipped}, live={budgeted.Live}, static={budgeted.Static}, {budgeted.Milliseconds:0.00} ms");
            if (!GameCombatDetailApi.TryPreviewAll(actorId, 0f, out SkillPreviewBatch all, out error)) { Warn("Shift+F2: " + error); return; }
            foreach (SkillPreview p in all.Previews) Say("  " + p.ToLine());
            Say($"Shift+F2: without a limit (texts now cached): {all.Previews.Count} preview(s), live={all.Live}, static={all.Static}, {all.Milliseconds:0.00} ms");
            if (all.Previews.Count == 0) Say("Shift+F2: nothing listed. Press it while a hero is waiting for your choice.");
        }

        // ---------------------------------------------------------------- Ctrl+F2

        private void LogFeed()
        {
            List<FeedEntry> entries = _feed.GetSince(0);
            int from = Math.Max(0, entries.Count - 20);
            Say($"Ctrl+F2 pressed: last {entries.Count - from} of {entries.Count} kept feed entries (newest id {_feed.LastId}), then the totals. Listening={_feed.Subscribed}");
            for (int i = from; i < entries.Count; i++)
            {
                FeedEntry e = entries[i];
                Say("  " + e);
                foreach (FeedTarget t in e.Targets)
                    Say($"      target {t.Id} \"{t.Name}\" outcome={t.Outcome} hp={t.HpChange:+0;-0;0} stress={t.StressChange:+0;-0;0}" +
                        (t.TokensGained.Count > 0 ? " gained=[" + string.Join(", ", t.TokensGained) + "]" : "") +
                        (t.TokensLost.Count > 0 ? " lost=[" + string.Join(", ", t.TokensLost) + "]" : "") +
                        (t.Died ? " DIED" : "") + (t.DeathsDoor ? " DEATHS-DOOR" : ""));
            }
            FightTally tally = _feed.GetTally();
            Say($"  totals, this fight (fights seen since start: {tally.FightsSeen}):");
            foreach (TallyLine l in tally.Fight) Say("    " + l);
            Say("  totals, this run since the plugin started:");
            foreach (TallyLine l in tally.Run) Say("    " + l);
        }

        private static void Say(string message) => Plugin.Log?.LogInfo($"{Prefix} {message}");

        private static void Warn(string message) => Plugin.Log?.LogWarning($"{Prefix} {message}");
    }
}
