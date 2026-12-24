using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using Dd2CouchCoopPlus.Plugin.Qr;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The panel's input: the click shield over the open panel, the panel keys, closing and hiding the panel.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        /// <summary>
        /// Tells the input guard which part of the screen the open panel covers, every frame, so clicks, hover and wheel
        /// there do not also reach the game. Nothing is shielded while the panel is hidden or its drawing has failed;
        /// the fight banner is never shielded (it has nothing to press).
        /// </summary>
        private void UpdateShield()
        {
            try
            {
                if (!_shieldInstalled)
                {
                    _shieldInstalled = true;
                    NativeInputGuard.InstallShield(new HarmonyLib.Harmony(Plugin.Guid + ".shield"), transform);
                }
                // The dice plate with the Roll button: a click there must not also reach the game behind it.
                // The same goes for the shopping cart and the "Drop from bag" vote.
                Rect? roll = _showPanel || _hub == null || _guiDead || _frameSkip || _framePlain || PanelSettings.PlainPanel ? null : _dice != null && !_diceDead && _dice.Pressable.HasValue ? _dice.Pressable : Plates();
                NativeInputGuard.ShieldIsDice = roll.HasValue;
                if (roll.HasValue)
                {
                    float unit = Mathf.Max(0.5f, Screen.height / PanelTokens.ReferenceHeight);
                    NativeInputGuard.SetUiShield(new Rect(roll.Value.x * unit, roll.Value.y * unit, roll.Value.width * unit, roll.Value.height * unit));
                    return;
                }
                if (!_showPanel || _guiDead || _frameSkip)
                {
                    NativeInputGuard.SetUiShield(null);
                    return;
                }
                float scale = Mathf.Max(0.5f, Screen.height / PanelTokens.ReferenceHeight);
                bool plain = _framePlain || PanelSettings.PlainPanel;
                Rect r = plain
                    ? new Rect(12f * scale, 12f * scale, PanelWidth * scale, Mathf.Min(1056f, _plainHeight) * scale)
                    : new Rect(PanelTokens.Margin * scale, PanelTokens.Margin * scale, PanelTokens.DrawerWidth * scale,
                        (PanelTokens.ReferenceHeight - 2f * PanelTokens.Margin) * scale);
                NativeInputGuard.SetUiShield(r);
                var panel = _panel;
                NativeInputGuard.SetUiTextFocus(!plain && panel != null && panel.TextFocused);
            }
            catch (Exception e)
            {
                try { NativeInputGuard.SetUiShield(null); } catch { }
                if (!_shieldErrorLogged)
                {
                    _shieldErrorLogged = true;
                    LogRaw(PanelPrefix + "panel shield error (shield off for now): " + e.GetType().Name + " " + e.Message);
                }
            }
        }

        private void PanelKeysViaInputSystem()
        {
            if (_newInputDead) return;
            try
            {
                bool ctrl, shift, alt, esc;
                if (NewInputPanelKeys(out ctrl, out shift, out alt, out esc)) PanelKey(ctrl, shift, alt);
                if (esc) ClosePanel();
            }
            catch (Exception e)
            {
                _newInputDead = true;
                Log("Input System unavailable for F8 (" + e.GetType().Name + "); using on-screen key events only");
            }
        }

        // Own method so a missing Input System assembly only breaks this path.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewInputPanelKeys(out bool ctrl, out bool shift, out bool alt, out bool esc)
        {
            ctrl = shift = alt = esc = false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return false;
            esc = kb.escapeKey.wasPressedThisFrame;
            if (!kb.f8Key.wasPressedThisFrame) return false;
            ctrl = kb.ctrlKey.isPressed;
            shift = kb.shiftKey.isPressed;
            alt = kb.altKey.isPressed;
            return true;
        }

        /// <summary>
        /// F8 shows or hides the panel, Shift+F8 swaps the themed and the plain panel, Ctrl+F8 steps to the next font pair,
        /// Alt+F8 steps to the next set of shield layers (for comparing them in the game).
        /// Those three are for developing the mod ("Test keys" in the settings file); for players every F8 is a plain F8.
        /// Only Shift+F8 also works for them while the plain panel is on, to get back to the themed one.
        /// A press can arrive from the Input System and from an on-screen key event in the same instant: count it once.
        /// </summary>
        private void PanelKey(bool ctrl, bool shift, bool alt)
        {
            long now = _clock == null ? 0 : _clock.NowMs;
            if (now - _lastToggleMs < ToggleDebounceMs) return;
            _lastToggleMs = now;
            if (!Plugin.TestKeys)
            {
                ctrl = alt = false;
                shift = shift && PanelSettings.PlainPanel;
            }
            if (alt)
            {
                Flash(NativeInputGuard.CycleShieldLayers()); // also written to the log by the guard
            }
            else if (shift)
            {
                PanelSettings.PlainPanel = !PanelSettings.PlainPanel;
                LogRaw(PanelPrefix + (PanelSettings.PlainPanel ? "plain panel on (Shift+F8 brings the themed panel back)" : "themed panel on (Shift+F8 for the plain panel)"));
            }
            else if (ctrl)
            {
                if (PanelSettings.PlainPanel) LogRaw(PanelPrefix + "Ctrl+F8 changes the themed panel's font, but the plain panel is on (Shift+F8 switches)");
                else _nextFontAsked = true; // done on the next drawing pass: fonts and styles belong to OnGUI
            }
            else
            {
                _greeted = true;
                _showPanel = !_showPanel;
                if (!_showPanel) HidePanelNow();
                Log("panel " + (_showPanel ? "shown" : "hidden"));
            }
        }

        /// <summary>
        /// There is something to show: the tested internet link, or the home one if remote play is off. A failure counts
        /// too, and so does a PC with no home network: the host must see why there is no code.
        /// </summary>
        private bool Connected()
        {
            if (_autoPending) return false;
            if (!RemoteWanted) return _home;
            RoutesSummary s = _sum;
            // A relay that does not answer counts too: the panel says so, and the same-Wi-Fi code still works.
            return s == null || s.Phase == RemotePhase.Failed || s.Phase == RemotePhase.On
                || (s.Phase == RemotePhase.Working && s.Step == RemoteAccess.RelayNotYet);
        }

        /// <summary>Esc: only ever closes an open panel.</summary>
        private void ClosePanel()
        {
            if (!_showPanel) return;
            _showPanel = false;
            HidePanelNow();
            Log("panel hidden (Esc)");
        }

        /// <summary>The shield never outlives the panel: it goes in the same instant, not a frame later.</summary>
        private void HidePanelNow()
        {
            try { NativeInputGuard.SetUiShield(null); } catch { }
            var panel = _panel;
            if (panel != null) panel.ReleaseFocus();
        }
    }
}
