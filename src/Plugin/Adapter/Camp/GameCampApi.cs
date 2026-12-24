using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Actor;
using Assets.Code.AltarOfHope;
using Assets.Code.Campaign;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Locale;
using Assets.Code.Profile;
using Assets.Code.Source;
using Assets.Code.UI;
using Assets.Code.UI.HeroSelect;
using Assets.Code.UI.Managers;
using Assets.Code.UI.Screens;
using Assets.Code.UI.Widgets;
using Assets.Code.Unlock;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Camp
{
    /// <summary>
    /// The two screens before a run: choosing heroes and the Altar of Hope. Reads the game's own data and makes the same
    /// calls its buttons make. Main thread only; nothing here throws.
    /// </summary>
    internal sealed partial class GameCampApi : IGameCamp
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo s_slots = typeof(HeroSelectBhv).GetField("m_HeroSelectRosterObjects", Private);
        private static readonly FieldInfo s_heroes = typeof(HeroSelectBhv).GetField("m_heroSelectActorBhvs", Private);
        private static readonly FieldInfo s_confirmed = typeof(HeroSelectBhv).GetField("m_RosterConfirmed", Private);
        private static readonly FieldInfo s_shown = typeof(HeroSelectBhv).GetField("m_SpawnedActorGuid", Private);
        private static readonly FieldInfo s_path = typeof(HeroSelectBhv).GetField("m_SelectedPathId", Private);
        private static readonly FieldInfo s_altarUi = typeof(AltarOfHopeBhv).GetField("m_altarOfHopeUiBhv", Private);
        private static readonly FieldInfo s_exiting = typeof(AltarOfHopeUiBhv).GetField("m_exiting", Private);
        private static readonly FieldInfo s_screens = typeof(AltarOfHopeUiBhv).GetField("m_altarSubScreenCollectionBhv", Private);
        private static readonly FieldInfo s_elements = typeof(SubScreenCollectionBhv).GetField("m_SpawnedElements", Private);
        private static readonly FieldInfo s_trackOf = typeof(AltarProgressTrackBaseBhv).GetField("m_unlockTrackDefinition", Private);
        private static readonly FieldInfo s_tables = typeof(AltarItemRewardButtonBhv).GetField("m_unlockTableIds", Private);
        private static readonly FieldInfo s_table = typeof(AltarItemRewardButtonBhv).GetField("m_currentUnlockTableId", Private);
        private static readonly FieldInfo s_itemKind = typeof(AltarItemRewardButtonBhv).GetField("m_itemType", Private);
        private static readonly FieldInfo s_itemTrack = typeof(AltarItemRewardButtonBhv).GetField("m_unlockTrackID", Private);
        private static readonly FieldInfo s_itemPic = typeof(AltarItemRewardButtonBhv).GetField("m_iconImage", Private);
        private static readonly FieldInfo s_itemLocked = typeof(AltarItemRewardButtonBhv).GetField("m_isLocked", Private);
        private static readonly FieldInfo s_reroll = typeof(AltarItemSubScreenBhv).GetField("m_isRerollScreen", Private);
        private static readonly MethodInfo s_instance = typeof(SubScreenCollectionBhv).GetMethod("GetContentInstance", Private);
        private static readonly FieldInfo s_intro = typeof(AltarOfHopeUiBhv).GetField("m_introPrefabs", Private);
        private static readonly FieldInfo s_classUnlock = typeof(ActorDataClass).GetField("m_UnlockDefinition", Private);
        private static readonly MethodInfo s_purchase = typeof(AltarItemRewardButtonBhv).GetMethod("Purchase", Private);
        private static readonly PropertyInfo s_tracks = typeof(AltarGeneralSubScreenBhv).GetProperty("UpgradeTracks", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly HashSet<string> _logged = new HashSet<string>();
        private HeroSelectBhv _select;

        private static void Say(string text) { Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][camp] " + text); }

        private bool Try(string what, out string error, Func<string> work)
        {
            try { error = work(); }
            catch (Exception e)
            {
                Exception x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                error = "The game reported an error";
                if (_logged.Add(what + x.GetType().Name)) Say(what + " failed (logged once): " + x.GetType().Name + " " + x.Message);
            }
            return error == null;
        }

        private T Read<T>(string what, T otherwise, Func<T> read)
        {
            T value = otherwise;
            string ignored;
            Try(what, out ignored, () => { value = read(); return null; });
            return value;
        }

        public string Screen()
        {
            return Read("screen", null, () =>
            {
                if (!Singleton<GameModeMgr>.HasInstance() || !Singleton<GameTypeMgr>.HasInstance()) return null;
                GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
                if (!mgr.IsGameTypeStarted || ReferenceEquals(mgr.CurrentGameType, GameType.KINGDOM)) return null;
                GameModeType mode = GameModeMgr.CurrentMode;
                string now = ReferenceEquals(mode, GameModeType.HERO_SELECT) ? "heroSelect" : ReferenceEquals(mode, GameModeType.ALTAR_OF_HOPE) ? "altar" : null;
                if (now != "heroSelect") _select = null;
                return now;
            });
        }

        // ---------------------------------------------------------------- choosing heroes

        private HeroSelectBhv Select()
        {
            if (_select == null) _select = UnityEngine.Object.FindObjectOfType<HeroSelectBhv>();
            return _select;
        }

        private Dictionary<uint, HeroSelectActorUIBhv> Heroes() { return s_heroes.GetValue(Select()) as Dictionary<uint, HeroSelectActorUIBhv>; }

        private ActorInstance Hero(uint id)
        {
            HeroSelectActorUIBhv ui;
            return Select() != null && Heroes() != null && Heroes().TryGetValue(id, out ui) && ui != null ? ui.ActorInstance : null;
        }

        public bool TryReadHeroes(out PickSnapshot snap)
        {
            var s = new PickSnapshot();
            string error;
            bool ok = Try("read hero selection", out error, () =>
            {
                HeroSelectBhv select = Select();
                if (select == null) return "not open";
                s.Confirmed = (bool)s_confirmed.GetValue(select);
                var slots = (List<HeroSelectActorUIBhv>)s_slots.GetValue(select);
                foreach (HeroSelectActorUIBhv slot in slots) s.Slots.Add(slot != null && slot.ActorInstance != null ? slot.ActorGuid : 0u);
                foreach (var kv in Heroes())
                {
                    ActorInstance a = kv.Value == null ? null : kv.Value.ActorInstance;
                    if (a == null) continue;
                    s.Heroes.Add(new PickHero { Id = a.ActorGuid, DataId = a.ActorDataId, Name = a.ActorName, ClassName = ActorDescription.GetClassName(a) });
                }
                return null;
            });
            snap = s;
            return ok;
        }

        public bool TryReadHero(uint id, out HeroSheet sheet, out List<PickPath> paths)
        {
            HeroSheet h = null;
            var list = new List<PickPath>();
            string error;
            bool ok = Try("read hero", out error, () =>
            {
                ActorInstance a = Hero(id);
                if (a == null) return "gone";
                h = ReadHero(a, list);
                return null;
            });
            sheet = h;
            paths = list;
            return ok;
        }

        /// <summary>A hero's sheet and paths; also for one in reserve at the Inn.</summary>
        internal static HeroSheet ReadHero(ActorInstance a, List<PickPath> list)
        {
            HeroSheet h = GamePartyApi.ReadAnyHero(a);
            string gender = a.ActorDataClass == null ? null : a.ActorDataClass.m_LocalizationGender;
            foreach (ActorDataPath p in ActorPathCalculation.GetActorDataPaths(a, true))
                if (p != null)
                    list.Add(new PickPath
                    {
                        Id = p.Id, Name = ActorPathDescription.GetNameString(p, gender, false), Lines = GamePartyApi.Lines(ActorPathDescription.GetDescriptionString(p, a)),
                        Active = a.ActorDataPath != null && a.ActorDataPath.Id == p.Id, Locked = !p.GetIsUnlocked(UnlockUtils.ExpeditionProfileNotExpeditionUnlocked)
                    });
            return h;
        }

        private string Closed()
        {
            return Screen() != "heroSelect" || Select() == null ? "Heroes are not being chosen right now" : (bool)s_confirmed.GetValue(Select()) ? "The party is already set" : null;
        }

        public bool TryPlace(int slot, uint hero, out string error)
        {
            return Try("place hero", out error, () =>
            {
                string closed = Closed();
                if (closed != null) return closed;
                var slots = (List<HeroSelectActorUIBhv>)s_slots.GetValue(Select());
                HeroSelectActorUIBhv ui;
                if (slot < 0 || slot >= slots.Count) return "There is no such place";
                if (!Heroes().TryGetValue(hero, out ui) || ui == null || ui.IsLocked() || ui.ActorInstance == null) return "That hero is not available";
                if (slots[slot].ActorGuid == hero) return "That hero is already there";
                // Already in the party: the hero moves, and whoever stood there takes the old place.
                int from = slots.FindIndex(x => x != null && x.ActorInstance != null && x.ActorGuid == hero);
                uint other = slots[slot].ActorInstance == null ? 0u : slots[slot].ActorGuid;
                if (from < 0 && Select().IsSelected(hero)) return "That hero is already in the party";
                Select().SetHeroSelection(hero, slot, true);
                if (from >= 0 && other != 0) Select().SetHeroSelection(other, from, true);
                Select().OnActorSelected(ui, false);
                return slots[slot].ActorGuid == hero ? null : "The game did not take that hero";
            });
        }

        public bool TryEmbark(out string error)
        {
            return Try("embark", out error, () =>
            {
                bool altar = Screen() == "altar";
                string closed = altar ? null : Closed();
                if (closed != null) return closed;
                if (SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.HasInstance(false) && SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance.IsConfirmationDialogActive) return "The game is asking something on the Shared Screen";
                if (altar)
                {
                    SubScreenCollectionBhv all = Screens();
                    foreach (SubScreenElementBhv area in Areas())
                    {
                        var live = s_instance.Invoke(all, new object[] { area }) as SubScreenElementBhv;
                        if (live == null || !live.IsOpen()) continue;
                        if (live is IItemRewardScreen reward && reward.IsPresenting) return "A reward is being shown on the Shared Screen";
                        if (live.IsBlockingScreenClose) return "Finish what is open on the Shared Screen first";
                    }
                    AltarOfHopeUiBhv ui = AltarUi();
                    if (ui == null) return "The Altar is not open";
                    InputGuard.PartyGate.Embark(ui);
                    if ((bool)s_exiting.GetValue(ui) || SingletonMonoBehaviour<Assets.Code.UI.Managers.CommonUiBhv>.Instance.IsConfirmationDialogActive) return null;
                    return "The game did not set out yet. Press Embark again";
                }
                InputGuard.PartyGate.Embark(Select());
                return null;
            });
        }

        public bool CloseReward()
        {
            return Read("close reward", false, () =>
            {
                SubScreenCollectionBhv all = Screens();
                foreach (SubScreenElementBhv area in Areas())
                {
                    var live = s_instance.Invoke(all, new object[] { area }) as SubScreenElementBhv;
                    if (live == null || !live.IsOpen() || !(live is IItemRewardScreen reward) || !reward.IsPresenting) continue;
                    if (!(bool)live.GetType().GetField("m_timelinePaused", Private).GetValue(live)) return true; // still appearing, or already closing
                    // What the game's "continue" press calls.
                    if (live is AltarItemSubScreenBhv items) items.OnTimelineResume();
                    else if (live is AltarCosmeticSubScreenBhv looks) looks.OnTimelineResume();
                    return true;
                }
                return false;
            });
        }

        public bool TryShowHero(uint hero, out string error)
        {
            return Try("show hero", out error, () =>
            {
                string closed = Closed();
                HeroSelectActorUIBhv ui;
                if (closed != null) return closed;
                if (!Heroes().TryGetValue(hero, out ui) || ui == null || ui.ActorInstance == null) return "That hero is not available";
                Select().OnActorSelected(ui, false);
                return null;
            });
        }

        public bool TrySetPath(uint hero, string path, out string error)
        {
            return Try("set path", out error, () =>
            {
                string closed = Closed();
                ActorInstance a = closed == null ? Hero(hero) : null;
                if (a == null) return closed ?? "That hero is not available";
                foreach (ActorDataPath p in ActorPathCalculation.GetActorDataPaths(a, true))
                {
                    if (p == null || p.Id != path) continue;
                    if (!p.GetIsUnlocked(UnlockUtils.ExpeditionProfileNotExpeditionUnlocked)) return "That path is still locked";
                    // The screen's own "choose this path" button: it acts on the hero being shown.
                    string problem;
                    if (!TryShowHero(hero, out problem)) return problem;
                    if ((uint)s_shown.GetValue(Select()) != hero) return "That hero is still loading. Try again";
                    s_path.SetValue(Select(), path);
                    Select().SetSelectedActorPath();
                    return a.ActorDataPath != null && a.ActorDataPath.Id == path ? null : "The game did not accept that path";
                }
                return "This hero does not have that path";
            });
        }

        public bool TrySetSkill(uint hero, string skill, bool on, out string error)
        {
            return Try("set skill", out error, () =>
            {
                string closed = Closed(), problem;
                ActorInstance a = closed == null ? Hero(hero) : null;
                if (a == null) return closed ?? "That hero is not available";
                return GamePartyApi.SetSkill(a, skill, on, out problem) ? null : problem;
            });
        }

        // ---------------------------------------------------------------- Altar of Hope

        private static ProfileInstance Profile() { return SingletonMonoBehaviour<ProfileBhv>.Instance.GetCurrentProfile(); }

        private static string Local(string key)
        {
            string text = Singleton<Localization>.Instance.GetString(key);
            return string.IsNullOrEmpty(text) || text.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ? null : text;
        }

        private static string Words(string id)
        {
            id = (id ?? "").Replace('_', ' ').Trim();
            return id.Length == 0 ? "?" : char.ToUpperInvariant(id[0]) + id.Substring(1);
        }

        internal static AltarOfHopeUiBhv AltarUi()
        {
            return SingletonMonoBehaviour<AltarOfHopeBhv>.HasInstance(false) ? s_altarUi.GetValue(SingletonMonoBehaviour<AltarOfHopeBhv>.Instance) as AltarOfHopeUiBhv : null;
        }

        private static SubScreenCollectionBhv Screens()
        {
            AltarOfHopeUiBhv ui = AltarUi();
            return ui == null ? null : s_screens.GetValue(ui) as SubScreenCollectionBhv;
        }

        private static List<SubScreenElementBhv> Areas()
        {
            var list = new List<SubScreenElementBhv>();
            SubScreenCollectionBhv all = Screens();
            var elements = all == null ? null : s_elements.GetValue(all) as List<ISubscreenContent>;
            if (elements != null)
                foreach (ISubscreenContent e in elements)
                    if (e is SubScreenElementBhv area && area != null) list.Add(area);
            return list;
        }

        /// <summary>On a new profile's first visits the game offers only a few areas and hides the rest. Hidden here too.</summary>
        private static bool Hidden(SubScreenElementBhv area)
        {
            if (!SingletonMonoBehaviour<AltarOfHopeBhv>.HasInstance(false) || !SingletonMonoBehaviour<AltarOfHopeBhv>.Instance.IsIntro) return false;
            AltarOfHopeUiBhv ui = AltarUi();
            var intro = ui == null || s_intro == null ? null : s_intro.GetValue(ui) as List<UnityEngine.GameObject>;
            return intro != null && !intro.Contains(area.gameObject);
        }

        public bool TryReadAltar(out AltarSnapshot snap)
        {
            var s = new AltarSnapshot();
            string error;
            bool ok = Try("read altar", out error, () =>
            {
                ProfileInstance profile = Profile();
                AltarOfHopeUiBhv ui = AltarUi();
                s.Leaving = ui != null && (bool)s_exiting.GetValue(ui);
                s.Candles = (int)profile.ProfileValues.GetValue(ProfileValueType.CANDLES);
                Icons.IconHarvester.RequestItems(new[] { "candles" }); // prices show its picture
                // The game has two Working Fields: the second one, for buying items again, replaces the first once everything is unlocked.
                bool again = false;
                List<SubScreenElementBhv> areas = Areas();
                foreach (SubScreenElementBhv area in areas) if (IsReroll(area)) again |= Read("items again", false, () => area.IsUnlocked());
                foreach (SubScreenElementBhv area in areas)
                {
                    SubScreenElementBhv at = area;
                    if (at is AltarItemSubScreenBhv && IsReroll(at) != again) continue;
                    if (Read("area hidden", false, () => Hidden(at))) continue;
                    var a = new AltarArea { Id = at.GetType().Name + ":" + at.name };
                    string name = Read("area name", null, () => at.GetScreenName());
                    a.Name = string.IsNullOrEmpty(name) ? Words(at.name) : Local(name) ?? name;
                    a.Locked = !Read("area lock", true, () => at.IsUnlocked());
                    if (a.Locked) { string why = Read("area lock text", null, () => at.GetLockedString()); a.Why = string.IsNullOrEmpty(why) ? null : Local(why) ?? why; }
                    a.Pic = Picture("tab_" + at.GetType().Name, () => at == null ? null : at.GetButtonSprite());
                    string note;
                    // A locked area shows its reason and nothing of what is inside: the game opens it for nobody.
                    if (!a.Locked) Try("area " + a.Id, out note, () => { Fill(a, at, profile); return null; });
                    s.Areas.Add(a);
                }
                return null;
            });
            snap = s;
            return ok;
        }

        private void Fill(AltarArea a, SubScreenElementBhv area, ProfileInstance profile)
        {
            if (area is AltarClassSubScreenBhv)
            {
                List<int> notOwned = DLCNumbers();
                var classes = new List<ActorDataClass>();
                foreach (ActorDataClass c in LibraryActorDataClass.LibraryActorDataClassInstance.GetLibraryElements())
                    if (c != null && c.IsPopulateInRoster && !notOwned.Contains(c.DLCNumber)) classes.Add(c);
                classes.Sort((x, y) => x.m_RosterOrderPriority.CompareTo(y.m_RosterOrderPriority));
                foreach (ActorDataClass c in classes) Track(a, c.Id, Local("actor_class_name_" + c.Id) ?? Local("class_name_" + c.Id) ?? Local(c.Id) ?? Words(c.Id), c.Id, profile);
            }
            else if (area is AltarGeneralSubScreenBhv)
            {
                var ids = s_tracks.GetValue(area, null) as List<string>;
                if (ids != null) foreach (string id in ids) Track(a, id, TrackName(id), null, profile);
            }
            else if (area is AltarMemorySubScreenBhv)
            {
                Track(a, "memory", TrackName("memory"), null, profile);
                a.Why = a.Why ?? "Which memories a hero keeps is chosen on the Shared Screen.";
            }
            else if (IsReroll(area)) a.HostOnly = true; // buying items again: on the PC
            else if (area is AltarItemSubScreenBhv || area is AltarCosmeticSubScreenBhv)
            {
                List<int> notOwned = DLCNumbers();
                foreach (AltarItemRewardButtonBhv b in area.GetComponentsInChildren<AltarItemRewardButtonBhv>(true))
                {
                    AltarItemRewardButtonBhv button = b;
                    string note;
                    Try("reward " + b.name, out note, () => { Reward(a, button, area is AltarCosmeticSubScreenBhv, notOwned, profile); return null; });
                }
            }
            else a.HostOnly = true; // the collection and the game options: on the PC
        }

        private static bool IsReroll(SubScreenElementBhv area) { return area is AltarItemSubScreenBhv && (bool)s_reroll.GetValue(area); }
        private static string TrackName(string id) { return Local("upgrade_track_" + id) ?? Local("altar_upgrade_" + id) ?? Words(id); }

        // The Altar's own icons, looked up when the harvester gets to them.
        public const string PicturePrefix = "aoh_";
        private static readonly Dictionary<string, Func<UnityEngine.Sprite>> s_pictures = new Dictionary<string, Func<UnityEngine.Sprite>>();

        private static string Picture(string name, Func<UnityEngine.Sprite> find)
        {
            string id = PicturePrefix + name.ToLowerInvariant();
            s_pictures[id] = find;
            Icons.IconHarvester.RequestUi(new[] { id });
            return id;
        }

        public static UnityEngine.Sprite FindPicture(string id, out string note)
        {
            Func<UnityEngine.Sprite> find;
            note = "Altar of Hope";
            return s_pictures.TryGetValue(id, out find) ? find() : null;
        }

        /// <summary>One "a random new thing of this kind" button: trinkets, Inn items, a hero's looks.</summary>
        private void Reward(AltarArea a, AltarItemRewardButtonBhv b, bool looks, List<int> notOwned, ProfileInstance profile)
        {
            var tables = s_tables.GetValue(b) as List<string>;
            if (tables == null || tables.Count == 0) return;
            int have = 0, total = 0;
            string open = null;
            foreach (string id in tables)
            {
                if (!LibraryUnlockTables.HasPossibleUnlockDefinitions(id)) continue; // a table of a DLC that is not there: counting it fails
                int n = LibraryUnlockTables.GetUnlockedCount(id), of = LibraryUnlockTables.GetTotalCount(id);
                have += n;
                total += of;
                if (open == null && n < of) open = id;
            }
            if (total == 0) return;
            var e = new AltarEntry { Id = "table:" + tables[0], Have = have, Total = total };
            string kind = Words(b.name.Replace("(Clone)", "").Replace("Button", "").Replace("Altar", "").Replace("Btn", ""));
            if (looks)
            {
                string hero = s_itemTrack.GetValue(b) as string;
                e.Name = kind;
                if (!string.IsNullOrEmpty(hero))
                {
                    ActorDataClass c = LibraryActorDataClass.LibraryActorDataClassInstance.GetLibraryElement(hero);
                    if (c != null && notOwned.Contains(c.DLCNumber)) return;
                    if (c != null) e.Hero = hero;
                    e.Name = Local("actor_class_name_" + hero) ?? Local("class_name_" + hero) ?? Words(hero);
                    ProfileValues spent = profile.GetProfileValuesForUnlockTrack(hero);
                    if (!profile.GetCanProgressOnUnlockTrack(hero) && (spent == null || spent.GetValue(ProfileValueType.CANDLES) <= 0f)) e.Why = "Locked for now";
                    if (c != null && !c.GetIsUnlocked(profile)) e.Why = "Locked for now"; // looks for a hero the profile does not have yet
                }
                e.Next = open == null ? null : "One random new look";
            }
            else
            {
                var type = s_itemKind.GetValue(b) as SelectionItemType;
                ItemType item = type == null ? null : type.GetSelection();
                e.Name = (item == ItemType.TRINKET ? Local("altar_item_trinket_button_label") : item == ItemType.COMBAT ? Local("altar_item_combat_button_label")
                    : item == ItemType.STAGE_COACH_UPGRADE ? Local("altar_item_stagecoach_button_label") : item == ItemType.REST ? Local("altar_item_rest_button_label") : null) ?? kind;
                e.Next = open == null ? null : "One random new item of this kind";
            }
            if (e.Hero == null) e.Pic = Picture("item_" + tables[0], () => { var i = b == null ? null : s_itemPic.GetValue(b) as UnityEngine.UI.Image; return i == null ? null : i.sprite; });
            if (open != null)
            {
                var price = profile.GetUnlockTableCost(open);
                if (price != null) e.Cost = (int)Math.Ceiling(price.GetProfileValueValue(1f));
                e.CanBuy = e.Cost > 0 && !a.Locked && e.Why == null && profile.CanAffordUnlockTableRoll(open, SourceType.RUN);
            }
            a.Entries.Add(e);
        }

        /// <summary>A hero's upgrades are for a hero the profile has, or one this same track is what unlocks.</summary>
        private static bool HeroOpen(string hero, UnlockTrackDefinition track, ProfileInstance profile)
        {
            ActorDataClass c = LibraryActorDataClass.LibraryActorDataClassInstance.GetLibraryElement(hero);
            if (c == null || c.GetIsUnlocked(profile)) return true;
            var needs = s_classUnlock == null ? null : s_classUnlock.GetValue(c) as UnlockDefinition;
            if (needs == null) return true;
            foreach (UnlockDefinition u in track.Unlocks) if (u != null && u.m_Id == needs.m_Id) return true;
            return false;
        }

        /// <summary>
        /// What the game's own button does when it is held, without its reward card: for an area that is not open on the
        /// Shared Screen, so buying from a phone does not pull the Shared Screen away from what someone else is doing there.
        /// </summary>
        private string BuyUnseen(string key, int cost, ProfileInstance profile, out string bought)
        {
            bought = null;
            List<string> tables = null;
            foreach (SubScreenElementBhv area in Areas())
            {
                if (IsReroll(area) || !area.IsUnlocked() || Hidden(area)) continue;
                foreach (AltarItemRewardButtonBhv b in area.GetComponentsInChildren<AltarItemRewardButtonBhv>(true))
                    if (tables == null && s_tables.GetValue(b) is List<string> ids && ids.Count > 0 && ids[0] == key) tables = ids;
            }
            if (tables == null) return "That is no longer offered";
            string open = null;
            foreach (string id in tables)
                if (open == null && LibraryUnlockTables.HasPossibleUnlockDefinitions(id) && LibraryUnlockTables.GetUnlockedCount(id) < LibraryUnlockTables.GetTotalCount(id)) open = id;
            var price = open == null ? null : profile.GetUnlockTableCost(open);
            if (price == null || (int)Math.Ceiling(price.GetProfileValueValue(1f)) != cost) return "The price changed. Look again";
            if (!profile.HasPossibleUnlockTableRoll(open)) return "Everything here is unlocked";
            IReadOnlyList<string> rolled = profile.TryUnlockTableRoll(open, SourceType.RUN);
            if (rolled == null || rolled.Count == 0) return "The game did not accept it";
            IReadOnlyList<string> items = LibraryItem.LibraryItemInstance.GetItemIdsForUnlockId(rolled[0]);
            if (items == null || items.Count == 0) { bought = "a new look"; return null; }
            Assets.Code.Item.Events.EventItemUnlocked.Trigger(items[0], open, (int)price.GetProfileValueValue(1f));
            foreach (string item in items)
            {
                ItemDefinition def = LibraryItem.LibraryItemInstance.GetLibraryElement(item);
                if (def != null) Singleton<GameTypeMgr>.Instance.PlayerInventory.AddItemsWithOverflow(def, def.m_maxQty, false);
            }
            bought = Local("item_name_" + items[0]) ?? Words(items[0]);
            return null;
        }

        private static List<int> DLCNumbers()
        {
            return Assets.Code.DLC.DLCManager.Instance == null ? new List<int>() : Assets.Code.DLC.DLCManager.Instance.GetUnownedDLCNumbers() ?? new List<int>();
        }

        private void Track(AltarArea a, string id, string name, string hero, ProfileInstance profile)
        {
            UnlockTrackDefinition track = LibraryUnlockTrack.LibraryUnlockTrackInstance.GetLibraryElement(id);
            if (track == null || track.Unlocks == null || track.Unlocks.Count == 0) return;
            ProfileValues spent = profile.GetProfileValuesForUnlockTrack(id);
            var e = new AltarEntry { Id = "track:" + id, Name = name, Hero = hero, Total = track.Unlocks.Count };
            // A track the game gives no picture of its own (Memories) shows its area's picture instead of an empty box.
            string areaPic = a.Pic;
            if (hero == null) e.Pic = Picture("track_" + id, () =>
            {
                ResourceUnlockTrack r = Singleton<ResourceDatabaseUnlockTrack>.Instance.GetResource(id);
                UnityEngine.Sprite own = r == null ? null : r.m_trackIcon;
                if (own != null) return own;
                Func<UnityEngine.Sprite> area;
                return areaPic != null && s_pictures.TryGetValue(areaPic, out area) ? area() : null;
            });
            float paid = spent == null ? 0f : spent.GetValue(ProfileValueType.CANDLES);
            UnlockDefinition next = null;
            foreach (UnlockDefinition u in track.Unlocks)
            {
                float needs = 0f;
                foreach (var cost in track.GetTotalCosts(u.m_Id)) needs += cost.GetProfileValueValue(1f);
                e.Marks.Add((int)Math.Ceiling(needs));
                e.Goal = Math.Max(e.Goal, (int)Math.Ceiling(needs));
                if (spent != null && track.GetIsUnlocked(u.m_Id, spent)) e.Have++;
                else if (next == null) next = u;
            }
            e.Spent = Math.Min(e.Goal, (int)paid);
            if (next != null)
            {
                float goal = 0f;
                foreach (var cost in track.GetTotalCosts(next.m_Id)) goal += cost.GetProfileValueValue(1f);
                e.Cost = (int)Math.Ceiling(goal - paid);
                e.Next = Read("unlock text", null, () => UnlockDescription.GetDescriptionString(next));
                bool open = profile.GetCanProgressOnUnlockTrack(id) && (hero == null || HeroOpen(hero, track, profile));
                e.CanGive = !a.Locked && e.Cost > 0 && open && profile.CanAffordCandleCost(1);
                e.CanBuy = e.CanGive && profile.CanAffordCandleCost(e.Cost);
                if (!open) e.Why = "Locked for now";
            }
            a.Entries.Add(e);
        }

        public bool TryBuy(string id, int cost, int give, out string got, out string error)
        {
            string bought = null;
            bool ok = Try("buy", out error, () =>
            {
                if (Screen() != "altar") return "The Altar is not open";
                AltarSnapshot now;
                AltarEntry entry = null;
                if (!TryReadAltar(out now)) return "The Altar cannot be read right now";
                foreach (AltarArea a in now.Areas) foreach (AltarEntry e in a.Entries) if (e.Id == id) entry = e;
                if (entry == null) return "That is no longer offered";
                if (entry.Cost != cost) return "The price changed. Look again";
                if (give < 1 || give > cost || give > now.Candles || (give == cost ? !entry.CanBuy : !entry.CanGive)) return "Not enough candles, or still locked";
                ProfileInstance profile = Profile();
                float before = profile.ProfileValues.GetValue(ProfileValueType.CANDLES);
                string key = id.Substring(6);
                if (id.StartsWith("track:", StringComparison.Ordinal))
                {
                    // If that track is on the Shared Screen, buy through it so it plays its own animation and sound.
                    AltarProgressTrackBaseBhv live = null;
                    foreach (AltarProgressTrackBaseBhv t in UnityEngine.Object.FindObjectsOfType<AltarProgressTrackBaseBhv>())
                        if (s_trackOf.GetValue(t) is UnlockTrackDefinition d && d.m_Id == key) live = t;
                    if (live != null) live.OnTrackSpendAttempt(give);
                    else if (!profile.TryUnlockTrackSpend(key, ProfileValueType.CANDLES, give)) return "The game did not accept it";
                    bought = entry.Next;
                }
                else
                {
                    // Only through the game's own button: it also puts the new item in the bag and plays the reward.
                    AltarItemRewardButtonBhv live = null;
                    foreach (AltarItemRewardButtonBhv x in UnityEngine.Object.FindObjectsOfType<AltarItemRewardButtonBhv>())
                        if (x.isActiveAndEnabled && s_tables.GetValue(x) is List<string> ids && ids.Count > 0 && ids[0] == key) live = x;
                    if (live == null)
                    {
                        // That area is not what the Shared Screen shows: bought without moving it there.
                        string problem = BuyUnseen(key, cost, profile, out bought);
                        if (problem != null) return problem;
                    }
                    else
                    {
                        var screen = live.GetComponentInParent<SubScreenElementBhv>() as IItemRewardScreen;
                        if (screen == null) return "Buy this one on the Shared Screen";
                        if (CloseReward()) return "Closing the last reward. " + Coop.CampFeed.Soon;
                        if ((bool)s_itemLocked.GetValue(live)) return "Locked for now";
                        string table = s_table.GetValue(live) as string; // what the game's button would roll on now
                        var price = string.IsNullOrEmpty(table) ? null : profile.GetUnlockTableCost(table);
                        if (price == null || (int)Math.Ceiling(price.GetProfileValueValue(1f)) != cost) return "Buy this one on the Shared Screen";
                        s_purchase.Invoke(live, null);
                        bought = entry.Name + " (look at the Shared Screen)";
                    }
                }
                float after = profile.ProfileValues.GetValue(ProfileValueType.CANDLES);
                Say("bought " + id + " for " + give + " of " + cost + ": candles " + before + " -> " + after);
                return after < before ? null : "The game did not accept it";
            });
            got = bought;
            return ok;
        }

        public bool TryShowArea(string id, out string error)
        {
            return Try("show area", out error, () =>
            {
                if (Screen() != "altar") return "The Altar is not open";
                SubScreenCollectionBhv all = Screens();
                List<SubScreenElementBhv> areas = Areas();
                foreach (SubScreenElementBhv area in areas)
                {
                    if (area.GetType().Name + ":" + area.name != id) continue;
                    if (!area.IsUnlocked() || Hidden(area)) return "That part is still locked";
                    // The game's own tabs go straight from one area to the next. Same here, under the same conditions.
                    if (SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false) && SingletonMonoBehaviour<CommonUiBhv>.Instance.IsConfirmationDialogActive) return "The game is asking a question on the Shared Screen";
                    foreach (SubScreenElementBhv other in areas)
                    {
                        var live = s_instance.Invoke(all, new object[] { other }) as SubScreenElementBhv;
                        if (live == null || !live.IsOpen()) continue;
                        if (other == area) return null; // already there; the game's call would close it
                        if (CloseReward()) return "Closing the last reward. Try again in a moment";
                        if (live.IsBlockingScreenClose) return "Finish what is open on the Shared Screen first";
                    }
                    if (!all.IsToggleable) return "The Shared Screen is busy. Try again in a moment";
                    all.ToggleSubScreenElement(area);
                    return null;
                }
                return "That part is not there";
            });
        }
    }
}
