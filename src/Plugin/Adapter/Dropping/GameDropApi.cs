using System;
using System.Collections.Generic;
using Assets.Code.Audio;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Item.Events;
using Assets.Code.Player;
using Assets.Code.Run;
using Assets.Code.UI.Canvases;
using Assets.Code.UI.Items;
using Assets.Code.UI.Managers;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Dropping
{
    /// <summary>
    /// Throwing items out of the shared bag (behind <see cref="DropFeed"/>). Makes the same calls as the bag slot's own
    /// discard (<c>PlayerInventoryItemBhv.OnDiscardItem</c>): the inventory's remove, <c>EventItemDiscarded</c>, the
    /// sound. Not the button itself: the bag need not be open on the Shared Screen, and while an Inn or a seller buys,
    /// that button sells. Main thread only.
    /// </summary>
    internal sealed class GameDropApi : IGameDrop
    {
        private readonly HashSet<string> _logged = new HashSet<string>();
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();

        private void Once(string what, Exception e)
        {
            if (_logged.Add(what + e.GetType().Name)) Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][drop] " + what + " failed (logged once): " + e.GetType().Name + " " + e.Message);
        }

        private static PlayerItemInventory Bag()
        {
            if (!Singleton<GameTypeMgr>.HasInstance()) return null;
            GameTypeMgr g = Singleton<GameTypeMgr>.Instance;
            if (!g.IsGameTypeStarted || ReferenceEquals(g.CurrentGameType, GameType.KINGDOM)) return null; // Expeditions only
            return g.PlayerInventory;
        }

        private static CommonUiBhv Ui() { return SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<CommonUiBhv>.Instance : null; }

        /// <summary>Why nothing can be dropped now, or null. The road and the Inn; after a fight only while the game itself has the bag or the loot open.</summary>
        private static string Blocked()
        {
            GameModeType mode = Singleton<GameModeMgr>.HasInstance() ? GameModeMgr.CurrentMode : null;
            if (GamePartyApi.InFight() || ReferenceEquals(mode, GameModeType.COMBAT)) return "Not during a fight";
            CommonUiBhv ui = Ui();
            if (ReferenceEquals(mode, GameModeType.RESULTS)) return ui != null && (ui.IsInventoryActive || ui.IsLootActive) ? null : "Not right now";
            if (!ReferenceEquals(mode, GameModeType.DRIVING) && !ReferenceEquals(mode, GameModeType.INN)) return "Not right now";
            if (ui == null) return null;
            if (ui.IsStoryScreenActive) return "Not during an encounter";
            return ui.IsInnHeroReplacementScreenActive() ? "Not while a new hero is being chosen" : null;
        }

        /// <summary>Null = no expedition. Throws when the game fails (the feed then says so).</summary>
        public DropRead Read()
        {
            PlayerItemInventory bag = Bag();
            if (bag == null) return null;
            var r = new DropRead { Why = Blocked() };
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = bag.GetItemOrDefault(i, null);
                ItemDefinition def = ItemUtils.IsValid(item) ? item.GetItemDefinition() : null;
                if (def == null || def.m_type == ItemType.CURRENCY) continue;
                string name;
                if (!_names.TryGetValue(def.m_id, out name)) _names[def.m_id] = name = GamePartyApi.ItemName(def.m_id);
                r.Items.Add(new BagStack { ItemId = def.m_id, Name = name, Qty = Math.Max(1, item.GetQty()), Why = Keep(def) });
            }
            return r;
        }

        /// <summary>Why the game would not let go of this one, or null.</summary>
        private string Keep(ItemDefinition def)
        {
            if (!def.m_canDiscard) return "The game does not let this be thrown away";
            try
            {
                // The Mountain (or another end) asks for a trophy on the coach. The game has its own question for the last one.
                RunBhv run = SingletonMonoBehaviour<RunBhv>.HasInstance(false) ? SingletonMonoBehaviour<RunBhv>.Instance : null;
                ItemSlotType needed = run == null || !run.IsRunStarted ? null : run.GetEndBiomeRequiredStageCoachItemSlotType();
                if (needed != null && def.m_slot == needed && run.GetItemSlotCount(needed) <= 1) return "This is the last trophy, and the coach needs one";
            }
            catch (Exception e)
            {
                Once("trophy", e);
                if (def.m_slot == ItemSlotType.TROPHY) return "The game could not say whether the coach needs this trophy";
            }
            return null;
        }

        public InnBuy Drop(string itemId, int n, out int dropped, out string error)
        {
            dropped = 0;
            error = null;
            try
            {
                PlayerItemInventory bag = Bag();
                error = bag == null ? "No expedition is running" : Blocked();
                if (error != null) return InnBuy.Failed;
                CommonUiBhv ui = Ui();
                if (ui != null && ui.IsConfirmationDialogActive) return InnBuy.Wait;
                if (SingletonMonoBehaviour<DragCanvasUiBhv>.HasInstance(false))
                {
                    DragCanvasUiBhv hand = SingletonMonoBehaviour<DragCanvasUiBhv>.Instance;
                    if (hand.IsDragging || hand.IsSlotSelect) return InnBuy.Wait; // the host is moving an item
                }
                while (dropped < n)
                {
                    int slot = Smallest(bag, itemId);
                    if (slot < 0) { error = "it is not in the bag any more"; break; }
                    ItemDefinition def = bag.GetItem(slot).GetItemDefinition();
                    error = Keep(def);
                    if (error != null) break;
                    int have = Math.Max(1, bag.GetItem(slot).GetQty()), take = Math.Min(n - dropped, have);
                    if (take == have) bag.RemoveItemAt(slot, true);
                    else bag.TakeItemQty(slot, take);
                    dropped += take;
                    EventItemDiscarded.Trigger(itemId, take, false, true);
                }
                if (dropped > 0)
                {
                    error = null;
                    Refresh(bag);
                    try { SingletonMonoBehaviour<AudioMgr>.Instance.Play(AudioPathsBhv.DiscardItem); } catch (Exception e) { Once("sound", e); }
                }
                Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][drop] " + itemId + ": dropped " + dropped + " of " + n + ", stacks too many now " + bag.OverfilledCount);
                return dropped > 0 ? InnBuy.Done : InnBuy.Failed;
            }
            catch (Exception e)
            {
                Once("drop", e);
                error = "the game reported an error";
                return dropped > 0 ? InnBuy.Done : InnBuy.Failed;
            }
        }

        /// <summary>The smallest stack first: that frees a place in the bag soonest.</summary>
        private static int Smallest(ItemInventory bag, string itemId)
        {
            int best = -1, least = int.MaxValue;
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = bag.GetItemOrDefault(i, null);
                if (!ItemUtils.IsValid(item) || item.GetItemDefinition() == null || item.GetItemDefinition().m_id != itemId || item.GetQty() >= least) continue;
                least = item.GetQty();
                best = i;
            }
            return best;
        }

        /// <summary>The open bag redraws its slots, as after its own discard (the marks on the ones over the limit move).</summary>
        private void Refresh(ItemInventory bag)
        {
            try
            {
                foreach (PlayerInventoryItemContainerBhv c in UnityEngine.Object.FindObjectsOfType<PlayerInventoryItemContainerBhv>())
                {
                    if (c == null || !c.isActiveAndEnabled || !ReferenceEquals(c.Inventory, bag)) continue;
                    for (int i = 0; i < c.GetElementCount(); i++) c.SetItemDirty(c.GetElement(i));
                }
            }
            catch (Exception e) { Once("refresh", e); }
        }
    }
}
