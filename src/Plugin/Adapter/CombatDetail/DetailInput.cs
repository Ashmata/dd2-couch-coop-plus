using System;
using System.Runtime.CompilerServices;
using UnityEngine.InputSystem;

namespace Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail
{
    /// <summary>
    /// Reads the detail probe's F2 hotkey from the new Input System (the one that works in this game).
    /// If that path ever throws it is switched off for good and reported once.
    /// </summary>
    internal static class DetailInput
    {
        private static bool s_dead;

        public static bool F2Down() => Plugin.ExperimentKeys && Read(NewF2, true);

        public static bool ShiftHeld() => Read(NewShift, false);

        public static bool CtrlHeld() => Read(NewCtrl, false);

        public static bool AltHeld() => Read(NewAlt, false);

        private static bool Read(Func<bool> read, bool report)
        {
            if (s_dead) return false;
            try { return read(); }
            catch (Exception e)
            {
                s_dead = true;
                if (report) Plugin.Log?.LogInfo($"{GameCombatDetailApi.Prefix} hotkeys disabled: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        // Kept in their own methods so a missing assembly or type only breaks the hotkeys, not the probe.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewF2()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.f2Key.wasPressedThisFrame;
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
    }
}
