using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Journey
{
    /// <summary>
    /// Reads the journey probe's F3 hotkey the same way the combat probe reads its keys: the new Input System
    /// (the one that works in this game) and the legacy Input class as a fallback. A path that throws is
    /// switched off for good and reported once.
    /// </summary>
    internal static class JourneyInput
    {
        private static bool s_newDead, s_legacyDead;

        public static bool F3Down()
        {
            if (!Plugin.ExperimentKeys) return false;
            bool down = false;
            if (!s_newDead)
            {
                try { down |= NewF3(); }
                catch (Exception e) { s_newDead = true; Report("new Input System path disabled: " + e.GetType().Name + ": " + e.Message); }
            }
            if (!s_legacyDead)
            {
                try { down |= Input.GetKeyDown(KeyCode.F3); }
                catch (Exception e) { s_legacyDead = true; Report("legacy Input path disabled: " + e.GetType().Name + ": " + e.Message); }
            }
            return down;
        }

        public static bool ShiftHeld() => Held(NewShift, () => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

        public static bool CtrlHeld() => Held(NewCtrl, () => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));

        public static bool AltHeld() => Held(NewAlt, () => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));

        private static bool Held(Func<bool> viaNew, Func<bool> viaLegacy)
        {
            bool held = false;
            if (!s_newDead)
            {
                try { held |= viaNew(); } catch { s_newDead = true; }
            }
            if (!s_legacyDead)
            {
                try { held |= viaLegacy(); } catch { s_legacyDead = true; }
            }
            return held;
        }

        // Kept in their own methods so a missing assembly or type only breaks that one path.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewF3()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.f3Key.wasPressedThisFrame;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewShift()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.shiftKey.isPressed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewCtrl()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.ctrlKey.isPressed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewAlt()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.altKey.isPressed;
        }

        private static void Report(string message) => Plugin.Log?.LogInfo($"{GameJourneyApi.Prefix} {message}");
    }
}
