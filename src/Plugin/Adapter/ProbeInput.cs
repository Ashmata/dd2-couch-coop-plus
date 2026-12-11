using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    internal enum ProbeKey { F9, F10, F11, F12 }

    /// <summary>
    /// Reads the probe's test hotkeys from whichever Unity input path works in this game:
    /// the new Input System (Keyboard.current) and/or the legacy UnityEngine.Input class.
    /// A path that throws is switched off for good and reported once.
    /// </summary>
    internal static class ProbeInput
    {
        private static bool s_newDead, s_legacyDead, s_reportedWorking;

        public static bool Down(ProbeKey key)
        {
            if (!Plugin.ExperimentKeys) return false;
            bool viaNew = false, viaLegacy = false;
            if (!s_newDead)
            {
                try { viaNew = NewDown(key); }
                catch (Exception e) { s_newDead = true; Report("new Input System path disabled: " + e.GetType().Name + ": " + e.Message); }
            }
            if (!s_legacyDead)
            {
                try { viaLegacy = LegacyDown(key); }
                catch (Exception e) { s_legacyDead = true; Report("legacy Input path disabled: " + e.GetType().Name + ": " + e.Message); }
            }
            if ((viaNew || viaLegacy) && !s_reportedWorking)
            {
                s_reportedWorking = true;
                Report($"hotkeys work: first key press seen via {(viaNew ? "new Input System" : "")}{(viaNew && viaLegacy ? " and " : "")}{(viaLegacy ? "legacy Input" : "")}");
            }
            return viaNew || viaLegacy;
        }

        public static bool ShiftHeld()
        {
            bool held = false;
            if (!s_newDead)
            {
                try { held |= NewShift(); } catch { s_newDead = true; }
            }
            if (!s_legacyDead)
            {
                try { held |= LegacyShift(); } catch { s_legacyDead = true; }
            }
            return held;
        }

        public static string Status =>
            $"input paths: new Input System {(s_newDead ? "OFF" : "on")}, legacy Input {(s_legacyDead ? "OFF" : "on")}";

        // Kept in their own methods so a missing assembly or type only breaks that one path.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewDown(ProbeKey key)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return false;
            switch (key)
            {
                case ProbeKey.F9: return kb.f9Key.wasPressedThisFrame;
                case ProbeKey.F10: return kb.f10Key.wasPressedThisFrame;
                case ProbeKey.F11: return kb.f11Key.wasPressedThisFrame;
                case ProbeKey.F12: return kb.f12Key.wasPressedThisFrame;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewShift()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.shiftKey.isPressed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LegacyDown(ProbeKey key)
        {
            switch (key)
            {
                case ProbeKey.F9: return Input.GetKeyDown(KeyCode.F9);
                case ProbeKey.F10: return Input.GetKeyDown(KeyCode.F10);
                case ProbeKey.F11: return Input.GetKeyDown(KeyCode.F11);
                case ProbeKey.F12: return Input.GetKeyDown(KeyCode.F12);
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LegacyShift() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        private static void Report(string message) => Plugin.Log?.LogInfo($"{CombatProbe.Prefix} {message}");
    }
}
