using System;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using HarmonyLib;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>
    /// What ties the mod to the game for as long as it runs: installs the guards on the host's mouse, listens to the
    /// game's travel events, keeps the coach held while the group votes, and writes to the log which parts of the game
    /// the mod found (the first thing to read after a game update). Every step stands alone: one that fails is logged
    /// and the others go on. Shows the guard's short notices ("Quinn is choosing for Vann") at the bottom left.
    /// </summary>
    public sealed class GameHooks : MonoBehaviour
    {
        public const string HarmonyId = "ashmatonia.dd2couchcoopplus.guard";
        internal const string CombatPrefix = "[Dd2CouchCoopPlus][combat]";
        private const float RetrySeconds = 2f;

        private readonly GameCombatApi.Listeners _fight = new GameCombatApi.Listeners();
        private float _nextTry;
        private bool _journeyLogged, _fightLogged, _updateLogged;
        private GUIStyle _style;

        private static void Info(string prefix, string text) { Plugin.Log?.LogInfo(prefix + " " + text); }
        private static void Warn(string prefix, string text) { Plugin.Log?.LogWarning(prefix + " " + text); }

        private static void Step(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Warn("[Dd2CouchCoopPlus]", what + " failed: " + e.GetType().Name + ": " + e.Message); }
        }

        private void Awake()
        {
            Step("mouse guard", () => NativeInputGuard.Install(new Harmony(HarmonyId)));
            Step("shop guard", () => ShopGate.Install(new Harmony(HarmonyId)));
            Step("embark guard", () => PartyGate.Install(new Harmony(HarmonyId)));
            Step("fight check", () => GameCombatApi.RunHookCheck(s => Info(CombatPrefix, s), s => Warn(CombatPrefix, s)));
            Step("party check", () => GamePartyApi.RunHookCheck(s => Info(GamePartyApi.Prefix, s), s => Warn(GamePartyApi.Prefix, s)));
            Step("journey check", () => GameJourneyApi.RunHookCheck(s => Info(GameJourneyApi.Prefix, s), s => Warn(GameJourneyApi.Prefix, s)));
            Step("fight detail check", () => GameCombatDetailApi.RunHookCheck(s => Info(GameCombatDetailApi.Prefix, s), s => Warn(GameCombatDetailApi.Prefix, s)));
            Step("map pictures", () => IconHarvester.UiFinder = GameMapApi.FindUiSprite);
            Step("coach hold", () => GameJourneyApi.HoldRequester = this);
            // For the log only: a play session is read back from these lines.
            _fight.StateChangedCb = (from, to, actor, team) => Info(CombatPrefix, "state " + from + " -> " + to + ", actor " + actor);
            _fight.BeginCb = (index, loaded) =>
            {
                GameCombatDetailApi.ClearTextCaches(); // trinkets, skills and upgrades may have changed since the last fight
                Info(CombatPrefix, "battle begins, index " + index + ", loaded from a save " + loaded);
            };
            _fight.ResultCb = text => Info(CombatPrefix, "battle result " + text);
            _fight.RoundCb = round => Info(CombatPrefix, "round " + round);
        }

        private void Update()
        {
            try
            {
                float now = Time.unscaledTime;
                if (now >= _nextTry && (!GameJourneyApi.Subscribed || !_fight.Subscribed))
                {
                    _nextTry = now + RetrySeconds;
                    string error;
                    if (!GameJourneyApi.Subscribed)
                    {
                        if (GameJourneyApi.TrySubscribe(out error)) Info(GameJourneyApi.Prefix, "listening to the game's travel, encounter and Inn events");
                        else if (!_journeyLogged) { _journeyLogged = true; Info(GameJourneyApi.Prefix, "not listening yet (will keep trying): " + error); }
                    }
                    if (!_fight.Subscribed && GameCombatApi.EventBusReady() && !_fight.TrySubscribe(out error) && !_fightLogged)
                    {
                        _fightLogged = true;
                        Warn(CombatPrefix, "could not listen to fight events for the log: " + error);
                    }
                }
                GameJourneyApi.TickHold();
            }
            catch (Exception e)
            {
                if (!_updateLogged) Warn("[Dd2CouchCoopPlus]", "game hooks error (logged once): " + e.GetType().Name + ": " + e.Message);
                _updateLogged = true;
            }
        }

        private void OnGUI()
        {
            try
            {
                string notice = NativeInputGuard.ManagementNotice, decided = NativeInputGuard.DecisionNotice;
                bool blocking = NativeInputGuard.IsBlocking && Plugin.TestKeys; // players have the banner for this
                if (notice == null && decided == null && !blocking) return;
                if (_style == null)
                {
                    _style = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = false }; // player names are shown as typed, never as markup
                    _style.normal.textColor = new Color(1f, 0.85f, 0.3f);
                }
                float y = Screen.height - 34f; // lines stack upwards
                if (blocking) { Line("Guard ON: " + NativeInputGuard.Reason + ", blocked " + NativeInputGuard.BlockedCount, y); y -= 24f; }
                if (notice != null) { Line(notice, y); y -= 24f; }
                if (decided != null) Line(decided, y);
            }
            catch { /* drawing must never disturb the game */ }
        }

        private void Line(string text, float y)
        {
            var rect = new Rect(12f, y, Screen.width - 24f, 26f);
            Color old = GUI.color; // a dark copy underneath, so the line reads on bright scenes
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, _style);
            GUI.color = old;
            GUI.Label(rect, text, _style);
        }

        private void OnDestroy()
        {
            try { _fight.Unsubscribe(); } catch { }
            try { GameJourneyApi.SetHold(HoldKind.Fork, false, "plugin stopping"); } catch { }
            try { GameJourneyApi.HoldSpeedCap = false; } catch { }
            try { GameJourneyApi.Unsubscribe(); } catch { }
            try { NativeInputGuard.Uninstall(); } catch { }
        }
    }
}
