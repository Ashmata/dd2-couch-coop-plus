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
    /// The fork in the road and the node choice.
    /// Part of <see cref="GameJourneyApi"/> (Adapter/Journey/GameJourneyApi.cs).
    /// </summary>
    internal static partial class GameJourneyApi
    {
        // ---------------------------------------------------------------- fork

        /// <summary>Road signs are only searched for between a fork's ENTER and EXIT (or always, if events are not flowing).</summary>
        private static bool ForkMayBeUp()
        {
            if (!Subscribed) return true;
            return s_forkState != null && s_forkSelected < 0 && s_forkState != IntersectionState.EXIT?.GetName(); // a chosen road needs no more looking
        }

        private static List<RoadIndicatorUIBhv> ActiveIndicators()
        {
            var list = new List<RoadIndicatorUIBhv>();
            RoadIndicatorUIBhv[] all = UnityEngine.Object.FindObjectsOfType<RoadIndicatorUIBhv>();
            for (int i = 0; all != null && i < all.Length; i++)
                if (all[i] != null && all[i].isActiveAndEnabled && all[i].IsTriggered()) list.Add(all[i]);
            return list;
        }

        /// <summary>
        /// Road signs for the detail read: searched for until as many are lit as the game said the fork has roads
        /// (a search costs 10 to 20 ms in the game). Without that number: after every event, and until two searches in
        /// a row find the same signs (at least two). Signs can light up one by one without an event, and
        /// a road missing here would be missing from the vote. After that the known ones are checked and reused.
        /// </summary>
        private static List<RoadIndicatorUIBhv> Signs()
        {
            bool search = !Subscribed || !s_signsSettled || (s_forkPaths < 2 && s_signsTick != ChangeTick);
            for (int i = 0; !search && i < s_signs.Count; i++) if (s_signs[i] == null) search = true;
            if (search)
            {
                bool sameEvents = s_signsTick == ChangeTick;
                s_signsTick = ChangeTick;
                s_signs.Clear();
                s_scans++;
                s_signs.AddRange(ActiveIndicators());
                s_signsSettled = s_forkPaths >= 2 && s_signs.Count >= s_forkPaths || sameEvents && s_signs.Count >= 2 && s_signs.Count == s_signsSeen;
                s_signsSeen = s_signs.Count;
                return s_signs;
            }
            var still = new List<RoadIndicatorUIBhv>(s_signs.Count);
            foreach (RoadIndicatorUIBhv sign in s_signs) if (sign.isActiveAndEnabled && sign.IsTriggered()) still.Add(sign);
            return still;
        }

        private static ForkInfo ReadFork()
        {
            List<RoadIndicatorUIBhv> signs = Signs();
            if (signs.Count == 0) return null;
            var f = new ForkInfo { Id = "f" + s_forkSeq, State = s_forkState, SelectedIndex = s_forkSelected, Held = IsHeld };
            Quiet(() =>
            {
                AVehicleControl v = CurrentVehicle();
                if (v != null) { f.Speed = v.GetSpeed(); f.Stopped = Math.Abs(f.Speed) < 0.05f; }
            });
            var wants = new List<string>();
            foreach (RoadIndicatorUIBhv sign in signs)
            {
                var o = new ForkOption();
                int index = Get(sign, "m_intersectionOptionIndex", -1);
                o.Id = index.ToString();
                o.NodeIndexInRow = Get(sign, "m_nodeIndexInRow", -1);
                object dir = GetObj(sign, "m_indicatorDirection");
                string d = dir?.ToString();
                o.Direction = d == "Left" ? "left" : d == "Forward" ? "middle" : d == "Right" ? "right" : "unknown";
                o.Selectable = Get(sign, "m_hoverable", false) && s_forkSelected < 0;

                // Node: shown only if both the sign and its minimap icon say it is revealed.
                bool shown = false;
                Quiet(() => shown = sign.IsRevealed() && Get(sign, "m_revealed", false));
                NodeType type = null;
                if (shown) Quiet(() => type = sign.GetNodeType());
                string typeName = type?.GetName();
                if (shown && !string.IsNullOrEmpty(typeName) && typeName != NodeType.UNKNOWN?.GetName())
                {
                    o.NodeRevealed = true;
                    o.NodeType = typeName.ToLowerInvariant();
                    o.NodeName = GameMapApi.NodeName(type);
                    Quiet(() => o.NodeDescription = NodeDesc(type));
                    o.NodeIcon = "node_" + o.NodeType;
                    wants.Add(o.NodeIcon);
                }
                else o.NodeName = "Unknown";

                // Road: the same lookup the sign itself makes (current minimap row, link from here to that node), and only if that link is revealed.
                Quiet(() =>
                {
                    var from = GetObj(sign, "m_fromNode") as MapObjectNode;
                    var to = GetObj(sign, "m_indicatorNode") as MapObjectNode;
                    MinimapMgrBhv mini = SingletonMonoBehaviour<MapMgrBhv>.Instance.GetMinimapMgr();
                    MinimapRow row = mini == null ? null : mini.GetCurrentMinimapRow();
                    MinimapLink link = row == null || from == null || to == null ? null : row.GetLink(from, to);
                    string route = link != null && link.IsRevealed() ? link.RouteDef?.m_RouteType?.GetName() : null;
                    if (string.IsNullOrEmpty(route)) return;
                    o.RoadRevealed = true;
                    o.RoadType = route.ToLowerInvariant();
                    o.RoadText = GameMapApi.RoadText(route);
                    o.RoadIcon = "road_" + o.RoadType;
                    wants.Add(o.RoadIcon);
                });
                f.Options.Add(o);
            }
            f.Options.Sort((a, b) => string.CompareOrdinal(a.Id.PadLeft(4), b.Id.PadLeft(4)));
            string st = s_forkState;
            bool early = st == null || st == IntersectionState.ENTER?.GetName() || st == IntersectionState.SLOW_DOWN?.GetName();
            f.Open = early && s_forkSelected < 0;
            try { IconHarvester.RequestUi(wants); } catch { }
            return f;
        }

        private static readonly Dictionary<string, string> s_nodeDescs = new Dictionary<string, string>();

        private static string NodeDesc(NodeType type)
        {
            string id = type.GetName() ?? "";
            string desc;
            if (s_nodeDescs.TryGetValue(id, out desc)) return desc;
            desc = GamePartyApi.Plain(GameMapApi.Loc(type.m_roadIndicatorDescKey));
            s_nodeDescs[id] = desc;
            return desc;
        }

        /// <summary>
        /// Chooses a road at the fork the way a held click on its road sign ends: RoadIndicatorUIBhv.OnClick(),
        /// which raises EventRoadIntersectionOptionSelected (the game then drives the coach down that road).
        /// Releases the adapter's hold first so the coach can go.
        /// </summary>
        public static bool TryChooseFork(string optionId, out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                int index;
                if (!int.TryParse(optionId, out index)) { error = "That is not a road at this fork"; return false; }
                if (GameModeMgr.CurrentMode?.GetName() != GameModeType.DRIVING?.GetName()) { error = "The party is not on the road"; return false; }
                if (s_forkSelected >= 0) { error = "A road has already been chosen at this fork"; return false; }
                RoadIndicatorUIBhv pick = null;
                foreach (RoadIndicatorUIBhv sign in ActiveIndicators())
                    if (Get(sign, "m_intersectionOptionIndex", -1) == index) { pick = sign; break; }
                if (pick == null) { error = "That road is not on offer right now"; return false; }
                if (!Get(pick, "m_hoverable", false)) { error = "The game is not taking a road choice right now"; return false; }

                ReleaseHold("a road was chosen");
                int before = ChangeTick;
                Native(() => pick.OnClick());
                LastActionNote = "RoadIndicatorUIBhv.OnClick() on option " + index + "; the game raised EventRoadIntersectionOptionSelected=" + (s_forkSelected == index);
                if (Subscribed && s_forkSelected != index)
                {
                    error = "The game did not accept that road" + (ChangeTick == before ? " (nothing happened)" : "");
                    return false;
                }
                return true;
            }
            catch (Exception e) { return Fail("TryChooseFork", e, out error); }
        }

        // ---------------------------------------------------------------- node choice

        private static List<StoryChoiceButtonBhv> StoryButtons()
        {
            return StoryButtons(SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null);
        }

        private static List<StoryChoiceButtonBhv> StoryButtons(CommonUiBhv ui)
        {
            var list = new List<StoryChoiceButtonBhv>();
            StoryScreenBhv screen = StoryScreen(ui);
            var fromScreen = screen == null ? null : GetObj(screen, "m_StoryChoiceButtons") as List<StoryChoiceButtonBhv>;
            if (fromScreen != null)
            {
                foreach (StoryChoiceButtonBhv b in fromScreen) if (b != null && b.isActiveAndEnabled) list.Add(b);
                return list;
            }
            StoryChoiceButtonBhv[] all = ScanAll<StoryChoiceButtonBhv>();
            for (int i = 0; all != null && i < all.Length; i++) if (all[i] != null && all[i].isActiveAndEnabled) list.Add(all[i]);
            return list;
        }

        private static string s_storyTitleFor, s_storyTitle;

        private static NodeChoiceInfo ReadNodeChoice(CommonUiBhv ui)
        {
            List<StoryChoiceButtonBhv> buttons = StoryButtons(ui);
            if (buttons.Count == 0) return null;
            var n = new NodeChoiceInfo { Id = "s" + s_storySeq, StoryType = s_storyType?.ToLowerInvariant(), State = s_storyState, SelectedHeroId = s_storySelectedHero };
            if (s_storyTitleFor != s_storyTitleKey)
            {
                s_storyTitleFor = s_storyTitleKey;
                s_storyTitle = "";
                Quiet(() => s_storyTitle = GamePartyApi.Plain(GameMapApi.Loc(s_storyTitleKey)));
            }
            n.Title = s_storyTitle ?? "";
            bool choosing = s_storyState == StoryState.CHOOSE.ToString() || (!Subscribed && s_storyState == null);
            Library<uint, ActorInstance> actors = SingletonMonoBehaviour<Library<uint, ActorInstance>>.HasInstance(false)
                ? SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance : null;
            foreach (StoryChoiceButtonBhv b in buttons)
            {
                uint hero = b.ActorGuid;
                if (hero == 0) continue;
                var o = new NodeOption { Id = hero.ToString(), HeroId = hero };
                try
                {
                    ActorInstance actor;
                    if (actors != null && actors.TryGetLibraryElement(hero, out actor) && actor != null) o.HeroName = actor.ActorName;
                    o.Selectable = choosing && s_storySelectedHero == 0 && b.Hoverable;
                }
                catch (Exception e) { s_exceptions++; LogErrorOnce("nodeOption", Describe(e)); }
                o.Label = P(GetObj(b, "m_barkString") as string);
                Previews(GetObj(b, "m_PlayerStoryChoicePreviews") as List<StoryChoiceDefinition.StoryChoicePreview>, o.PartyPreviews, o.PartyLines);
                Previews(GetObj(b, "m_EnemyStoryChoicePreviews") as List<StoryChoiceDefinition.StoryChoicePreview>, o.FoePreviews, o.FoeLines);
                if (o.Selectable) n.Selectable = true;
                n.Options.Add(o);
            }
            Quiet(() => Approvals(n));
            return n.Options.Count == 0 ? null : n;
        }

        private static Action s_unhover;

        /// <summary>
        /// Shows one option on the Shared Screen the way resting the mouse on it does (road sign, encounter hero, region
        /// card, expedition). Chooses nothing. Null id = take the last highlight off. Never throws.
        /// </summary>
        public static bool Highlight(string moment, string optionId, out string error)
        {
            error = null;
            Action off = s_unhover;
            s_unhover = null;
            if (off != null) Quiet(off);
            if (optionId == null) return true;
            try
            {
                var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
                if (moment == MomentKinds.Fork)
                {
                    foreach (RoadIndicatorUIBhv sign in Signs())
                    {
                        if (Get(sign, "m_intersectionOptionIndex", -1).ToString() != optionId) continue;
                        Native(() => sign.OnPointerEnter(pointer));
                        s_unhover = () => { if (sign != null) Native(() => sign.OnPointerExit(pointer)); };
                        return true;
                    }
                }
                else if (moment == MomentKinds.NodeChoice)
                {
                    foreach (StoryChoiceButtonBhv b in StoryButtons())
                    {
                        if (b.ActorGuid.ToString() != optionId) continue;
                        Native(() => b.OnEnter());
                        s_unhover = () => { if (b != null) Native(() => b.OnExit()); };
                        return true;
                    }
                }
                else if (moment == MomentKinds.RegionChoice)
                {
                    foreach (BiomeChoiceBhv card in s_regionCards ?? new BiomeChoiceBhv[0])
                    {
                        if (!Alive(card) || Get(card, "m_index", -1).ToString() != optionId) continue;
                        Native(() => card.OnPointerEnter(pointer));
                        s_unhover = () => { if (card != null) Native(() => card.OnPointerExit(pointer)); };
                        return true;
                    }
                }
                else if (moment == MomentKinds.Confession) return TryChooseConfession(optionId, out error); // only highlights; the signature is a separate step
                error = "nothing on screen to highlight";
                return false;
            }
            catch (Exception e) { return Fail("Highlight", e, out error); }
        }

        private static string s_approvalsFor;
        private static readonly Dictionary<uint, object> s_choices = new Dictionary<uint, object>();
        private static PropertyInfo s_storyInstance;
        private static MethodInfo s_choiceOf;

        /// <summary>
        /// Who would like or dislike each hero's suggestion: StoryCalculation.GetAlignmentType(hovered, other), the
        /// call the native screen makes to light the portraits gold or red (StoryScreenBhv.OnButtonHover).
        /// </summary>
        private static void Approvals(NodeChoiceInfo n)
        {
            if (s_choiceOf == null)
            {
                Type story = typeof(StoryCalculation).Assembly.GetType("Assets.Code.Story.StoryBhv"); // not public
                s_storyInstance = story?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                s_choiceOf = s_storyInstance == null ? null : story.GetMethod("GetStoryChoiceFromActorGuid", Any);
                if (s_choiceOf == null) { LogErrorOnce("approvals", "StoryBhv lookup not found"); return; }
            }
            string key = n.Id + ":" + n.Options.Count;
            if (key != s_approvalsFor)
            {
                s_choices.Clear();
                object bhv = s_storyInstance.GetValue(null, null);
                if (bhv == null) return;
                bool all = true;
                foreach (NodeOption o in n.Options)
                {
                    object choice = s_choiceOf.Invoke(bhv, new object[] { o.HeroId });
                    if (choice == null) all = false; else s_choices[o.HeroId] = choice;
                }
                if (all) s_approvalsFor = key;
            }
            foreach (NodeOption o in n.Options)
                foreach (NodeOption other in n.Options)
                {
                    object hovered, reaction;
                    if (o == other || !s_choices.TryGetValue(o.HeroId, out hovered) || !s_choices.TryGetValue(other.HeroId, out reaction)) continue;
                    StoryAlignmentType t = StoryCalculation.GetAlignmentType((StoryChoiceDefinition)hovered, (StoryChoiceDefinition)reaction);
                    if (t == StoryAlignmentType.HARMONIOUS) o.Approve.Add(other.HeroId);
                    else if (t == StoryAlignmentType.DISHARMONIOUS) o.Disapprove.Add(other.HeroId);
                }
        }

        private static void Previews(List<StoryChoiceDefinition.StoryChoicePreview> previews, List<PreviewLine> into, List<string> lines)
        {
            for (int i = 0; previews != null && i < previews.Count && into.Count < 8; i++)
            {
                StoryChoiceDefinition.StoryChoicePreview p = previews[i];
                if (p == null || string.IsNullOrEmpty(p.PreviewId)) continue;
                PreviewLine line = PreviewText.Make(p.PreviewId, p.Value, p.ShowNumber, GameText(p.PreviewId));
                into.Add(line);
                lines.Add(line.Text);
            }
        }

        private static readonly Dictionary<string, string> s_previewGameText = new Dictionary<string, string>();

        /// <summary>
        /// The game's own words for a preview icon, if its text table has an entry under the icon's id itself
        /// (tried once per id). The key the native tooltip really uses is built inside the game and is not known,
        /// so this usually finds nothing and the id is put into words by <see cref="PreviewText"/> instead.
        /// </summary>
        private static string GameText(string previewId)
        {
            string text;
            if (s_previewGameText.TryGetValue(previewId, out text)) return text;
            text = null;
            try
            {
                string found = GamePartyApi.Plain(GameMapApi.Loc(previewId));
                if (!string.IsNullOrEmpty(found) && !string.Equals(found, previewId, StringComparison.OrdinalIgnoreCase) && found.IndexOf(previewId, StringComparison.OrdinalIgnoreCase) < 0)
                    text = found;
            }
            catch (Exception e) { s_exceptions++; LogErrorOnce("preview.text", Describe(e)); }
            s_previewGameText[previewId] = text;
            return text;
        }

        /// <summary>
        /// Picks one hero's option at an encounter the way a held click on that hero ends:
        /// StoryChoiceButtonBhv.OnChoiceSelected() (private), which raises EventSelectStoryChoice.
        /// </summary>
        public static bool TryChooseNodeOption(string optionId, out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                uint hero;
                if (!uint.TryParse(optionId, out hero) || hero == 0) { error = "That is not one of the choices here"; return false; }
                if (Subscribed && s_storyState != StoryState.CHOOSE.ToString()) { error = "The game is not waiting for a choice here"; return false; }
                if (s_storySelectedHero != 0) { error = "A choice has already been made here"; return false; }
                StoryChoiceButtonBhv pick = null;
                foreach (StoryChoiceButtonBhv b in StoryButtons()) if (b.ActorGuid == hero) { pick = b; break; }
                if (pick == null) { error = "That choice is not on offer right now"; return false; }
                if (!pick.Hoverable) { error = "The game is not taking that choice right now (is a character sheet open?)"; return false; }
                MethodInfo handler = Method(typeof(StoryChoiceButtonBhv), "OnChoiceSelected");
                if (handler == null) { error = "This game version has no such choice handler"; return false; }

                Native(() => handler.Invoke(pick, null));
                LastActionNote = "StoryChoiceButtonBhv.OnChoiceSelected() for hero " + hero + "; the game raised EventSelectStoryChoice=" + (s_storySelectedHero == hero);
                if (Subscribed && s_storySelectedHero != hero) { error = "The game did not accept that choice"; return false; }
                return true;
            }
            catch (Exception e) { return Fail("TryChooseNodeOption", e, out error); }
        }
    }
}
