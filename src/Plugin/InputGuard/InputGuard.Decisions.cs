using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Boss;
using Assets.Code.Inn.Presentation;
using Assets.Code.UI;
using Assets.Code.UI.Story;
using Assets.Code.UI.Widgets;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using HarmonyLib;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>Which native group-decision control the host just used.</summary>
    public enum NativeDecisionKind { Fork, NodeOption, Region, LeaveInn, Embark, Confession, ConfessionConfirm, DialogYes, DialogNo, Retreat }

    // Group decisions part of the guard: the host's click on a road sign, an encounter option, a region, Embark,
    // a confession, a yes/no dialog or Retreat is offered to the co-op layer first, so it can count as a vote.
    public static partial class NativeInputGuard
    {
        /// <summary>Option id passed with <see cref="NativeDecisionKind.LeaveInn"/> when the Inn's button is the greyed "choose a region first" variant.</summary>
        public const string NeedsRegionOption = "needs-region";
        /// <summary>Option ids passed with DialogYes / DialogNo: the same words as the journey snapshot's dialog kind.</summary>
        public const string DialogOptionConfirm = "confirm", DialogOptionLair = "lair";

        private const int DecisionNoticeMilliseconds = 2000;
        private const int DecisionRepeatMilliseconds = 500;

        /// <summary>
        /// Called on the main thread when the HOST uses one of those native controls.
        /// optionId: fork option id / proposing hero's actor id / region index / confession id, or null.
        /// Return true = swallow the native click (it was recorded as a vote/ready or is deliberately blocked);
        /// false = let the game handle it natively. Null handler = never intercept.
        /// </summary>
        public static Func<NativeDecisionKind, string, bool> NativeDecisionHandler;

        /// <summary>Master switch for the decision intercept. On by default; does nothing until a handler is set.</summary>
        public static bool DecisionInterceptEnabled { get; set; } = true;

        /// <summary>Optional, set by the bridge: the sentence to show for two seconds after a swallowed click.</summary>
        public static Func<string> LastDecisionNotice;

        /// <summary>
        /// Only meaningful inside the handler call for DialogYes / DialogNo: the game's own type of the dialog
        /// ("InnEmbark", "AbandonRun", "DiscardItem", "Default", ...), or "lair". Null otherwise.
        /// </summary>
        public static string DecisionDialogType { get; private set; }

        public static int DecisionSwallowedCount { get; private set; }
        /// <summary>For example "took native Fork option=1 at 12:01:03", or null.</summary>
        public static string LastDecisionDescription { get; private set; }

        /// <summary>The bridge's sentence (or "Counted as your vote") for two seconds after a swallowed click, otherwise null.</summary>
        public static string DecisionNotice
        {
            get
            {
                if (s_decisionNotice == null) return null;
                int age = unchecked(Environment.TickCount - s_decisionNoticeStart);
                if (age >= 0 && age < DecisionNoticeMilliseconds) return s_decisionNotice;
                s_decisionNotice = null;
                return null;
            }
        }

        /// <summary>Test handler (Ctrl+Alt+F7). While set it is asked instead of the bridge's; null restores the bridge's.</summary>
        public static Func<NativeDecisionKind, string, bool> TestDecisionHandler { get; set; }

        private static readonly List<string> s_decideActive = new List<string>();
        private static readonly List<string> s_decideMissing = new List<string>();
        private static string s_decisionNotice;
        private static int s_decisionNoticeStart;
        private static bool s_inDecisionHandler;
        // The last swallowed click, so a control that keeps firing while it is held is asked about only once.
        private static NativeDecisionKind s_lastKind;
        private static string s_lastOption;
        private static int s_lastSwallowTick;
        private static bool s_hasLastSwallow;

        private static bool s_decideMembersResolved;
        private static FieldInfo s_signOptionIndex, s_regionIndex, s_embarkHeld, s_bossSelected,
            s_dialogCallbackSent, s_dialogConfirmStarted, s_dialogDeclineStarted;
        private static MethodInfo s_storySetHeld;

        // ---------------------------------------------------------------- install

        private static void InstallDecisions()
        {
            D("Assets.Code.UI.RoadIndicatorUIBhv", "OnClick", nameof(Pre_D_Fork));
            D("Assets.Code.UI.Story.StoryChoiceButtonBhv", "OnChoiceSelected", nameof(Pre_D_NodeOption));
            D("Assets.Code.Inn.Presentation.BiomeChoiceBhv", "ClickAttempt", nameof(Pre_D_Region));
            D("Assets.Code.Inn.Presentation.InnPresentationBhv", "OnEmbark", nameof(Pre_D_LeaveInn));
            D("Assets.Code.Inn.Presentation.InnPresentationBhv", "OnDisabledEmbarkClick", nameof(Pre_D_LeaveInnNeedsRegion));
            D("Assets.Code.UI.EmbarkUiBhv", "OnEmbark", nameof(Pre_D_Embark));
            D("Assets.Code.UI.SelectBossOptionBhv", "OnSelected", nameof(Pre_D_Confession));
            D("Assets.Code.UI.Widgets.BossSelectWidgetBhv", "OnConfirm", nameof(Pre_D_ConfessionConfirm));
            D("Assets.Code.UI.DungeonConfirmationDialogBhv", "OnConfirm", nameof(Pre_D_LairYes));
            D("Assets.Code.UI.DungeonConfirmationDialogBhv", "OnDecline", nameof(Pre_D_LairNo));
            D("Assets.Code.UI.Widgets.ConfirmationDialogBhv", "OnConfirmPressed", nameof(Pre_D_DialogYes));
            D("Assets.Code.UI.Widgets.ConfirmationDialogBhv", "OnDeclinePressed", nameof(Pre_D_DialogNo));
            // Retreat: BattleInfoUiBhv.ButtonFuncAttemptRetreat is patched once, by the combat guard (Pre_RetreatButton),
            // which asks RetreatDecision() first and applies the guest-turn block second.
        }

        private static void D(string typeName, string method, string prefix)
        {
            Patch(s_decideActive, s_decideMissing, typeName, method, Type.EmptyTypes, prefix, null);
        }

        private static readonly List<string> s_decideUnread = new List<string>();

        /// <summary>
        /// For the F8 panel: "Group votes are off for: road forks, ... The host's click decides there. Update the mod."
        /// when a game update left some of the game's decision controls unhooked (or unreadable), so the host's click
        /// there goes past the vote. Null when everything is hooked. Main thread.
        /// </summary>
        public static string VoteGapsLine
        {
            get
            {
                if (!Installed || s_decideMissing.Count == 0 && s_decideUnread.Count == 0 && s_missing.Count == 0) return null;
                var missing = new List<string>(s_decideMissing);
                foreach (string name in s_missing) if (name.StartsWith("BattleInfoUiBhv.ButtonFuncAttemptRetreat", StringComparison.Ordinal)) missing.Add(name);
                return VoteGaps.Line(missing, s_decideUnread);
            }
        }

        private static string DecisionSelfCheck()
        {
            return $"decide enabled={DecisionInterceptEnabled} handler={(TestDecisionHandler != null ? "test" : NativeDecisionHandler != null ? "bridge" : "none")} " +
                   $"decide active({s_decideActive.Count})=[{string.Join(", ", s_decideActive)}] decide missing({s_decideMissing.Count})=[{string.Join(", ", s_decideMissing)}]";
        }

        // ---------------------------------------------------------------- patches
        // All twelve targets return nothing, so "swallow" simply means the game's method does not run.
        // Each prefix starts with one cheap check. Returning true lets the game's method run.

        /// <summary>Road sign. Option id = the sign's private m_intersectionOptionIndex as a plain number (same as ForkOption.Id).</summary>
        private static bool Pre_D_Fork(RoadIndicatorUIBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                ResolveDecisionMembers();
                if (s_signOptionIndex == null || !(s_signOptionIndex.GetValue(__instance) is int index)) return NoOption("road sign");
                if (!Swallow(NativeDecisionKind.Fork, index.ToString())) return true;
                // The game's own call for clearing the sign's hold ring.
                Quietly("fork release", () => __instance.StopAndResetFillDirector());
                return false;
            }
            catch (Exception e) { return Failed("D_Fork", e); }
        }

        /// <summary>Encounter option. Option id = the button's ActorGuid as a plain number (same as NodeOption.Id).</summary>
        private static bool Pre_D_NodeOption(StoryChoiceButtonBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                if (!Swallow(NativeDecisionKind.NodeOption, __instance.ActorGuid.ToString())) return true;
                // Same thing the game does when the mouse button is let go: "not held", which lets its ring run down.
                ResolveDecisionMembers();
                if (s_storySetHeld != null) Quietly("encounter release", () => s_storySetHeld.Invoke(__instance, new object[] { false }));
                return false;
            }
            catch (Exception e) { return Failed("D_NodeOption", e); }
        }

        /// <summary>Region card, at the first thing a click or confirm reaches. Option id = the card's private m_index as a plain number (same as RegionOption.Index).</summary>
        private static bool Pre_D_Region(BiomeChoiceBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                ResolveDecisionMembers();
                if (s_regionIndex == null || !(s_regionIndex.GetValue(__instance) is int index)) return NoOption("region card");
                return !Swallow(NativeDecisionKind.Region, index.ToString());
            }
            catch (Exception e) { return Failed("D_Region", e); }
        }

        private static bool Pre_D_LeaveInn()
        {
            if (!DecisionArmed()) return true;
            try { return !Swallow(NativeDecisionKind.LeaveInn, null); }
            catch (Exception e) { return Failed("D_LeaveInn", e); }
        }

        /// <summary>The greyed Inn button: natively it only opens the region screen. Reported apart so the handler can let it through.</summary>
        private static bool Pre_D_LeaveInnNeedsRegion()
        {
            if (!DecisionArmed()) return true;
            try { return !Swallow(NativeDecisionKind.LeaveInn, NeedsRegionOption); }
            catch (Exception e) { return Failed("D_LeaveInnNeedsRegion", e); }
        }

        private static bool Pre_D_Embark(EmbarkUiBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                if (!Swallow(NativeDecisionKind.Embark, null)) return true;
                // No release method without side effects exists here; clear the "held" flag the game's own release clears.
                ResolveDecisionMembers();
                if (s_embarkHeld != null) Quietly("embark release", () => s_embarkHeld.SetValue(__instance, false));
                return false;
            }
            catch (Exception e) { return Failed("D_Embark", e); }
        }

        /// <summary>Confession option. Option id = GetBossDefinition().m_Id (same as ConfessionOption.Id).</summary>
        private static bool Pre_D_Confession(SelectBossOptionBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                string id = BossId(__instance);
                if (string.IsNullOrEmpty(id)) return NoOption("confession option");
                return !Swallow(NativeDecisionKind.Confession, id);
            }
            catch (Exception e) { return Failed("D_Confession", e); }
        }

        /// <summary>Confession signature. Option id = the id of the option highlighted in the game, or null when none can be read.</summary>
        private static bool Pre_D_ConfessionConfirm(BossSelectWidgetBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                ResolveDecisionMembers();
                string id = s_bossSelected == null ? null : BossId(s_bossSelected.GetValue(__instance) as SelectBossOptionBhv);
                return !Swallow(NativeDecisionKind.ConfessionConfirm, string.IsNullOrEmpty(id) ? null : id);
            }
            catch (Exception e) { return Failed("D_ConfessionConfirm", e); }
        }

        private static bool Pre_D_LairYes(DungeonConfirmationDialogBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                if (!Swallow(NativeDecisionKind.DialogYes, DialogOptionLair, DialogOptionLair)) return true;
                Quietly("lair release", () => __instance.OnAdvancePointerUp()); // the game's own "button let go"
                return false;
            }
            catch (Exception e) { return Failed("D_LairYes", e); }
        }

        private static bool Pre_D_LairNo(DungeonConfirmationDialogBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try
            {
                if (!Swallow(NativeDecisionKind.DialogNo, DialogOptionLair, DialogOptionLair)) return true;
                Quietly("lair release", () => __instance.OnDeclinePointerUp());
                return false;
            }
            catch (Exception e) { return Failed("D_LairNo", e); }
        }

        private static bool Pre_D_DialogYes(ConfirmationDialogBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try { return !SwallowDialog(__instance, NativeDecisionKind.DialogYes); }
            catch (Exception e) { return Failed("D_DialogYes", e); }
        }

        private static bool Pre_D_DialogNo(ConfirmationDialogBhv __instance)
        {
            if (!DecisionArmed()) return true;
            try { return !SwallowDialog(__instance, NativeDecisionKind.DialogNo); }
            catch (Exception e) { return Failed("D_DialogNo", e); }
        }

        private static bool SwallowDialog(ConfirmationDialogBhv dialog, NativeDecisionKind kind)
        {
            // The game's type, or "HostMenu" for an untyped question of the pause menu, options or main menu: those and
            // the quit questions are the host's alone (DecisionDirector.HostOnlyDialogTypes), never asked about.
            string type = null;
            try { type = GameJourneyApi.DialogTypeName(dialog); } catch { }
            if (Coop.Decisions.DecisionDirector.IsHostOnlyDialog(type)) return false;
            if (!Swallow(kind, DialogOptionConfirm, type)) return false;
            // The gamepad route marks the dialog as "answered" before it presses the button. Put those marks back
            // to what the dialog sets when it opens, or a second press would be ignored.
            ResolveDecisionMembers();
            Quietly("dialog release", () =>
            {
                s_dialogCallbackSent?.SetValue(dialog, false);
                s_dialogConfirmStarted?.SetValue(dialog, false);
                s_dialogDeclineStarted?.SetValue(dialog, false);
            });
            return true;
        }

        /// <summary>
        /// Retreat, called first thing by the combat guard's one patch on BattleInfoUiBhv.ButtonFuncAttemptRetreat.
        /// True = swallowed (the game's method must not run).
        /// </summary>
        private static bool RetreatDecision(object battleInfo)
        {
            if (!DecisionArmed()) return false;
            try
            {
                if (!Swallow(NativeDecisionKind.Retreat, null)) return false;
                // The game's own "button let go": stops the hold so the ring does not stay full.
                if (battleInfo is BattleInfoUiBhv ui) Quietly("retreat release", () => ui.OnRetreatUp());
                return true;
            }
            catch (Exception e) { LogOnce("D_Retreat", e); return false; }
        }

        // ---------------------------------------------------------------- core

        private static bool DecisionArmed()
        {
            return DecisionInterceptEnabled && (TestDecisionHandler != null || NativeDecisionHandler != null);
        }

        /// <summary>True while the plugin itself is carrying out a settled choice through the same native handlers.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PluginIsActing()
        {
            if (s_trustedDepth > 0) return true;
            try { return GameJourneyApi.IsReplaying; }
            catch (Exception e) { LogOnce("IsReplaying", e); return false; }
        }

        /// <summary>Asks the handler. True = the click is swallowed.</summary>
        private static bool Swallow(NativeDecisionKind kind, string optionId, string dialogType = null)
        {
            if (PluginIsActing() || s_inDecisionHandler) return false;

            // Hold-to-confirm controls can call their handler again every frame while the button stays down.
            // A repeat of the click that was just swallowed stays swallowed, and the handler is not asked again.
            int now = Environment.TickCount;
            if (s_hasLastSwallow && kind == s_lastKind && string.Equals(optionId, s_lastOption, StringComparison.Ordinal))
            {
                int age = unchecked(now - s_lastSwallowTick);
                if (age >= 0 && age < DecisionRepeatMilliseconds)
                {
                    s_lastSwallowTick = now;
                    return true;
                }
            }

            Func<NativeDecisionKind, string, bool> test = TestDecisionHandler;
            Func<NativeDecisionKind, string, bool> handler = test ?? NativeDecisionHandler;
            if (handler == null) return false;

            bool taken;
            s_inDecisionHandler = true; // a handler that replays a choice from inside its own call must not be intercepted
            DecisionDialogType = dialogType;
            try { taken = handler(kind, optionId); }
            catch (Exception e)
            {
                LogOnce("NativeDecisionHandler " + kind, e);
                taken = false;
            }
            finally
            {
                s_inDecisionHandler = false;
                DecisionDialogType = null;
            }
            if (!taken) { s_hasLastSwallow = false; return false; }

            s_hasLastSwallow = true;
            s_lastKind = kind;
            s_lastOption = optionId;
            s_lastSwallowTick = now;
            DecisionSwallowedCount++;
            LastDecisionDescription = $"took native {kind} option={optionId ?? "-"} at {DateTime.Now:HH:mm:ss}";

            string notice = null;
            if (test == null)
            {
                try { notice = LastDecisionNotice?.Invoke(); }
                catch (Exception e) { LogOnce("LastDecisionNotice", e); }
                LimitedInfo($"took native {kind} option={optionId ?? "-"} for the group decision [#{DecisionSwallowedCount}]");
            }
            s_decisionNotice = string.IsNullOrEmpty(notice) ? "Counted as your vote" : notice;
            s_decisionNoticeStart = now;
            return true;
        }

        private static void ResolveDecisionMembers()
        {
            if (s_decideMembersResolved) return;
            s_decideMembersResolved = true;
            s_signOptionIndex = AccessTools.Field(typeof(RoadIndicatorUIBhv), "m_intersectionOptionIndex");
            s_regionIndex = AccessTools.Field(typeof(BiomeChoiceBhv), "m_index");
            s_embarkHeld = AccessTools.Field(typeof(EmbarkUiBhv), "m_embarkHeld");
            s_bossSelected = AccessTools.Field(typeof(BossSelectWidgetBhv), "m_selectedOption");
            s_dialogCallbackSent = AccessTools.Field(typeof(ConfirmationDialogBhv), "m_callbackSent");
            s_dialogConfirmStarted = AccessTools.Field(typeof(ConfirmationDialogBhv), "m_confirmStarted");
            s_dialogDeclineStarted = AccessTools.Field(typeof(ConfirmationDialogBhv), "m_declineStarted");
            s_storySetHeld = AccessTools.PropertySetter(typeof(StoryChoiceButtonBhv), "IsButtonHeld");
        }

        private static string BossId(SelectBossOptionBhv option)
        {
            if (option == null) return null;
            BossDefinition def = option.GetBossDefinition();
            return def == null ? null : def.m_Id;
        }

        /// <summary>The option could not be identified: the game handles the click itself, and the log says so once.</summary>
        private static bool NoOption(string where)
        {
            if (!s_decideUnread.Contains(where)) s_decideUnread.Add(where); // the F8 panel says votes are off there (VoteGapsLine)
            if (s_loggedErrors.Count <= 50 && s_loggedErrors.Add("no-option:" + where))
                Warn($"could not tell which option was clicked on: {where} (logged once; NOT intercepted)");
            return true;
        }

        /// <summary>Tidy-up after a swallowed click must never undo the swallow or disturb the game.</summary>
        private static void Quietly(string what, Action tidy)
        {
            try { tidy(); }
            catch (Exception e) { LogOnce(what, e); }
        }
    }
}
