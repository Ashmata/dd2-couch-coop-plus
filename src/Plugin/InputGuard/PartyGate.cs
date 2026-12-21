using System;
using System.Reflection;
using Assets.Code.Campaign;
using Assets.Code.UI;
using HarmonyLib;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>Hero selection and the Altar of Hope: the game's Embark button counts as "ready" and works once everyone is. On any doubt the game carries on.</summary>
    internal static class PartyGate
    {
        private static readonly FieldInfo s_held = AccessTools.Field(typeof(HeroSelectBhv), "m_embarkHeld");
        private static bool s_going;

        /// <summary>Asked when Embark is pressed on the PC. True = embark now.</summary>
        public static Func<bool> MayEmbark;

        public static void Install(Harmony harmony)
        {
            try { harmony.Patch(AccessTools.DeclaredMethod(typeof(HeroSelectBhv), "ConfirmRosterSelection"), prefix: new HarmonyMethod(typeof(PartyGate), nameof(Pressed))); }
            catch (Exception e) { NativeInputGuard.Warn("hero selection: Embark not patched: " + e.GetType().Name + " " + e.Message); }
            try { harmony.Patch(AccessTools.DeclaredMethod(typeof(AltarOfHopeUiBhv), "OnEmbark"), prefix: new HarmonyMethod(typeof(PartyGate), nameof(AltarPressed))); }
            catch (Exception e) { NativeInputGuard.Warn("Altar of Hope: Embark not patched: " + e.GetType().Name + " " + e.Message); }
        }

        private static bool Pressed(HeroSelectBhv __instance)
        {
            if (s_going || MayEmbark == null) return true;
            try
            {
                if (MayEmbark()) return true;
                if (Waved("hero selection")) return true;
                if (s_held != null) s_held.SetValue(__instance, false); // the button starts over, or the game would ask again every frame
                return false;
            }
            catch (Exception e)
            {
                NativeInputGuard.Warn("embark check failed, embarking: " + e.GetType().Name + " " + e.Message);
                return true;
            }
        }

        private static bool AltarPressed()
        {
            if (s_going || MayEmbark == null) return true;
            try { return MayEmbark() || Waved("Altar of Hope"); } // the game resets its hold-to-embark button by itself
            catch (Exception e)
            {
                NativeInputGuard.Warn("Altar embark check failed, embarking: " + e.GetType().Name + " " + e.Message);
                return true;
            }
        }

        /// <summary>For developing the mod: a development tool may let an Embark press through the ready check (it is told where). Never set in the released mod.</summary>
        internal static Func<string, bool> WaveThrough;

        private static bool Waved(string where)
        {
            Func<string, bool> wave = WaveThrough;
            return wave != null && wave(where);
        }

        public static void Embark(AltarOfHopeUiBhv altar)
        {
            s_going = true;
            try { altar.OnEmbark(); }
            finally { s_going = false; }
        }

        /// <summary>Everyone is ready: press the game's own button.</summary>
        public static void Embark(HeroSelectBhv select)
        {
            s_going = true;
            try { select.ConfirmRosterSelection(); }
            finally { s_going = false; }
        }
    }
}
