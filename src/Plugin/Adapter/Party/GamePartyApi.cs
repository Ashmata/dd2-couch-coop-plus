using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Assets.Code.Actor;
using Assets.Code.Affinity;
using Assets.Code.Combat;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Item.Events;
using Assets.Code.Library;
using Assets.Code.Locale;
using Assets.Code.Player;
using Assets.Code.Quirk;
using Assets.Code.Roster;
using Assets.Code.Skill;
using Assets.Code.Trinket;
using Assets.Code.UI.Managers;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Party
{
    /// <summary>
    /// The only place that talks to the game's character-sheet and inventory code.
    /// Everything is a direct, compile-checked call to public game members; reflection is used only by
    /// <see cref="RunHookCheck"/> to report missing names. Unity main thread only. Nothing here throws to the caller.
    ///
    /// Changes go through the same game methods the native screens call (found by call-site scan, see
    /// docs/party-adapter.md), so the game's own rules stay in charge. No item effect is re-implemented here.
    /// </summary>
    internal static class GamePartyApi
    {
        public const string Prefix = "[Dd2CouchCoopPlus][party]";
        public const int MaxTextLength = 300;
        public const string Trinket = "trinket";
        public const string Combat = "combat";

        private static readonly HashSet<string> s_loggedErrors = new HashSet<string>();

        // Static text, looked up once per id. Cleared for skills after a successful change (numbers may move).
        private static readonly Dictionary<string, string> s_itemNames = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> s_itemDescs = new Dictionary<string, string>();
        // An item's "BLOCKED BY" line names only quirks the present party has, so its text is kept per set of party quirks.
        private static string s_partyQuirks = "";
        private static readonly Dictionary<string, string> s_skillNames = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> s_skillDescs = new Dictionary<string, string>();
        private static readonly Dictionary<string, string[]> s_quirkTexts = new Dictionary<string, string[]>();
        private static readonly Dictionary<string, string> s_pathNames = new Dictionary<string, string>();
        private const int MaxCacheEntries = 4000;

        /// <summary>What the last successful action did, in words (which game calls and events). Evidence for the log.</summary>
        public static string LastActionNote { get; private set; }

        // ================================================================ gate

        private sealed class Gate
        {
            public bool Skills, Items;
            public string Why, ItemsWhy, Mode, Type;
        }

        /// <summary>
        /// Decides whether changes are allowed, from the same game state the native screens look at:
        /// the skill button refuses in COMBAT mode; the trinket and combat item slots refuse in COMBAT,
        /// HERO_SELECT and ALTAR_OF_HOPE modes and while a story, inn-storage or hero-replacement screen is up.
        /// Deliberately stricter than the game: only the road (DRIVING) and the inn (INN) are open.
        /// </summary>
        private static Gate ReadGate()
        {
            var g = new Gate();
            if (!Singleton<GameTypeMgr>.HasInstance()) { g.Why = "No expedition is running"; return g; }
            GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
            try { g.Type = mgr.CurrentGameType?.GetName(); } catch { }
            try { g.Mode = Singleton<GameModeMgr>.HasInstance() ? GameModeMgr.CurrentMode?.GetName() : null; } catch { }
            if (!mgr.IsGameTypeStarted || mgr.RosterManager == null || mgr.PlayerInventory == null) { g.Why = "No expedition is running"; return g; }
            if (g.Type != null && g.Type == GameType.KINGDOM?.GetName()) { g.Why = "Kingdoms mode is not supported"; return g; }

            if (InFight() || g.Mode == GameModeType.COMBAT?.GetName()) { g.Why = "In a fight"; return g; }
            bool road = g.Mode != null && g.Mode == GameModeType.DRIVING?.GetName();
            bool inn = g.Mode != null && g.Mode == GameModeType.INN?.GetName();
            if (!road && !inn) { g.Why = "Not available right now (game mode " + (g.Mode ?? "unknown") + ")"; return g; }

            g.Skills = true;
            g.Items = true;
            try
            {
                if (SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false))
                {
                    CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.Instance;
                    if (ui.IsStoryScreenActive) { g.Items = false; g.ItemsWhy = "Items are locked during an encounter"; }
                    else if (ui.IsInnStorageActive) { g.Items = false; g.ItemsWhy = "Items are locked while the inn storage is open"; }
                    else if (ui.IsInnHeroReplacementScreenActive()) { g.Items = false; g.ItemsWhy = "Items are locked while a new hero is being chosen"; }
                }
            }
            catch (Exception e)
            {
                // Cannot tell: stay on the safe side for items.
                g.Items = false;
                g.ItemsWhy = "Items are locked (could not read the game's screen state)";
                LogErrorOnce("gate.ui", Describe(e));
            }
            if (!g.Items) g.Why = g.ItemsWhy;
            return g;
        }

        internal static bool InFight()
        {
            if (!SingletonMonoBehaviour<CombatBhv>.HasInstance(false)) return false;
            BattleState state = SingletonMonoBehaviour<CombatBhv>.Instance.CurrentBattleState;
            return state != null && !ReferenceEquals(state, BattleState.INACTIVE) && state.GetName() != BattleState.INACTIVE?.GetName();
        }

        // ================================================================ read

        public static bool TryReadParty(out PartySnapshot snap, out string error)
        {
            snap = new PartySnapshot();
            error = null;
            try
            {
                ReadPartyCore(snap);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryReadParty", error);
                return false;
            }
        }

        private static void ReadPartyCore(PartySnapshot s)
        {
            Gate g = ReadGate();
            s.SkillsOpen = g.Skills;
            s.ItemsOpen = g.Items;
            s.ManageOpen = g.Skills;
            s.ManageWhy = g.Why;
            s.ItemsWhy = g.ItemsWhy;
            s.GameMode = g.Mode;
            s.GameType = g.Type;

            if (!Singleton<GameTypeMgr>.HasInstance()) return;
            GameTypeMgr mgr = Singleton<GameTypeMgr>.Instance;
            if (!mgr.IsGameTypeStarted) return;
            RosterManager roster = mgr.RosterManager;
            PlayerItemInventory bag = mgr.PlayerInventory;
            var iconIds = new List<string>();

            var party = new List<ActorInstance>();
            if (roster != null)
                Soft(s, "party", () =>
                {
                    IReadOnlyList<ActorInstance> actors = roster.GetPartyActors();
                    for (int i = 0; actors != null && i < actors.Count; i++) if (actors[i] != null) party.Add(actors[i]);
                });
            foreach (ActorInstance actor in party)
            {
                ActorInstance a = actor;
                Soft(s, "hero " + a.ActorGuid, () => s.Heroes.Add(ReadHero(a, s, iconIds)));
            }

            NotePartyQuirks(s.Heroes);
            Soft(s, "bonds", () => ReadBonds(mgr.AffinityManager, party, s));

            if (bag != null) Soft(s, "bag", () => ReadBag(bag, party, s, iconIds));

            // Item pictures are looked for a few per frame by the icon harvester (keys "item/<id>").
            try { IconHarvester.RequestItems(iconIds); } catch (Exception e) { LogErrorOnce("icons.request", Describe(e)); }
        }

        private static void NotePartyQuirks(List<HeroSheet> heroes)
        {
            var ids = new SortedSet<string>(StringComparer.Ordinal);
            foreach (HeroSheet h in heroes) foreach (QuirkLine q in h.Quirks) if (q.Id != null) ids.Add(q.Id);
            string now = ids.Count == 0 ? "" : "|" + string.Join("|", ids);
            if (now == s_partyQuirks) return;
            s_partyQuirks = now;
            s_itemDescs.Clear();
        }

        /// <summary>The sheet of a hero who may not be in the party yet (hero selection).</summary>
        internal static HeroSheet ReadAnyHero(ActorInstance actor) { return ReadHero(actor, new PartySnapshot(), new List<string>()); }

        internal static ItemLine ReadShopItem(IReadOnlyItemInstance item, int slot) { return ReadItem(item, slot); }

        internal static string ItemName(string id)
        {
            ItemDefinition def = LibraryItem.LibraryItemInstance.GetLibraryElement(id);
            return def == null ? id : ItemName(def);
        }

        private static HeroSheet ReadHero(ActorInstance actor, PartySnapshot s, List<string> iconIds)
        {
            var h = new HeroSheet { Id = actor.ActorGuid };
            Quiet(() => h.DataId = actor.ActorDataId);
            Quiet(() => h.Name = actor.ActorName);
            Quiet(() => h.ClassName = ActorDescription.GetClassName(actor));
            Quiet(() => h.PathName = PathName(actor));
            Quiet(() => h.Alive = actor.IsLiving);
            Quiet(() => h.Position = actor.TeamPosition);
            Quiet(() => { h.Hp = Whole(actor.HpRounded); h.HpMax = Whole(actor.CurrentHpMax); });
            Quiet(() => { if (actor.GetIsStressEnabled()) h.Stress = Whole(actor.Stress); });
            Soft(s, "stats " + h.Id, () => ReadStats(actor, h));
            Soft(s, "quirks " + h.Id, () => ReadQuirks(actor, h));
            Soft(s, "skills " + h.Id, () => ReadSkills(actor, h));
            Soft(s, "circles " + h.Id, () => ReadCircles(actor, h));
            Soft(s, "roles " + h.Id, () => ReadRoles(actor, h));
            Soft(s, "trinkets " + h.Id, () =>
            {
                ItemInventory inv = actor.GetTrinketInventory();
                if (inv == null) return;
                h.TrinketSlots = inv.GetNumberOfTotalSlots();
                for (int i = 0; i < h.TrinketSlots; i++) h.Trinkets.Add(ReadHeroItem(inv, i, "t", iconIds));
            });
            Soft(s, "combatItems " + h.Id, () =>
            {
                ItemInventory inv = actor.GetCombatSkillInventory();
                if (inv == null) return;
                h.CombatSlots = inv.GetNumberOfTotalSlots();
                for (int i = 0; i < h.CombatSlots; i++) h.CombatItems.Add(ReadHeroItem(inv, i, "c", iconIds));
            });
            return h;
        }

        private static string PathName(ActorInstance actor)
        {
            ActorDataPath path = actor.ActorDataPath;
            if (path == null) return null;
            string gender = actor.ActorDataClass?.m_LocalizationGender;
            string key = path.Id + "|" + gender;
            string name;
            if (s_pathNames.TryGetValue(key, out name)) return name;
            name = Plain(ActorPathDescription.GetNameString(path, gender, false));
            Remember(s_pathNames, key, name);
            return name;
        }

        private static readonly string[] s_statIcons = { "icon_health_v2", "icon_speed", "icon_stun", "icon_move", "icon_bleed", "icon_blight", "icon_burn", "icon_debuff", "icon_disease", "icon_death_outline" };

        private static void ReadStats(ActorInstance actor, HeroSheet h)
        {
            float speed = actor.GetClampedStatValue(ActorStatType.SPEED);
            IconHarvester.RequestUi(s_statIcons);
            h.Stats.Add(new StatLine { Key = "speed", Label = "Speed", Value = Number(speed), Raw = Number(speed) });

            // Resistances: one sub-stat per kind (bleed, blight, ...). A plain percentage: the game's own text adds words like "Base".
            string[] keys = actor.GetSubstatKeys(ActorStatType.RESISTANCE);
            for (int i = 0; keys != null && i < keys.Length; i++)
            {
                string k = keys[i];
                if (string.IsNullOrEmpty(k)) continue;
                float raw = actor.GetClampedStatValue(ActorStatType.RESISTANCE, k);
                h.Stats.Add(new StatLine
                {
                    Key = "resist." + k,
                    Label = Title(k) + " resist",
                    Value = Percent(raw),
                    Raw = raw.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                });
            }
        }

        private static void ReadQuirks(ActorInstance actor, HeroSheet h)
        {
            if (!actor.HasEnabledQuirkContainer) return;
            QuirkContainer container = actor.QuirkContainer;
            IReadOnlyList<QuirkInstance> list = container?.GetInstances();
            for (int i = 0; list != null && i < list.Count; i++)
            {
                QuirkInstance q = list[i];
                QuirkDefinition def = q?.Definition;
                if (def == null || q.IsHidden) continue;
                string key = actor.ActorDataId + "|" + def.Id;
                string[] texts;
                if (!s_quirkTexts.TryGetValue(key, out texts))
                {
                    texts = new string[2];
                    try { texts[0] = Plain(QuirkDescription.GetNameString(def, actor, false)); } catch (Exception e) { LogErrorOnce("quirk.name", Describe(e)); }
                    try { texts[1] = PlainLines(QuirkDescription.GetDescriptionString(def, actor)); } catch (Exception e) { LogErrorOnce("quirk.desc", Describe(e)); }
                    if (s_quirkTexts.Count > MaxCacheEntries) s_quirkTexts.Clear();
                    s_quirkTexts[key] = texts;
                }
                h.Quirks.Add(new QuirkLine { Id = def.Id, Name = texts[0] ?? def.Id, Good = def.IsPositive, Description = texts[1] ?? "" });
            }
        }

        private sealed class BondText { public string Key, Text; public int At; }
        private static readonly Dictionary<string, BondText> s_bondTexts = new Dictionary<string, BondText>();
        private static readonly Dictionary<string, string> s_bondNames = new Dictionary<string, string>();
        private static bool s_bondsMissing; // a pair had no text at the last read: those go before refreshing old ones
        // 12 pairs, two per read, a read every 3 s in a fight: 18 s for all of them.
        private const int BondTextMs = 20000, BondTextsPerRead = 2, BondTextLength = 600;

        /// <summary>
        /// The Relationships page of the character sheet (CharacterSheetRelationshipDisplay). Only reads: the "new" mark on the
        /// page stays until the host looks. The tooltip walks every quirk, item and buff of two heroes, so it is made
        /// for at most two pairs per read and kept for a while; the score and the name are always up to date.
        /// </summary>
        private static void ReadBonds(AffinityManager affinity, List<ActorInstance> party, PartySnapshot s)
        {
            if (affinity == null) return;
            int now = Environment.TickCount, made = 0;
            bool missing = false;
            foreach (ActorInstance actor in party)
            {
                HeroSheet h = s.Heroes.Find(x => x.Id == actor.ActorGuid);
                if (h == null) continue;
                foreach (ActorInstance other in party)
                {
                    AffinityConnection c = other == actor ? null : affinity.GetConnection(actor.ActorGuid, other.ActorGuid);
                    if (c == null) continue; // dead, or a hero who has no relationships
                    AffinityRelationshipDefinition formed = c.GetCurrentRelationship();
                    AffinityLeaningLevelDefinition level = c.GetAffinityLeaningLevel();
                    var b = new BondLine { Hero = other.ActorGuid, Formed = formed != null, Score = c.GetLeaning(), Max = c.GetLeaningMax() };
                    if (formed != null)
                    {
                        b.Label = BondName(formed.m_Id, AffinityRelationshipDescription.GetName);
                        b.Tone = Has(formed.m_Tags, "positive") ? 1 : Has(formed.m_Tags, "negative") ? -1 : 0;
                    }
                    else if (level != null)
                    {
                        b.Label = BondName("affinity_leaning_level_" + level.m_Id, x => Singleton<Localization>.Instance.GetString(x));
                        float good, bad;
                        level.RelationshipTagChances.TryGetValue("positive", out good);
                        level.RelationshipTagChances.TryGetValue("negative", out bad);
                        b.Tone = good > bad ? 1 : good < bad ? -1 : 0;
                    }
                    string pair = actor.ActorGuid + "|" + other.ActorGuid, key = b.Score + "|" + (formed == null ? "" : formed.m_Id) + "|" + actor.ActorName + "|" + other.ActorName;
                    BondText t;
                    if (!s_bondTexts.TryGetValue(pair, out t)) s_bondTexts[pair] = t = new BondText { Key = "", Text = "" };
                    bool none = level != null && t.Key != key;
                    if (none && made >= BondTextsPerRead) missing = true;
                    else if (none || level != null && !s_bondsMissing && made < BondTextsPerRead && unchecked(now - t.At) > BondTextMs)
                    {
                        made++;
                        if (none) t.Text = ""; // never the text of what they were before, should the new one fail
                        t.Key = key;
                        t.At = now;
                        Quiet(() => t.Text = BondTooltip(actor, other, formed, level));
                    }
                    b.Description = t.Key == key ? t.Text : "";
                    h.Bonds.Add(b);
                }
            }
            s_bondsMissing = missing;
            if (s_bondTexts.Count > 200) s_bondTexts.Clear(); // heroes of earlier expeditions
        }

        /// <summary>The game picks one at random when a text has several versions: asked once, so the word stays the same.</summary>
        private static string BondName(string id, Func<string, string> ask)
        {
            string name;
            if (!s_bondNames.TryGetValue(id, out name)) s_bondNames[id] = name = Plain(ask(id));
            return name;
        }

        private static bool Has(IReadOnlyList<string> list, string what)
        {
            for (int i = 0; list != null && i < list.Count; i++) if (list[i] == what) return true;
            return false;
        }

        /// <summary>The same two parts as CharacterSheetRelationshipActorUiBhv.GetTooltipText.</summary>
        private static string BondTooltip(ActorInstance actor, ActorInstance other, AffinityRelationshipDefinition formed, AffinityLeaningLevelDefinition level)
        {
            string key = formed == null ? "affinity_actor_tooltip_leaning_level_" + level.m_Id : "affinity_actor_tooltip_" + formed.m_Id;
            string text = PlainLines(string.Format(Singleton<Localization>.Instance.GetString(key), actor.ActorName, other.ActorName), BondTextLength);
            string chances = PlainLines(ActorDescription.GetRelationshipChancesString(actor, other, level.RelationshipTagChances), BondTextLength);
            return chances.Length == 0 ? text : Limit(text + "\n" + chances, BondTextLength);
        }

        private static void ReadSkills(ActorInstance actor, HeroSheet h)
        {
            Quiet(() => h.SkillSlots = actor.ActorDataClass != null ? actor.ActorDataClass.m_EquippedCombatSkillLimit : 0);
            IReadOnlyList<string> known = actor.GetUnlockedCharacterSheetCombatSkillIds();
            if (known == null) return;
            // Copies first: the game may hand back shared lists.
            var ids = new List<string>(known);
            HashSet<string> equipped = ToSet(actor.GetEquippedCharacterSheetCombatSkillIds());
            HashSet<string> upgraded = new HashSet<string>();
            Quiet(() => upgraded = ToSet(actor.GetUpgradedCombatSkillIds()));
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                var k = new SheetSkill { Id = id, Equipped = equipped.Contains(id) };
                SkillInstance inst = null;
                Quiet(() => inst = actor.GetCombatSkillInstance(id));
                k.Mastered = upgraded.Contains(id);
                if (inst != null)
                {
                    Quiet(() => k.Mastered = k.Mastered || inst.GetIsUpgraded());
                    // "Locked" = the game refuses to flip this skill's equipped state (forced on, or forced by a modifier).
                    Quiet(() => k.Locked = !inst.GetCanChangeEquip(actor.ActorGuid, !k.Equipped));
                }
                k.Name = SkillName(id);
                k.Description = SkillDesc(actor, id);
                Quiet(() => ReadSkillFacts(k));
                if (k.Equipped) h.SkillsEquipped++;
                h.Skills.Add(k);
            }
        }

        private static readonly Dictionary<string, string> s_skillDamage = new Dictionary<string, string>();

        private static string Ranks(IReadOnlyList<int> ranks)
        {
            string t = "";
            for (int rank = 0; ranks != null && rank < 4; rank++)
                for (int i = 0; i < ranks.Count; i++) if (ranks[i] == rank) { t += (char)('1' + rank); break; }
            return t;
        }

        private static void ReadSkillFacts(SheetSkill k)
        {
            ActorDataSkill data = FindSkillData(k.Id);
            if (data == null) return;
            k.From = Ranks(data.LaunchRanks);
            k.Friendly = data.m_IsFriendly;
            k.Self = data.m_IsOnlySelfTargetValid;
            k.To = k.Self ? "" : Ranks(data.GetTargetRanks(null));
            k.Cooldown = data.m_Cooldown;
            if (!s_skillDamage.TryGetValue(k.Id, out k.Damage))
            {
                k.Damage = Plain(SkillDescription.GetDamageCritString(data));
                Remember(s_skillDamage, k.Id, k.Damage);
            }
        }

        /// <summary>The same sum as the game's SkillAveragePositionPipGroup.PopulateRankPips.</summary>
        private static void ReadCircles(ActorInstance actor, HeroSheet h)
        {
            int limit = actor.ActorDataClass == null ? 0 : actor.ActorDataClass.m_EquippedCombatSkillLimit;
            if (limit <= 0) return;
            int[] fit = new int[4], reach = new int[4];
            string aid = "";
            foreach (string id in new List<string>(actor.GetEquippedCombatSkillIds()))
            {
                ActorDataSkill data = FindSkillData(id);
                if (data == null) continue;
                string to = Ranks(data.GetTargetRanks(null));
                foreach (char c in Ranks(data.LaunchRanks)) fit[c - '1']++;
                if (!data.m_IsFriendly) foreach (char c in to) reach[c - '1']++;
                else if (!data.m_IsOnlySelfTargetValid) foreach (char c in to) if (aid.IndexOf(c) < 0) aid += c;
            }
            for (int i = 0; i < 4; i++) { fit[i] = Math.Min(100, fit[i] * 100 / limit); reach[i] = Math.Min(100, reach[i] * 100 / limit); }
            h.Fit = fit;
            h.Reach = reach;
            h.Aid = aid;
        }

        private static string Words(string key)
        {
            string t = Singleton<Assets.Code.Locale.Localization>.Instance.GetString(key);
            return string.IsNullOrEmpty(t) || t.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ? "" : t;
        }

        private static void ReadRoles(ActorInstance actor, HeroSheet h)
        {
            foreach (string line in Lines(Words("actor_descriptors_" + actor.ActorDataId))) h.Roles.Add(line.TrimStart('+', ' '));
            h.Quote = Plain(Words("actor_verbose_description_" + actor.ActorDataId));
            if (actor.RunGoal != null) h.Goal = Plain(RunGoalDescription.GetDescription(actor.RunGoal, false));
        }

        /// <summary>Game text as separate plain lines.</summary>
        internal static List<string> Lines(string text)
        {
            var list = new List<string>();
            foreach (string line in Regex.Replace(text ?? "", @"<br */?>|\\n", "\n", RegexOptions.IgnoreCase).Split('\n'))
            {
                string t = Plain(line);
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }

        private static string SkillName(string id)
        {
            string name;
            if (s_skillNames.TryGetValue(id, out name)) return name;
            name = null;
            try { name = Plain(SkillDescription.GetNameText(id)); } catch (Exception e) { LogErrorOnce("skill.name", Describe(e)); }
            if (string.IsNullOrEmpty(name)) name = id;
            Remember(s_skillNames, id, name);
            return name;
        }

        private static string SkillDesc(ActorInstance actor, string id)
        {
            string key = actor.ActorGuid + "|" + id;
            string desc;
            if (s_skillDescs.TryGetValue(key, out desc)) return desc;
            desc = "";
            try
            {
                ActorDataSkill data = FindSkillData(id);
                if (data != null)
                {
                    // The same call the game's skill tooltip uses for its effect lines.
                    List<string> lines = SkillDescription.GetResultStringsByTargetType(data, false, actor.ActorGuid);
                    var sb = new StringBuilder();
                    for (int i = 0; lines != null && i < lines.Count; i++)
                    {
                        string line = Plain(lines[i], int.MaxValue);
                        if (string.IsNullOrEmpty(line)) continue;
                        if (sb.Length > 0) sb.Append("; ");
                        sb.Append(line);
                    }
                    desc = Limit(sb.ToString(), MaxTextLength);
                }
            }
            catch (Exception e) { LogErrorOnce("skill.desc", Describe(e)); }
            Remember(s_skillDescs, key, desc);
            return desc;
        }

        private static ActorDataSkill FindSkillData(string id)
        {
            if (!SingletonMonoBehaviour<Library<string, ActorDataSkill>>.HasInstance(false)) return null;
            ActorDataSkill data;
            return SingletonMonoBehaviour<Library<string, ActorDataSkill>>.Instance.TryGetLibraryElement(id, out data) ? data : null;
        }

        private static ItemLine ReadHeroItem(ItemInventory inv, int slot, string prefix, List<string> iconIds)
        {
            IReadOnlyItemInstance item = inv.GetItemOrDefault(slot, null);
            if (!ItemUtils.IsValid(item)) return null;
            ItemLine line = ReadItem(item, slot);
            if (line == null) return null;
            line.Key = prefix + slot + ":" + line.Id;
            Quiet(() => line.CannotUnequip = item.GetItemDefinition().m_IsUnequipInvalid);
            iconIds.Add(line.Id);
            return line;
        }

        private static ItemLine ReadItem(IReadOnlyItemInstance item, int slot)
        {
            ItemDefinition def = item.GetItemDefinition();
            if (def == null || string.IsNullOrEmpty(def.m_id)) return null;
            var line = new ItemLine { Slot = slot, Id = def.m_id, Kind = KindOf(def) };
            Quiet(() => line.Quantity = item.GetQty());
            line.Name = ItemName(def);
            line.Description = ItemDesc(item, def);
            return line;
        }

        private static string ItemName(ItemDefinition def)
        {
            string name;
            if (s_itemNames.TryGetValue(def.m_id, out name)) return name;
            name = null;
            try { name = Plain(ItemDescription.GetTitle(def, 1)); } catch (Exception e) { LogErrorOnce("item.name", Describe(e)); }
            if (string.IsNullOrEmpty(name)) name = def.m_id;
            Remember(s_itemNames, def.m_id, name);
            return name;
        }

        private static string ItemDesc(IReadOnlyItemInstance item, ItemDefinition def)
        {
            string desc;
            string key = def.m_id;   // the texts are dropped when the party's quirks change (NotePartyQuirks)
            if (s_itemDescs.TryGetValue(key, out desc)) return desc;
            desc = "";
            // The game's own tooltip text for the item, without the title, sell and discard lines.
            try { desc = TextClean.MarkBlocked(PlainLines(ItemDescription.GetDescription(item, true, false, false, true)), Plain(Words("blocked_by_label"))); } catch (Exception e) { LogErrorOnce("item.desc", Describe(e)); }
            Remember(s_itemDescs, key, desc);
            return desc;
        }

        private static string KindOf(ItemDefinition def)
        {
            ItemType t = def.m_type;
            if (Same(t, ItemType.TRINKET)) return Trinket;
            if (Same(t, ItemType.COMBAT)) return Combat;
            if (Same(t, ItemType.REST)) return "inn";
            if (Same(t, ItemType.STAGE_COACH_UPGRADE)) return "stagecoach";
            return "other";
        }

        private static bool Same(ItemType a, ItemType b)
        {
            return a != null && b != null && (ReferenceEquals(a, b) || a.GetName() == b.GetName());
        }

        private static void ReadBag(PlayerItemInventory bag, List<ActorInstance> party, PartySnapshot s, List<string> iconIds)
        {
            // The same two numbers the game's own slot counter shows.
            Quiet(() => s.Bag.Capacity = bag.InventoryLimit);
            Quiet(() => s.Bag.Used = bag.GetNumberOfFilledSlots());
            IReadOnlyList<IReadOnlyItemInstance> items = bag.GetItems();
            var currencies = new Dictionary<string, CurrencyLine>();
            for (int i = 0; items != null && i < items.Count; i++)
            {
                IReadOnlyItemInstance item = items[i];
                if (!ItemUtils.IsValid(item)) continue;
                ItemDefinition def = item.GetItemDefinition();
                if (def == null || string.IsNullOrEmpty(def.m_id)) continue;
                iconIds.Add(def.m_id);
                if (Same(def.m_type, ItemType.CURRENCY))
                {
                    CurrencyLine c;
                    if (!currencies.TryGetValue(def.m_id, out c))
                    {
                        c = new CurrencyLine { Id = def.m_id, Name = ItemName(def) };
                        currencies[def.m_id] = c;
                        s.Bag.Currencies.Add(c);
                    }
                    c.Amount += item.GetQty();
                    continue;
                }
                ItemLine line = ReadItem(item, i);
                if (line == null) continue;
                line.Key = i + ":" + line.Id;
                if (line.Kind == Trinket || line.Kind == Combat)
                    foreach (ActorInstance actor in party)
                    {
                        ActorInstance a = actor;
                        Quiet(() => { if (a.IsLiving && CanUse(a, def, line.Kind)) line.UsableBy.Add(a.ActorGuid); });
                    }
                s.Bag.Items.Add(line);
            }
        }

        /// <summary>Asks the game whether this hero may equip this item (class and condition rules). Slot room is not part of it.</summary>
        private static bool CanUse(ActorInstance actor, ItemDefinition def, string kind)
        {
            if (kind == Trinket)
            {
                var inv = actor.GetTrinketInventory() as TrinketItemInventory;
                return inv != null && inv.GetIsItemEquipType(def) && inv.GetCanEquip(def, true, true);
            }
            if (kind == Combat)
            {
                var inv = actor.GetCombatSkillInventory() as CombatItemInventory;
                return inv != null && def.IsUsedInCombat() && inv.GetCanEquip(def);
            }
            return false;
        }

        // ================================================================ act: skills

        /// <summary>
        /// Equips or unequips one skill the way the character sheet's skill button does:
        /// ActorInstance.SetCombatSkillEquipped. The game method itself raises EventActorChangeSkillEquipped,
        /// which the native skill buttons listen to, so an open character sheet follows along.
        /// </summary>
        public static bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error)
        {
            error = null;
            LastActionNote = null;
            try
            {
                Gate g = ReadGate();
                if (!g.Skills) { error = g.Why ?? "Skills cannot be changed right now"; return false; }
                ActorInstance actor;
                return FindPartyHero(heroId, out actor, out error) && SetSkill(actor, skillId, equipped, out error);
            }
            catch (Exception e)
            {
                error = "The game reported an error: " + Describe(e);
                LogErrorOnce("TrySetSkillEquipped", error);
                return false;
            }
        }

        /// <summary>The change itself, for a hero the caller has already checked.</summary>
        internal static bool SetSkill(ActorInstance actor, string skillId, bool equipped, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(skillId)) { error = "No skill was named"; return false; }
                if (!ToSet(actor.GetUnlockedCharacterSheetCombatSkillIds()).Contains(skillId)) { error = "This hero does not have that skill"; return false; }

                bool now = actor.GetCombatSkillEquipped(skillId);
                if (now == equipped) { error = equipped ? "That skill is already equipped" : "That skill is not equipped"; return false; }
                SkillInstance inst = actor.GetCombatSkillInstance(skillId);
                if (inst == null) { error = "The game has no record of that skill on this hero"; return false; }
                if (!inst.GetCanChangeEquip(actor.ActorGuid, equipped)) { error = "That skill is locked and cannot be changed"; return false; }
                // Heroes with more than one form (modes) count their slots per form inside the game, so for them
                // the count is left to the game and checked afterwards instead of guessed here.
                bool manyForms = false;
                Quiet(() => manyForms = actor.ActorDataClass != null && actor.ActorDataClass.Modes != null && actor.ActorDataClass.Modes.Count > 1);
                if (equipped && !manyForms)
                {
                    int limit = actor.ActorDataClass != null ? actor.ActorDataClass.m_EquippedCombatSkillLimit : 0;
                    int used = ToSet(actor.GetEquippedCharacterSheetCombatSkillIds()).Count;
                    if (limit > 0 && used >= limit) { error = "All " + limit + " skill slots are in use. Unequip a skill first"; return false; }
                }

                actor.SetCombatSkillEquipped(skillId, equipped, true);

                if (actor.GetCombatSkillEquipped(skillId) != equipped)
                {
                    error = equipped ? "The game did not accept the change (the skill slots may all be in use)" : "The game did not accept the change";
                    return false;
                }
                s_skillDescs.Clear();
                LastActionNote = "ActorInstance.SetCombatSkillEquipped(\"" + skillId + "\", " + equipped + ", refreshStats: true); the game raised EventActorChangeSkillEquipped itself";
                return true;
            }
            catch (Exception e)
            {
                error = "The game reported an error: " + Describe(e);
                LogErrorOnce("TrySetSkillEquipped", error);
                return false;
            }
        }

        // ================================================================ act: items

        /// <summary>
        /// Moves a trinket or combat item from the shared bag onto a hero, with the same inventory calls the
        /// bag's own click-to-equip makes. If <paramref name="slot"/> names an occupied slot, the item there
        /// goes back to the bag first (the same calls as clicking it off); refused if the bag has no room for it.
        /// An empty <paramref name="slot"/> is not honoured as a position: the game picks the first free slot.
        /// </summary>
        public static bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error)
        {
            error = null;
            LastActionNote = null;
            try
            {
                Gate g = ReadGate();
                if (!g.Items) { error = g.ItemsWhy ?? g.Why ?? "Items cannot be moved right now"; return false; }
                ActorInstance actor;
                if (!FindPartyHero(heroId, out actor, out error)) return false;
                PlayerItemInventory bag = Singleton<GameTypeMgr>.Instance.PlayerInventory;

                int bagIndex;
                ItemDefinition def;
                if (!FindBagItem(bag, bagKey, out bagIndex, out def, out error)) return false;
                string kind = KindOf(def);
                if (kind != Trinket && kind != Combat) { error = "Only trinkets and combat items can be equipped"; return false; }
                if (!CanUse(actor, def, kind)) { error = "This hero cannot use that item"; return false; }

                ItemInventory dest = kind == Trinket ? actor.GetTrinketInventory() : actor.GetCombatSkillInventory();
                int slots = dest.GetNumberOfTotalSlots();
                if (slot.HasValue && (slot.Value < 0 || slot.Value >= slots)) { error = "There is no such slot on this hero"; return false; }
                // Combat items live in one slot; with no slot named, that is the one meant.
                int target = slot ?? (kind == Combat && slots > 0 ? 0 : -1);

                IReadOnlyItemInstance old = target >= 0 ? dest.GetItemOrDefault(target, null) : null;
                bool occupied = ItemUtils.IsValid(old);
                // A combat item of the same kind already in the slot is topped up, not replaced.
                bool replace = occupied && !(kind == Combat && old.Is(def));
                ItemDefinition oldDef = null;
                int oldQty = 0;
                if (replace)
                {
                    oldDef = old.GetItemDefinition();
                    oldQty = old.GetQty();
                    if (oldDef == null) { error = "The item in that slot could not be read"; return false; }
                    if (oldDef.m_IsUnequipInvalid) { error = "The item in that slot cannot be removed"; return false; }
                    if (!bag.CanAdd(oldDef, oldQty)) { error = "The bag is full, so the item in that slot has nowhere to go"; return false; }
                }
                else if (kind == Trinket && dest.GetNumberOfEmptySlots() <= 0)
                {
                    error = "This hero has no free trinket slot. Choose a slot to replace";
                    return false;
                }

                int bagQty = bag.GetItemQty(bagIndex);
                int moveQty;
                if (kind == Trinket)
                {
                    moveQty = 1;
                    if (!replace && !dest.CanAdd(def, moveQty)) { error = "The game will not put that trinket on this hero"; return false; }
                }
                else
                {
                    moveQty = replace ? 0 : dest.GetPossibleQtyToAdd(def, bagQty);
                    if (!replace && moveQty <= 0) { error = "This hero cannot carry any more of that item"; return false; }
                }

                var note = new StringBuilder();
                if (replace)
                {
                    int bagBefore = bag.GetItemQty(oldDef);
                    dest.TakeItemQty(target, oldQty);
                    bag.AddItems(oldDef, oldQty, false);
                    Raise(oldDef, dest, bag);
                    note.Append("old item '").Append(oldDef.m_id).Append("' x").Append(oldQty).Append(" to bag (TakeItemQty, AddItems); ");
                    if (bag.GetItemQty(oldDef) != bagBefore + oldQty)
                        Plugin.Log?.LogWarning($"{Prefix} WARNING: after returning '{oldDef.m_id}' to the bag its count is {bag.GetItemQty(oldDef)}, expected {bagBefore + oldQty}");

                    // The bag may have rearranged itself: find the wanted stack again before touching it.
                    IReadOnlyItemInstance again = bag.GetItemOrDefault(bagIndex, null);
                    if (!ItemUtils.IsValid(again) || !again.Is(def)) bagIndex = bag.FindIndex(def, 0);
                    if (bagIndex < 0) { error = "The old item went back to the bag, but the new item could no longer be found there"; LastActionNote = note.ToString(); return false; }
                    bagQty = bag.GetItemQty(bagIndex);
                    moveQty = kind == Trinket ? 1 : dest.GetPossibleQtyToAdd(def, bagQty);
                    if (moveQty <= 0 || (kind == Trinket && !dest.CanAdd(def, moveQty)))
                    {
                        error = "The old item went back to the bag, but the game would not take the new one";
                        LastActionNote = note.ToString();
                        return false;
                    }
                }

                int heroBefore = dest.GetItemQty(def);
                bag.TakeItemQty(bagIndex, moveQty);
                if (kind == Trinket) dest.AddItems(def, moveQty, false);
                else actor.AddCombatSkillInventoryItem(def, moveQty);
                Raise(def, bag, dest);
                int heroAfter = dest.GetItemQty(def);
                note.Append("'").Append(def.m_id).Append("' x").Append(moveQty).Append(" bag slot ").Append(bagIndex).Append(" to hero ").Append(heroId)
                    .Append(kind == Trinket ? " (TakeItemQty, ItemInventory.AddItems)" : " (TakeItemQty, ActorInstance.AddCombatSkillInventoryItem)")
                    .Append("; raised EventInventoryItemSwapped; the inventories raise their own quantity and slot events");
                LastActionNote = note.ToString();
                s_skillDescs.Clear();
                if (heroAfter != heroBefore + moveQty)
                {
                    error = "The item left the bag but the hero's count is " + heroAfter + " (expected " + (heroBefore + moveQty) + "). Check the bag and the hero on the Shared Screen";
                    Plugin.Log?.LogWarning($"{Prefix} WARNING: {error}");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = "The game reported an error: " + Describe(e);
                LogErrorOnce("TryEquipFromBag", error);
                return false;
            }
        }

        /// <summary>
        /// Moves the item in one of a hero's slots back to the shared bag, with the same inventory calls the
        /// native slot's click-to-unequip makes. <paramref name="what"/> is "trinket" or "combat".
        /// </summary>
        public static bool TryUnequipToBag(uint heroId, string what, int slot, out string error)
        {
            error = null;
            LastActionNote = null;
            try
            {
                Gate g = ReadGate();
                if (!g.Items) { error = g.ItemsWhy ?? g.Why ?? "Items cannot be moved right now"; return false; }
                ActorInstance actor;
                if (!FindPartyHero(heroId, out actor, out error)) return false;
                if (what != Trinket && what != Combat) { error = "Only a trinket or a combat item can be taken off"; return false; }
                PlayerItemInventory bag = Singleton<GameTypeMgr>.Instance.PlayerInventory;
                ItemInventory inv = what == Trinket ? actor.GetTrinketInventory() : actor.GetCombatSkillInventory();
                if (inv == null) { error = "This hero has no such slots"; return false; }
                if (slot < 0 || slot >= inv.GetNumberOfTotalSlots()) { error = "There is no such slot on this hero"; return false; }
                IReadOnlyItemInstance item = inv.GetItemOrDefault(slot, null);
                if (!ItemUtils.IsValid(item)) { error = "That slot is empty"; return false; }
                ItemDefinition def = item.GetItemDefinition();
                int qty = item.GetQty();
                if (def == null || qty <= 0) { error = "The item in that slot could not be read"; return false; }
                if (def.m_IsUnequipInvalid) { error = "That item cannot be removed"; return false; }
                if (!bag.CanAdd(def, qty)) { error = "The bag is full"; return false; }

                int bagBefore = bag.GetItemQty(def);
                inv.TakeItemQty(slot, qty);
                bag.AddItems(def, qty, false);
                Raise(def, inv, bag);
                int bagAfter = bag.GetItemQty(def);
                LastActionNote = "'" + def.m_id + "' x" + qty + " hero " + heroId + " " + what + " slot " + slot +
                                 " to bag (TakeItemQty, ItemInventory.AddItems); raised EventInventoryItemSwapped; the inventories raise their own quantity and slot events";
                s_skillDescs.Clear();
                if (bagAfter != bagBefore + qty)
                {
                    error = "The item left the hero but the bag's count is " + bagAfter + " (expected " + (bagBefore + qty) + "). Check the bag on the Shared Screen";
                    Plugin.Log?.LogWarning($"{Prefix} WARNING: {error}");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = "The game reported an error: " + Describe(e);
                LogErrorOnce("TryUnequipToBag", error);
                return false;
            }
        }

        /// <summary>
        /// The event the native drag-and-drop raises after an item changes inventory (the hero ribbon, the slot
        /// counter and the inventory screen listen to it), plus the game's own "refresh the bag window" call
        /// when that window is open. Failures here never undo the move.
        /// </summary>
        private static void Raise(ItemDefinition def, ItemInventory from, ItemInventory to)
        {
            try { EventInventoryItemSwapped.Trigger(def, from, to); }
            catch (Exception e) { LogErrorOnce("raise.swapped", Describe(e)); }
            try
            {
                if (SingletonMonoBehaviour<CommonUiBhv>.HasInstance(false))
                {
                    CommonUiBhv ui = SingletonMonoBehaviour<CommonUiBhv>.Instance;
                    if (ui.IsInventoryActive) ui.TryRefreshPlayerInventory();
                }
            }
            catch (Exception e) { LogErrorOnce("raise.refresh", Describe(e)); }
        }

        private static bool FindPartyHero(uint heroId, out ActorInstance actor, out string error)
        {
            actor = null;
            error = null;
            if (!Singleton<GameTypeMgr>.HasInstance()) { error = "No expedition is running"; return false; }
            RosterManager roster = Singleton<GameTypeMgr>.Instance.RosterManager;
            IReadOnlyList<ActorInstance> party = roster?.GetPartyActors();
            for (int i = 0; party != null && i < party.Count; i++)
                if (party[i] != null && party[i].ActorGuid == heroId) { actor = party[i]; break; }
            if (actor == null) { error = "That hero is not in the party"; return false; }
            if (!actor.IsLiving) { error = "That hero is dead"; actor = null; return false; }
            return true;
        }

        private static bool FindBagItem(PlayerItemInventory bag, string key, out int index, out ItemDefinition def, out string error)
        {
            index = -1;
            def = null;
            error = null;
            if (bag == null) { error = "There is no bag right now"; return false; }
            int colon = key == null ? -1 : key.IndexOf(':');
            if (colon <= 0 || colon == key.Length - 1 || !int.TryParse(key.Substring(0, colon), out index) || index < 0)
            {
                error = "That is not a bag item";
                return false;
            }
            string id = key.Substring(colon + 1);
            IReadOnlyItemInstance item = index < bag.GetNumberOfTotalSlots() ? bag.GetItemOrDefault(index, null) : null;
            def = ItemUtils.IsValid(item) ? item.GetItemDefinition() : null;
            if (def == null || def.m_id != id)
            {
                def = null;
                error = "That item is no longer in that bag slot. Try again";
                return false;
            }
            return true;
        }

        // ================================================================ startup check

        /// <summary>Looks up, by name, every game member this file binds to and logs the result once. Reads names only.</summary>
        public static void RunHookCheck(Action<string> info, Action<string> warn)
        {
            int ok = 0;
            var missing = new List<string>();
            void Check(Type t, params string[] members)
            {
                foreach (string m in members)
                {
                    try
                    {
                        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                        var found = t.GetMember(m, all);
                        if (found != null && found.Length > 0) ok++; else missing.Add(t.Name + "." + m);
                    }
                    catch (Exception e) { missing.Add(t.Name + "." + m + " (" + e.GetType().Name + ")"); }
                }
            }
            try
            {
                Check(typeof(Singleton<GameTypeMgr>), "HasInstance", "Instance");
                Check(typeof(GameTypeMgr), "IsGameTypeStarted", "CurrentGameType", "RosterManager", "PlayerInventory");
                Check(typeof(GameType), "KINGDOM");
                Check(typeof(GameModeMgr), "CurrentMode");
                Check(typeof(GameModeType), "COMBAT", "DRIVING", "INN");
                Check(typeof(CombatBhv), "CurrentBattleState");
                Check(typeof(BattleState), "INACTIVE");
                Check(typeof(CommonUiBhv), "IsStoryScreenActive", "IsInnStorageActive", "IsInnHeroReplacementScreenActive", "IsInventoryActive", "TryRefreshPlayerInventory");
                Check(typeof(RosterManager), "GetPartyActors");
                Check(typeof(ActorInstance), "ActorGuid", "ActorDataId", "ActorName", "IsLiving", "TeamPosition", "HpRounded", "CurrentHpMax", "GetIsStressEnabled", "Stress",
                    "ActorDataPath", "ActorDataClass", "GetClampedStatValue", "GetSubstatKeys", "HasEnabledQuirkContainer", "QuirkContainer",
                    "GetUnlockedCharacterSheetCombatSkillIds", "GetEquippedCharacterSheetCombatSkillIds", "GetUpgradedCombatSkillIds", "GetCombatSkillInstance",
                    "GetCombatSkillEquipped", "SetCombatSkillEquipped", "GetTrinketInventory", "GetCombatSkillInventory", "AddCombatSkillInventoryItem");
                Check(typeof(ActorDataClass), "m_EquippedCombatSkillLimit", "m_LocalizationGender");
                Check(typeof(ActorDescription), "GetClassName", "GetRelationshipChancesString");
                Check(typeof(GameTypeMgr), "AffinityManager");
                Check(typeof(AffinityManager), "GetConnection");
                Check(typeof(AffinityConnection), "GetCurrentRelationship", "GetAffinityLeaningLevel", "GetLeaning", "GetLeaningMax");
                Check(typeof(AffinityRelationshipDefinition), "m_Tags");
                Check(typeof(AffinityRelationshipDescription), "GetName");
                Check(typeof(AffinityLeaningLevelDefinition), "RelationshipTagChances");
                Check(typeof(ActorPathDescription), "GetNameString");
                Check(typeof(ActorStatType), "SPEED", "RESISTANCE");
                Check(typeof(QuirkContainer), "GetInstances");
                Check(typeof(QuirkInstance), "Definition", "IsHidden");
                Check(typeof(QuirkDefinition), "Id", "IsPositive");
                Check(typeof(QuirkDescription), "GetNameString", "GetDescriptionString");
                Check(typeof(SkillInstance), "GetCanChangeEquip", "GetIsUpgraded");
                Check(typeof(SkillDescription), "GetNameText", "GetResultStringsByTargetType");
                Check(typeof(Library<string, ActorDataSkill>), "TryGetLibraryElement");
                Check(typeof(ItemInventory), "GetItems", "GetItemOrDefault", "GetNumberOfTotalSlots", "GetNumberOfEmptySlots", "GetNumberOfFilledSlots", "InventoryLimit",
                    "GetItemQty", "GetPossibleQtyToAdd", "CanAdd", "TakeItemQty", "AddItems", "FindIndex", "GetIsItemEquipType");
                Check(typeof(TrinketItemInventory), "GetCanEquip");
                Check(typeof(CombatItemInventory), "GetCanEquip");
                Check(typeof(IReadOnlyItemInstance), "GetItemDefinition", "GetQty", "Is");
                Check(typeof(ItemDefinition), "m_id", "m_type", "m_IsUnequipInvalid", "IsUsedInCombat");
                Check(typeof(ItemType), "TRINKET", "COMBAT", "REST", "STAGE_COACH_UPGRADE", "CURRENCY");
                Check(typeof(ItemDescription), "GetTitle", "GetDescription");
                Check(typeof(ItemUtils), "IsValid");
                Check(typeof(EventInventoryItemSwapped), "Trigger");
            }
            catch (Exception e)
            {
                warn("hook check FAILED to run: " + Describe(e) + " (a game type this plugin was built against is gone; rebuild against this game version)");
                return;
            }
            if (missing.Count == 0) info($"hook check OK ({ok} items)");
            else warn($"hook check: {ok} OK, {missing.Count} MISSING: {string.Join(", ", missing)}");
        }

        // ================================================================ small helpers

        private static readonly Regex s_spriteTag = new Regex("<sprite[^>]*?name=\"?([^\">\\s]+)\"?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex s_anyTag = new Regex("<[^<>]{1,200}>", RegexOptions.Compiled);
        private static readonly Regex s_space = new Regex("\\s+", RegexOptions.Compiled);

        /// <summary>Game text to plain text: picture tags become [name], other markup goes, whitespace collapses, length is capped.</summary>
        internal static string Plain(string text, int max = MaxTextLength)
        {
            if (string.IsNullOrEmpty(text)) return "";
            // The phone shows "[token_block]" as the game's picture of that name, so ask for it.
            foreach (Match m in s_spriteTag.Matches(text)) IconHarvester.RequestUi(new[] { m.Groups[1].Value.ToLowerInvariant() });
            string t = s_spriteTag.Replace(text, " [$1] ");
            t = s_anyTag.Replace(t, " ");
            t = s_space.Replace(t, " ").Trim();
            return Limit(t, max);
        }

        /// <summary>The same with the game's line breaks kept, for descriptions. A list the game wraps after a comma stays one line.</summary>
        internal static string PlainLines(string text, int max = MaxTextLength)
        {
            var sb = new StringBuilder();
            foreach (string line in Lines(Regex.Replace(text ?? "", ",[ \\t\\r]*\\n", ", "))) sb.Append(sb.Length > 0 ? "\n" : "").Append(line);
            return Limit(sb.ToString(), max);
        }

        private static string Limit(string t, int max)
        {
            if (t == null) return "";
            if (t.Length <= max) return t;
            t = t.Substring(0, Math.Max(0, max - 3));
            int open = t.LastIndexOf('['); // never half a picture's name
            if (open > t.LastIndexOf(']')) t = t.Substring(0, open);
            return t.TrimEnd() + "...";
        }

        private static int Whole(float v) => (int)Math.Round(v);

        private static string Number(float v)
        {
            return Math.Round(v, 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Fallback only, used when the game gave no wording: values up to 1.5 are taken to be fractions.</summary>
        private static string Percent(float v)
        {
            double p = Math.Abs(v) <= 1.5f ? v * 100.0 : v;
            return Math.Round(p).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        private static string Title(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string t = key.Replace('_', ' ').Trim();
            return t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        private static void Remember(Dictionary<string, string> cache, string key, string value)
        {
            if (cache.Count > MaxCacheEntries) cache.Clear();
            cache[key] = value;
        }

        private static HashSet<string> ToSet(IReadOnlyList<string> list)
        {
            var set = new HashSet<string>();
            for (int i = 0; list != null && i < list.Count; i++) if (list[i] != null) set.Add(list[i]);
            return set;
        }

        private static void Soft(PartySnapshot s, string what, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                string msg = what + ": " + Describe(e);
                s.Warnings.Add(msg);
                LogErrorOnce("read." + what, msg);
            }
        }

        private static void Quiet(Action read)
        {
            try { read(); }
            catch (Exception e) { LogErrorOnce("quiet", Describe(e)); }
        }

        private static string Describe(Exception e)
        {
            string where = null;
            try { where = e.TargetSite != null ? e.TargetSite.DeclaringType?.Name + "." + e.TargetSite.Name : null; } catch { }
            return e.GetType().Name + ": " + e.Message + (where != null ? " @ " + where : "");
        }

        private static void LogErrorOnce(string key, string message)
        {
            if (!s_loggedErrors.Add(key + "|" + message)) return;
            if (s_loggedErrors.Count > 200) return; // keep the log bounded if something goes badly wrong
            Plugin.Log?.LogWarning($"{Prefix} error (logged once) in {key}: {message}");
        }
    }
}
