using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Assets.Code.Actor;
using Assets.Code.Cost;
using Assets.Code.Game;
using Assets.Code.Inn;
using Assets.Code.Inn.Presentation;
using Assets.Code.Item;
using Assets.Code.Library;
using Assets.Code.Player;
using Assets.Code.Roster;
using Assets.Code.Run;
using Assets.Code.Skill;
using Assets.Code.Source;
using Assets.Code.UI.Items;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Widgets;
using Assets.Code.Unlock;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Camp
{
    /// <summary>The Inn's Provisioner, Wainwright and trainer. Buys through the game's own shop buttons. Main thread only; nothing throws.</summary>
    internal sealed class GameInnApi : IGameInn
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo s_screens = typeof(InnPresentationBhv).GetField("m_innSubScreenCollectionBhv", Private);
        private static readonly FieldInfo s_elements = typeof(SubScreenCollectionBhv).GetField("m_SpawnedElements", Private);
        private static readonly MethodInfo s_master = typeof(InnUpgradeSkillsBhv).GetMethod("ApplySkillToUpgrade", Private);
        /// <summary>The game keeps a mastered skill, and what mastering costs, under the skill's id plus this.</summary>
        private const string Upgraded = "_u";
        private static readonly FieldInfo s_buttons = typeof(InnUpgradeSkillsBhv).GetField("m_skillSelectionBhv", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo s_redraw = typeof(Assets.Code.UI.SkillSelectionBhv).GetMethod("RepopulateSkillButtons", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo s_pointLabel = typeof(InnUpgradeSkillsBhv).GetMethod("UpdateSkillPointLabel", Private);
        private static readonly PropertyInfo s_picked = typeof(InnUpgradeSkillsBhv).GetProperty("NumSelectedSkills", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private readonly HashSet<string> _logged = new HashSet<string>();

        private static void Say(string text) { Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][inn] " + text); }

        private string Guard(string what, Func<string> work)
        {
            try { return work(); }
            catch (Exception e)
            {
                Exception x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                if (_logged.Add(what + x.GetType().Name)) Say(what + " failed (logged once): " + x.GetType().Name + " " + x.Message);
                return "the game reported an error";
            }
        }

        public string Place()
        {
            if (Open()) return "inn";
            string place = null;
            Guard("place", () =>
            {
                if (!Singleton<GameModeMgr>.HasInstance() || !ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.DRIVING)) return null;
                if (ReferenceEquals(Singleton<GameTypeMgr>.Instance.CurrentGameType, GameType.KINGDOM)) return null;
                place = ShopGate.Hospital != null ? "hospital" : ShopGate.Store != null ? "shop" : null;
                return null;
            });
            return place;
        }

        public void Leave() { Guard("leave shop", () => { ShopGate.Leave(); return null; }); }

        private static bool Open2(InnBhv inn) { return inn.GetInnState() == InnState.WAIT_ON_PLAYER && inn.GetInnInstance() != null; }

        private bool Open()
        {
            return Guard("open", () =>
            {
                if (!Singleton<GameModeMgr>.HasInstance() || !ReferenceEquals(GameModeMgr.CurrentMode, GameModeType.INN) || !Singleton<InnBhv>.HasInstance()) return "no";
                if (ReferenceEquals(Singleton<GameTypeMgr>.Instance.CurrentGameType, GameType.KINGDOM)) return "no";
                return Open2(Singleton<InnBhv>.Instance) ? null : "no";
            }) == null;
        }

        private static int Holds(CostDefinition cost)
        {
            int n = 0;
            PlayerItemInventory bag = Singleton<GameTypeMgr>.Instance.PlayerInventory;
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = bag.GetItemOrDefault(i, null);
                if (ItemUtils.IsValid(item) && cost.IsValid(item.GetItemDefinition())) n += item.GetQty();
            }
            return n;
        }

        private static bool Price(InnSnapshot s, InnOffer o, CostDefinition cost, float factor)
        {
            if (cost == null || !cost.HasItemCost || cost.HasRunValueCost || cost.HasProfileValueCost) return false;
            o.Cost = cost.GetItemQty(factor);
            o.Currency = !string.IsNullOrEmpty(cost.ItemId) ? cost.ItemId : "tag " + cost.ItemTag;
            if (!s.Money.ContainsKey(o.Currency))
            {
                s.Money[o.Currency] = Holds(cost);
                if (!string.IsNullOrEmpty(cost.ItemId)) Icons.IconHarvester.RequestItems(new[] { cost.ItemId }); // prices show its picture
                s.MoneyNames[o.Currency] = string.IsNullOrEmpty(cost.ItemId) ? cost.ItemTag == "faction" ? "Baubles" : cost.ItemTag : GamePartyApi.ItemName(cost.ItemId);
            }
            return o.Cost >= 0;
        }

        public bool TryRead(out InnSnapshot snap)
        {
            var s = new InnSnapshot();
            string error = Guard("read", () =>
            {
                foreach (ActorInstance a in Singleton<GameTypeMgr>.Instance.RosterManager.GetPartyActors()) if (a != null && a.IsLiving) s.Heroes[a.ActorGuid] = a.ActorName;
                if (!Open()) 
                {
                    string treat = ShopGate.Hospital == null ? null : Guard("hospital", () => { Hospital.Read(ShopGate.Hospital, s, (o, cost, factor) => Price(s, o, cost, factor)); return null; });
                    return Guard("road shop", () => { ReadShop(s, RoadStock()); return null; }) ?? (s.Offers.Count == 0 ? treat : null);
                }
                InnInstance inn = Singleton<InnBhv>.Instance.GetInnInstance();
                string shop = Guard("shop", () => { ReadShop(s, inn.StoreInventory); return null; });
                string repairs = Guard("repairs", () => { ReadRepairs(s, inn); return null; });
                Guard("rest items", () => { ReadRest(s); return null; });
                Guard("coach", () => { ReadCoach(s); return null; });
                Guard("recruits", () => { ReadRecruits(s); return null; });
                string mastery = Guard("mastery", () => { ReadMastery(s, inn); return null; });
                return shop != null && repairs != null && mastery != null ? shop : null; // one broken part must not hide the others
            });
            snap = s;
            return error == null;
        }

        /// <summary>What the open road shop sells; null while its shelves are not filled (the hospital's shop tab was not opened yet).</summary>
        private static ItemInventory RoadStock()
        {
            StoreUiBhv store = ShopGate.Store != null ? ShopGate.Store : ShopGate.Hospital == null ? null : ShopGate.Hospital.GetComponentInChildren<StoreUiBhv>(true);
            return store == null || !store.IsInitialized() || store.ItemContainerBhv == null ? null : store.ItemContainerBhv.Inventory;
        }

        private static readonly HashSet<string> s_skipped = new HashSet<string>();

        /// <summary>Logs once per item why a shop item is not offered to the phones.</summary>
        private static void Skipped(string itemId, string why)
        {
            if (s_skipped.Add(itemId ?? "?")) Say("shop item " + (itemId ?? "?") + " not offered to the phones (logged once): " + why);
        }

        private static void ReadShop(InnSnapshot s, ItemInventory store)
        {
            float factor = Singleton<GameTypeMgr>.Instance.RunDataManager.GetStatValue(RunStatType.STORE_COST_BUY_MULTIPLIER);
            var icons = new List<string>();
            Icons.IconHarvester.RequestUi(new[] { "icon_relic", "icon_heropoints", "cost_faction" });
            for (int i = 0; store != null && i < store.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = store.GetItemOrDefault(i, null);
                if (!ItemUtils.IsValid(item) || item.GetQty() <= 0) continue;
                // No HasBuyCost check: pets (and anything else the game gives away) have no buy cost at all, and the
                // game's own shelf sells them for nothing. Skipping them hid every pet from the phones.
                CostDefinition cost = item.HasBuyCost ? item.BuyCostDefinition : null;
                string itemId = item.GetItemDefinition().m_id;
                InnFeed.ShopPrice kind = cost == null ? InnFeed.ShopPrice.Free : InnFeed.PriceKind(cost.HasItemCost, cost.HasRunValueCost, cost.HasProfileValueCost);
                if (kind == InnFeed.ShopPrice.Unsupported) { Skipped(itemId, "its price is not paid in items (run or profile value)"); continue; }
                ItemLine line = GamePartyApi.ReadShopItem(item, i);
                if (line == null) { Skipped(itemId, "the item could not be read"); continue; }
                var o = new InnOffer
                {
                    Id = "shop:" + i + ":" + line.Id, Kind = line.Kind == "stagecoach" ? "coach" : "item", Sort = line.Kind, Name = line.Name, Desc = line.Description, ItemId = line.Id, Qty = item.GetQty()
                };
                // The game's shop has filters of their own for these two.
                if (o.Kind == "coach" && ReferenceEquals(item.GetItemDefinition().m_slot, ItemSlotType.PET)) o.Sort = "pet";
                if (o.Kind == "coach" && ReferenceEquals(item.GetItemDefinition().m_slot, ItemSlotType.FLAME)) o.Sort = "flame";
                if (kind == InnFeed.ShopPrice.Free) { o.Cost = 0; o.Currency = InnFeed.Free; }
                else if (!Price(s, o, cost, factor)) { Skipped(itemId, "its price could not be read"); continue; }
                s.Offers.Add(o);
                icons.Add(line.Id);
            }
            Icons.IconHarvester.RequestItems(icons);
        }

        private static void ReadRepairs(InnSnapshot s, InnInstance inn)
        {
            RunValues values = Singleton<GameTypeMgr>.Instance.RunValues;
            // No STAGE_COACH_REPAIR check: only Kingdoms mode switches repairs on and off that way; the game's own buttons ignore it.
            foreach (SourceDefinition<RunValueTransactionDefinition> t in inn.GetInnDefinition().SourceRunValueTransactions)
            {
                RunValueTransactionDefinition d = t.Definition;
                bool armor = ReferenceEquals(d.m_RunValueType, RunValueType.STAGE_COACH_ARMOR), wheels = ReferenceEquals(d.m_RunValueType, RunValueType.STAGE_COACH_WHEELS);
                if (!armor && !wheels || !values.CanDoTransactionIgnoringCost(t)) continue;
                var o = new InnOffer
                {
                    Id = "repair:" + d.m_Id, Kind = "repair", Name = armor ? "Repair armor" : "Repair wheels",
                    Qty = d.m_TransactionAmount > 0 ? Math.Max(1, (int)Math.Ceiling((values.GetMaxValue(d.m_RunValueType) - values.GetValue(d.m_RunValueType)) / (double)d.m_TransactionAmount)) : 1,
                    Desc = "Now " + values.GetValue(d.m_RunValueType) + " of " + values.GetMaxValue(d.m_RunValueType) + ". Adds " + d.m_TransactionAmount + "."
                };
                if (Price(s, o, d.TransactionCost, values.GetTransactionCostMultiplier(d))) s.Offers.Add(o);
            }
        }

        private static void ReadMastery(InnSnapshot s, InnInstance inn)
        {
            GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
            InnUpgradeSkillsBhv live = Trainer();
            // Points the host has put on skills on the open trainer screen but not confirmed are already spoken for.
            s.Points = Math.Max(0, (int)mgr.RunValues.GetValue(RunValueType.HERO_UPGRADE_POINTS) - (live == null ? 0 : (int)s_picked.GetValue(live, null)));
            int limit = (int)inn.GetStatValue(InnStatType.UPGRADE_SKILL_LIMIT);
            foreach (ActorInstance a in mgr.RosterManager.GetPartyActors())
            {
                if (a == null || !a.IsLiving) continue;
                if (limit > 0 && a.GetUpgradedCombatSkillIds().Count >= limit) continue;
                foreach (SheetSkill k in GamePartyApi.ReadAnyHero(a).Skills)
                {
                    ActorDataSkill better;
                    string up = k.Id + Upgraded;
                    if (k.Mastered || !SingletonMonoBehaviour<Library<string, ActorDataSkill>>.Instance.TryGetLibraryElement(up, out better)) continue;
                    if (live != null && live.IsSkillSelectedForUpgrade(a, up)) continue;
                    UnlockDefinition u = SkillUtils.GetUnlockFromSkillId(up);
                    CostDefinition cost = u == null ? null : u.CostDefinition;
                    if (cost == null || !cost.HasRunValueCost || !ReferenceEquals(cost.RunValueType, RunValueType.HERO_UPGRADE_POINTS)) continue;
                    s.Skills.Add(new InnSkill { Hero = a.ActorGuid, Id = k.Id, Name = k.Name, Desc = k.Description, Cost = Math.Max(1, (int)cost.GetRunValue(1f)) });
                }
            }
        }

        private static ItemInventory Bag() { return Singleton<GameTypeMgr>.Instance.PlayerInventory; }

        private static void ReadRest(InnSnapshot s)
        {
            ItemInventory bag = Bag();
            var icons = new List<string>();
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = bag.GetItemOrDefault(i, null);
                if (!ItemUtils.IsValid(item) || !ReferenceEquals(item.GetItemDefinition().m_type, ItemType.REST)) continue;
                ItemLine line = GamePartyApi.ReadShopItem(item, i);
                if (line == null) continue;
                s.Rest.Add(new InnRest { Key = i + ":" + line.Id, ItemId = line.Id, Name = line.Name, Desc = line.Description, Qty = item.GetQty(), Targets = Math.Max(0, Math.Min(4, item.GetItemDefinition().GetNumberOfSelectableRestItemTargets())) });
                icons.Add(line.Id);
            }
            Icons.IconHarvester.RequestItems(icons);
        }

        private static readonly Dictionary<string, ItemSlotType> Slots = new Dictionary<string, ItemSlotType>
            { { "general", ItemSlotType.GENERAL }, { "trophy", ItemSlotType.TROPHY }, { "pet", ItemSlotType.PET }, { "flame", ItemSlotType.FLAME } };

        private static void ReadCoach(InnSnapshot s)
        {
            GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
            s.Armor = (int)mgr.RunValues.GetValue(RunValueType.STAGE_COACH_ARMOR);
            s.ArmorMax = (int)mgr.RunValues.GetMaxValue(RunValueType.STAGE_COACH_ARMOR);
            s.Wheels = (int)mgr.RunValues.GetValue(RunValueType.STAGE_COACH_WHEELS);
            s.WheelsMax = (int)mgr.RunValues.GetMaxValue(RunValueType.STAGE_COACH_WHEELS);
            var icons = new List<string>();
            foreach (var kind in Slots)
            {
                ItemInventory on = mgr.StageCoach.GetSlotInventory(kind.Value);
                for (int i = 0; on != null && i < on.GetNumberOfTotalSlots() && i < 12; i++) // all usable places; the locked ones are counted apart
                    AddCoach(s, "slot:" + kind.Key + ":" + i, kind.Key, on.GetItemOrDefault(i, null), i, icons);
                for (int i = 0; on != null && i < on.GetNumberOfLockedSlots() && i < 12; i++)
                    s.Coach.Add(new InnCoach { Key = "locked:" + kind.Key + ":" + i, Kind = kind.Key, Name = "", Desc = "", Locked = true });
            }
            ItemInventory bag = Bag();
            for (int i = 0; i < bag.GetNumberOfTotalSlots(); i++)
            {
                IReadOnlyItemInstance item = bag.GetItemOrDefault(i, null);
                if (ItemUtils.IsValid(item) && ReferenceEquals(item.GetItemDefinition().m_type, ItemType.STAGE_COACH_UPGRADE)) AddCoach(s, "bag:" + i + ":" + item.GetItemDefinition().m_id, "bag", item, i, icons);
            }
            Icons.IconHarvester.RequestItems(icons);
        }

        private static void AddCoach(InnSnapshot s, string key, string kind, IReadOnlyItemInstance item, int slot, List<string> icons)
        {
            ItemLine line = ItemUtils.IsValid(item) ? GamePartyApi.ReadShopItem(item, slot) : null;
            s.Coach.Add(new InnCoach { Key = key, Kind = kind, ItemId = line == null ? null : line.Id, Name = line == null ? "" : line.Name, Desc = line == null ? "" : line.Description, Fixed = line != null && item.GetItemDefinition().m_IsUnequipInvalid });
            if (line != null) icons.Add(line.Id);
        }

        public bool TryCoach(string key, out string error)
        {
            error = Guard("coach item", () =>
            {
                if (!Open()) return "The party is not at an Inn";
                string[] part = key.Split(new[] { ':' }, 3);
                ItemInventory bag = Bag();
                Assets.Code.Game.StageCoach.StageCoach coach = Singleton<GameTypeMgr>.Instance.StageCoach;
                if (part[0] == "bag")
                {
                    int from = int.Parse(part[1]);
                    IReadOnlyItemInstance item = bag.GetItemOrDefault(from, null);
                    if (!ItemUtils.IsValid(item) || item.GetItemDefinition().m_id != part[2]) return "That moved. Try again";
                    ItemInventory on = coach.GetSlotInventory(item.GetItemDefinition().m_slot);
                    int to = 0, places = on == null ? 0 : on.GetNumberOfTotalSlots();
                    while (to < places && ItemUtils.IsValid(on.GetItemOrDefault(to, null))) to++;
                    if (to >= places || !on.GetIsItemEquipType(item.GetItemDefinition())) return "No free place on the coach. Take something off first";
                    on.SwapItems(bag, from, to, false); // the move a drag onto the slot makes
                }
                else
                {
                    ItemInventory on = coach.GetSlotInventory(Slots[part[1]]);
                    int at = int.Parse(part[2]);
                    IReadOnlyItemInstance item = on.GetItemOrDefault(at, null);
                    if (!ItemUtils.IsValid(item)) return "That is already off";
                    ItemDefinition def = item.GetItemDefinition();
                    int qty = item.GetQty();
                    if (def.m_IsUnequipInvalid) return "The game does not let this be taken off";
                    if (!bag.CanAdd(def, qty)) return "The bag is full";
                    on.TakeItemQty(at, qty);
                    bag.AddItemsWithOverflow(def, qty, false);
                    bag.RefreshStackQtysAndAddToOverflow();
                }
                var screen = UnityEngine.Object.FindObjectOfType<StageCoachConfigUiBhv>();
                if (screen != null) Guard("coach screen", () => { screen.Refresh(); screen.RefreshStats(); return null; });
                Guard("bag screen", () => { SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance.TryRefreshPlayerInventory(); return null; });
                Say("coach item " + key);
                return null;
            });
            return error == null;
        }

        private float _clearAt, _bagAt; // when the mod may press close / open the bag again: both take a moment to play

        /// <summary>Closes the room that is open on the Shared Screen, as its own tab does: players on phones cannot. Null = nothing is open, or it is closing.</summary>
        private string ClearScreen(out bool clear)
        {
            InnPresentationBhv pres = Presentation();
            clear = pres != null && !pres.HasSubScreensActive();
            if (pres == null || clear) return null;
            if (SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance.IsConfirmationDialogActive) return "the game is asking something on the Shared Screen";
            InnUpgradeSkillsBhv trainer = Trainer();
            if (trainer != null && (int)s_picked.GetValue(trainer, null) > 0) return "someone is choosing skills at the trainer on the Shared Screen"; // closing it would spend those points
            var all = s_screens.GetValue(pres) as SubScreenCollectionBhv;
            foreach (ISubscreenContent e in (List<ISubscreenContent>)s_elements.GetValue(all))
                if (e is SubScreenElementBhv open && open != null && open.IsOpen() && open.IsBlockingScreenClose) return "something has to be finished on the Shared Screen first";
            if (UnityEngine.Time.unscaledTime < _clearAt || !all.IsToggleable) return null;
            _clearAt = UnityEngine.Time.unscaledTime + 1.5f;
            using (NativeInputGuard.Trusted()) pres.CloseActiveSubscreen();
            Say("closed the open room on the Shared Screen");
            return null;
        }

        public bool Clear(out string problem)
        {
            bool clear = true;
            problem = Guard("clear", () => Open() ? ClearScreen(out clear) : null);
            return clear && problem == null;
        }

        /// <summary>Drives the Inn's own "use item" strip: the item, then each hero, then apply. The strip checks the game's rules and plays the effects.</summary>
        public InnBuy Rest(string key, List<uint> heroes, out string error)
        {
            bool wait = false;
            error = Guard("rest item", () =>
            {
                if (!Open()) return "The party is not at an Inn";
                string[] part = key.Split(new[] { ':' }, 2);
                int slot = int.Parse(part[0]);
                ItemInventory bag = Bag();
                IReadOnlyItemInstance item = bag.GetItemOrDefault(slot, null);
                if (!ItemUtils.IsValid(item) || item.GetItemDefinition().m_id != part[1]) return "That moved. Try again";
                bool clear;
                string busy = ClearScreen(out clear);
                if (busy != null) return busy;
                var strip = UnityEngine.Object.FindObjectOfType<RestWidgetBhv>();
                if (!clear || strip == null || strip.AreHeroSlotsBlocked() || strip.IsApplyingAffinityOutlines) { wait = true; return null; }
                PlayerInventoryItemBhv shown = null;
                foreach (PlayerInventoryItemBhv b in UnityEngine.Object.FindObjectsOfType<PlayerInventoryItemBhv>())
                    if (b.ItemIndex == slot && b.ItemContainer != null && b.ItemContainer.Inventory != null && ItemUtils.IsValid(b.Item) && b.Item.GetItemDefinition().m_id == part[1]) shown = b; // a spare widget has slot 0 and nothing behind it
                if (shown == null)
                {
                    wait = true;
                    if (UnityEngine.Time.unscaledTime < _bagAt) return null;
                    _bagAt = UnityEngine.Time.unscaledTime + 1.5f;
                    var ui = SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance;
                    ui.ShowInnPlayerInventory(true);
                    ui.TrySetPlayerInventoryFilter(ItemType.REST);
                    return null;
                }
                int before = bag.GetItemQty(item.GetItemDefinition());
                ItemDefinition def = item.GetItemDefinition();
                strip.SetItem(shown);
                foreach (uint hero in heroes)
                {
                    RestItemSlotBhv place = null;
                    foreach (RestItemSlotBhv r in UnityEngine.Object.FindObjectsOfType<RestItemSlotBhv>()) if (r.IsActive && r.GetTargetActorGuid() == hero) place = r;
                    if (place == null || !strip.CanAddTarget(place)) { strip.ClearStagingItemAndEndDragging(); return "That hero cannot use it now"; }
                    strip.SetTarget(place);
                }
                if (bag.GetItemQty(def) >= before && strip.TryGetStagingItem() != null) strip.AttemptApplyItem();
                bool used = bag.GetItemQty(def) < before || !item.IsConsumable();
                if (!used) strip.ClearStagingItemAndEndDragging();
                Say("inn item " + key + " on " + heroes.Count + ": " + (used ? "used" : "refused"));
                return used ? null : "the game did not accept it";
            });
            return error != null ? InnBuy.Failed : wait ? InnBuy.Wait : InnBuy.Done;
        }

        private static readonly FieldInfo s_recruit = typeof(Assets.Code.UI.InnReplacementActorBhv).GetField("m_ReplacementActorGuid", Private);
        private static readonly FieldInfo s_place = typeof(RestItemSlotBhv).GetField("m_InnPosition", Private);
        private float _recruitAt; // when the mod may open the game's choice again

        /// <summary>
        /// The game's own list for an empty place: during an expedition the heroes in reserve, so never one who is locked,
        /// in the party or dead. The last two are checked again here.
        /// </summary>
        private static void ReadRecruits(InnSnapshot s)
        {
            RosterManager roster = Singleton<GameTypeMgr>.Instance.RosterManager;
            s.Places = Math.Max(0, RosterManager.FULL_PARTY_SIZE - roster.GetActorGuids(RosterStatusType.PARTY).Count);
            if (s.Places == 0) return;
            foreach (uint id in roster.GetReplacementActorGuids())
            {
                ActorInstance a = SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance.GetLibraryElement(id);
                IReadOnlyRosterEntry entry = roster.GetReadOnlyRosterEntryByActorGuid(id);
                if (a == null || entry == null || ReferenceEquals(entry.GetRosterStatus(), RosterStatusType.DEAD) || roster.GetIsActorInParty(id)) continue;
                s.Recruits.Add(new InnRecruit { Id = id, DataId = a.ActorDataId, Name = a.ActorName, ClassName = ActorDescription.GetClassName(a) });
            }
        }

        public bool TryReadRecruit(uint hero, out HeroSheet sheet, out List<PickPath> paths)
        {
            HeroSheet h = null;
            var list = new List<PickPath>();
            Guard("read recruit", () =>
            {
                ActorInstance a = SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance.GetLibraryElement(hero);
                if (a != null) h = GameCampApi.ReadHero(a, list);
                return null;
            });
            sheet = h;
            paths = list;
            return h != null;
        }

        /// <summary>
        /// Goes the way of a player at the PC: opens the game's own choice for the first empty place, then clicks the
        /// hero there. The game itself puts them in the party, spawns them at the Inn and closes the choice.
        /// </summary>
        public InnBuy Recruit(uint hero, out string error)
        {
            bool wait = false;
            error = Guard("recruit", () =>
            {
                if (!Open()) return "The party is not at an Inn";
                RosterManager roster = Singleton<GameTypeMgr>.Instance.RosterManager;
                if (roster.GetIsActorInParty(hero)) return null;
                if (roster.GetActorGuids(RosterStatusType.PARTY).Count >= RosterManager.FULL_PARTY_SIZE) return "the party is full";
                bool free = false;
                foreach (uint id in roster.GetReplacementActorGuids()) free |= id == hero;
                if (!free) return "that hero is not free any more";
                var ui = SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance;
                wait = true;
                if (ui.IsInnHeroReplacementScreenActive())
                {
                    foreach (var face in UnityEngine.Object.FindObjectsOfType<Assets.Code.UI.InnReplacementActorBhv>())
                    {
                        if ((uint)s_recruit.GetValue(face) != hero) continue;
                        using (NativeInputGuard.Trusted()) face.OnPointerClick(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
                        wait = !roster.GetIsActorInParty(hero);
                        Say("new hero " + hero + ": " + (wait ? "clicked, not in the party yet" : "in the party"));
                        break;
                    }
                    return null;
                }
                bool clear;
                string busy = ClearScreen(out clear);
                if (busy != null) return busy;
                var strip = UnityEngine.Object.FindObjectOfType<RestWidgetBhv>();
                if (!clear || UnityEngine.Time.unscaledTime < _recruitAt || strip != null && strip.TryGetStagingItem() != null) return null;
                RestItemSlotBhv place = null;
                foreach (RestItemSlotBhv r in UnityEngine.Object.FindObjectsOfType<RestItemSlotBhv>())
                    if (!(r.IsActive && roster.GetIsActorInParty(r.GetTargetActorGuid())) && (place == null || (int)s_place.GetValue(r) < (int)s_place.GetValue(place))) place = r;
                if (place == null) return null;
                _recruitAt = UnityEngine.Time.unscaledTime + 3f;
                Say("opening the game's choice of a new hero for place " + s_place.GetValue(place));
                ui.StartCoroutine(ui.ToggleInnReplacementScreen(place.IsActive ? place.GetTargetActorGuid() : 0u, (int)s_place.GetValue(place)));
                return null;
            });
            return error != null ? InnBuy.Failed : wait ? InnBuy.Wait : InnBuy.Done;
        }

        private static InnPresentationBhv Presentation() { return SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false) ? SingletonMonoBehaviour<InnPresentationBhv>.Instance : null; }

        /// <summary>The trainer's screen while it is on the Shared Screen; else null.</summary>
        private static InnUpgradeSkillsBhv Trainer()
        {
            InnPresentationBhv pres = Presentation();
            return pres != null && pres.HasSubScreensActive() ? UnityEngine.Object.FindObjectOfType<InnUpgradeSkillsBhv>() : null;
        }

        public bool TryMaster(uint hero, string skill, out string error)
        {
            error = Guard("master", () =>
            {
                if (!Open()) return "The party is not at an Inn";
                GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
                InnSnapshot now;
                if (!TryRead(out now) || !now.Skills.Exists(k => k.Hero == hero && k.Id == skill && k.Cost <= now.Points)) return "That skill cannot be mastered now";
                ActorInstance a = null;
                foreach (ActorInstance x in mgr.RosterManager.GetPartyActors()) if (x != null && x.ActorGuid == hero) a = x;
                float before = mgr.RunValues.GetValue(RunValueType.HERO_UPGRADE_POINTS);
                InnUpgradeSkillsBhv live = Trainer();
                // The step the trainer's screen runs for each skill when it closes. It uses nothing of the screen object itself, so a blank one will do.
                object on = live != null ? live : FormatterServices.GetUninitializedObject(typeof(InnUpgradeSkillsBhv));
                string up = skill + Upgraded;
                s_master.Invoke(on, new object[] { a, up, true });
                ActorDataSkill data = SingletonMonoBehaviour<Library<string, ActorDataSkill>>.Instance.GetLibraryElement(up);
                ActorDataSkill linked = data == null ? null : data.ModeLinkedActorDataSkill;
                if (linked != null) s_master.Invoke(on, new object[] { a, linked.Id, false });
                if (live != null)
                {
                    s_pointLabel.Invoke(live, null);
                    live.UpdateApplyAndResetButtons();
                    // The skill has a new id now, so the screen's buttons must be filled again (the game does this after a path change).
                    Guard("trainer buttons", () => { s_redraw.Invoke(s_buttons.GetValue(live), null); return null; });
                }
                float after = mgr.RunValues.GetValue(RunValueType.HERO_UPGRADE_POINTS);
                Say("mastered " + skill + ": points " + before + " -> " + after);
                return after < before ? null : "The game did not accept it";
            });
            return error == null;
        }

        public InnBuy Buy(string offer, int cost, out string error)
        {
            InnBuy result = InnBuy.Failed;
            error = Guard("buy", () => BuyCore(offer, cost, out result));
            if (result != InnBuy.Wait || error != null) Say("buy " + offer + " for " + cost + ": " + (error ?? result.ToString()));
            return error != null ? InnBuy.Failed : result;
        }

        private string BuyCore(string offer, int cost, out InnBuy result)
        {
            result = InnBuy.Failed;
            string place = Place();
            if (place == null) return "the shop is closed";
            InnSnapshot now;
            InnOffer o = TryRead(out now) ? now.Offers.Find(x => x.Id == offer) : null;
            if (o == null) return "no longer for sale";
            if (o.Cost != cost) return "the price changed";
            int purse;
            if (cost > 0 && (!now.Money.TryGetValue(o.Currency, out purse) || purse < cost)) return "not enough money";
            if (o.Kind == "heal")
            {
                if (ShopGate.Hospital == null) return "the hospital is closed";
                string problem = Hospital.Treat(ShopGate.Hospital, o);
                InnSnapshot then;
                int rest;
                if (problem == null && TryRead(out then) && then.Money.TryGetValue(o.Currency, out rest) && rest >= now.Money[o.Currency]) problem = "the game refused";
                if (problem == null) result = InnBuy.Done;
                return problem;
            }
            if (o.Kind == "repair")
            {
                RunValues values = Singleton<GameTypeMgr>.Instance.RunValues;
                foreach (SourceDefinition<RunValueTransactionDefinition> t in Singleton<InnBhv>.Instance.GetInnInstance().GetInnDefinition().SourceRunValueTransactions)
                {
                    if ("repair:" + t.Definition.m_Id != offer) continue;
                    if (!values.CanDoTransaction(t)) return "the game does not allow it";
                    values.DoTransaction(t);
                    result = InnBuy.Done;
                    var coach = UnityEngine.Object.FindObjectOfType<StageCoachConfigUiBhv>();
                    if (coach != null) Guard("coach screen", () => { coach.RefreshStats(); return null; });
                    return null;
                }
                return "no longer for sale";
            }
            // Items only through the shop's own shelf, which also handles the bag, the stock and the sounds.
            UnityEngine.Component shop = place == "inn" ? (UnityEngine.Component)UnityEngine.Object.FindObjectOfType<InnStoreUiBhv>() : ShopGate.Store;
            if (shop == null && place != "inn") return "open the shop tab on the PC first";
            if (shop == null)
            {
                InnPresentationBhv pres = Presentation();
                var all = pres == null ? null : s_screens.GetValue(pres) as SubScreenCollectionBhv;
                if (all == null) return "the shop cannot be opened";
                result = InnBuy.Wait; // closes another open room (the party voted to buy), then opens the shop
                bool clear;
                if (ClearScreen(out clear) != null || !clear || all.HasAnySubScreensOpen(true)) return null;
                foreach (ISubscreenContent e in (List<ISubscreenContent>)s_elements.GetValue(all))
                    if (e is InnStoreUiBhv)
                    {
                        all.ToggleSubScreenElement(e);
                        return null;
                    }
                return "this Inn has no shop";
            }
            int slot = int.Parse(offer.Split(':')[1]);
            foreach (StoreInventoryItemBhv b in shop.GetComponentsInChildren<StoreInventoryItemBhv>(true))
            {
                // A spare shelf widget the game keeps around has no shelf behind it and the slot number 0: reading its item
                // fails. It came before the real one, so nothing in the first slot could be bought (play test 2026-12-11).
                if (b.ItemIndex != slot || b.ItemContainer == null || b.ItemContainer.Inventory == null) continue;
                if (!ItemUtils.IsValid(b.Item) || b.Item.GetItemDefinition().m_id != o.ItemId) continue;
                int before;
                now.Money.TryGetValue(o.Currency, out before);
                ShopGate.Buying = true;
                // The game's own button can throw after the item has already changed hands (seen with pets, which have no
                // price: something listening to "item purchased" fails). So an error here decides nothing: what the shelf
                // and the purse show afterwards does. The first such error goes to the log in full.
                Exception thrown = null;
                try { b.OnTryBuyItem(); }
                catch (Exception e) { thrown = e; }
                finally { ShopGate.Buying = false; }
                if (thrown != null && _logged.Add("buy button " + thrown.GetType().Name)) Say("the game's buy button reported an error for " + o.ItemId + " (logged once): " + thrown);
                InnSnapshot after;
                int left;
                bool read = TryRead(out after);
                if (thrown != null && !read) return "the game reported an error";
                if (read && cost > 0 && after.Money.TryGetValue(o.Currency, out left) && left >= before) return "the game refused; the bag may be full";
                // Nothing paid for a free item (a pet): it is bought when the shelf has one fewer.
                InnOffer still = read ? after.Offers.Find(x => x.Id == offer) : null;
                if (cost == 0 && still != null && still.Qty >= o.Qty) return "the game refused; the stagecoach may have no room for it";
                result = InnBuy.Done;
                return null;
            }
            result = InnBuy.Wait; // the shelves are still being filled
            return null;
        }
    }
}
