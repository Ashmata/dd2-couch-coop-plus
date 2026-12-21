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
    /// The Inn and the region choice.
    /// Part of <see cref="GameJourneyApi"/> (Adapter/Journey/GameJourneyApi.cs).
    /// </summary>
    internal static partial class GameJourneyApi
    {
        // ---------------------------------------------------------------- inn and region

        /// <summary>The line phones get at an Inn where the run ends (no road on from here).</summary>
        public const string RunEndsLine = "The run ends at this Inn: there is no road on. End it in the End Run room on the Shared Screen.";

        private static void ReadInn(JourneySnapshot s, Gate g)
        {
            if (!Singleton<InnBhv>.HasInstance()) return;
            InnBhv inn = Singleton<InnBhv>.Instance;
            var info = new InnInfo();
            InnState state = inn.GetInnState();
            info.State = state.ToString();
            info.WaitingOnPlayer = state == InnState.WAIT_ON_PLAYER;
            Quiet(() => info.RegionChosen = inn.HasSelectedBiomeChoice());
            Quiet(() => info.CanEmbark = inn.GetCanEmbark());
            InnPresentationBhv pres = SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false) ? SingletonMonoBehaviour<InnPresentationBhv>.Instance : null;
            if (pres != null) Quiet(() => info.SubScreenOpen = pres.HasSubScreensActive());
            // Set when the scene is set up (InnPresentationBhv.SetupScene, START or LOAD), so a save loaded into the Inn has it too.
            if (pres != null) Quiet(() => info.RunEnds = pres.IsForcedRunEnd);
            if (info.RunEnds && state == InnState.WAIT_ON_PLAYER) s.Place.Lines.Add(RunEndsLine);
            if (pres != null && info.WaitingOnPlayer)
                Quiet(() =>
                {
                    // The text the game itself puts in its "leave the Inn?" dialog.
                    MethodInfo m = Method(typeof(InnPresentationBhv), "GetInnExitDescription");
                    string text = m == null ? null : m.Invoke(pres, null) as string;
                    if (string.IsNullOrEmpty(text)) return;
                    foreach (string line in text.Split('\n'))
                    {
                        string plain = P(line);
                        if (plain.Length > 0 && info.ExitReminders.Count < 8) info.ExitReminders.Add(plain);
                    }
                });
            s.Inn = info;
            if (info.ExitReminders.Count > 0) s.Place.Lines.AddRange(info.ExitReminders);
            if (!info.WaitingOnPlayer) return;

            var region = new RegionChoiceInfo { CanEmbark = info.CanEmbark };
            if (pres != null) Quiet(() => region.ScreenOpen = pres.IsBiomeSelectScreenActive);
            Quiet(() => region.Highlighted = inn.HasSelectedBiomeChoice() ? inn.GetSelectedBiomeChoiceIndex() : -1);
            IReadOnlyList<BiomeChoice> choices = inn.GetBiomeChoices();
            // The region cards are searched for once per opening of the region screen and kept while they live.
            BiomeChoiceBhv[] cards = null;
            if (region.ScreenOpen)
            {
                bool search = s_regionCards == null || s_regionCards.Length == 0;
                for (int k = 0; !search && k < s_regionCards.Length; k++) if (s_regionCards[k] == null) search = true;
                if (search) s_regionCards = ScanAll<BiomeChoiceBhv>();
                cards = s_regionCards;
            }
            else s_regionCards = null;
            var wants = new List<string>();
            for (int i = 0; choices != null && i < choices.Count; i++)
            {
                BiomeChoice c = choices[i];
                if (c == null) continue;
                var o = new RegionOption { Index = i };
                Quiet(() =>
                {
                    o.TypeId = c.m_BiomeGenerationData?.GetBiomeType()?.GetName()?.ToLowerInvariant();
                    o.Name = GameMapApi.Title(o.TypeId);
                    if (o.TypeId != null) { o.Icon = "region_" + o.TypeId; wants.Add(o.Icon); }
                });
                Quiet(() => { if (c.m_BiomeGoal != null) o.GoalText = GameMapApi.Title(c.m_BiomeGoal.m_Id); });
                Quiet(() =>
                {
                    // The same list the card on the Shared Screen draws its reward from.
                    if (c.m_BiomeGoalReward == null || c.m_BiomeGoalReward.LootPreRoll == null) return;
                    foreach (var reward in c.m_BiomeGoalReward.LootPreRoll.LootRewards)
                    {
                        bool item = reward.m_type == Assets.Code.Loot.LootType.ITEM || reward.m_type == Assets.Code.Loot.LootType.PROVISION;
                        string name = item ? GamePartyApi.ItemName(reward.m_id) : GameMapApi.Title(string.IsNullOrEmpty(reward.m_id) ? reward.m_type.GetName() : reward.m_id);
                        if (o.Rewards.Count < 4) o.Rewards.Add(name + (reward.m_qty > 1 ? " x" + reward.m_qty : ""));
                    }
                });
                Quiet(() =>
                {
                    if (c.m_BiomeModifier == null) return;
                    o.ModifierText = ModifierText(c.m_BiomeModifier);
                    if (o.ModifierText.Length == 0) o.ModifierText = GameMapApi.Title(c.m_BiomeModifier.m_Id);
                });
                for (int k = 0; cards != null && k < cards.Length; k++)
                    if (cards[k] != null && cards[k].isActiveAndEnabled && Get(cards[k], "m_index", -1) == i) { Lines(cards[k], o.ScreenLines, 10); break; }
                region.Options.Add(o);
            }
            if (region.Options.Count > 0) s.Region = region;
            try { IconHarvester.RequestUi(wants); } catch { }
        }

        /// <summary>The top middle of each region card on the Shared Screen (pixels from the top left), by option index. Empty when the cards are not up.</summary>
        public static Dictionary<int, UnityEngine.Vector2> RegionCardTops()
        {
            var tops = new Dictionary<int, UnityEngine.Vector2>();
            Quiet(() =>
            {
                var corners = new UnityEngine.Vector3[4];
                foreach (BiomeChoiceBhv card in s_regionCards ?? new BiomeChoiceBhv[0])
                {
                    var rect = card == null || !card.isActiveAndEnabled ? null : card.transform as UnityEngine.RectTransform;
                    if (rect == null) continue;
                    UnityEngine.Canvas canvas = card.GetComponentInParent<UnityEngine.Canvas>();
                    UnityEngine.Camera cam = canvas == null || canvas.rootCanvas.renderMode == UnityEngine.RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
                    rect.GetWorldCorners(corners);
                    UnityEngine.Vector2 top = UnityEngine.RectTransformUtility.WorldToScreenPoint(cam, (corners[1] + corners[2]) / 2f);
                    tops[Get(card, "m_index", -1)] = new UnityEngine.Vector2(top.x, UnityEngine.Screen.height - top.y);
                }
            });
            return tops;
        }

        private static readonly Dictionary<string, string> s_modifierTexts = new Dictionary<string, string>();

        private static string ModifierText(BiomeModifierDefinition modifier)
        {
            string id = modifier.m_Id ?? "";
            string text;
            if (s_modifierTexts.TryGetValue(id, out text)) return text;
            text = GamePartyApi.Plain(BiomeDescription.GetBiomeModifierDescription(modifier));
            s_modifierTexts[id] = text;
            return text;
        }

        private static bool InnWaiting(out InnBhv inn, out string error)
        {
            inn = null;
            error = null;
            if (GameModeMgr.CurrentMode?.GetName() != GameModeType.INN?.GetName() || !Singleton<InnBhv>.HasInstance()) { error = "The party is not at the Inn"; return false; }
            inn = Singleton<InnBhv>.Instance;
            if (inn.GetInnState() != InnState.WAIT_ON_PLAYER) { error = "The Inn is busy right now"; return false; }
            return true;
        }

        /// <summary>
        /// Highlights a region for the next leg. With the game's region screen open this goes through
        /// SubScreenBiomeChoiceBhv.OnBiomeChoiceClick(index), the callback a native click on a region card ends
        /// in; with the screen closed it sets the same value through InnBhv.SetSelectedBiomeChoiceIndex(index).
        /// Nothing is final until the party leaves the Inn.
        /// </summary>
        public static bool TrySelectRegion(int index, out string error)
        {
            LastActionNote = null;
            Invalidate();
            try
            {
                InnBhv inn;
                if (!InnWaiting(out inn, out error)) return false;
                IReadOnlyList<BiomeChoice> choices = inn.GetBiomeChoices();
                if (choices == null || index < 0 || index >= choices.Count) { error = "That region is not on offer"; return false; }
                if (inn.HasSelectedBiomeChoice() && inn.GetSelectedBiomeChoiceIndex() == index) { LastActionNote = "that region was already highlighted"; return true; }
                SubScreenBiomeChoiceBhv screen = UnityEngine.Object.FindObjectOfType<SubScreenBiomeChoiceBhv>();
                if (screen != null && screen.isActiveAndEnabled)
                {
                    Native(() => screen.OnBiomeChoiceClick(index));
                    LastActionNote = "SubScreenBiomeChoiceBhv.OnBiomeChoiceClick(" + index + ")";
                }
                else
                {
                    Native(() => inn.SetSelectedBiomeChoiceIndex(index));
                    LastActionNote = "InnBhv.SetSelectedBiomeChoiceIndex(" + index + ") (region screen closed)";
                }
                if (!inn.HasSelectedBiomeChoice() || inn.GetSelectedBiomeChoiceIndex() != index) { error = "The game did not accept that region"; return false; }
                return true;
            }
            catch (Exception e) { return Fail("TrySelectRegion", e, out error); }
        }

        /// <summary>
        /// The game has no separate "confirm region" button: the highlighted region becomes final when the
        /// party leaves the Inn. This closes the region screen if it is open (InnPresentationBhv.CloseActiveSubscreen).
        /// </summary>
        public static bool TryConfirmRegion(out string error)
        {
            LastActionNote = null;
            Invalidate();
            try
            {
                InnBhv inn;
                if (!InnWaiting(out inn, out error)) return false;
                if (!inn.HasSelectedBiomeChoice()) { error = "No region is chosen yet"; return false; }
                InnPresentationBhv pres = SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false) ? SingletonMonoBehaviour<InnPresentationBhv>.Instance : null;
                if (pres != null && pres.IsBiomeSelectScreenActive)
                {
                    Native(() => pres.CloseActiveSubscreen());
                    LastActionNote = "InnPresentationBhv.CloseActiveSubscreen() (region screen closed; choice stays highlighted)";
                }
                else LastActionNote = "nothing to do: the region is highlighted and the region screen is not open";
                return true;
            }
            catch (Exception e) { return Fail("TryConfirmRegion", e, out error); }
        }

        /// <summary>Opens the game's region screen the way the greyed-out Embark button does (InnPresentationBhv.OnDisabledEmbarkClick).</summary>
        public static bool TryOpenRegionSelect(out string error)
        {
            LastActionNote = null;
            Invalidate();
            try
            {
                InnBhv inn;
                if (!InnWaiting(out inn, out error)) return false;
                if (!SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false)) { error = "The Inn screen is not ready"; return false; }
                InnPresentationBhv pres = SingletonMonoBehaviour<InnPresentationBhv>.Instance;
                if (pres.IsBiomeSelectScreenActive) { error = "The region screen is already open"; return false; }
                Native(() => pres.OnDisabledEmbarkClick());
                LastActionNote = "InnPresentationBhv.OnDisabledEmbarkClick()";
                return true;
            }
            catch (Exception e) { return Fail("TryOpenRegionSelect", e, out error); }
        }

        /// <summary>
        /// Presses the Inn's one big button, Embark (InnPresentationBhv.OnEmbark). The game then shows its own
        /// "leave the Inn?" dialog with its reminders; answer it with <see cref="TryConfirmDialog"/>. Refused
        /// until a region is chosen. There is no separate "Rest" step in this build.
        /// </summary>
        public static bool TryAdvanceInn(out string error)
        {
            LastActionNote = null;
            Invalidate();
            try
            {
                InnBhv inn;
                if (!InnWaiting(out inn, out error)) return false;
                if (!SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false)) { error = "The Inn screen is not ready"; return false; }
                CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null;
                if (ui != null && ui.IsConfirmationDialogActive) { error = "A question is already on screen. Answer it first"; return false; }
                if (!inn.GetCanEmbark()) { error = "Choose the next region first"; return false; }
                if (Singleton<GameTypeMgr>.Instance.PlayerInventory.IsOverfilled) { error = "The bag is too full. Make room first"; return false; }
                Native(() => SingletonMonoBehaviour<InnPresentationBhv>.Instance.OnEmbark());
                bool asked = ui != null && ui.IsConfirmationDialogActive;
                LastActionNote = "InnPresentationBhv.OnEmbark(); " + (asked ? "the game is now asking to confirm (use TryConfirmDialog)" : "no confirmation dialog is up (the game may have refused, or left at once)");
                return true;
            }
            catch (Exception e) { return Fail("TryAdvanceInn", e, out error); }
        }
    }
}
