using System;
using System.Runtime.CompilerServices;
using Dd2CouchCoopPlus.Plugin.Adapter;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>
    /// Test harness for the native input guard (experiments S3 and S3b). Installs the guard and gives the tester keys:
    /// F7 guard on/off (manual), Shift+F7 one plugin order inside a Trusted scope, Ctrl+F7 next guard mode,
    /// Alt+F7 hero management test rule (the two rear heroes are "not the host's"), Ctrl+Shift+F7 next management mode,
    /// Ctrl+Alt+F7 capture every native group-decision click (test).
    /// Add with <c>host.AddComponent&lt;InputGuard.InputGuardProbe&gt;()</c>.
    /// </summary>
    public sealed class InputGuardProbe : MonoBehaviour
    {
        public const string HarmonyId = "ashmatonia.dd2couchcoopplus.guard";

        private bool _keysDead;
        private GUIStyle _style;

        private void Awake()
        {
            try
            {
                var harmony = new Harmony(HarmonyId);
                NativeInputGuard.Install(harmony);
                ShopGate.Install(harmony);
                PartyGate.Install(harmony);
                NativeInputGuard.Info("ready. Keys (only with the Experiment keys setting): F7 guard on/off | Shift+F7 plugin order inside Trusted scope | Ctrl+F7 next guard mode | " +
                                      "Alt+F7 rear heroes are not the host's (test) | Ctrl+Shift+F7 next management mode | " +
                                      "Ctrl+Alt+F7 capture decision clicks (test)");
            }
            catch (Exception e) { NativeInputGuard.Warn("probe could not install the guard: " + e.GetType().Name + ": " + e.Message); }
        }

        private void Update()
        {
            if (_keysDead) return;
            try
            {
                if (!ReadF7(out bool shift, out bool ctrl, out bool alt)) return;
                if (ctrl && alt) ToggleDecisionCapture();
                else if (ctrl && shift) NextManagementMode();
                else if (alt) ToggleTestOracle();
                else if (shift) TrustedOrder();
                else if (ctrl) NextMode();
                else ToggleManual();
            }
            catch (Exception e)
            {
                _keysDead = true;
                NativeInputGuard.Warn("probe keys disabled: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Own method so a missing Input System type only breaks the keys, not the component.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadF7(out bool shift, out bool ctrl, out bool alt)
        {
            shift = ctrl = alt = false;
            Keyboard kb = Keyboard.current;
            if (!Plugin.ExperimentKeys || kb == null || !kb.f7Key.wasPressedThisFrame) return false;
            shift = kb.shiftKey.isPressed;
            ctrl = kb.ctrlKey.isPressed;
            alt = kb.altKey.isPressed;
            return true;
        }

        private static void ToggleTestOracle()
        {
            if (NativeInputGuard.TestOracleActive)
            {
                NativeInputGuard.SetTestOracle(null, null);
                NativeInputGuard.Info($"Alt+F7: management test rule OFF; blocked so far {NativeInputGuard.ManagementBlockedCount}, " +
                                      $"not-blocked leaks {NativeInputGuard.ManagementLeakCount}");
                return;
            }
            if (!NativeInputGuard.TryPickRearHeroes(out var ids, out string names, out string error))
            {
                NativeInputGuard.Warn("Alt+F7: management test rule NOT started: " + error);
                return;
            }
            NativeInputGuard.SetTestOracle(ids, names);
            NativeInputGuard.Info($"Alt+F7: management test rule ON (mode {NativeInputGuard.ManagementMode}): the host may NOT change {names}");
        }

        private static void ToggleDecisionCapture()
        {
            if (NativeInputGuard.TestDecisionHandler != null)
            {
                NativeInputGuard.TestDecisionHandler = null;
                NativeInputGuard.Info($"Ctrl+Alt+F7: decision capture OFF; the bridge's handler is {(NativeInputGuard.NativeDecisionHandler != null ? "back in charge" : "not set, so clicks go to the game")}; " +
                                      $"captured so far {NativeInputGuard.DecisionSwallowedCount}");
                return;
            }
            NativeInputGuard.TestDecisionHandler = CaptureEverything;
            NativeInputGuard.Info($"Ctrl+Alt+F7: decision capture ON: every native decision click is swallowed and logged " +
                                  $"(intercept enabled={NativeInputGuard.DecisionInterceptEnabled})");
        }

        private static bool CaptureEverything(NativeDecisionKind kind, string optionId)
        {
            string dialog = NativeInputGuard.DecisionDialogType;
            NativeInputGuard.Info($"intercepted {kind} option={optionId ?? "-"}{(dialog != null ? " dialogType=" + dialog : "")}");
            return true;
        }

        private static void NextManagementMode()
        {
            int count = Enum.GetValues(typeof(ManagementGuardMode)).Length;
            NativeInputGuard.ManagementMode = (ManagementGuardMode)(((int)NativeInputGuard.ManagementMode + 1) % count);
            NativeInputGuard.Info("Ctrl+Shift+F7: management guard mode is now " + NativeInputGuard.ManagementMode);
        }

        private static void ToggleManual()
        {
            NativeInputGuard.ManualMode = !NativeInputGuard.ManualMode;
            NativeInputGuard.Info(NativeInputGuard.ManualMode
                ? $"F7: manual guard ON (mode {NativeInputGuard.Mode}); blocked so far {NativeInputGuard.BlockedCount}"
                : $"F7: manual guard OFF; blocking now={NativeInputGuard.IsBlocking} (still true only if the bridge asks for it); blocked so far {NativeInputGuard.BlockedCount}");
        }

        private static void NextMode()
        {
            int count = Enum.GetValues(typeof(GuardMode)).Length;
            NativeInputGuard.Mode = (GuardMode)(((int)NativeInputGuard.Mode + 1) % count);
            NativeInputGuard.Info("Ctrl+F7: guard mode is now " + NativeInputGuard.Mode);
        }

        /// <summary>The same order F10 gives (first legal non-pass skill on its first legal target), but inside Trusted().</summary>
        private static void TrustedOrder()
        {
            if (!GameCombatApi.TryReadSnapshot(out CombatSnapshot snap, out string error))
            {
                NativeInputGuard.Warn("Shift+F7: snapshot FAILED: " + error);
                return;
            }
            if (!snap.InCombat || !snap.IsSelectState || !snap.CurrentActorIsPlayerControlled)
            {
                NativeInputGuard.Info($"Shift+F7: nothing done, no hero is waiting for an order (inCombat={snap.InCombat}, state={snap.BattleState})");
                return;
            }
            SkillSnapshot pick = null;
            for (int i = 0; i < snap.Skills.Count && pick == null; i++)
                if (snap.Skills[i].IsLegal && !snap.Skills[i].IsPass) pick = snap.Skills[i];
            if (pick == null)
            {
                NativeInputGuard.Info("Shift+F7: nothing done, no legal non-pass skill with a target right now");
                return;
            }

            uint actor = snap.CurrentActorId, target = pick.TargetIds[0];
            int blockedBefore = NativeInputGuard.BlockedCount;
            bool ok;
            using (NativeInputGuard.Trusted())
            {
                ok = GameCombatApi.TryUseSkill(actor, pick.SkillId, target, out error);
            }
            int eaten = NativeInputGuard.BlockedCount - blockedBefore;
            string state = $"guard blocking={NativeInputGuard.IsBlocking}, mode {NativeInputGuard.Mode}, blocked during this order={eaten}";
            if (ok && eaten == 0)
                NativeInputGuard.Info($"Shift+F7: TRUSTED ORDER SENT: actor {actor} uses '{pick.SkillId}' on {target} ({state})");
            else
                NativeInputGuard.Warn($"Shift+F7: TRUSTED ORDER FAILED: actor {actor} '{pick.SkillId}' on {target}: {error ?? "the guard blocked part of it"} ({state})");
        }

        private void OnGUI()
        {
            try
            {
                string notice = NativeInputGuard.ManagementNotice;
                bool test = NativeInputGuard.TestOracleActive;
                string decided = NativeInputGuard.DecisionNotice;
                bool capture = NativeInputGuard.TestDecisionHandler != null;
                if (!NativeInputGuard.IsBlocking && notice == null && !test && decided == null && !capture) return;
                if (_style == null)
                {
                    _style = new GUIStyle(GUI.skin.label) { fontSize = 16 };
                    _style.normal.textColor = new Color(1f, 0.85f, 0.3f);
                }
                // Lines stack upward from the bottom-left corner.
                float y = Screen.height - 34f;
                if (NativeInputGuard.IsBlocking && Plugin.TestKeys) // players have the panel's banner for this
                {
                    Line($"Guard ON: {NativeInputGuard.Reason} \u2014 blocked {NativeInputGuard.BlockedCount}", y);
                    y -= 24f;
                }
                if (test)
                {
                    Line($"Test: host may not change {NativeInputGuard.TestOracleNames} \u2014 blocked {NativeInputGuard.ManagementBlockedCount}", y);
                    y -= 24f;
                }
                if (capture)
                {
                    Line($"Decision clicks are being captured (test) \u2014 captured {NativeInputGuard.DecisionSwallowedCount}", y);
                    y -= 24f;
                }
                if (notice != null) { Line(notice, y); y -= 24f; }
                if (decided != null) Line(decided, y);
            }
            catch { /* drawing must never disturb the game */ }
        }

        private void Line(string text, float y)
        {
            var rect = new Rect(12f, y, Screen.width - 24f, 26f);
            // Dark copy underneath so the line stays readable on bright scenes.
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, _style);
            GUI.color = old;
            GUI.Label(rect, text, _style);
        }

        private void OnDestroy()
        {
            NativeInputGuard.ManualMode = false;
            NativeInputGuard.SetTestOracle(null, null);
            NativeInputGuard.TestDecisionHandler = null;
            NativeInputGuard.Uninstall();
        }
    }
}
