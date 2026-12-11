using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Actor;
using Assets.Code.Actor.ActorController;
using Assets.Code.Combat;
using Assets.Code.Library;
using Assets.Code.UI;
using Assets.Code.Utils;
using HarmonyLib;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>Where the guard intercepts the host's native combat orders.</summary>
    public enum GuardMode
    {
        /// <summary>
        /// Recommended. Stops the game's own UI entry points (skill button, actor click, pass button, retreat button).
        /// Mouse, keyboard hotkeys and gamepad all funnel through these. Game-internal and plugin-issued orders never pass
        /// through them, so they are untouched.
        /// </summary>
        UiHandlers = 0,
        /// <summary>
        /// Fallback. Stops the order events themselves (skill selected, actor selected, pass) unless raised inside
        /// <see cref="NativeInputGuard.Trusted"/> or by the game's own turn controller. Catches every source, but also
        /// catches plugin orders that forgot the Trusted scope.
        /// </summary>
        OrderEvents = 1,
        /// <summary>Both of the above at once.</summary>
        Both = 2,
    }

    /// <summary>What to do with a native click or submit on a character while guarding.</summary>
    public enum ActorClickPolicy
    {
        /// <summary>Recommended. Block only when the acting hero has a skill selected (the click would pick its target).</summary>
        WhenSkillSelected = 0,
        /// <summary>Block every native character click while guarding (loses click-to-inspect, keeps hover).</summary>
        Always = 1,
    }

    /// <summary>
    /// Stops the host's own mouse, keyboard or gamepad from giving combat orders while a guest's hero is acting.
    /// Contract used by the co-op bridge. Main thread only.
    /// </summary>
    public static partial class NativeInputGuard
    {
        internal const string Prefix = "[Dd2CouchCoopPlus][guard]";
        private const int MaxLogsPerSecond = 5;

        // The one flag every patch reads first. Everything else is behind it.
        private static bool s_blocking;
        private static bool s_bridgeBlocked;
        private static string s_bridgeReason;
        private static bool s_manual;
        private static int s_trustedDepth;
        private static int s_gameInternalDepth;

        private static readonly List<string> s_active = new List<string>();
        private static readonly List<string> s_missing = new List<string>();
        private static readonly HashSet<string> s_loggedErrors = new HashSet<string>();
        private static Harmony s_harmony;
        private static int s_logWindowStart;
        private static int s_logsInWindow;
        private static int s_logsSuppressed;

        // ---------------------------------------------------------------- contract

        /// <summary>True while native combat orders are being blocked (bridge request OR manual test mode).</summary>
        public static bool IsBlocking => s_blocking;

        /// <summary>Human-readable reason shown on the overlay, or null.</summary>
        public static string Reason { get; private set; }

        /// <summary>Turn blocking on or off. Safe to call every frame with the same value.</summary>
        public static void SetBlocked(bool blocked, string reason)
        {
            if (blocked == s_bridgeBlocked && (!blocked || string.Equals(reason, s_bridgeReason, StringComparison.Ordinal))) return;
            bool changed = blocked != s_bridgeBlocked;
            s_bridgeBlocked = blocked;
            s_bridgeReason = blocked ? reason : null;
            Recompute();
            if (changed) Info(blocked ? $"bridge asked for guard ON: {reason}" : "bridge asked for guard OFF");
        }

        /// <summary>
        /// Wrap plugin-issued orders in this so the guard lets them through:
        /// <c>using (NativeInputGuard.Trusted()) { GameCombatApi.TryUseSkill(...); }</c>
        /// Re-entrant. Everything the game raises synchronously inside the scope passes too.
        /// </summary>
        public static IDisposable Trusted()
        {
            s_trustedDepth++;
            return new Scope();
        }

        private sealed class Scope : IDisposable
        {
            private bool _done;
            public void Dispose()
            {
                if (_done) return;
                _done = true;
                if (s_trustedDepth > 0) s_trustedDepth--;
            }
        }

        // ---------------------------------------------------------------- extras

        /// <summary>Interception point in use. Can be changed at any time, including while blocking.</summary>
        public static GuardMode Mode { get; set; } = GuardMode.UiHandlers;

        public static ActorClickPolicy ActorClicks { get; set; } = ActorClickPolicy.WhenSkillSelected;

        /// <summary>Also stop the native retreat button while guarding (retreat is a whole-party decision).</summary>
        public static bool BlockRetreat { get; set; } = true;

        /// <summary>Manual test switch (F7). Forces blocking on regardless of what the bridge asks.</summary>
        public static bool ManualMode
        {
            get => s_manual;
            set { if (s_manual == value) return; s_manual = value; Recompute(); }
        }

        public static bool InTrustedScope => s_trustedDepth > 0;
        public static bool Installed => s_harmony != null;
        public static int BlockedCount { get; private set; }
        /// <summary>For example "blocked native skill select hwm_wicked_slice by host at 12:01:03", or null.</summary>
        public static string LastBlockedDescription { get; private set; }

        private static void Recompute()
        {
            s_blocking = s_bridgeBlocked || s_manual;
            Reason = !s_blocking ? null
                : s_bridgeBlocked ? (string.IsNullOrEmpty(s_bridgeReason) ? "guest's turn" : s_bridgeReason) + (s_manual ? " + manual test" : "")
                : "manual test (F7)";
        }

        // ---------------------------------------------------------------- install

        /// <summary>Applies whatever patches can be resolved. Never throws. Safe to call twice (second call does nothing).</summary>
        public static void Install(Harmony harmony)
        {
            if (s_harmony != null || harmony == null) return;
            s_harmony = harmony;
            try
            {
                // Native UI entry points (GuardMode.UiHandlers).
                Patch("Assets.Code.UI.SelectableSkillButton", "OnClick", new[] { typeof(bool) }, nameof(Pre_SkillButtonClick));
                Patch("Assets.Code.Actor.ActorBhv", "OnClick", Type.EmptyTypes, nameof(Pre_ActorClick));
                Patch("Assets.Code.Actor.ActorBhv", "TrySelectPartyMemberAtPosition", new[] { typeof(int) }, nameof(Pre_SelectPartyMember));
                Patch("Assets.Code.UI.PassTurnButtonBhv", "OnPass", Type.EmptyTypes, nameof(Pre_PassButton));
                Patch("Assets.Code.UI.BattleInfoUiBhv", "ButtonFuncAttemptRetreat", Type.EmptyTypes, nameof(Pre_RetreatButton));

                // Order events (GuardMode.OrderEvents).
                Patch("Assets.Code.Actor.Events.EventSkillSelectionChanged", "Trigger",
                    new[] { typeof(bool), typeof(uint), typeof(string), typeof(bool), typeof(bool) }, nameof(Pre_EventSkillSelection));
                Patch("Assets.Code.Actor.Events.EventSelectActor", "Trigger", new[] { typeof(uint), typeof(bool) }, nameof(Pre_EventSelectActor));
                Patch("Assets.Code.Combat.Events.EventBattlePass", "Trigger", new[] { typeof(uint) }, nameof(Pre_EventBattlePass));

                // The game's own turn controller raises the same events for automatic picks (forced skills, skipped turns).
                // Mark that stretch so OrderEvents mode never eats them.
                Patch("Assets.Code.Actor.ActorController.ActorControllerBase", "OnTurnSelect", Type.EmptyTypes,
                    nameof(Pre_GameInternal), nameof(Fin_GameInternal));
            }
            catch (Exception e) { Warn("install stopped early: " + Describe(e)); }
            try { InstallManagement(); }
            catch (Exception e) { Warn("management install stopped early: " + Describe(e)); }
            try { InstallDecisions(); }
            catch (Exception e) { Warn("decision install stopped early: " + Describe(e)); }
            Info(SelfCheck());
        }

        /// <summary>Removes this guard's patches. Never throws.</summary>
        public static void Uninstall()
        {
            try { s_harmony?.UnpatchSelf(); } catch (Exception e) { Warn("uninstall: " + Describe(e)); }
            s_harmony = null;
            s_active.Clear();
            s_missing.Clear();
            s_mgmtActive.Clear();
            s_mgmtMissing.Clear();
            s_decideActive.Clear();
            s_decideMissing.Clear();
            s_gameInternalDepth = 0;
            s_uiDepth = 0;
        }

        /// <summary>One line: which patches are active and which targets were not found.</summary>
        public static string SelfCheck()
        {
            return $"self-check: installed={Installed} mode={Mode} actorClicks={ActorClicks} blockRetreat={BlockRetreat} " +
                   $"active({s_active.Count})=[{string.Join(", ", s_active)}] missing({s_missing.Count})=[{string.Join(", ", s_missing)}] | " +
                   ManagementSelfCheck() + " | " + DecisionSelfCheck();
        }

        private static void Patch(string typeName, string method, Type[] args, string prefix, string finalizer = null)
        {
            Patch(s_active, s_missing, typeName, method, args, prefix, finalizer);
        }

        /// <summary><paramref name="args"/> null = the method has no overloads, find it by name alone.</summary>
        private static void Patch(List<string> active, List<string> missing, string typeName, string method, Type[] args, string prefix, string finalizer)
        {
            string name = ShortName(typeName) + "." + method;
            try
            {
                Type type = AccessTools.TypeByName(typeName);
                MethodInfo target = type == null ? null : AccessTools.Method(type, method, args);
                // An inherited method would mean patching the base class for every subclass: not what was asked for.
                if (target != null && target.DeclaringType != type) target = null;
                if (target == null)
                {
                    missing.Add(name);
                    Warn("missing: " + name);
                    return;
                }
                const BindingFlags mine = BindingFlags.Static | BindingFlags.NonPublic;
                MethodInfo pre = typeof(NativeInputGuard).GetMethod(prefix, mine);
                MethodInfo fin = finalizer == null ? null : typeof(NativeInputGuard).GetMethod(finalizer, mine);
                if (pre == null) throw new MissingMethodException("guard prefix " + prefix);
                s_harmony.Patch(target, prefix: new HarmonyMethod(pre), finalizer: fin == null ? null : new HarmonyMethod(fin));
                active.Add(name);
            }
            catch (Exception e)
            {
                missing.Add(name + " (patch failed)");
                Warn($"missing: {name} (patch failed: {Describe(e)})");
            }
        }

        private static string ShortName(string typeName)
        {
            int dot = typeName.LastIndexOf('.');
            return dot < 0 ? typeName : typeName.Substring(dot + 1);
        }

        // ---------------------------------------------------------------- patches: native UI entry points
        // Every prefix starts with the single s_blocking check; returning true lets the game's method run.

        private static bool Pre_SkillButtonClick(object __instance)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: true)) return true;
                return !Blocked("skill select " + SkillOf(__instance));
            }
            catch (Exception e) { return Failed("SkillButtonClick", e); }
        }

        private static bool Pre_ActorClick(object __instance)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: true) || !ActorClickIsOrder()) return true;
                return !Blocked("target pick on actor " + ActorOf(__instance));
            }
            catch (Exception e) { return Failed("ActorClick", e); }
        }

        private static bool Pre_SelectPartyMember(int teamPosition)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: true) || !ActorClickIsOrder()) return true;
                return !Blocked("target pick by party position " + teamPosition);
            }
            catch (Exception e) { return Failed("SelectPartyMember", e); }
        }

        private static bool Pre_PassButton(object __instance)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: true)) return true;
                return !Blocked("pass turn" + PassActorOf(__instance));
            }
            catch (Exception e) { return Failed("PassButton", e); }
        }

        /// <summary>
        /// The one patch on the native retreat button, two rules in a fixed order:
        /// 1. group decision: the co-op layer may take the click as a retreat proposal (see InputGuard.Decisions.cs);
        /// 2. otherwise the guest-turn block.
        /// A retreat the plugin itself carries out (trusted scope, or the journey adapter replaying) passes both.
        /// </summary>
        private static bool Pre_RetreatButton(object __instance)
        {
            if (RetreatDecision(__instance)) return false;
            if (!s_blocking) return true;
            try
            {
                // Retreat is stopped in every mode: there is one native route to it.
                if (!BlockRetreat || PluginIsActing() || !CombatActive()) return true;
                return !Blocked("retreat");
            }
            catch (Exception e) { return Failed("RetreatButton", e); }
        }

        // ---------------------------------------------------------------- patches: order events

        private static bool Pre_EventSkillSelection(bool isSelected, uint actorGuid, string skillId, bool isUserInput)
        {
            if (!s_blocking) return true;
            try
            {
                // Deselecting is never an order.
                if (!isSelected || !Bites(ui: false) || !CurrentActorIsPlayerControlled()) return true;
                return !Blocked($"skill select {skillId} (event, actor {actorGuid}, userInput={isUserInput})");
            }
            catch (Exception e) { return Failed("EventSkillSelection", e); }
        }

        private static bool Pre_EventSelectActor(uint actorGuid, bool isUserInput)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: false) || !CurrentActorIsPlayerControlled() || !ActorClickIsOrder()) return true;
                return !Blocked($"target pick on actor {actorGuid} (event, userInput={isUserInput})");
            }
            catch (Exception e) { return Failed("EventSelectActor", e); }
        }

        private static bool Pre_EventBattlePass(uint actorGuid)
        {
            if (!s_blocking) return true;
            try
            {
                if (!Bites(ui: false) || !CurrentActorIsPlayerControlled()) return true;
                return !Blocked($"pass turn (event, actor {actorGuid})");
            }
            catch (Exception e) { return Failed("EventBattlePass", e); }
        }

        private static void Pre_GameInternal() { s_gameInternalDepth++; }

        // A finalizer runs even when the game's method throws, so the counter always comes back down.
        private static void Fin_GameInternal() { if (s_gameInternalDepth > 0) s_gameInternalDepth--; }

        // ---------------------------------------------------------------- decisions

        /// <summary>Slow-path gate shared by the patches; only reached while blocking.</summary>
        private static bool Bites(bool ui)
        {
            if (s_trustedDepth > 0) return false;
            GuardMode mode = Mode;
            if (ui) { if (mode == GuardMode.OrderEvents) return false; }
            else
            {
                if (mode == GuardMode.UiHandlers) return false;
                if (s_gameInternalDepth > 0) return false;
            }
            return CombatActive();
        }

        /// <summary>True in a running fight. If that cannot be read, assume yes (blocking an order matters more).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CombatActive()
        {
            try
            {
                if (!SingletonMonoBehaviour<CombatBhv>.HasInstance(false)) return false;
                return SingletonMonoBehaviour<CombatBhv>.Instance.IsBattleRunning;
            }
            catch (Exception e) { LogOnce("CombatActive", e); return true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ActorInstance CurrentActor()
        {
            if (!SingletonMonoBehaviour<CombatBhv>.HasInstance(false)) return null;
            uint id = SingletonMonoBehaviour<CombatBhv>.Instance.GetCurrentActorGuid();
            if (id == LibraryActors.INVALID_ACTOR_GUID) return null;
            if (!SingletonMonoBehaviour<Library<uint, ActorInstance>>.HasInstance(false)) return null;
            return SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance.TryGetLibraryElement(id, out ActorInstance actor) ? actor : null;
        }

        /// <summary>Is the hero whose turn it is driven by a human? Unknown counts as yes.</summary>
        private static bool CurrentActorIsPlayerControlled()
        {
            try
            {
                ActorInstance actor = CurrentActor();
                if (actor == null) return false; // nobody is acting, so nothing can be ordered
                ActorControllerBase controller = actor.Controller;
                return controller != null && controller.m_ActorControllerType == ActorControllerType.INPUT;
            }
            catch (Exception e) { LogOnce("CurrentActorIsPlayerControlled", e); return true; }
        }

        /// <summary>
        /// A character click only becomes an order when the acting hero already has a skill selected.
        /// Without one it is just looking at a character. Unknown counts as an order.
        /// </summary>
        private static bool ActorClickIsOrder()
        {
            if (ActorClicks == ActorClickPolicy.Always) return true;
            try
            {
                ActorInstance actor = CurrentActor();
                if (actor == null) return false;
                return !string.IsNullOrEmpty(actor.GetSelectedSkillId());
            }
            catch (Exception e) { LogOnce("ActorClickIsOrder", e); return true; }
        }

        // ---------------------------------------------------------------- descriptions (never throw)

        private static string SkillOf(object button)
        {
            try { return button is SkillButtonBhv b ? $"{b.SkillId} (actor {b.ActorGuid})" : "?"; }
            catch { return "?"; }
        }

        private static string ActorOf(object actorBhv)
        {
            try { return actorBhv is ActorBhv a ? a.GetActorGuid().ToString() : "?"; }
            catch { return "?"; }
        }

        private static string PassActorOf(object passButton)
        {
            try { return passButton is PassTurnButtonBhv p ? $" (actor {p.m_SelectedActorGuid})" : ""; }
            catch { return ""; }
        }

        // ---------------------------------------------------------------- bookkeeping

        /// <summary>Records one blocked attempt. Always returns true so callers can write <c>return !Blocked(...)</c>.</summary>
        private static bool Blocked(string what)
        {
            BlockedCount++;
            string line = $"blocked native {what} by host at {DateTime.Now:HH:mm:ss}";
            LastBlockedDescription = line;
            LimitedInfo($"{line} [#{BlockedCount}, mode {Mode}, reason: {Reason}]");
            return true;
        }

        /// <summary>Writes a log line unless more than five were already written this second.</summary>
        private static void LimitedInfo(string message)
        {
            int now = Environment.TickCount;
            if (unchecked(now - s_logWindowStart) >= 1000 || unchecked(now - s_logWindowStart) < 0)
            {
                s_logWindowStart = now;
                s_logsInWindow = 0;
                if (s_logsSuppressed > 0)
                {
                    Info($"({s_logsSuppressed} more blocked attempts not logged, limit {MaxLogsPerSecond} per second)");
                    s_logsSuppressed = 0;
                }
            }
            if (s_logsInWindow < MaxLogsPerSecond)
            {
                s_logsInWindow++;
                Info(message);
            }
            else s_logsSuppressed++;
        }

        /// <summary>A patch broke: say so once and let the game's own method run, so the game can never get stuck on us.</summary>
        private static bool Failed(string where, Exception e)
        {
            LogOnce(where, e);
            return true;
        }

        private static void LogOnce(string where, Exception e)
        {
            if (s_loggedErrors.Count > 50 || !s_loggedErrors.Add(where)) return;
            Warn($"error in {where} (logged once; the game's own handling was left to run): {Describe(e)}");
        }

        private static string Describe(Exception e) => e == null ? "?" : e.GetType().Name + ": " + e.Message;

        internal static void Info(string message) => Plugin.Log?.LogInfo($"{Prefix} {message}");

        internal static void Warn(string message) => Plugin.Log?.LogWarning($"{Prefix} {message}");
    }
}
