using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Icons;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Journey
{
    /// <summary>
    /// Experiment S16: travel, forks, encounters, the Inn, run start, and the region map.
    /// F3 log everything | Shift+F3 hold the coach for 10 s | Ctrl+F3 take the first option of the decision on screen |
    /// Alt+F3 press the Inn's / setting-out screen's big button (and answer its question) | Ctrl+Shift+F3 log coach progress for 10 s.
    /// See docs/experiments/s16-journey.md. No Harmony patches. Also keeps the adapter's event listeners and hold timer running.
    /// </summary>
    public class JourneyProbe : MonoBehaviour
    {
        private const string Prefix = GameJourneyApi.Prefix;
        private const float SubscribeRetrySeconds = 2f;
        private const float TestSeconds = 10f;

        private float _nextSubscribeTry;
        private bool _subscribeFailureLogged;

        private float _holdTestUntil, _holdTestNextRefresh, _holdTestNextLog;
        private float _progressUntil, _progressNext;
        private int _progressCount;
        private float _progressLastFraction = -1f;
        private int _progressBackwards;

        // ---------------------------------------------------------------- public surface for later layers

        public bool TryReadJourney(out JourneySnapshot snapshot, out string error) => GameJourneyApi.TryReadJourney(out snapshot, out error);
        public bool TryReadMap(out MapSnapshot map, out string error) => GameMapApi.TryReadMap(out map, out error);
        public bool TryReadMapSignature(out int signature) => GameMapApi.TryReadMapSignature(out signature);
        public bool TryReadCoachProgress(out CoachProgress progress) => GameMapApi.TryReadCoachProgress(out progress);
        public bool SetHold(HoldKind kind, bool on, string reason) => GameJourneyApi.SetHold(kind, on, reason);

        // ---------------------------------------------------------------- Unity lifecycle

        private void Awake()
        {
            try { GameJourneyApi.RunHookCheck(Say, Warn); }
            catch (Exception e) { Warn("hook check could not run: " + e.GetType().Name + ": " + e.Message); }
            IconHarvester.UiFinder = GameMapApi.FindUiSprite;
            GameJourneyApi.HoldRequester = this;
            Say("ready. Keys: F3 log journey and map | Shift+F3 hold the coach 10 s | Ctrl+F3 take the first option | Alt+F3 Inn / setting-out button | Ctrl+Shift+F3 coach progress for 10 s");
        }

        private void OnDestroy()
        {
            try { GameJourneyApi.SetHold(HoldKind.Fork, false, "plugin stopping"); } catch { }
            GameJourneyApi.HoldSpeedCap = false;
            try { GameJourneyApi.Unsubscribe(); } catch { }
        }

        private void Update()
        {
            try
            {
                float now = Time.unscaledTime;
                if (!GameJourneyApi.Subscribed && now >= _nextSubscribeTry)
                {
                    _nextSubscribeTry = now + SubscribeRetrySeconds;
                    if (GameJourneyApi.TrySubscribe(out string error)) Say("listening to the game's travel, encounter and Inn events");
                    else if (!_subscribeFailureLogged) { _subscribeFailureLogged = true; Say("not listening yet (will keep trying): " + error); }
                }
                GameJourneyApi.TickHold();
                TickHoldTest(now);
                TickProgressTest(now);

                if (!JourneyInput.F3Down()) return;
                bool shift = JourneyInput.ShiftHeld(), ctrl = JourneyInput.CtrlHeld(), alt = JourneyInput.AltHeld();
                if (alt && (shift || ctrl)) { Say("that key combination does nothing. Use F3, Shift+F3, Ctrl+F3, Alt+F3 or Ctrl+Shift+F3."); return; }
                if (ctrl && shift) StartProgressTest(now);
                else if (shift) ToggleHoldTest(now);
                else if (ctrl) TakeFirstOption();
                else if (alt) PressBigButton();
                else LogEverything();
            }
            catch (Exception e) { Warn("probe error (ignored): " + e.GetType().Name + ": " + e.Message); }
        }

        // ---------------------------------------------------------------- F3

        private void LogEverything()
        {
            Say("F3 pressed: journey, map and coach progress follow. listening=" + GameJourneyApi.Subscribed);
            float t0 = Time.realtimeSinceStartup;
            LogJourney("F3");
            float t1 = Time.realtimeSinceStartup;
            if (GameMapApi.TryReadMap(out MapSnapshot map, out string error)) foreach (string line in map.ToLines()) Say(line);
            else Warn("F3: MAP READ FAILED: " + error);
            float t2 = Time.realtimeSinceStartup;
            GameMapApi.TryReadCoachProgress(out CoachProgress p);
            float t3 = Time.realtimeSinceStartup;
            Say(p.ToString());
            Say($"F3: read times: journey {(t1 - t0) * 1000f:0.0} ms, map {(t2 - t1) * 1000f:0.0} ms, coach progress {(t3 - t2) * 1000f:0.00} ms (journey and map include writing these log lines)");
            Say("F3: " + GameJourneyApi.StatsLine());
            if (!IconHarvester.ReportItemsNow(Time.unscaledTime)) Say("F3: no icon harvester yet, so pictures were not looked for.");
        }

        private static JourneySnapshot LogJourney(string key)
        {
            if (!GameJourneyApi.TryReadJourney(out JourneySnapshot snap, out string error)) { Warn(key + ": JOURNEY READ FAILED: " + error); return null; }
            foreach (string line in snap.ToLines()) Say(line);
            return snap;
        }

        // ---------------------------------------------------------------- Shift+F3

        private void ToggleHoldTest(float now)
        {
            if (_holdTestUntil > now)
            {
                _holdTestUntil = 0f;
                GameJourneyApi.SetHold(HoldKind.Fork, false, "Shift+F3 pressed again");
                GameJourneyApi.HoldSpeedCap = false;
                Say("Shift+F3: hold test stopped early; the coach is free.");
                return;
            }
            GameJourneyApi.HoldSpeedCap = false;
            if (!GameJourneyApi.SetHold(HoldKind.Fork, true, "Shift+F3 test"))
            {
                Warn("Shift+F3: HOLD NOT SET: " + GameJourneyApi.LastHoldError);
                return;
            }
            _holdTestUntil = now + TestSeconds;
            _holdTestNextRefresh = now + 1f;
            _holdTestNextLog = now;
            Say($"Shift+F3: HOLD ON for {TestSeconds:0} s. First half: driving input blocked only (lets go by itself). Second half: top speed capped at zero as well. " +
                "Keep trying to drive and watch whether the coach stops in each half. Press Shift+F3 again to stop early.");
        }

        private void TickHoldTest(float now)
        {
            if (_holdTestUntil <= 0f) return;
            if (now >= _holdTestUntil)
            {
                _holdTestUntil = 0f;
                GameJourneyApi.SetHold(HoldKind.Fork, false, "Shift+F3 test finished");
                GameJourneyApi.HoldSpeedCap = false;
                GameMapApi.TryReadCoachProgress(out CoachProgress end);
                Say("Shift+F3: HOLD OFF after the test. The coach should drive normally again. " + end);
                return;
            }
            if (now >= _holdTestNextRefresh)
            {
                _holdTestNextRefresh = now + 1f;
                GameJourneyApi.HoldSpeedCap = _holdTestUntil - now <= TestSeconds / 2f;
                if (!GameJourneyApi.SetHold(HoldKind.Fork, true, "Shift+F3 test")) Warn("Shift+F3: hold refresh failed: " + GameJourneyApi.LastHoldError);
            }
            if (now >= _holdTestNextLog)
            {
                _holdTestNextLog = now + 1f;
                GameMapApi.TryReadCoachProgress(out CoachProgress p);
                Say($"  hold test [{(GameJourneyApi.HoldSpeedCap ? "input blocked + speed cap" : "input blocked only")}]: held={GameJourneyApi.IsHeld} speed={p.Speed:0.00} {p.Motion} rowFraction={p.RowFraction:0.000} ({_holdTestUntil - now:0} s left)");
            }
        }

        // ---------------------------------------------------------------- Ctrl+Shift+F3

        private void StartProgressTest(float now)
        {
            _progressUntil = now + TestSeconds;
            _progressNext = now;
            _progressCount = 0;
            _progressBackwards = 0;
            _progressLastFraction = -1f;
            Say($"Ctrl+Shift+F3: logging coach progress 5 times a second for {TestSeconds:0} s. Drive now.");
        }

        private void TickProgressTest(float now)
        {
            if (_progressUntil <= 0f || now < _progressNext) return;
            if (now >= _progressUntil)
            {
                _progressUntil = 0f;
                Say($"Ctrl+Shift+F3: done. {_progressCount} samples, region fraction went backwards {_progressBackwards} time(s) (0 is what we want while driving forwards).");
                return;
            }
            _progressNext = now + 0.2f;
            if (!GameMapApi.TryReadCoachProgress(out CoachProgress p)) { Say("  progress: not available"); return; }
            _progressCount++;
            if (_progressLastFraction >= 0f && p.RegionFraction < _progressLastFraction - 0.00001f) _progressBackwards++;
            _progressLastFraction = p.RegionFraction;
            Say("  progress " + _progressCount + ": " + p);
        }

        // ---------------------------------------------------------------- Ctrl+F3

        private void TakeFirstOption()
        {
            Say("Ctrl+F3 pressed: take the FIRST option of the decision on screen. BEFORE follows.");
            JourneySnapshot before = LogJourney("Ctrl+F3");
            if (before == null) return;
            bool ok;
            string error, what;
            if (before.Moment == MomentKinds.Fork)
            {
                ForkOption pick = null;
                foreach (ForkOption o in before.Fork.Options) if (o.Selectable) { pick = o; break; }
                if (pick == null) { Say("Ctrl+F3: NOT DONE, no road at this fork can be chosen right now."); return; }
                what = $"fork option {pick.Id} ({pick.Direction}, {pick.NodeName})";
                ok = GameJourneyApi.TryChooseFork(pick.Id, out error);
            }
            else if (before.Moment == MomentKinds.NodeChoice)
            {
                NodeOption pick = null;
                foreach (NodeOption o in before.NodeChoice.Options) if (o.Selectable) { pick = o; break; }
                if (pick == null) { Say("Ctrl+F3: NOT DONE, no choice here can be taken right now."); return; }
                what = $"encounter option of hero {pick.HeroId} \"{pick.HeroName}\"";
                ok = GameJourneyApi.TryChooseNodeOption(pick.Id, out error);
            }
            else if (before.Region != null && (before.Moment == MomentKinds.RegionChoice || before.Moment == MomentKinds.InnPhase))
            {
                what = $"highlight region 0 \"{before.Region.Options[0].Name}\" (nothing final)";
                ok = GameJourneyApi.TrySelectRegion(0, out error);
            }
            else if (before.Moment == MomentKinds.Confession)
            {
                ConfessionOption pick = null;
                foreach (ConfessionOption o in before.Confession.Options) if (!o.Locked) { pick = o; break; }
                if (pick == null) { Say("Ctrl+F3: NOT DONE, every expedition is locked."); return; }
                what = $"highlight expedition \"{pick.Name}\" (nothing final)";
                ok = GameJourneyApi.TryChooseConfession(pick.Id, out error);
            }
            else
            {
                Say($"Ctrl+F3: NOT DONE, nothing to choose right now (moment={before.Moment}). Use it at a fork, an encounter, the Inn or the expedition choice.");
                return;
            }
            if (ok) Say($"Ctrl+F3: ACCEPTED: {what}. Called: {GameJourneyApi.LastActionNote}. AFTER follows.");
            else Warn($"Ctrl+F3: REFUSED: {what}: {error}" + (GameJourneyApi.LastActionNote != null ? " (called: " + GameJourneyApi.LastActionNote + ")" : " Nothing was sent to the game.") + " AFTER follows.");
            LogJourney("Ctrl+F3");
        }

        // ---------------------------------------------------------------- Alt+F3

        private void PressBigButton()
        {
            Say("Alt+F3 pressed: the Inn's / setting-out screen's big button. BEFORE follows.");
            JourneySnapshot before = LogJourney("Alt+F3");
            if (before == null) return;
            bool atInn = before.Place.Kind == PlaceKinds.Inn, atEmbark = before.Place.Kind == PlaceKinds.Embark;
            if (!atInn && !atEmbark) { Say("Alt+F3: NOT DONE, this key only works at the Inn and on the setting-out screen."); return; }
            bool ok;
            string error, what;
            if (before.Dialog != null)
            {
                what = $"answer YES to \"{before.Dialog.Title}\"";
                ok = GameJourneyApi.TryConfirmDialog(true, out error);
            }
            else if (atEmbark)
            {
                what = "Embark (setting-out screen)";
                ok = GameJourneyApi.TryEmbark(out error);
            }
            else if (before.Inn != null && !before.Inn.CanEmbark)
            {
                what = "open the region screen (no region is chosen yet, so the game will not let the party leave)";
                ok = GameJourneyApi.TryOpenRegionSelect(out error);
            }
            else
            {
                what = "Embark (leave the Inn); the game should now ask to confirm, press Alt+F3 again to say yes";
                ok = GameJourneyApi.TryAdvanceInn(out error);
            }
            if (ok) Say($"Alt+F3: ACCEPTED: {what}. Called: {GameJourneyApi.LastActionNote}. AFTER follows.");
            else Warn($"Alt+F3: REFUSED: {what}: {error}. Nothing was sent to the game. AFTER follows.");
            LogJourney("Alt+F3");
        }

        private static void Say(string message) => Plugin.Log?.LogInfo($"{Prefix} {message}");

        private static void Warn(string message) => Plugin.Log?.LogWarning($"{Prefix} {message}");
    }
}
