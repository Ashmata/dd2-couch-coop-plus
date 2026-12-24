using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Actor;
using Assets.Code.Boss;
using Assets.Code.Boss.Events;
using Assets.Code.Combat;
using Assets.Code.Events;
using Assets.Code.Game;
using Assets.Code.Game.Events;
using Assets.Code.Inn;
using Assets.Code.Inn.Events;
using Assets.Code.Inn.Presentation;
using Assets.Code.Library;
using Assets.Code.Map;
using Assets.Code.Map.Events;
using Assets.Code.Map.Generation;
using Assets.Code.Map.Generation.Biome;
using Assets.Code.Map.Generation.Biome.Events;
using Assets.Code.Map.Generation.Row;
using Assets.Code.Map.Minimap;
using Assets.Code.Story;
using Assets.Code.Story.Events;
using Assets.Code.UI;
using Assets.Code.UI.Canvases;
using Assets.Code.UI.Managers;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Story;
using Assets.Code.UI.Widgets;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Icons;
using TMPro;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Journey
{
    /// <summary>
    /// Reading the game: the gate, which screen waits for the party, timing, and the widgets kept between reads.
    /// Part of <see cref="GameJourneyApi"/> (Adapter/Journey/GameJourneyApi.cs).
    /// </summary>
    internal static partial class GameJourneyApi
    {
        // ================================================================ read
        //
        // Two speeds. Every call does the GATE: game mode, a few flags the game keeps in its screen list, the
        // event tick, and (at the Inn) a handful of getters. If the gate looks exactly as it did at the last
        // full read and that read is recent enough, the previous snapshot object is handed back untouched.
        // Otherwise the DETAIL read builds a new snapshot for whatever the gate says can be on screen, using
        // widget references kept from earlier reads. Nothing in the gate searches the scene.

        /// <summary>While a decision screen is up the detail read is repeated at least this often (things like "is this option clickable" have no event).</summary>
        public const float LiveRefreshSeconds = 0.5f;
        /// <summary>With nothing on screen the detail read is still repeated this often, as a safety net.</summary>
        public const float IdleRefreshSeconds = 2f;
        public const double SlowReadMs = 8.0, NoteworthyMs = 2.0;

        private static JourneySnapshot s_last;
        private static int s_lastGate;
        private static float s_lastDetailAt;
        private static bool s_force = true;
        private static int s_version;

        /// <summary>Makes the next read a full one. Called after every action and whenever a read failed.</summary>
        public static void Invalidate() { s_force = true; }

        public static bool TryReadJourney(out JourneySnapshot snap, out string error)
        {
            bool changed;
            return TryReadJourneyFast(out snap, out changed, out error);
        }

        /// <summary>
        /// Same as <see cref="TryReadJourney"/>, and also says whether the snapshot was rebuilt.
        /// <paramref name="changed"/> false = the very same object as last time (nothing to redo);
        /// true = a fresh snapshot (its content may or may not differ; <see cref="JourneySnapshot.Version"/> went up).
        /// </summary>
        public static bool TryReadJourneyFast(out JourneySnapshot snap, out bool changed, out string error)
        {
            error = null;
            changed = false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Gate g = ReadGate();
                float now = Time.unscaledTime;
                float maxAge = g.Live ? LiveRefreshSeconds : IdleRefreshSeconds;
                if (!s_force && s_last != null && g.Signature == s_lastGate && now - s_lastDetailAt < maxAge && now >= s_lastDetailAt)
                {
                    snap = s_last;
                    s_gateStats.Add(Ms(t0));
                    MinuteLog(now);
                    return true;
                }
                s_secCount = 0;
                s_secMark = System.Diagnostics.Stopwatch.GetTimestamp();
                Mark("gate", t0);
                var fresh = new JourneySnapshot();
                BuildSnapshot(fresh, g);
                fresh.Version = ++s_version;
                s_last = fresh;
                s_lastGate = g.Signature;
                s_lastDetailAt = now;
                s_force = false;
                snap = fresh;
                changed = true;
                double ms = Ms(t0);
                s_detailStats.Add(ms);
                if (ms > SlowReadMs) WarnSlow(ms, fresh);
                MinuteLog(now);
                return true;
            }
            catch (Exception e)
            {
                s_force = true;
                s_exceptions++;
                snap = new JourneySnapshot();
                changed = true;
                error = Describe(e);
                LogErrorOnce("TryReadJourney", error);
                return false;
            }
        }

        // ---------------------------------------------------------------- gate

        private struct Gate
        {
            public string Mode;
            public bool Combat, Inn, Driving, Embark, HeroSelect;
            public bool Story, Dialog, Lair, Boss, ForkActive, RegionScreen;
            public CommonUiBhv Ui;
            /// <summary>Which controller tab matches the window the host has open: heroes, bag, map or null.</summary>
            public string HostScreen;
            /// <summary>On the road: the bag window is open; it is open by itself (no loot or shop beside it); how many stacks too many the bag holds.</summary>
            public bool BagShown, BagOpen;
            public int BagOver;
            public int Signature;
            /// <summary>A decision screen is (or may be) up: refresh the detail more often.</summary>
            public bool Live { get { return Story || Dialog || Lair || Boss || ForkActive || RegionScreen || Embark; } }
        }

        private static GameModeType s_modeRef;
        private static string s_modeName;
        private static int s_modeKind; // 0 other, 1 combat, 2 inn, 3 driving, 4 embark, 5 hero select

        /// <summary>The title screen's mode, read directly (the poll may not be running yet).</summary>
        public static bool AtMainMenu
        {
            get
            {
                try { return Singleton<GameModeMgr>.HasInstance() && GameModeMgr.CurrentMode != null && ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.MAIN_MENU); }
                catch { return false; }
            }
        }

        /// <summary>The bag window is open and nothing that needs it (loot, a shop, the hospital) is open beside it.</summary>
        private static bool BagAlone(CommonUiBhv ui) { return ui != null && ui.IsInventoryActive && !ui.IsLootActive && !ui.IsAnyStoreActive && !ui.IsHospitalActive; }

        /// <summary>
        /// Closes the bag window as its close button and I do. For the bag the game opened because it was too full to drive:
        /// it stays open afterwards, without a close button. Refused while it is still too full, while something else is
        /// open with it, and while the host has an item in hand.
        /// </summary>
        public static bool TryCloseBag(out string error)
        {
            error = null;
            LastActionNote = null;
            try
            {
                CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null;
                if (InFight() || !ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.DRIVING)) { error = "Not on the road"; return false; }
                if (!BagAlone(ui)) { error = "The bag is not open by itself"; return false; }
                if (ui.IsConfirmationDialogActive) { error = "The game is asking something"; return false; }
                if (ui.IsCharacterSheetActive || ui.IsStageCoachSheetActive) { error = "Another window is open beside the bag"; return false; }
                if (Singleton<GameTypeMgr>.Instance.PlayerInventory.IsOverfilled) { error = "The bag is still too full"; return false; }
                if (SingletonMonoBehaviour<DragCanvasUiBhv>.HasInstance(false))
                {
                    DragCanvasUiBhv hand = SingletonMonoBehaviour<DragCanvasUiBhv>.Instance;
                    if (hand.IsDragging || hand.IsSlotSelect) { error = "The host is moving an item"; return false; }
                }
                Invalidate();
                Native(() => ui.HidePlayerInventory());
                LastActionNote = "CommonUiBhv.HidePlayerInventory()";
                return true;
            }
            catch (Exception e) { return Fail("TryCloseBag", e, out error); }
        }

        private static Gate ReadGate()
        {
            var g = new Gate();
            GameModeType mode = null;
            try { mode = Singleton<GameModeMgr>.HasInstance() ? GameModeMgr.CurrentMode : null; } catch { s_exceptions++; }
            if (!ReferenceEquals(mode, s_modeRef) || (mode != null && s_modeName == null))
            {
                s_modeRef = mode;
                s_modeName = mode?.GetName();
                s_modeKind = s_modeName == null ? 0
                    : s_modeName == GameModeType.COMBAT?.GetName() ? 1
                    : s_modeName == GameModeType.INN?.GetName() ? 2
                    : s_modeName == GameModeType.DRIVING?.GetName() ? 3
                    : s_modeName == GameModeType.EMBARK?.GetName() ? 4
                    : s_modeName == GameModeType.HERO_SELECT?.GetName() ? 5 : 0;
            }
            g.Mode = s_modeName;
            bool fight = false;
            try { fight = InFight(); } catch { s_exceptions++; }
            g.Combat = s_modeKind == 1 || fight;
            g.Inn = s_modeKind == 2;
            g.Driving = s_modeKind == 3;
            g.Embark = s_modeKind == 4;
            g.HeroSelect = s_modeKind == 5;

            unchecked
            {
                int h = 17 * 31 + s_modeKind;
                h = h * 31 + ChangeTick;
                h = h * 31 + (fight ? 1 : 0);
                h = h * 31 + (IsHeld ? 1 : 0);
                h = h * 31 + (Subscribed ? 1 : 0);

                // Flags the game answers from its own list of open screens (no scene search).
                CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null;
                g.Ui = ui;
                if (ui != null)
                {
                    try
                    {
                        g.Dialog = ui.IsConfirmationDialogActive;
                        if (g.Combat) g.Lair = ui.IsDungeonConfirmationDialogActive();
                        if (g.Driving) g.Story = ui.IsStoryScreenActive;
                        if (!g.Combat && !g.Inn) g.Boss = ui.IsBossSelectActive;
                        if (!g.Combat)
                            g.HostScreen = ui.IsCharacterSheetActive ? "heroes"
                                : ui.IsLootActive || ui.IsAnyStoreActive || ui.IsInventoryActive || ui.IsInnStorageActive || ui.IsStageCoachSheetActive ? "bag"
                                : ui.IsMinimapActive ? "map" : null;
                    }
                    catch (Exception e) { s_exceptions++; s_force = true; LogErrorOnce("gate.flags", Describe(e)); }
                }
                g.ForkActive = g.Driving && !g.Story && ForkMayBeUp();
                if (s_modeName != null && s_modeName == GameModeType.MAIN_MENU?.GetName()) g.HostScreen = "drive"; // the main menu needs the mouse
                if (g.Driving && !g.Combat && g.HostScreen != null)
                {
                    try
                    {
                        g.BagShown = ui.IsInventoryActive;
                        g.BagOpen = BagAlone(ui);
                        if (g.BagShown) g.BagOver = Singleton<GameTypeMgr>.Instance.PlayerInventory.OverfilledCount;
                    }
                    catch (Exception e) { s_exceptions++; LogErrorOnce("gate.bag", Describe(e)); }
                }
                h = h * 31 + (g.HostScreen == null ? 0 : g.HostScreen[0]);
                h = h * 31 + (g.BagShown ? 1 + 2 * g.BagOver : 0) + (g.BagOpen ? 1 : 0);
                h = h * 31 + ((g.Dialog ? 1 : 0) | (g.Lair ? 2 : 0) | (g.Story ? 4 : 0) | (g.Boss ? 8 : 0) | (g.ForkActive ? 16 : 0) | (ui != null ? 32 : 0));

                if (g.Inn)
                {
                    try
                    {
                        if (Singleton<InnBhv>.HasInstance())
                        {
                            InnBhv inn = Singleton<InnBhv>.Instance;
                            h = h * 31 + (int)inn.GetInnState();
                            bool chosen = inn.HasSelectedBiomeChoice();
                            h = h * 31 + (chosen ? 1 + inn.GetSelectedBiomeChoiceIndex() : 0);
                            h = h * 31 + (inn.GetCanEmbark() ? 1 : 0);
                        }
                        if (SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false))
                        {
                            InnPresentationBhv pres = SingletonMonoBehaviour<InnPresentationBhv>.Instance;
                            g.RegionScreen = pres.IsBiomeSelectScreenActive;
                            h = h * 31 + (g.RegionScreen ? 1 : 0) + (pres.HasSubScreensActive() ? 2 : 0);
                        }
                    }
                    catch (Exception e) { s_exceptions++; s_force = true; LogErrorOnce("gate.inn", Describe(e)); }
                }
                if (g.Embark && s_embarkUi != null)
                {
                    try { h = h * 31 + (s_embarkUi.IsApplying ? 1 : 0) + (s_embarkUi.HasRelationshipsApplied ? 2 : 0) + (s_embarkUi.isActiveAndEnabled ? 4 : 0) + 8 * Get(s_embarkUi, "m_relationshipCount", 0); }
                    catch { s_exceptions++; }
                }
                g.Signature = h;
            }
            return g;
        }

        // ---------------------------------------------------------------- detail

        private static void BuildSnapshot(JourneySnapshot s, Gate g)
        {
            s.ChangeTick = ChangeTick;
            s.LastEvent = LastEventName;
            s.GameMode = g.Mode;
            s.HostScreen = g.HostScreen;
            s.BagShown = g.BagShown;
            s.BagOpen = g.BagOpen;
            s.BagOver = g.BagOver;
            bool combat = g.Combat, inn = g.Inn, driving = g.Driving, embark = g.Embark, story = g.Story;

            // ---- place
            if (combat) { s.Place.Kind = PlaceKinds.Combat; s.Place.Title = "In a fight"; }
            else if (inn) { s.Place.Kind = PlaceKinds.Inn; s.Place.Title = "At the Inn"; }
            else if (embark) { s.Place.Kind = PlaceKinds.Embark; s.Place.Title = "Setting out"; }
            else if (g.HeroSelect) { s.Place.Kind = PlaceKinds.HeroSelect; s.Place.Title = "Choosing heroes"; }
            else if (driving)
            {
                s.Place.Kind = PlaceKinds.Road;
                s.Place.Title = "On the road";
                if (g.Boss) s_expeditionAsked = true;
                if (s_atNodeType != null && (g.Boss || !s_expeditionAsked) || story)
                {
                    s.Place.Kind = PlaceKinds.Node;
                    s.Place.NodeType = s_atNodeType?.ToLowerInvariant();
                    if (s_atNodeType == NodeType.HOSPITAL?.GetName()) s.Place.Kind = PlaceKinds.Hospital;
                    else if (s_atNodeType == NodeType.STORE?.GetName()) s.Place.Kind = PlaceKinds.Hoarder;
                    s.Place.Title = NodeTitle(s_atNodeType) ?? "At a stop";
                }
                Soft(s, "distance", () => { string d = DistanceLine(); if (d != null) s.Place.Lines.Add(d); });
            }
            else { s.Place.Kind = PlaceKinds.Other; s.Place.Title = GameMapApi.Title(g.Mode); }
            Mark("place");

            // ---- things that can sit on top of anything
            if (g.Lair) Soft(s, "lair", () => s.Dialog = ReadLairDialog());
            else s_lairDialog = null;
            if (s.Dialog == null && g.Dialog) Soft(s, "dialog", () => s.Dialog = ReadDialog());
            if (!g.Dialog) s_dialog = null;
            Mark("dialog");

            // ---- per place
            if (inn) { Soft(s, "inn", () => ReadInn(s, g)); Mark("inn"); }
            else s_regionCards = null;
            if (embark) { Soft(s, "embark", () => ReadEmbark(s)); Mark("embark"); }
            else s_embarkUi = null;
            if (story) { Soft(s, "nodeChoice", () => s.NodeChoice = ReadNodeChoice(g.Ui)); Mark("nodeChoice"); }
            else s_storyScreen = null;
            if (g.ForkActive) { Soft(s, "fork", () => s.Fork = ReadFork()); Mark("fork"); }
            else { s_signs.Clear(); s_signsSettled = false; s_signsSeen = -1; }
            if (g.Boss) { Soft(s, "confession", () => s.Confession = ReadConfession(g.Ui)); Mark("confession"); }
            else s_bossWidget = null;
            if (s.Confession != null) { s.Place.Kind = PlaceKinds.BossSelect; s.Place.Title = "Choosing the expedition"; }
            if (s.Fork != null && s.Fork.Open) { s.Place.Kind = PlaceKinds.Fork; s.Place.Title = "At a fork in the road"; }

            // ---- which one is waiting for the party right now (top-most first)
            if (s.Dialog != null) s.Moment = s.Dialog.Kind == "lair" ? MomentKinds.Lair : MomentKinds.Dialog;
            else if (s.NodeChoice != null && s.NodeChoice.Selectable) s.Moment = MomentKinds.NodeChoice;
            else if (s.Confession != null) s.Moment = MomentKinds.Confession;
            else if (s.Fork != null && s.Fork.Open) s.Moment = MomentKinds.Fork;
            else if (s.Region != null && s.Region.ScreenOpen) s.Moment = MomentKinds.RegionChoice;
            else if (s.Inn != null && s.Inn.WaitingOnPlayer && !s.Inn.SubScreenOpen) s.Moment = MomentKinds.InnPhase;
            else if (s.Embark != null && s.Embark.ScreenUp) s.Moment = MomentKinds.Embark;
        }

        // ---------------------------------------------------------------- timing

        private sealed class Rolling
        {
            private readonly double[] _ms = new double[200];
            private int _next;
            public int Total;
            public void Add(double ms) { _ms[_next] = ms; _next = (_next + 1) % _ms.Length; Total++; }
            public int Window { get { return Math.Min(Total, _ms.Length); } }
            public double Mean { get { int n = Window; if (n == 0) return 0; double sum = 0; for (int i = 0; i < n; i++) sum += _ms[i]; return sum / n; } }
            public double Max { get { int n = Window; double m = 0; for (int i = 0; i < n; i++) if (_ms[i] > m) m = _ms[i]; return m; } }
            public override string ToString() { return $"n={Total}, mean {Mean:0.000} ms, max {Max:0.000} ms"; }
        }

        private static readonly Rolling s_gateStats = new Rolling(), s_detailStats = new Rolling();
        private static int s_exceptions, s_scans, s_slowWarnings;
        private static float s_nextMinuteLog;
        private static readonly string[] s_secNames = new string[12];
        private static readonly long[] s_secTicks = new long[12];
        private static int s_secCount;
        private static long s_secMark;

        private static double Ms(long since)
        {
            return (System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        private static void Mark(string name, long from = 0)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (s_secCount < s_secNames.Length)
            {
                s_secNames[s_secCount] = name;
                s_secTicks[s_secCount++] = now - (from != 0 ? from : s_secMark);
            }
            s_secMark = now;
        }

        private static string Sections()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s_secCount; i++)
                sb.Append(i == 0 ? "" : ", ").Append(s_secNames[i]).Append(' ').Append((s_secTicks[i] * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.00")).Append(" ms");
            return sb.ToString();
        }

        private static void WarnSlow(double ms, JourneySnapshot snap)
        {
            if (s_slowWarnings >= 10) return; // enough evidence; keep the log readable
            s_slowWarnings++;
            int worst = 0;
            for (int i = 1; i < s_secCount; i++) if (s_secTicks[i] > s_secTicks[worst]) worst = i;
            Plugin.Log?.LogWarning($"{Prefix} SLOW READ {ms:0.0} ms (limit {SlowReadMs:0} ms), slowest part: {(s_secCount > 0 ? s_secNames[worst] : "?")}. " +
                                   $"Parts: {Sections()}. place={snap.Place.Kind} moment={snap.Moment} scene searches so far={s_scans} (warning {s_slowWarnings} of 10)");
        }

        private static void MinuteLog(float now)
        {
            if (now < s_nextMinuteLog) return;
            s_nextMinuteLog = now + 60f;
            if (s_gateStats.Max > NoteworthyMs || s_detailStats.Max > NoteworthyMs) Plugin.Log?.LogDebug($"{Prefix} {StatsLine()}");
        }

        /// <summary>Rolling cost of the journey read (last 200 of each kind), for the log.</summary>
        public static string StatsLine()
        {
            return $"read cost: quick (gate only) {s_gateStats} | full (detail) {s_detailStats} | last full read parts: {Sections()} | " +
                   $"scene searches {s_scans}, errors swallowed {s_exceptions}, slow-read warnings {s_slowWarnings}";
        }

        // ---------------------------------------------------------------- widgets kept between reads

        private static StoryScreenBhv s_storyScreen;
        private static ConfirmationDialogBhv s_dialog;
        private static DungeonConfirmationDialogBhv s_lairDialog;
        private static BossSelectWidgetBhv s_bossWidget;
        private static EmbarkUiBhv s_embarkUi;
        private static BiomeChoiceBhv[] s_regionCards;
        private static readonly List<RoadIndicatorUIBhv> s_signs = new List<RoadIndicatorUIBhv>();
        private static int s_signsTick = -1, s_signsSeen = -1;
        private static bool s_signsSettled;

        /// <summary>A whole-scene search. Counted, because these are what made the first version slow.</summary>
        private static T Scan<T>() where T : UnityEngine.Object
        {
            s_scans++;
            return UnityEngine.Object.FindObjectOfType<T>();
        }

        private static T[] ScanAll<T>() where T : UnityEngine.Object
        {
            s_scans++;
            return UnityEngine.Object.FindObjectsOfType<T>();
        }

        /// <summary>Looks for a widget on the screen the game has on top (its own screen list; no scene search).</summary>
        private static T FromTopScreen<T>() where T : Component
        {
            try
            {
                if (!SingletonMonoBehaviour<ScreenStackBhv>.HasInstance(false)) return null;
                ScreenStackBhv.ScreenOrderItem top = SingletonMonoBehaviour<ScreenStackBhv>.Instance.GetTopMostScreenInstance();
                GameObject go = top == null ? null : top.m_screenObj;
                return go == null ? null : go.GetComponentInChildren<T>(false);
            }
            catch { s_exceptions++; return null; }
        }

        private static bool Alive(Behaviour b) { return b != null && b.isActiveAndEnabled; }

        private static StoryScreenBhv StoryScreen(CommonUiBhv ui)
        {
            if (Alive(s_storyScreen)) return s_storyScreen;
            s_storyScreen = null;
            try
            {
                UiScreenBhv screen = ui == null ? null : ui.GetActiveStoryScreen(); // the game's own handle to the encounter screen
                if (screen != null) s_storyScreen = screen.GetWidget<StoryScreenBhv>();
            }
            catch (Exception e) { s_exceptions++; LogErrorOnce("storyScreen", Describe(e)); }
            if (!Alive(s_storyScreen)) s_storyScreen = FromTopScreen<StoryScreenBhv>() ?? Scan<StoryScreenBhv>();
            return Alive(s_storyScreen) ? s_storyScreen : null;
        }

        private static ConfirmationDialogBhv DialogWidget()
        {
            if (Alive(s_dialog)) return s_dialog;
            s_dialog = FromTopScreen<ConfirmationDialogBhv>() ?? Scan<ConfirmationDialogBhv>();
            return Alive(s_dialog) ? s_dialog : null;
        }

        private static DungeonConfirmationDialogBhv LairWidget()
        {
            if (Alive(s_lairDialog)) return s_lairDialog;
            s_lairDialog = FromTopScreen<DungeonConfirmationDialogBhv>() ?? Scan<DungeonConfirmationDialogBhv>();
            return Alive(s_lairDialog) ? s_lairDialog : null;
        }

        private static BossSelectWidgetBhv BossWidget(CommonUiBhv ui)
        {
            if (Alive(s_bossWidget)) return s_bossWidget;
            s_bossWidget = null;
            var instance = ui == null ? null : GetObj(ui, "m_bossSelectInstance") as GameObject; // the game's own handle to that screen
            if (instance != null) s_bossWidget = instance.GetComponentInChildren<BossSelectWidgetBhv>(false);
            if (!Alive(s_bossWidget)) s_bossWidget = FromTopScreen<BossSelectWidgetBhv>() ?? Scan<BossSelectWidgetBhv>();
            return Alive(s_bossWidget) ? s_bossWidget : null;
        }

        private static BossSelectWidgetBhv BossWidget()
        {
            return BossWidget(SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null);
        }

        // Plain-text results are remembered: the same game string is cleaned once, not on every read.
        private static readonly Dictionary<string, string> s_plain = new Dictionary<string, string>();

        private static string P(string raw, int max = GamePartyApi.MaxTextLength)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string plain;
            if (s_plain.TryGetValue(raw, out plain)) return plain;
            plain = GamePartyApi.Plain(raw, Math.Max(max, 400));
            if (s_plain.Count > 600) s_plain.Clear();
            s_plain[raw] = plain;
            return plain;
        }

        private static bool InFight()
        {
            if (!SingletonMonoBehaviour<CombatBhv>.HasInstance(false)) return false;
            BattleState state = SingletonMonoBehaviour<CombatBhv>.Instance.CurrentBattleState;
            return state != null && !ReferenceEquals(state, BattleState.INACTIVE) && state.GetName() != BattleState.INACTIVE?.GetName();
        }

        private static string NodeTitle(string nodeTypeName)
        {
            if (string.IsNullOrEmpty(nodeTypeName)) return null;
            NodeType type = FindNodeType(nodeTypeName);
            return type != null ? GameMapApi.NodeName(type) : GameMapApi.Title(nodeTypeName);
        }

        private static Dictionary<string, NodeType> s_nodeTypes;

        private static NodeType FindNodeType(string name)
        {
            if (s_nodeTypes == null)
            {
                s_nodeTypes = new Dictionary<string, NodeType>();
                foreach (FieldInfo f in typeof(NodeType).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    var v = f.FieldType == typeof(NodeType) ? f.GetValue(null) as NodeType : null;
                    if (v != null && v.GetName() != null) s_nodeTypes[v.GetName()] = v;
                }
            }
            NodeType t;
            return s_nodeTypes.TryGetValue(name, out t) ? t : null;
        }

        private static string DistanceLine()
        {
            if (!SingletonMonoBehaviour<MapMgrBhv>.HasInstance(false)) return null;
            MapMgrBhv map = SingletonMonoBehaviour<MapMgrBhv>.Instance;
            // GetProgress asks where the coach is (MapMgrBhv.GetCarriagePos): with no region loaded or no coach on the
            // road yet it threw a NullReferenceException on every read (play-test log 2026-12-11).
            if (!map.IsBiomeSet() || !map.HasSpawnedCarriage()) return null;
            ProgressInfo info = map.GetProgress();
            if (!info.IsValid || info.GetRowCount() <= 0) return null;
            int left = Math.Max(0, info.GetRowCount() - 1 - info.GetRowIndex());
            return left == 0 ? "Last stop of this region" : left == 1 ? "1 stop to the end of this region" : left + " stops to the end of this region";
        }
    }
}
