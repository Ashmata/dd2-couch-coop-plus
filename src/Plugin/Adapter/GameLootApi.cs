using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Game;
using Assets.Code.Inn;
using Assets.Code.Inn.Presentation;
using Assets.Code.Item;
using Assets.Code.Loot;
using Assets.Code.UI.Controllers;
using Assets.Code.UI.Items;
using Assets.Code.UI.Managers;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Widgets;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>The game's loot window, worked through its own buttons and item slots. Main thread only; nothing throws.</summary>
    internal sealed class GameLootApi : IGameLoot
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo s_box = typeof(LootUiControllerBhv).GetField("m_itemContainerBhv", Any);
        private static readonly FieldInfo s_widget = typeof(LootUiControllerBhv).GetField("m_lootScreenWidget", Any);
        private static readonly FieldInfo s_screen = typeof(LootUiControllerBhv).GetField("m_screenBhv", Any);
        private static readonly MethodInfo s_close = typeof(LootUiControllerBhv).GetMethod("CloseAction", Any);
        private static readonly MethodInfo s_take = typeof(LootInventoryItemBhv).GetMethod("OnTryAutoTransfer", Any);
        private readonly HashSet<string> _logged = new HashSet<string>();
        private LootUiControllerBhv _loot;
        private SubScreenBiomeResultsBhv _log;

        private string Guard(string what, Func<string> work)
        {
            try { using (NativeInputGuard.Trusted()) return work(); }
            catch (Exception e)
            {
                Exception x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                if (_logged.Add(what + x.GetType().Name)) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][loot] " + what + " failed (logged once): " + x.GetType().Name + " " + x.Message);
                return "The game reported an error. Use the Shared Screen";
            }
        }

        private static CommonUiBhv Ui { get { return SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null; } }

        public bool Open
        {
            get
            {
                try { CommonUiBhv ui = Ui; if (ui != null && ui.IsLootActive) return true; }
                catch (Exception e) { if (_logged.Add("open")) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][loot] open check failed: " + e.GetType().Name); }
                _loot = null;
                return Travelogue() != null;
            }
        }

        /// <summary>The travelogue the Inn waits on when the party arrives, once it is fully open and no loot covers it; else null.
        /// Opened again later from the Inn it is only something to read, so that does not count.</summary>
        private SubScreenBiomeResultsBhv Travelogue()
        {
            SubScreenBiomeResultsBhv found = null;
            Guard("travelogue", () =>
            {
                if (!Singleton<GameModeMgr>.HasInstance() || !ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.INN) || !Singleton<InnBhv>.HasInstance()) return null;
                if (Singleton<InnBhv>.Instance.GetInnState() != InnState.WAIT_TO_CLOSE_RESULTS || ReferenceEquals(Singleton<GameTypeMgr>.Instance.CurrentGameType, GameType.KINGDOM)) return null;
                if (Ui == null || Ui.IsLootActive) return null;
                if (!SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false) || !SingletonMonoBehaviour<InnPresentationBhv>.Instance.IsBiomeResultsActive()) return null;
                if (_log == null || !_log.isActiveAndEnabled) _log = UnityEngine.Object.FindObjectOfType<SubScreenBiomeResultsBhv>();
                if (_log != null && _log.ScreenState == UiScreenState.Open) found = _log;
                return null;
            });
            return found;
        }

        private LootUiControllerBhv Loot()
        {
            if (_loot == null || !_loot.isActiveAndEnabled) _loot = UnityEngine.Object.FindObjectOfType<LootUiControllerBhv>();
            return _loot;
        }

        private static ItemInventory Bag { get { return Singleton<GameTypeMgr>.Instance.PlayerInventory; } }

        public bool TryRead(out LootSnapshot snap)
        {
            var s = new LootSnapshot();
            string error = Guard("read", () =>
            {
                if (Travelogue() != null)
                {
                    s.Title = "Travelogue";
                    s.Text = "The story so far is on the Shared Screen. Continue takes everyone into the Inn.";
                    return null;
                }
                LootUiControllerBhv loot = Loot();
                if (loot == null) return "no window";
                var p = ((UiScreenBhv)s_screen.GetValue(loot)).PushParams as LootUiPushParams;
                ItemInventory box = ((LootInventoryItemContainerBhv)s_box.GetValue(loot)).Inventory;
                if (p == null || box == null) return "not ready";
                s.Title = ReferenceEquals(p.m_reason, LootReason.COMBAT_COMPLETE) || ReferenceEquals(p.m_reason, LootReason.COMBAT_PARTIAL_COMPLETE) ? "Victory"
                    : ReferenceEquals(p.m_reason, LootReason.COMBAT_INCOMPLETE) ? "The fight is over" : "Loot";
                if (p.m_heroPoints > 0) s.Gains.Add("+" + p.m_heroPoints + (p.m_heroPoints == 1 ? " mastery point" : " mastery points"));
                if (p.m_torchGain != 0) s.Gains.Add((p.m_torchGain > 0 ? "+" : "") + p.m_torchGain + " flame");
                if (p.m_armorGain > 0) s.Gains.Add("+" + p.m_armorGain + " coach armor");
                if (p.m_wheelGain > 0) s.Gains.Add("+" + p.m_wheelGain + " coach wheels");
                var icons = new List<string>();
                for (int i = 0; i < box.GetNumberOfTotalSlots(); i++)
                {
                    IReadOnlyItemInstance item = box.GetItemOrDefault(i, null);
                    ItemLine line = ItemUtils.IsValid(item) ? GamePartyApi.ReadShopItem(item, i) : null;
                    if (line == null) continue;
                    s.Items.Add(new LootItem { Key = i + ":" + line.Id, ItemId = line.Id, Name = line.Name, Desc = line.Description, Qty = item.GetQty(), Fits = Bag.CanAdd(item.GetItemDefinition(), item.GetQty()) });
                    icons.Add(line.Id);
                }
                Icons.IconHarvester.RequestItems(icons);
                return null;
            });
            snap = error == null ? s : null;
            return error == null;
        }

        /// <summary>The window is up and nothing covers it. Ends the items flying in, as a click does.</summary>
        private string Ready(LootUiControllerBhv loot)
        {
            if (loot == null) return "The loot is gone";
            if (Ui != null && Ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
            var widget = (LootScreenWidgetBhv)s_widget.GetValue(loot);
            if (widget != null && widget.IsPresenting()) widget.SkipPresentation();
            return null;
        }

        public string Take(string key)
        {
            return Guard("take", () =>
            {
                LootUiControllerBhv loot = Loot();
                string no = Ready(loot);
                if (no != null) return no;
                var box = (LootInventoryItemContainerBhv)s_box.GetValue(loot);
                for (int i = 0; i < box.GetElementCount(); i++)
                {
                    var slot = box.GetElement(i) as LootInventoryItemBhv;
                    IReadOnlyItemInstance item = slot == null ? null : slot.Item;
                    if (!ItemUtils.IsValid(item) || slot.ItemIndex + ":" + item.GetItemDefinition().m_id != key) continue;
                    int had = item.GetQty();
                    string id = item.GetItemDefinition().m_id;
                    s_take.Invoke(slot, null);
                    IReadOnlyItemInstance now = box.Inventory.GetItemOrDefault(slot.ItemIndex, null);
                    return ItemUtils.IsValid(now) && now.GetItemDefinition().m_id == id && now.GetQty() >= had ? "There is no room for it in the bag" : null;
                }
                return "That is already taken";
            });
        }

        public string TakeAll()
        {
            return Guard("take all", () =>
            {
                LootUiControllerBhv loot = Loot();
                if (loot == null) return "The loot is gone";
                if (Ui != null && Ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                loot.ButtonTakeAll();
                return null;
            });
        }

        public string Leave()
        {
            return Guard("leave", () =>
            {
                SubScreenBiomeResultsBhv log = Travelogue();
                if (log != null)
                {
                    if (Ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                    log.HandleContinueButton(); // the game's own Continue
                    Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][loot] travelogue: Continue pressed from a phone, screen now " + log.ScreenState);
                    return null;
                }
                LootUiControllerBhv loot = Loot();
                string no = Ready(loot);
                if (no != null) return no;
                s_close.Invoke(loot, null); // what the game's "leave it behind?" question runs on yes
                return null;
            });
        }
    }
}
