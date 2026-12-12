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
    /// Embark (run start), confession (boss select), dialogs and retreat.
    /// Part of <see cref="GameJourneyApi"/> (Adapter/Journey/GameJourneyApi.cs).
    /// </summary>
    internal static partial class GameJourneyApi
    {
        // ---------------------------------------------------------------- embark (run start)

        private static void ReadEmbark(JourneySnapshot s)
        {
            if (!Alive(s_embarkUi)) s_embarkUi = Scan<EmbarkUiBhv>(); // once per visit to this screen (again every half second until it exists)
            EmbarkUiBhv ui = s_embarkUi;
            if (!Alive(ui)) return;
            var e = new EmbarkInfo { ScreenUp = true };
            Quiet(() => { e.RelationshipsApplied = ui.HasRelationshipsApplied; e.Applying = ui.IsApplying; });
            e.Relationships = Get(ui, "m_relationshipCount", 0);
            e.CanConfirm = !e.Applying && !Get(ui, "m_exiting", false);
            s.Embark = e;
        }

        /// <summary>EmbarkUiBhv.OnApplyAllRelationshipsButton(): every new relationship is revealed in turn. Without this the game asks before it sets out.</summary>
        public static bool TryRevealRelationships(out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                EmbarkUiBhv ui = UnityEngine.Object.FindObjectOfType<EmbarkUiBhv>();
                if (ui == null || !ui.isActiveAndEnabled) { error = "The setting-out screen is not up"; return false; }
                Native(() => ui.OnApplyAllRelationshipsButton());
                return true;
            }
            catch (Exception e) { return Fail("TryRevealRelationships", e, out error); }
        }

        /// <summary>Presses Embark on the setting-out screen: EmbarkUiBhv.OnEmbark() (what the held button ends in). The game may ask to confirm.</summary>
        public static bool TryEmbark(out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                if (GameModeMgr.CurrentMode?.GetName() != GameModeType.EMBARK?.GetName()) { error = "The setting-out screen is not up"; return false; }
                EmbarkUiBhv ui = UnityEngine.Object.FindObjectOfType<EmbarkUiBhv>();
                if (ui == null || !ui.isActiveAndEnabled) { error = "The setting-out screen is not up"; return false; }
                if (ui.IsApplying) { error = "The game is still dealing out relationships"; return false; }
                if (Get(ui, "m_exiting", false)) { error = "The party is already setting out"; return false; }
                Native(() => ui.OnEmbark());
                LastActionNote = "EmbarkUiBhv.OnEmbark()";
                return true;
            }
            catch (Exception e) { return Fail("TryEmbark", e, out error); }
        }

        // ---------------------------------------------------------------- confession (boss select)

        private static ConfessionInfo ReadConfession(CommonUiBhv ui)
        {
            BossSelectWidgetBhv widget = BossWidget(ui);
            if (widget == null) return null;
            var c = new ConfessionInfo();
            var selected = GetObj(widget, "m_selectedOption") as SelectBossOptionBhv;
            SelectBossOptionBhv[] options = widget.GetComponentsInChildren<SelectBossOptionBhv>(false);
            for (int i = 0; options != null && i < options.Length; i++)
            {
                SelectBossOptionBhv opt = options[i];
                BossDefinition def = opt == null ? null : opt.GetBossDefinition();
                if (def == null || string.IsNullOrEmpty(def.m_Id)) continue;
                var o = new ConfessionOption { Id = def.m_Id };
                var button = GetObj(opt, "m_buttonComponent") as UnityEngine.UI.Button;
                o.Locked = button == null || !button.interactable;
                o.Selected = selected == opt || Get(opt, "m_selected", false);
                Lines(opt, o.Lines, 6);
                o.Name = o.Lines.Count > 0 ? o.Lines[0] : GameMapApi.Title(def.m_Id);
                if (o.Selected) c.Highlighted = o.Id;
                c.Options.Add(o);
            }
            c.CanConfirm = c.Highlighted != null && !Get(widget, "m_confirmClicked", false);
            return c.Options.Count == 0 ? null : c;
        }

        /// <summary>Highlights a Confession the way a native click on it does: SelectBossOptionBhv.OnSelected().</summary>
        public static bool TryChooseConfession(string id, out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                BossSelectWidgetBhv widget = BossWidget();
                if (widget == null) { error = "The expedition choice is not on screen"; return false; }
                if (Get(widget, "m_confirmClicked", false)) { error = "The expedition has already been confirmed"; return false; }
                foreach (SelectBossOptionBhv opt in widget.GetComponentsInChildren<SelectBossOptionBhv>(false))
                {
                    BossDefinition def = opt == null ? null : opt.GetBossDefinition();
                    if (def == null || def.m_Id != id) continue;
                    var button = GetObj(opt, "m_buttonComponent") as UnityEngine.UI.Button;
                    if (button == null || !button.interactable) { error = "That expedition is locked"; return false; }
                    Native(() => opt.OnSelected());
                    LastActionNote = "SelectBossOptionBhv.OnSelected() on '" + id + "'";
                    if (GetObj(widget, "m_selectedOption") as SelectBossOptionBhv != opt) { error = "The game did not accept that expedition"; return false; }
                    return true;
                }
                error = "That expedition is not on offer";
                return false;
            }
            catch (Exception e) { return Fail("TryChooseConfession", e, out error); }
        }

        /// <summary>Confirms the highlighted Confession: BossSelectWidgetBhv.OnConfirm() (raises EventSelectBoss).</summary>
        public static bool TryConfirmConfession(out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                BossSelectWidgetBhv widget = BossWidget();
                if (widget == null) { error = "The expedition choice is not on screen"; return false; }
                if (GetObj(widget, "m_selectedOption") as SelectBossOptionBhv == null) { error = "No expedition is chosen yet"; return false; }
                if (Get(widget, "m_confirmClicked", false)) { error = "The expedition has already been confirmed"; return false; }
                Native(() => widget.OnConfirm());
                LastActionNote = "BossSelectWidgetBhv.OnConfirm()";
                return true;
            }
            catch (Exception e) { return Fail("TryConfirmConfession", e, out error); }
        }

        // ---------------------------------------------------------------- dialogs

        /// <summary>
        /// The game's own type of a yes/no dialog ("InnEmbark", "AbandonRun", "MainMenuExitGame", ...). The game gives
        /// most menu questions no type of their own ("Default"; "HotkeyCloseable"): those are named
        /// <see cref="Coop.Decisions.DecisionDirector.HostMenuDialogType"/> while the pause menu, the options or the
        /// main menu is open, so they stay the host's (resolution, feedback, delete a save). Null when unreadable.
        /// The input guard uses the same name for the click, so the two always agree.
        /// </summary>
        public static string DialogTypeName(ConfirmationDialogBhv dialog)
        {
            string type = null;
            try { type = dialog.DialogType.ToString(); } catch { }
            if (type != null && type != "Default" && type != "HotkeyCloseable") return type;
            try
            {
                if (AtMainMenu) return Coop.Decisions.DecisionDirector.HostMenuDialogType;
                if (SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) && SingletonMonoBehaviour<CommonUiBhv>.Instance.IsPauseOrOptionsMenuActive())
                    return Coop.Decisions.DecisionDirector.HostMenuDialogType;
            }
            catch (Exception e) { LogErrorOnce("dialog.menu", Describe(e)); }
            return type;
        }

        private static DialogInfo ReadDialog()
        {
            ConfirmationDialogBhv dialog = DialogWidget();
            if (dialog == null) return null;
            var d = new DialogInfo { Kind = "confirm" };
            d.Type = DialogTypeName(dialog);
            Lines(dialog, d.Lines, 12);
            var title = GetObj(dialog, "m_TitleText") as TMP_Text;
            if (title != null) d.Title = P(title.text);
            var accept = GetObj(dialog, "m_AcceptBtn") as GameObject;
            var decline = GetObj(dialog, "m_DeclineBtn") as GameObject;
            d.ConfirmLabel = FirstLine(accept);
            d.HasDecline = decline != null && decline.activeInHierarchy;
            d.DeclineLabel = d.HasDecline ? FirstLine(decline) : "";
            d.Body = BodyOf(d);
            return d;
        }

        private static DialogInfo ReadLairDialog()
        {
            DungeonConfirmationDialogBhv dialog = LairWidget();
            if (dialog == null) return null;
            var d = new DialogInfo { Kind = "lair", HasDecline = true, ConfirmLabel = "Continue", DeclineLabel = "Leave" };
            Lines(dialog, d.Lines, 14);
            if (d.Lines.Count > 0) d.Title = d.Lines[0];
            d.Body = BodyOf(d);
            return d;
        }

        private static string BodyOf(DialogInfo d)
        {
            var parts = new List<string>();
            foreach (string line in d.Lines)
                if (line != d.Title && line != d.ConfirmLabel && line != d.DeclineLabel) parts.Add(line);
            string body = string.Join(" ", parts);
            return body.Length <= 400 ? body : body.Substring(0, 397) + "...";
        }

        /// <summary>
        /// Answers the yes/no question on screen with the handler its own buttons call:
        /// the Lair prompt's DungeonConfirmationDialogBhv.OnConfirm()/OnDecline(), otherwise
        /// ConfirmationDialogBhv.OnConfirmPressed()/OnDeclinePressed().
        /// </summary>
        public static bool TryConfirmDialog(bool yes, out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null;
                if (ui == null) { error = "No question is on screen"; return false; }
                if (ui.IsDungeonConfirmationDialogActive())
                {
                    DungeonConfirmationDialogBhv lair = UnityEngine.Object.FindObjectOfType<DungeonConfirmationDialogBhv>();
                    if (lair != null && lair.isActiveAndEnabled)
                    {
                        Native(() => { if (yes) lair.OnConfirm(); else lair.OnDecline(); });
                        LastActionNote = "DungeonConfirmationDialogBhv." + (yes ? "OnConfirm()" : "OnDecline()");
                        return true;
                    }
                }
                if (!ui.IsConfirmationDialogActive) { error = "No question is on screen"; return false; }
                ConfirmationDialogBhv dialog = UnityEngine.Object.FindObjectOfType<ConfirmationDialogBhv>();
                if (dialog == null || !dialog.isActiveAndEnabled) { error = "No question is on screen"; return false; }
                if (!yes)
                {
                    var decline = GetObj(dialog, "m_DeclineBtn") as GameObject;
                    if (decline == null || !decline.activeInHierarchy) { error = "This question has no \"no\" answer"; return false; }
                }
                Native(() => { if (yes) dialog.OnConfirmPressed(); else dialog.OnDeclinePressed(); });
                LastActionNote = "ConfirmationDialogBhv." + (yes ? "OnConfirmPressed()" : "OnDeclinePressed()");
                return true;
            }
            catch (Exception e) { return Fail("TryConfirmDialog", e, out error); }
        }

        // ---------------------------------------------------------------- retreat

        /// <summary>
        /// Asks the game to attempt a retreat the way the held Retreat button ends:
        /// BattleInfoUiBhv.ButtonFuncAttemptRetreat() (which calls CombatBhv.AttemptRetreat). The game decides whether it is allowed.
        /// </summary>
        public static bool TryRetreat(out string error)
        {
            error = null;
            LastActionNote = null;
            Invalidate();
            try
            {
                if (!InFight()) { error = "Not in a fight"; return false; }
                BattleState state = SingletonMonoBehaviour<CombatBhv>.Instance.CurrentBattleState;
                if (state == null || state.GetName() != BattleState.IN_TURN_SELECT?.GetName()) { error = "Retreat can only be asked for while a hero is choosing"; return false; }
                BattleInfoUiBhv info = UnityEngine.Object.FindObjectOfType<BattleInfoUiBhv>();
                if (info == null || !info.isActiveAndEnabled) { error = "The fight screen is not ready"; return false; }
                var button = GetObj(info, "m_RetreatButton");
                var go = button as GameObject ?? (button as Component)?.gameObject;
                if (go != null && !go.activeInHierarchy) { error = "Retreat is not available in this fight"; return false; }
                Native(() => info.ButtonFuncAttemptRetreat());
                LastActionNote = "BattleInfoUiBhv.ButtonFuncAttemptRetreat()";
                return true;
            }
            catch (Exception e) { return Fail("TryRetreat", e, out error); }
        }
    }
}
