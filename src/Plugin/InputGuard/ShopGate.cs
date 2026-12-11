using System;
using Assets.Code.UI.Screens;
using HarmonyLib;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>
    /// Shops on the road (Hoarder and other sellers, field hospital). Remembers which one is open, so nobody has to search
    /// the scene for it, and holds the game's exit button until everyone is done. On any doubt the host gets out.
    /// </summary>
    internal static class ShopGate
    {
        private static StoreUiBhv s_store;
        private static HospitalScreenBhv s_hospital;
        private static bool s_leaving;

        /// <summary>Asked when the host presses the shop's exit. True = close it now.</summary>
        public static Func<bool> MayLeave;

        /// <summary>Asked when something on the game's shelf is clicked or dragged to the bag. True = it went in the shopping cart instead.</summary>
        public static Func<string, bool> ToCart;
        /// <summary>The cart itself is buying.</summary>
        public static bool Buying;

        private static bool ShelfBuys(Assets.Code.UI.Items.StoreInventoryItemBhv __instance)
        {
            if (Buying || ToCart == null) return true;
            try
            {
                var item = __instance.Item;
                return item == null || item.GetItemDefinition() == null || !ToCart("shop:" + __instance.ItemIndex + ":" + item.GetItemDefinition().m_id);
            }
            catch (Exception e)
            {
                NativeInputGuard.Warn("shopping cart failed, the game sells it directly: " + e.GetType().Name + " " + e.Message);
                return true;
            }
        }

        public static StoreUiBhv Store { get { return s_store != null ? s_store : null; } }
        public static HospitalScreenBhv Hospital { get { return s_hospital != null ? s_hospital : null; } }

        public static void Install(Harmony harmony)
        {
            Patch(harmony, typeof(StoreUiBhv), "OnScreenOpenStart", nameof(StoreOpens));
            Patch(harmony, typeof(StoreUiBhv), "OnScreenCloseStart", nameof(StoreCloses));
            Patch(harmony, typeof(HospitalScreenBhv), "OnScreenPushed", nameof(HospitalOpens));
            Patch(harmony, typeof(HospitalScreenBhv), "OnScreenPopped", nameof(HospitalCloses));
            Patch(harmony, typeof(Assets.Code.UI.Items.StoreInventoryItemBhv), "OnTryBuyItem", nameof(ShelfBuys));
            Patch(harmony, typeof(StoreUiBhv), "HandleDoneButton", nameof(StoreExit));
            Patch(harmony, typeof(HospitalScreenBhv), "HandleCloseButton", nameof(HospitalExit));
        }

        private static void Patch(Harmony harmony, Type type, string method, string prefix)
        {
            try { harmony.Patch(AccessTools.DeclaredMethod(type, method), prefix: new HarmonyMethod(typeof(ShopGate), prefix)); }
            catch (Exception e) { NativeInputGuard.Warn("shop: " + type.Name + "." + method + " not patched: " + e.GetType().Name + " " + e.Message); }
        }

        private static void StoreOpens(StoreUiBhv __instance) { s_store = __instance; }
        private static void StoreCloses(StoreUiBhv __instance) { if (ReferenceEquals(s_store, __instance)) s_store = null; }
        private static void HospitalOpens(HospitalScreenBhv __instance) { s_hospital = __instance; }
        private static void HospitalCloses(HospitalScreenBhv __instance) { if (ReferenceEquals(s_hospital, __instance)) s_hospital = null; }

        // Inside the hospital the store is only one of its tabs: leaving the hospital is what counts.
        private static bool StoreExit() { return Hospital != null || Allowed(); }
        private static bool HospitalExit() { return Allowed(); }

        private static bool Allowed()
        {
            if (s_leaving || MayLeave == null) return true;
            try { return MayLeave(); }
            catch (Exception e)
            {
                NativeInputGuard.Warn("shop exit check failed, leaving: " + e.GetType().Name + " " + e.Message);
                return true;
            }
        }

        /// <summary>Everyone is done: press the game's own exit.</summary>
        public static void Leave()
        {
            s_leaving = true;
            try
            {
                if (Hospital != null) Hospital.HandleCloseButton();
                else if (Store != null) Store.HandleDoneButton();
            }
            finally { s_leaving = false; }
        }
    }
}
