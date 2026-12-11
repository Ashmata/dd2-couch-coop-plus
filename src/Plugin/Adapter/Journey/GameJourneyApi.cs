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
    /// The only place that talks to the game's travel, encounter, Inn and run-start code (the map lives in
    /// <see cref="GameMapApi"/>). Detects the moments where the party must decide, reads the options as
    /// the native screen shows them, can hold the coach, and carries a settled choice out through the same
    /// handler a native click reaches. Unity main thread only. Nothing here throws to the caller.
    ///
    /// Reflection is used for private members of on-screen widgets (listed in docs/journey-adapter.md);
    /// every lookup is cached, null-checked and reported by <see cref="RunHookCheck"/>.
    /// </summary>
    internal static partial class GameJourneyApi
    {
        public const string Prefix = "[Dd2CouchCoopPlus][journey]";
        /// <summary>How long one SetHold(on) lasts unless refreshed. Refresh about once a second.</summary>
        public const float HoldSeconds = 2.5f;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly HashSet<string> s_loggedErrors = new HashSet<string>();

        /// <summary>What the last action did, in words (which native handler was called). Evidence for the log.</summary>
        public static string LastActionNote { get; private set; }

        /// <summary>
        /// True only while this adapter is inside one of the native handlers it replays (RoadIndicatorUIBhv.OnClick,
        /// StoryChoiceButtonBhv.OnChoiceSelected, InnPresentationBhv.OnEmbark, ...). The input guard, which intercepts
        /// those same handlers when the host clicks, must let the call through when this is true.
        /// </summary>
        public static bool IsReplaying { get; private set; }

        private static void Native(Action call)
        {
            bool was = IsReplaying;
            IsReplaying = true;
            try { call(); }
            finally { IsReplaying = was; }
        }

        // ================================================================ events

        /// <summary>Goes up by one for every game event seen. The bridge re-reads when it changes.</summary>
        public static int ChangeTick { get; private set; }
        public static string LastEventName { get; private set; }
        public static bool Subscribed { get; private set; }
        /// <summary>Set false to stop the one-line-per-event log (the tick still counts).</summary>
        public static bool LogEvents = true;

        private static readonly List<Action> s_unsubscribe = new List<Action>();

        // State remembered from events.
        private static string s_forkState;          // IntersectionState name, null before the first fork
        private static int s_forkSeq;
        private static int s_forkSelected = -1;
        private static int s_forkPaths;             // how many roads the game says the fork has
        private static string s_storyState;         // StoryState name
        private static string s_storyType, s_storyTitleKey;
        private static int s_storySeq;
        private static uint s_storySelectedHero;
        private static bool s_expeditionAsked;      // the expedition screen was open at this node; once it closes, the coach drives on
        private static string s_atNodeType;         // NodeType name while the party is at a node
        private static string s_atNodeSubType;

        public static bool TrySubscribe(out string error)
        {
            error = null;
            if (Subscribed) return true;
            try
            {
                if (!Singleton<EventManager>.HasInstance()) { error = "the game's event bus is not ready yet"; return false; }
                Sub<EventIntersectionStateChanged>(e =>
                {
                    string to = e.m_ToIntersectionState?.GetName();
                    if (to == IntersectionState.ENTER?.GetName()) { s_forkSeq++; s_forkSelected = -1; }
                    s_forkState = to;
                    Note("IntersectionStateChanged", e.m_FromIntersectionState?.GetName() + " -> " + to);
                });
                Sub<EventIntersectionCalculatedChoices>(e => { s_forkPaths = e.m_pathCount; s_signsSettled = false; Note("IntersectionCalculatedChoices", "paths=" + e.m_pathCount); });
                Sub<EventRoadIntersectionOptionSelected>(e =>
                {
                    s_forkSelected = e.m_IntersectionOptionIndex;
                    Note("RoadIntersectionOptionSelected", "option=" + e.m_IntersectionOptionIndex + " nodeIndexInRow=" + e.m_NodeIndexInRow);
                });
                Sub<EventNodePathTaken>(e => Note("NodePathTaken", "hasIntersection=" + e.m_hasIntersection));
                Sub<EventStoryTriggered>(e =>
                {
                    s_storySeq++;
                    s_storySelectedHero = 0;
                    s_storyType = e.m_StoryType?.GetName();
                    s_storyTitleKey = e.m_TitleLocKey;
                    Note("StoryTriggered", "type=" + s_storyType + " subType=" + e.m_NodeSubType);
                });
                Sub<EventStoryStateChanged>(e =>
                {
                    s_storyState = e.m_ToStoryState.ToString();
                    Note("StoryStateChanged", e.m_FromStoryState + " -> " + e.m_ToStoryState);
                });
                Sub<EventSelectStoryChoice>(e =>
                {
                    s_storySelectedHero = e.m_ActorGuid;
                    Note("SelectStoryChoice", "hero=" + e.m_ActorGuid);
                });
                Sub<EventStoryEngageStateChanged>(e => Note("StoryEngageStateChanged", e.m_engageType.ToString()));
                Sub<EventInnStateChanged>(e => Note("InnStateChanged", e.m_FromInnState + " -> " + e.m_ToInnState));
                Sub<EventNextBiomeSelected>(e => Note("NextBiomeSelected", e.m_biomeType?.GetName()));
                Sub<EventNextBiomeEmbarked>(e => Note("NextBiomeEmbarked", e.m_biomeType?.GetName()));
                Sub<EventReachedNode>(e =>
                {
                    s_atNodeType = e.m_NodeType?.GetName();
                    s_expeditionAsked = false;
                    s_atNodeSubType = e.m_NodeSubType;
                    Note("ReachedNode", s_atNodeType);
                });
                Sub<EventLeftNode>(e =>
                {
                    s_atNodeType = null;
                    s_atNodeSubType = null;
                    Note("LeftNode", e.m_NodeType?.GetName());
                });
                Sub<EventSelectBoss>(e => Note("SelectBoss", e.m_BossDefinition?.m_Id));
                Sub<EventMapStateChanged>(e => Note("MapStateChanged", null));
                Sub<EventTriggerScout>(e => Note("TriggerScout", null));
                Subscribed = true;
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                Unsubscribe();
                return false;
            }
        }

        public static void Unsubscribe()
        {
            Subscribed = false;
            bool bus = false;
            try { bus = Singleton<EventManager>.HasInstance(); } catch { }
            foreach (Action a in s_unsubscribe)
            {
                if (!bus) break; // the bus is already gone (game shutting down)
                try { a(); } catch { }
            }
            s_unsubscribe.Clear();
        }

        private static void Sub<T>(Action<T> handler) where T : EventBase
        {
            // Handlers never let an exception escape into the game's event dispatch.
            Action<T> safe = e =>
            {
                try { handler(e); }
                catch (Exception ex) { LogErrorOnce("listener." + typeof(T).Name, Describe(ex)); }
            };
            EventManager.AddListener(safe, false, EventManager.PRIORITY_VERY_LOW);
            s_unsubscribe.Add(() => EventManager.RemoveListener(safe));
        }

        private static void Note(string name, string detail)
        {
            ChangeTick++;
            LastEventName = name;
            if (LogEvents) Plugin.Log?.LogInfo($"{Prefix} event {name}{(string.IsNullOrEmpty(detail) ? "" : " " + detail)} (tick {ChangeTick})");
        }

        // ================================================================ hold

        private static CanDriveFunc s_holdDelegate;
        private static AVehicleControl s_holdVehicle;
        private static float s_holdUntil;
        private static string s_holdReason;

        /// <summary>True while the adapter's hold is registered with the coach and has not run out.</summary>
        public static bool IsHeld => s_holdVehicle != null && Time.unscaledTime < s_holdUntil;
        public static string HoldReason => IsHeld ? s_holdReason : null;
        public static string LastHoldError { get; private set; }

        /// <summary>
        /// Second, optional lever (off by default): while held, also cap the coach's top speed at zero with the
        /// game's own AVehicleControl.RegisterSpeedAdjustment. Unlike the "may drive" hook this one does NOT let
        /// go by itself: it is taken off by <see cref="TickHold"/> / release, so it needs this plugin alive.
        /// Only for finding out, in a test, whether the first lever alone stops a rolling coach.
        /// </summary>
        public static bool HoldSpeedCap;
        /// <summary>The Unity object named as the requester of the speed cap (the probe sets itself).</summary>
        public static UnityEngine.Object HoldRequester;
        private const int SpeedCapPriority = 1000;
        private static bool s_capOn;

        /// <summary>
        /// Holds (or releases) the stagecoach with the game's own "may the coach drive?" hook
        /// (AVehicleControl.RegisterCanDriveDelegate), the one the game's loot window, character sheet and
        /// encounters use. A hold lasts <see cref="HoldSeconds"/> and must be refreshed by calling this again
        /// about once a second; if nobody refreshes it, the answer goes back to "yes" by itself, even if this
        /// plugin has stopped running. Returns false (see <see cref="LastHoldError"/>) when there is no coach.
        /// </summary>
        public static bool SetHold(HoldKind kind, bool on, string reason)
        {
            LastHoldError = null;
            try
            {
                if (!on) { ReleaseHold("released" + (string.IsNullOrEmpty(reason) ? "" : ": " + reason)); return true; }
                AVehicleControl vehicle = CurrentVehicle();
                if (vehicle == null) { LastHoldError = "There is no stagecoach to hold right now"; return false; }
                if (s_holdDelegate == null) s_holdDelegate = HoldCanDrive;
                if (s_holdVehicle != vehicle)
                {
                    if (s_holdVehicle != null) { try { s_holdVehicle.UnregisterCanDriveDelegate(s_holdDelegate); } catch { } }
                    vehicle.RegisterCanDriveDelegate(s_holdDelegate);
                    s_holdVehicle = vehicle;
                    Plugin.Log?.LogInfo($"{Prefix} hold ON ({kind}): {reason}");
                }
                s_holdUntil = Time.unscaledTime + HoldSeconds;
                s_holdReason = reason;
                if (HoldSpeedCap && !s_capOn && HoldRequester != null)
                {
                    vehicle.RegisterSpeedAdjustment(HoldRequester, SpeedCapPriority, 0f);
                    s_capOn = true;
                    Plugin.Log?.LogInfo($"{Prefix} hold: speed cap 0 ON (AVehicleControl.RegisterSpeedAdjustment)");
                }
                else if (!HoldSpeedCap && s_capOn) RemoveSpeedCap(vehicle);
                return true;
            }
            catch (Exception e)
            {
                LastHoldError = "The game reported an error: " + Describe(e);
                LogErrorOnce("SetHold", LastHoldError);
                return false;
            }
        }

        /// <summary>Call every frame (the probe does): takes the hook off the coach once the hold has run out.</summary>
        public static void TickHold()
        {
            if (ReferenceEquals(s_holdVehicle, null)) return;
            if (s_holdVehicle == null) { s_holdVehicle = null; s_holdUntil = 0f; return; } // the coach object was destroyed (scene change)
            if (Time.unscaledTime >= s_holdUntil) ReleaseHold("ran out (not refreshed)");
        }

        private static void ReleaseHold(string why)
        {
            s_holdUntil = 0f;
            AVehicleControl vehicle = s_holdVehicle;
            s_holdVehicle = null;
            if (vehicle == null || s_holdDelegate == null) { s_capOn = false; return; }
            RemoveSpeedCap(vehicle);
            try { vehicle.UnregisterCanDriveDelegate(s_holdDelegate); } catch (Exception e) { LogErrorOnce("ReleaseHold", Describe(e)); }
            Plugin.Log?.LogInfo($"{Prefix} hold OFF: {why}");
        }

        private static void RemoveSpeedCap(AVehicleControl vehicle)
        {
            if (!s_capOn) return;
            s_capOn = false;
            try
            {
                if (vehicle != null && HoldRequester != null) vehicle.UnregisterSpeedAdjustment(HoldRequester);
                Plugin.Log?.LogInfo($"{Prefix} hold: speed cap OFF");
            }
            catch (Exception e) { LogErrorOnce("RemoveSpeedCap", Describe(e)); }
        }

        // The game asks this (StageCoachVehicleControlBhv.IsPlayerInputEnabled) to know whether the player may drive. Time-limited by design.
        private static bool HoldCanDrive() => Time.unscaledTime >= s_holdUntil;

        private static AVehicleControl CurrentVehicle()
        {
            if (!SingletonMonoBehaviour<MapMgrBhv>.HasInstance(false)) return null;
            MapMgrBhv map = SingletonMonoBehaviour<MapMgrBhv>.Instance;
            return map.HasSpawnedCarriage() ? map.GetVehicleControl() : null;
        }

        // ================================================================ startup check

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
                // fork
                Check(typeof(RoadIndicatorUIBhv), "IsTriggered", "IsRevealed", "GetNodeType", "OnClick",
                    "m_intersectionOptionIndex", "m_nodeIndexInRow", "m_indicatorDirection", "m_hoverable", "m_revealed", "m_fromNode", "m_indicatorNode");
                Check(typeof(IntersectionState), "ENTER", "SLOW_DOWN", "EXIT");
                Check(typeof(EventIntersectionStateChanged), "m_FromIntersectionState", "m_ToIntersectionState");
                Check(typeof(EventRoadIntersectionOptionSelected), "m_IntersectionOptionIndex", "m_NodeIndexInRow");
                Check(typeof(EventIntersectionCalculatedChoices), "m_pathCount");
                Check(typeof(EventNodePathTaken), "m_hasIntersection");
                Check(typeof(NodeType), "m_roadIndicatorNameKey", "m_roadIndicatorDescKey", "UNKNOWN", "HOSPITAL", "STORE");
                // hold
                Check(typeof(AVehicleControl), "RegisterCanDriveDelegate", "UnregisterCanDriveDelegate", "RegisterSpeedAdjustment", "UnregisterSpeedAdjustment", "GetSpeed", "GetSpeedRatio");
                Check(typeof(MapMgrBhv), "GetVehicleControl", "HasSpawnedCarriage", "GetMinimapMgr", "GetProgress", "IsBiomeSet", "GetCurrentBiomeIndex", "LoadedBiome", "GetNodeIcon");
                // map
                Check(typeof(MinimapMgrBhv), "GetMinimapRow", "GetCurrentMinimapRow", "GetCurrentChosenLink", "ToMinimapPosition", "GetRouteTypeImage");
                Check(typeof(MinimapRow), "GetMinimapIcons", "GetLinks", "GetLink");
                Check(typeof(MinimapIcon), "IsRevealed", "GetNodeType", "GetChosenState", "GetPosition");
                Check(typeof(MinimapLink), "IsRevealed", "IsChosen", "GetChosenState", "RouteDef", "FromIcon", "ApproachingIcon");
                Check(typeof(ProgressInfo), "IsValid", "IsAtNode", "GetRowIndex", "GetBiomeIndex", "GetIndex", "GetRowCount", "GetBiomeTravelRatio", "GetMinimapRatioBetweenRows");
                Check(typeof(BiomeManager), "BiomeCount", "BiomeOptionalCount", "GetRunNumberOfTypicalBiomes", "CurrentBiomeGoal", "CurrentBiomeModifier");
                // encounter
                Check(typeof(StoryScreenBhv), "m_StoryChoiceButtons");
                Check(typeof(StoryChoiceButtonBhv), "ActorGuid", "Hoverable", "OnChoiceSelected", "m_barkString", "m_PlayerStoryChoicePreviews", "m_EnemyStoryChoicePreviews");
                Check(typeof(EventStoryTriggered), "m_StoryType", "m_TitleLocKey", "m_NodeSubType");
                Check(typeof(EventStoryStateChanged), "m_FromStoryState", "m_ToStoryState");
                Check(typeof(EventSelectStoryChoice), "m_ActorGuid");
                Check(typeof(CommonUiBhv), "IsStoryScreenActive", "IsConfirmationDialogActive", "IsDungeonConfirmationDialogActive", "IsBossSelectActive", "GetActiveStoryScreen", "m_bossSelectInstance");
                Check(typeof(UiScreenBhv), "GetWidget");
                Check(typeof(ScreenStackBhv), "GetTopMostScreenInstance");
                // inn
                Check(typeof(InnBhv), "GetInnState", "GetBiomeChoices", "GetSelectedBiomeChoiceIndex", "SetSelectedBiomeChoiceIndex", "HasSelectedBiomeChoice", "GetCanEmbark");
                Check(typeof(InnPresentationBhv), "OnEmbark", "OnDisabledEmbarkClick", "GetInnExitDescription", "IsBiomeSelectScreenActive", "HasSubScreensActive", "CloseActiveSubscreen", "BiomeChoiceSprites");
                Check(typeof(SubScreenBiomeChoiceBhv), "OnBiomeChoiceClick");
                Check(typeof(BiomeChoiceBhv), "m_index");
                Check(typeof(BiomeChoice), "m_BiomeGenerationData", "m_BiomeGoal", "m_BiomeModifier");
                Check(typeof(BiomeDescription), "GetBiomeModifierDescription");
                // run start
                Check(typeof(EmbarkUiBhv), "OnEmbark", "HasRelationshipsApplied", "IsApplying", "m_exiting");
                Check(typeof(BossSelectWidgetBhv), "OnConfirm", "m_selectedOption", "m_confirmClicked");
                Check(typeof(SelectBossOptionBhv), "OnSelected", "GetBossDefinition", "m_buttonComponent", "m_selected");
                // dialogs, retreat
                Check(typeof(ConfirmationDialogBhv), "OnConfirmPressed", "OnDeclinePressed", "m_TitleText", "m_AcceptBtn", "m_DeclineBtn");
                Check(typeof(DungeonConfirmationDialogBhv), "OnConfirm", "OnDecline");
                Check(typeof(BattleInfoUiBhv), "ButtonFuncAttemptRetreat", "IsInitialized", "m_RetreatButton");
            }
            catch (Exception e)
            {
                warn("hook check FAILED to run: " + Describe(e) + " (a game type this plugin was built against is gone; rebuild against this game version)");
                return;
            }
            if (missing.Count == 0) info($"hook check OK ({ok} items)");
            else warn($"hook check: {ok} OK, {missing.Count} MISSING: {string.Join(", ", missing)}");
        }

        // ================================================================ helpers

        private static readonly Dictionary<Type, Dictionary<string, FieldInfo>> s_fields = new Dictionary<Type, Dictionary<string, FieldInfo>>();
        private static readonly Dictionary<string, MethodInfo> s_methods = new Dictionary<string, MethodInfo>();

        private static FieldInfo Field(Type type, string name)
        {
            Dictionary<string, FieldInfo> byName;
            if (!s_fields.TryGetValue(type, out byName)) s_fields[type] = byName = new Dictionary<string, FieldInfo>();
            FieldInfo f;
            if (byName.TryGetValue(name, out f)) return f;
            f = null;
            try { for (Type t = type; t != null && f == null; t = t.BaseType) f = t.GetField(name, Any | BindingFlags.DeclaredOnly); } catch { }
            byName[name] = f;
            if (f == null) LogErrorOnce("reflection", "field " + type.Name + "." + name + " not found");
            return f;
        }

        private static MethodInfo Method(Type type, string name)
        {
            string key = type.FullName + "." + name;
            MethodInfo m;
            if (s_methods.TryGetValue(key, out m)) return m;
            m = null;
            try { m = type.GetMethod(name, Any, null, Type.EmptyTypes, null); } catch { }
            s_methods[key] = m;
            if (m == null) LogErrorOnce("reflection", "method " + type.Name + "." + name + "() not found");
            return m;
        }

        /// <summary>Reads a private field of an on-screen widget. Null when the field is missing or the read fails.</summary>
        private static object GetObj(object target, string name)
        {
            if (target == null) return null;
            FieldInfo f = Field(target.GetType(), name);
            if (f == null) return null;
            try { return f.GetValue(target); } catch { return null; }
        }

        private static T Get<T>(object target, string name, T fallback) where T : struct
        {
            object v = GetObj(target, name);
            return v is T ? (T)v : fallback;
        }

        /// <summary>The text lines a widget shows right now (active text components under it, in hierarchy order), as plain text.</summary>
        private static void Lines(Component root, List<string> into, int max)
        {
            if (root == null) return;
            Lines(root.gameObject, into, max);
        }

        private static void Lines(GameObject root, List<string> into, int max)
        {
            if (root == null) return;
            try
            {
                TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(false);
                for (int i = 0; texts != null && i < texts.Length && into.Count < max; i++)
                {
                    if (texts[i] == null || !texts[i].enabled) continue;
                    string line = P(texts[i].text, 400);
                    if (line.Length > 0 && !into.Contains(line)) into.Add(line);
                }
            }
            catch (Exception e) { LogErrorOnce("lines", Describe(e)); }
        }

        private static string FirstLine(GameObject root)
        {
            var l = new List<string>();
            Lines(root, l, 1);
            return l.Count > 0 ? l[0] : "";
        }

        private static bool Fail(string where, Exception e, out string error)
        {
            if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            error = "The game reported an error: " + Describe(e);
            LogErrorOnce(where, error);
            return false;
        }

        private static void Soft(JourneySnapshot s, string what, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                s_exceptions++;
                string msg = what + ": " + Describe(e);
                s.Warnings.Add(msg);
                LogErrorOnce("read." + what, msg);
            }
        }

        private static void Quiet(Action read)
        {
            try { read(); }
            catch (Exception e) { s_exceptions++; LogErrorOnce("quiet", Describe(e)); }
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
            if (s_loggedErrors.Count > 200) return;
            Plugin.Log?.LogWarning($"{Prefix} error (logged once) in {key}: {message}");
        }
    }
}
