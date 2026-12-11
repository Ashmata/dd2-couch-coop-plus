using System;
using System.Collections.Generic;
using Assets.Code.Cost;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Player;
using Assets.Code.UI.Items;
using Assets.Code.UI.Managers;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Selling
{
    /// <summary>
    /// Selling from the shared bag (behind <see cref="SellFeed"/>). Open exactly when the game says so
    /// (<c>PlayerItemInventory.GetIsSellingActive</c>: an Inn with item selling, or a road seller such as the Hoarder).
    /// The price is the item's own sell cost for the whole stack (<c>SellCostDefinition.GetItemQty(qty)</c>, the number
    /// the game's tooltip and <c>PlayerItemInventory.HandleEventItemDiscarded</c> use). Selling presses the bag slot's
    /// own discard (<c>PlayerInventoryItemBhv.OnDiscardItem</c>), which the game turns into a sale while selling is open,
    /// so the game pays and plays its sound itself. Main thread only. Names come from the installed game's assembly
    /// (tools/sigdump); none of this has run in the game yet.
    /// </summary>
    internal sealed class GameSellApi : IGameSelling
    {
        private readonly HashSet<string> _logged = new HashSet<string>();

        private void Once(string what, Exception e)
        {
            if (_logged.Add(what + e.GetType().Name)) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][sell] " + what + " failed (logged once): " + e.GetType().Name + " " + e.Message);
        }

        private static PlayerItemInventory Bag()
        {
            if (!Singleton<GameTypeMgr>.HasInstance()) return null;
            GameTypeMgr g = Singleton<GameTypeMgr>.Instance;
            if (ReferenceEquals(g.CurrentGameType, GameType.KINGDOM)) return null; // Expeditions only
            return g.PlayerInventory;
        }

        /// <summary>Null = not open. Throws when the game fails (the feed turns that into "needs a click").</summary>
        public SaleRead Read()
        {
            PlayerItemInventory bag = Bag();
            if (bag == null || !bag.GetIsSellingActive()) return null;
            var r = new SaleRead { Where = Singleton<GameModeMgr>.HasInstance() && ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.INN) ? "inn" : "shop" };
            var currencies = new List<string>();
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                SaleOffer o = null;
                try { o = Offer(bag, i); }
                catch (Exception e) { Once("price slot", e); } // one odd item must not hide the others
                if (o == null) continue;
                r.Items.Add(o);
                if (!currencies.Contains(o.Currency)) currencies.Add(o.Currency);
            }
            if (currencies.Count > 0)
                try { Icons.IconHarvester.RequestItems(currencies); } catch (Exception e) { Once("currency icons", e); }
            return r;
        }

        private static SaleOffer Offer(ItemInventory bag, int slot)
        {
            IReadOnlyItemInstance item = bag.GetItemOrDefault(slot, null);
            if (!ItemUtils.IsValid(item) || !item.HasSellCost) return null;
            ItemDefinition def = item.GetItemDefinition();
            if (def == null || !def.m_canDiscard || def.m_type == ItemType.CURRENCY) return null;
            CostDefinition cost = item.SellCostDefinition;
            if (cost == null || !cost.HasItemCost || string.IsNullOrEmpty(cost.ItemId)) return null;
            int qty = Math.Max(1, item.GetQty());
            int price = cost.GetItemQty(qty);
            if (price <= 0) return null;
            return new SaleOffer
            {
                Key = slot + ":" + def.m_id, ItemId = def.m_id, Name = GamePartyApi.ItemName(def.m_id), Qty = qty,
                Price = price, Currency = cost.ItemId, CurrencyName = GamePartyApi.ItemName(cost.ItemId)
            };
        }

        public string Sell(SaleOffer offer, out int sold, out int got)
        {
            sold = got = 0;
            try
            {
                PlayerItemInventory bag = Bag();
                if (bag == null || !bag.GetIsSellingActive()) return "Nobody is buying here";
                CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null;
                if (ui != null && ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                int slot;
                if (!int.TryParse(offer.Key.Substring(0, Math.Max(0, offer.Key.IndexOf(':'))), out slot)) return "That item is no longer in the bag";
                SaleOffer now = Offer(bag, slot);
                if (now == null || now.ItemId != offer.ItemId || now.Qty != offer.Qty || now.Price != offer.Price) return "That item is no longer in the bag";
                PlayerInventoryItemBhv button = SlotButton(bag, slot);
                if (button == null) return "The bag is not on the Shared Screen. Open it there once, then sell again";
                int itemsBefore = Count(bag, offer.ItemId), moneyBefore = Count(bag, offer.Currency);
                using (NativeInputGuard.Trusted()) button.OnDiscardItem(); // the game's own discard, a sale while selling is open
                sold = Math.Max(0, itemsBefore - Count(bag, offer.ItemId));
                got = Math.Max(0, Count(bag, offer.Currency) - moneyBefore);
                Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][sell] " + offer.Key + " from a phone: sold " + sold + ", got " + got + " " + offer.Currency);
                if (sold > 0) return null;
                if (ui != null && ui.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                return "The game did not take it. Use the Shared Screen";
            }
            catch (Exception e) { Once("sell", e); return "The game reported an error. Use the Shared Screen"; }
        }

        private static int Count(ItemInventory bag, string itemId)
        {
            return bag.GetItemQty(x => ItemUtils.IsValid(x) && x.GetItemDefinition() != null && x.GetItemDefinition().m_id == itemId);
        }

        /// <summary>The bag's own slot button for that slot, on the bag the game shows (its container holds this very inventory).</summary>
        private static PlayerInventoryItemBhv SlotButton(ItemInventory bag, int slot)
        {
            foreach (PlayerInventoryItemContainerBhv c in UnityEngine.Object.FindObjectsOfType<PlayerInventoryItemContainerBhv>())
            {
                if (c == null || !c.isActiveAndEnabled || !ReferenceEquals(c.Inventory, bag)) continue;
                var b = c.FindItemBhvWithItemIndex(slot) as PlayerInventoryItemBhv;
                if (b != null) return b;
            }
            return null;
        }
    }
}
