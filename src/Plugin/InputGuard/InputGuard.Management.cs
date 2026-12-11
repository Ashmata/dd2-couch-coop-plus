using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Assets.Code.Actor;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Library;
using Assets.Code.Trinket;
using Assets.Code.UI;
using Assets.Code.UI.Canvases;
using Assets.Code.UI.Dragging;
using Assets.Code.UI.Items;
using Assets.Code.UI.Managers;
using Assets.Code.Utils;
using HarmonyLib;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>Where the guard stops the host's native changes to another player's hero.</summary>
    public enum ManagementGuardMode
    {
        /// <summary>
        /// Recommended. Stops the specific native handlers that change a hero: the sheet's skill button, a hero slot's
        /// click-to-unequip, dragging out of a hero slot, dropping or swapping onto one, and quick-equip from the bag.
        /// Where the game asks "is this allowed?", the answer is the game's own "no".
        /// </summary>
        UiHandlers = 0,
        /// <summary>
        /// Fallback, coarser. Stops every native click, submit and drop on a guarded hero's slots, and clicks on bag
        /// trinkets and combat items while a guarded hero's sheet is open; plus the two all-or-nothing game calls
        /// (skill equip, inventory-to-inventory swap) when reached from native input.
        /// </summary>
        EntryPoints = 1,
        /// <summary>Both of the above at once.</summary>
        Both = 2,
    }

    // Hero and bag management part of the guard: the host's own input may only change heroes the host may manage.
    public static partial class NativeInputGuard
    {
        private const int NoticeMilliseconds = 3000;

        // The one flag every management patch reads first.
        private static bool s_mgmtArmed;
        private static bool s_mgmtEnabled = true;
        private static Func<uint, bool> s_bridgeOracle;
        private static HashSet<uint> s_testGuarded;
        private static string s_testNames;
        // > 0 while one of the game's own item or sheet-skill input handlers is running.
        private static int s_uiDepth;

        private static readonly List<string> s_mgmtActive = new List<string>();
        private static readonly List<string> s_mgmtMissing = new List<string>();
        private static FieldInfo s_trinketOwnerField, s_combatOwnerField;
        private static bool s_ownerFieldsResolved;
        private static string s_notice;
        private static int s_noticeStart;

        // ---------------------------------------------------------------- contract for the bridge

        /// <summary>
        /// Set by the bridge: may the host change this hero right now? Null = no rule, everything is allowed.
        /// Expected: <c>heroId =&gt; session.CanManage(1, heroId)</c>. Called on the main thread from the game's input handlers.
        /// </summary>
        public static Func<uint, bool> HostMayManageHero
        {
            get => s_bridgeOracle;
            set { s_bridgeOracle = value; RecomputeManagement(); }
        }

        /// <summary>Optional, set by the bridge: display name of the player who owns this hero, for the on-screen notice.</summary>
        public static Func<uint, string> OwnerNameForHero { get; set; }

        /// <summary>Master switch for the hero management guard. On by default; does nothing until a rule is set.</summary>
        public static bool ManagementGuardEnabled
        {
            get => s_mgmtEnabled;
            set { s_mgmtEnabled = value; RecomputeManagement(); }
        }

        public static ManagementGuardMode ManagementMode { get; set; } = ManagementGuardMode.UiHandlers;

        public static int ManagementBlockedCount { get; private set; }
        /// <summary>For example "blocked native trinket unequip on hero 12 at 12:01:03", or null.</summary>
        public static string LastManagementBlockedDescription { get; private set; }
        /// <summary>
        /// Times native input changed a guarded hero's items anyway (a route the guard does not cover).
        /// Those calls are reported, never blocked: see <see cref="Pre_M_WatchInventory"/>.
        /// </summary>
        public static int ManagementLeakCount { get; private set; }

        /// <summary>"That hero belongs to ..." for three seconds after a block, otherwise null. For the overlay.</summary>
        public static string ManagementNotice
        {
            get
            {
                if (s_notice == null) return null;
                int age = unchecked(Environment.TickCount - s_noticeStart);
                if (age >= 0 && age < NoticeMilliseconds) return s_notice;
                s_notice = null;
                return null;
            }
        }

        // ---------------------------------------------------------------- stand-alone test rule (Alt+F7)

        public static bool TestOracleActive => s_testGuarded != null;
        /// <summary>Names of the heroes the test rule treats as another player's, or null.</summary>
        public static string TestOracleNames => s_testNames;

        /// <summary>Test rule: these heroes are "not the host's". While active it wins over the bridge's rule.</summary>
        public static void SetTestOracle(IEnumerable<uint> guardedHeroIds, string names)
        {
            s_testGuarded = guardedHeroIds == null ? null : new HashSet<uint>(guardedHeroIds);
            s_testNames = s_testGuarded == null ? null : names;
            RecomputeManagement();
        }

        /// <summary>The two rearmost living party heroes right now, for the test rule. Never throws.</summary>
        public static bool TryPickRearHeroes(out List<uint> ids, out string names, out string error)
        {
            ids = new List<uint>();
            names = null;
            error = null;
            try
            {
                var found = new List<KeyValuePair<int, ActorInstance>>();
                IReadOnlyList<ActorInstance> party = Party();
                for (int i = 0; party != null && i < party.Count; i++)
                {
                    ActorInstance a = party[i];
                    if (a == null || !a.IsLiving) continue;
                    found.Add(new KeyValuePair<int, ActorInstance>(a.GetIsRankSet() ? a.GetFrontRank() : a.TeamPosition, a));
                }
                if (found.Count < 3) { error = $"need at least 3 living party heroes to leave the host one (found {found.Count})"; return false; }
                found.Sort((x, y) => y.Key.CompareTo(x.Key)); // rearmost first
                var parts = new List<string>();
                for (int i = 0; i < 2; i++)
                {
                    ids.Add(found[i].Value.ActorGuid);
                    parts.Add($"{HeroLabel(found[i].Value)} (id {found[i].Value.ActorGuid}, rank {found[i].Key})");
                }
                names = string.Join(", ", parts);
                return true;
            }
            catch (Exception e) { error = Describe(e); return false; }
        }

        private static void RecomputeManagement()
        {
            s_mgmtArmed = s_mgmtEnabled && (s_bridgeOracle != null || s_testGuarded != null);
        }

        // ---------------------------------------------------------------- install

        private static void InstallManagement()
        {
            const string Items = "Assets.Code.UI.Items.";
            const string Drag = "Assets.Code.UI.Dragging.DragElementBhv";

            // Specific handlers (ManagementGuardMode.UiHandlers).
            M("Assets.Code.UI.CharacterSheetSkillButtonBhv", "OnClick", new[] { typeof(bool) }, nameof(Pre_M_SheetSkillClick));
            M(Items + "TrinketInventoryItemBhv", "OnTryAutoTransfer", Type.EmptyTypes, nameof(Pre_M_SlotClickUnequip));
            M(Items + "CombatInventoryItemBhv", "OnTryAutoTransfer", Type.EmptyTypes, nameof(Pre_M_SlotClickUnequip));
            M(Items + "PlayerInventoryItemBhv", "TryAutoTransferTrinket", Type.EmptyTypes, nameof(Pre_M_BagQuickEquipTrinket));
            M(Items + "PlayerInventoryItemBhv", "TryAutoTransferCombatItem", Type.EmptyTypes, nameof(Pre_M_BagQuickEquipCombat));
            M(Items + "InventoryItemBhv", "IsDropValid", null, nameof(Pre_M_DropValid));
            M(Items + "InventoryItemBhv", "CanSwapWith", null, nameof(Pre_M_CanSwap));
            M(Items + "InventoryItemBhv", "DefaultSwap", null, nameof(Pre_M_DefaultSwap));

            // Drag start out of a hero slot (every mode): the game's own "can this be dragged?" answers no.
            M(Items + "TrinketInventoryItemBhv", "get_IsDraggable", Type.EmptyTypes, nameof(Pre_M_SlotDraggable));
            M(Items + "CombatInventoryItemBhv", "get_IsDraggable", Type.EmptyTypes, nameof(Pre_M_SlotDraggable));

            // Outermost input entry points: mark "native input is running" (every mode) and, in EntryPoints mode, block.
            M(Drag, "OnPointerClick", null, nameof(Pre_M_EntryClick), nameof(Fin_M_Entry));
            M(Drag, "OnSubmit", null, nameof(Pre_M_EntryClick), nameof(Fin_M_Entry));
            M(Items + "InventoryItemBhv", "OnSubmit", null, nameof(Pre_M_EntryClick), nameof(Fin_M_Entry));
            M(Items + "PlayerInventoryItemBhv", "OnSubmit", null, nameof(Pre_M_EntryClick), nameof(Fin_M_Entry));
            M(Drag, "OnDrop", null, nameof(Pre_M_EntryDrop), nameof(Fin_M_Entry));
            M("Assets.Code.UI.CharacterSheetSkillButtonBhv", "OnPointerClick", null, nameof(Pre_M_Mark), nameof(Fin_M_Entry));
            M("Assets.Code.UI.CharacterSheetSkillButtonBhv", "Submit", Type.EmptyTypes, nameof(Pre_M_Mark), nameof(Fin_M_Entry));

            // All-or-nothing game calls (EntryPoints mode, only when reached from native input).
            M("Assets.Code.Actor.ActorInstance", "SetCombatSkillEquipped", new[] { typeof(string), typeof(bool), typeof(bool) }, nameof(Pre_M_LowSkillEquip));
            M("Assets.Code.Item.ItemInventory", "SwapItems", new[] { typeof(ItemInventory), typeof(int), typeof(int), typeof(bool) }, nameof(Pre_M_LowSwap));

            // Half-of-a-move game calls: watched and reported, never blocked.
            M("Assets.Code.Item.ItemInventory", "TakeItemQty", new[] { typeof(int), typeof(int) }, nameof(Pre_M_WatchInventory));
            M("Assets.Code.Item.ItemInventory", "AddItems", new[] { typeof(ItemDefinition), typeof(int), typeof(bool) }, nameof(Pre_M_WatchInventory));
            M("Assets.Code.Item.ItemInventory", "AddItemToSlot", null, nameof(Pre_M_WatchInventory));
        }

        private static void M(string typeName, string method, Type[] args, string prefix, string finalizer = null)
        {
            Patch(s_mgmtActive, s_mgmtMissing, typeName, method, args, prefix, finalizer);
        }

        private static string ManagementSelfCheck()
        {
            return $"mgmt enabled={ManagementGuardEnabled} mode={ManagementMode} rule={(TestOracleActive ? "test" : s_bridgeOracle != null ? "bridge" : "none")} " +
                   $"mgmt active({s_mgmtActive.Count})=[{string.Join(", ", s_mgmtActive)}] mgmt missing({s_mgmtMissing.Count})=[{string.Join(", ", s_mgmtMissing)}]";
        }

        // ---------------------------------------------------------------- patches: specific native handlers
        // Each starts with the single s_mgmtArmed check. Returning true lets the game's method run.

        /// <summary>Sheet skill button. Hero = the button's own actor id. Void method: skipped.</summary>
        private static bool Pre_M_SheetSkillClick(object __instance)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific()) return true;
                if (!(__instance is SkillButtonBhv b)) return Unknown("sheet skill button");
                uint hero = b.ActorGuid;
                if (hero == LibraryActors.INVALID_ACTOR_GUID) return Unknown("sheet skill button (no actor id)");
                return HostMay(hero) || !MBlocked($"skill change {b.SkillId}", hero);
            }
            catch (Exception e) { return Failed("M_SheetSkillClick", e); }
        }

        /// <summary>Click or submit on a hero's trinket or combat-item slot (unequip to bag). Hero = owner of the slot's inventory. Void: skipped.</summary>
        private static bool Pre_M_SlotClickUnequip(InventoryItemBhv __instance)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific()) return true;
                if (!TryOwner(__instance, out uint hero, out bool isHeroSlot)) return !isHeroSlot || Unknown("hero slot click");
                return HostMay(hero) || !MBlocked("unequip " + ItemOf(__instance), hero);
            }
            catch (Exception e) { return Failed("M_SlotClickUnequip", e); }
        }

        /// <summary>Quick-equip a bag trinket onto the open sheet's hero. Hero = the game's active character sheet. Void: skipped.</summary>
        private static bool Pre_M_BagQuickEquipTrinket(InventoryItemBhv __instance)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific() || !TrySheetHero(out uint hero)) return true;
                return HostMay(hero) || !MBlocked("trinket quick-equip " + ItemOf(__instance), hero);
            }
            catch (Exception e) { return Failed("M_BagQuickEquipTrinket", e); }
        }

        /// <summary>Quick-equip a bag combat item. Same hero rule. Returns the game's "nothing was transferred" (false).</summary>
        private static bool Pre_M_BagQuickEquipCombat(InventoryItemBhv __instance, ref bool __result)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific() || !TrySheetHero(out uint hero) || HostMay(hero)) return true;
                MBlocked("combat item quick-equip " + ItemOf(__instance), hero);
                __result = false;
                return false;
            }
            catch (Exception e) { return Failed("M_BagQuickEquipCombat", e); }
        }

        /// <summary>
        /// Drop onto a slot. Heroes = owner of the target slot and owner of the dragged slot; either one guarded
        /// makes it the game's "invalid drop" (false), which only plays the game's refusal sound.
        /// </summary>
        private static bool Pre_M_DropValid(InventoryItemBhv __instance, DragElementBhv droppedElement, ref bool __result)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific() || !GuardedPair(__instance, droppedElement as InventoryItemBhv, "drop", out uint hero)) return true;
                MBlocked("item drop " + ItemOf(droppedElement as InventoryItemBhv), hero);
                __result = false;
                return false;
            }
            catch (Exception e) { return Failed("M_DropValid", e); }
        }

        /// <summary>The game's "may these two slots swap?" (drag-and-drop and gamepad pick-then-place). Same pair rule; answers false.</summary>
        private static bool Pre_M_CanSwap(InventoryItemBhv __instance, InventoryItemBhv sourceBhv, ref bool __result)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific() || !GuardedPair(__instance, sourceBhv, "swap check", out uint hero)) return true;
                MBlocked("item swap " + ItemOf(sourceBhv), hero);
                __result = false;
                return false;
            }
            catch (Exception e) { return Failed("M_CanSwap", e); }
        }

        /// <summary>Safety net behind the swap check: the swap itself. One call moves both sides, so skipping it changes nothing.</summary>
        private static bool Pre_M_DefaultSwap(InventoryItemBhv __instance, InventoryItemBhv sourceBhv)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Specific() || !GuardedPair(__instance, sourceBhv, "swap", out uint hero)) return true;
                return !MBlocked("item swap (late) " + ItemOf(sourceBhv), hero);
            }
            catch (Exception e) { return Failed("M_DefaultSwap", e); }
        }

        /// <summary>Drag start out of a hero slot. Hero = owner of the slot's inventory. Answers the game's "not draggable" (false).</summary>
        private static bool Pre_M_SlotDraggable(InventoryItemBhv __instance, ref bool __result)
        {
            if (!s_mgmtArmed) return true;
            try
            {
                if (s_trustedDepth > 0) return true;
                if (!TryOwner(__instance, out uint hero, out bool isHeroSlot)) return !isHeroSlot || Unknown("hero slot drag start");
                if (HostMay(hero)) return true;
                // Only a real, occupied slot counts as an attempt; an empty slot could not be dragged anyway.
                if (__instance.IsOccupied) MBlocked("drag of " + ItemOf(__instance), hero);
                __result = false;
                return false;
            }
            catch (Exception e) { return Failed("M_SlotDraggable", e); }
        }

        // ---------------------------------------------------------------- patches: outermost entry points

        /// <summary>Native click or submit on any draggable element. Marks native input; in EntryPoints mode also blocks.</summary>
        private static bool Pre_M_EntryClick(DragElementBhv __instance, ref bool __state)
        {
            s_uiDepth++;
            __state = true;
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Coarse()) return true;
                var slot = __instance as InventoryItemBhv;
                if (slot == null) return true;
                if (TryOwner(slot, out uint hero, out _))
                    return HostMay(hero) || !MBlocked("click on slot " + ItemOf(slot), hero);
                // A bag trinket or combat item while a guarded hero's sheet is open: the click would equip it there.
                if (slot is PlayerInventoryItemBhv && IsEquipKind(slot) && TrySheetHero(out hero) && !HostMay(hero))
                    return !MBlocked("click on bag item " + ItemOf(slot), hero);
                return true;
            }
            catch (Exception e) { return Failed("M_EntryClick", e); }
        }

        /// <summary>Native drop on any draggable element. Marks native input; in EntryPoints mode a drop that touches a guarded hero is skipped (the drag then ends as if dropped on nothing).</summary>
        private static bool Pre_M_EntryDrop(DragElementBhv __instance, ref bool __state)
        {
            s_uiDepth++;
            __state = true;
            if (!s_mgmtArmed) return true;
            try
            {
                if (!Coarse()) return true;
                var target = __instance as InventoryItemBhv;
                if (target == null) return true;
                if (!GuardedPair(target, Dragged() as InventoryItemBhv, "drop entry", out uint hero)) return true;
                return !MBlocked("drop on slot " + ItemOf(target), hero);
            }
            catch (Exception e) { return Failed("M_EntryDrop", e); }
        }

        private static void Pre_M_Mark(ref bool __state)
        {
            s_uiDepth++;
            __state = true;
        }

        // Runs even when the game's method throws or was skipped. __state says this call really counted up.
        private static void Fin_M_Entry(bool __state)
        {
            if (__state && s_uiDepth > 0) s_uiDepth--;
        }

        // ---------------------------------------------------------------- patches: game calls reached from native input

        /// <summary>The game's skill equip call. Hero = the actor it is called on. Blocked only in EntryPoints mode and only from native input.</summary>
        private static bool Pre_M_LowSkillEquip(ActorInstance __instance, string skillId)
        {
            if (!s_mgmtArmed || s_uiDepth == 0) return true;
            try
            {
                if (!Coarse() || __instance == null) return true;
                uint hero = __instance.ActorGuid;
                return HostMay(hero) || !MBlocked($"skill change {skillId} (game call)", hero);
            }
            catch (Exception e) { return Failed("M_LowSkillEquip", e); }
        }

        /// <summary>The game's inventory-to-inventory swap. Heroes = owners of both inventories. One call moves both sides.</summary>
        private static bool Pre_M_LowSwap(ItemInventory __instance, ItemInventory sourceInventory)
        {
            if (!s_mgmtArmed || s_uiDepth == 0) return true;
            try
            {
                if (!Coarse()) return true;
                uint hero;
                bool guarded = (TryOwner(__instance, out hero, out _) && !HostMay(hero))
                               || (TryOwner(sourceInventory, out hero, out _) && !HostMay(hero));
                return !guarded || !MBlocked("item swap (game call)", hero);
            }
            catch (Exception e) { return Failed("M_LowSwap", e); }
        }

        /// <summary>
        /// Take-from and add-to are two halves of one move. Refusing one half would duplicate or destroy the item,
        /// so these are never blocked. If native input reaches one on a guarded hero, a route was missed: say so.
        /// </summary>
        private static void Pre_M_WatchInventory(ItemInventory __instance, MethodBase __originalMethod)
        {
            if (!s_mgmtArmed || s_uiDepth == 0 || s_trustedDepth > 0) return;
            try
            {
                if (!TryOwner(__instance, out uint hero, out _) || HostMay(hero)) return;
                ManagementLeakCount++;
                LimitedInfo($"NOT BLOCKED: native input changed hero {hero}'s items through {__originalMethod?.Name} " +
                            $"(leak #{ManagementLeakCount}; a route the guard does not cover, please report what you clicked)");
            }
            catch (Exception e) { LogOnce("M_WatchInventory", e); }
        }

        // ---------------------------------------------------------------- decisions

        private static bool Specific() => s_trustedDepth == 0 && ManagementMode != ManagementGuardMode.EntryPoints;

        private static bool Coarse() => s_trustedDepth == 0 && ManagementMode != ManagementGuardMode.UiHandlers;

        /// <summary>May the host change this hero? The test rule wins while on; a rule that throws counts as "yes".</summary>
        private static bool HostMay(uint heroId)
        {
            if (s_trustedDepth > 0) return true;
            HashSet<uint> test = s_testGuarded;
            if (test != null) return !test.Contains(heroId);
            Func<uint, bool> rule = s_bridgeOracle;
            if (rule == null) return true;
            try { return rule(heroId); }
            catch (Exception e) { LogOnce("HostMayManageHero rule", e); return true; }
        }

        /// <summary>True when either slot belongs to a hero the host may not change; <paramref name="hero"/> is that hero.</summary>
        private static bool GuardedPair(InventoryItemBhv a, InventoryItemBhv b, string where, out uint hero)
        {
            hero = 0;
            bool heroSlotA = false, heroSlotB = false;
            bool knownA = a != null && TryOwner(a, out hero, out heroSlotA);
            if (knownA && !HostMay(hero)) return true;
            bool knownB = b != null && TryOwner(b, out hero, out heroSlotB);
            if (knownB && !HostMay(hero)) return true;
            if ((heroSlotA && !knownA) || (heroSlotB && !knownB)) Unknown(where);
            return false;
        }

        /// <summary>Which hero owns the inventory this slot shows? False for the bag, the store, loot and so on.</summary>
        private static bool TryOwner(InventoryItemBhv slot, out uint hero, out bool isHeroSlot)
        {
            hero = 0;
            isHeroSlot = false;
            InventoryItemContainerBhv container = slot == null ? null : slot.ItemContainer;
            return TryOwner(container == null ? null : container.Inventory, out hero, out isHeroSlot);
        }

        /// <summary>
        /// Hero inventories are the two classes the game builds with an owning actor. The owner is read from that
        /// class's own actor field; if the field is gone, by finding the party hero whose inventory this is.
        /// <paramref name="isHeroInventory"/> true with a false result means "a hero's, but which one is unknown".
        /// </summary>
        private static bool TryOwner(ItemInventory inventory, out uint hero, out bool isHeroInventory)
        {
            hero = 0;
            bool trinket = inventory is TrinketItemInventory;
            isHeroInventory = trinket || inventory is CombatItemInventory;
            if (!isHeroInventory) return false;

            if (!s_ownerFieldsResolved)
            {
                s_ownerFieldsResolved = true;
                s_trinketOwnerField = AccessTools.Field(typeof(TrinketItemInventory), "m_Actor");
                s_combatOwnerField = AccessTools.Field(typeof(CombatItemInventory), "m_Actor");
            }
            FieldInfo field = trinket ? s_trinketOwnerField : s_combatOwnerField;
            if (field != null && field.GetValue(inventory) is ActorInstance owner)
            {
                hero = owner.ActorGuid;
                return true;
            }

            IReadOnlyList<ActorInstance> party = Party();
            for (int i = 0; party != null && i < party.Count; i++)
            {
                ActorInstance a = party[i];
                if (a == null) continue;
                if (ReferenceEquals(trinket ? a.GetTrinketInventory() : a.GetCombatSkillInventory(), inventory))
                {
                    hero = a.ActorGuid;
                    return true;
                }
            }
            return false;
        }

        /// <summary>The hero whose character sheet the game has open, if any.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TrySheetHero(out uint hero)
        {
            hero = 0;
            if (!SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false)) return false;
            CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.Instance;
            if (!ui.IsCharacterSheetActive) return false;
            hero = ui.ActiveCharacterSheetActorGuid;
            return hero != LibraryActors.INVALID_ACTOR_GUID;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DragElementBhv Dragged()
        {
            return SingletonMonoBehaviour<DragCanvasUiBhv>.HasInstance(false) ? SingletonMonoBehaviour<DragCanvasUiBhv>.Instance.DragElement : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IReadOnlyList<ActorInstance> Party()
        {
            if (!Singleton<GameTypeMgr>.HasInstance()) return null;
            var roster = Singleton<GameTypeMgr>.Instance.RosterManager;
            return roster == null ? null : roster.GetPartyActors();
        }

        private static bool IsEquipKind(InventoryItemBhv slot)
        {
            ItemDefinition def = slot.Item?.GetItemDefinition();
            if (def == null) return false;
            return SameType(def.m_type, ItemType.TRINKET) || SameType(def.m_type, ItemType.COMBAT);
        }

        private static bool SameType(ItemType a, ItemType b)
        {
            return a != null && b != null && (ReferenceEquals(a, b) || a.GetName() == b.GetName());
        }

        // ---------------------------------------------------------------- descriptions and bookkeeping

        private static string ItemOf(InventoryItemBhv slot)
        {
            try { return slot?.Item?.GetItemDefinition()?.m_id ?? "(empty slot)"; }
            catch { return "?"; }
        }

        private static string HeroLabel(ActorInstance actor)
        {
            try { if (!string.IsNullOrEmpty(actor.ActorName)) return actor.ActorName; } catch { }
            try { return ActorDescription.GetClassName(actor) ?? "hero"; } catch { return "hero"; }
        }

        /// <summary>Records one blocked change and raises the on-screen notice. Always returns true.</summary>
        private static bool MBlocked(string what, uint hero)
        {
            ManagementBlockedCount++;
            LastManagementBlockedDescription = $"blocked native {what} on hero {hero} at {DateTime.Now:HH:mm:ss}";

            string owner = null;
            if (s_testGuarded == null)
            {
                try { owner = OwnerNameForHero?.Invoke(hero); }
                catch (Exception e) { LogOnce("OwnerNameForHero", e); }
            }
            s_notice = "That hero belongs to " + (string.IsNullOrEmpty(owner) ? "another player" : owner);
            s_noticeStart = Environment.TickCount;

            LimitedInfo($"blocked native {what} on hero {hero} [#{ManagementBlockedCount}, mgmt mode {ManagementMode}]");
            return true;
        }

        /// <summary>A handler could not tell which hero it affects: let the game carry on, and say so once per handler.</summary>
        private static bool Unknown(string where)
        {
            if (s_loggedErrors.Count <= 50 && s_loggedErrors.Add("unknown-hero:" + where))
                Warn($"could not tell which hero is affected in: {where} (logged once; NOT blocked)");
            return true;
        }
    }
}
