using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Web;

namespace WebHostHarness
{
    /// <summary>
    /// --serve-v3: the real MiniServer + real CoopHub + real rules Session, wired the way CoopBridge wires them,
    /// serving the real embedded page, with a scripted game instead of Darkest Dungeon II. For proving the real
    /// page and the real server work together outside the game (tools/integration-smoke/run_smoke.py).
    ///
    ///   --serve-v3 [--port N] [--auto-accept] [--legacy-off] [--fight-after S] [--verbose]
    ///              [--journey] [--host-votes agree|differ|decline|never] [--host-delay MS]
    ///
    /// --journey adds the scripted road for group decisions (ServeJourney.cs): after the first fight a fork, then an
    /// encounter, the Inn and the setting-out screen; the pretend host answers a moment after the guest
    /// (--host-votes, default agree; --host-delay, default 800 ms). Without --journey nothing about decisions is sent.
    ///
    /// Prints exactly one line "JOIN &lt;link&gt;". Commands on standard
    /// input, one per line: fight, endfight, drop (cut every connection, like a network drop), quit; with --journey
    /// also: journey road|fork|node|inn|embark|lair, hostvotes agree|differ|decline|never, and
    /// hostclick &lt;Kind&gt; [option] (the host clicks one of the game's own controls, e.g. "hostclick Fork 2").
    /// </summary>
    internal static partial class Program
    {
        /// <summary>
        /// A small fight and a small party, with no game behind them. Everything runs on the pump thread (the
        /// stand-in for Unity's main thread): the hub calls in from Pump, <see cref="Tick"/> is called between pumps.
        /// </summary>
        private sealed class ScriptedGame : IGameCombat, IGameParty
        {
            private const int HeroTeam = 0, EnemyTeam = 1;
            private const int ActMs = 500, EnemyThinkMs = 700, HostThinkMs = 1200;

            private sealed class Skill
            {
                public string Id, Name, Desc;
                /// <summary>"foe" (enemy ranks From..To, 1-based), "ally" (any living hero), "self".</summary>
                public string Aim;
                public int From, To, Power;
                public bool Equipped, Mastered, Locked;
            }

            private sealed class Item
            {
                public string Id, Name, Desc, Kind;
                public int Qty = 1;
                /// <summary>Null = every hero.</summary>
                public uint[] Only;
            }

            private sealed class Unit
            {
                public uint Id;
                public string DataId, Name, Cls, Path;
                public bool Hero, Alive = true;
                public int Rank, Hp, HpMax, Stress;
                public List<Skill> Skills = new List<Skill>();
                public Item[] Trinkets = new Item[2];
                public Item Combat;
            }

            private readonly IClock _clock;
            private readonly Action<string> _log;
            private readonly List<Unit> _heroes = new List<Unit>();
            private readonly List<Unit> _enemies = new List<Unit>();
            private readonly List<Item> _bag = new List<Item>();
            private const int BagSlots = 12;

            private bool _fight;
            private int _round, _turn, _index;
            private List<uint> _order = new List<uint>();
            private string _phase = "none";       // select | acting | enemy
            private long _phaseUntil;
            private Action _pending;

            /// <summary>True for heroes nobody at a controller plays: the "host" plays them by itself after a moment.</summary>
            public Func<uint, bool> HostPlays = id => true;
            public bool InFight { get { return _fight; } }
            public uint[] HeroIds { get { return _heroes.Select(h => h.Id).ToArray(); } }

            public ScriptedGame(IClock clock, Action<string> log)
            {
                _clock = clock;
                _log = log;
                Unit vann = Hero(101, "highwayman", "Vann", "Highwayman", "Sharpshot", 1, 35);
                vann.Skills.Add(new Skill { Id = "hwm_wicked_slice", Name = "Wicked Slice", Desc = "Melee. Hits enemy ranks 1-2.", Aim = "foe", From = 1, To = 2, Power = 6, Equipped = true, Mastered = true });
                vann.Skills.Add(new Skill { Id = "hwm_pistol_shot", Name = "Pistol Shot", Desc = "Ranged. Hits enemy ranks 2-4.", Aim = "foe", From = 2, To = 4, Power = 5, Equipped = true });
                vann.Skills.Add(new Skill { Id = "hwm_take_aim", Name = "Take Aim", Desc = "Self. Gain crit and dodge.", Aim = "self", Equipped = true });
                vann.Skills.Add(new Skill { Id = "hwm_duelists_advance", Name = "Duelist's Advance", Desc = "Self. Gain riposte.", Aim = "self", Equipped = true });
                vann.Skills.Add(new Skill { Id = "hwm_grapeshot", Name = "Grapeshot Blast", Desc = "Ranged. Hits enemy ranks 1-3.", Aim = "foe", From = 1, To = 3, Power = 4 });
                vann.Skills.Add(new Skill { Id = "hwm_tracking_shot", Name = "Tracking Shot", Desc = "Ranged. Removes dodge.", Aim = "foe", From = 1, To = 4, Power = 3 });
                vann.Skills.Add(new Skill { Id = "hwm_double_tap", Name = "Double Tap", Desc = "Not learned yet.", Aim = "foe", From = 1, To = 4, Power = 9, Locked = true });
                vann.Trinkets[0] = new Item { Id = "trinket_lucky_coin", Name = "Lucky Coin", Desc = "+5% crit chance.", Kind = "trinket" };

                Unit odile = Hero(102, "plague_doctor", "Odile", "Plague Doctor", "Alchemist", 2, 28);
                odile.Hp = 22; odile.Stress = 3;
                odile.Skills.Add(new Skill { Id = "pd_noxious_blast", Name = "Noxious Blast", Desc = "Ranged. Applies blight.", Aim = "foe", From = 1, To = 3, Power = 5, Equipped = true });
                odile.Skills.Add(new Skill { Id = "pd_blinding_gas", Name = "Blinding Gas", Desc = "Ranged. Blinds enemy ranks 3-4.", Aim = "foe", From = 3, To = 4, Power = 2, Equipped = true });
                odile.Skills.Add(new Skill { Id = "pd_battlefield_medicine", Name = "Battlefield Medicine", Desc = "Heal an ally.", Aim = "ally", Power = 5, Equipped = true });
                odile.Skills.Add(new Skill { Id = "pd_incision", Name = "Incision", Desc = "Melee. Applies bleed.", Aim = "foe", From = 1, To = 2, Power = 5, Equipped = true });
                odile.Skills.Add(new Skill { Id = "pd_ounce_of_prevention", Name = "Ounce of Prevention", Desc = "Self. Party gains resistances.", Aim = "self", Equipped = true });
                odile.Skills.Add(new Skill { Id = "pd_plague_grenade", Name = "Plague Grenade", Desc = "Ranged. Blights enemy ranks 3-4.", Aim = "foe", From = 3, To = 4, Power = 4 });
                odile.Trinkets[0] = new Item { Id = "trinket_bloodied_bandage", Name = "Bloodied Bandage", Desc = "+10% healing done.", Kind = "trinket" };
                odile.Trinkets[1] = new Item { Id = "trinket_old_compass", Name = "Old Compass", Desc = "+1 speed.", Kind = "trinket" };
                odile.Combat = new Item { Id = "combat_healing_salve", Name = "Healing Salve", Desc = "Heal 25% of max HP.", Kind = "combat" };

                Unit garrick = Hero(103, "man_at_arms", "Garrick", "Man-at-Arms", "Bulwark", 0, 44);
                garrick.Skills.Add(new Skill { Id = "maa_crush", Name = "Crush", Desc = "Melee. Heavy hit.", Aim = "foe", From = 1, To = 2, Power = 7, Equipped = true });
                garrick.Skills.Add(new Skill { Id = "maa_defender", Name = "Defender", Desc = "Guard an ally.", Aim = "ally", Equipped = true });
                garrick.Trinkets[0] = new Item { Id = "trinket_iron_ring", Name = "Iron Ring", Desc = "+1 block at the start of a fight.", Kind = "trinket" };

                Unit maud = Hero(104, "vestal", "Sister Maud", "Vestal", "Confessor", 3, 30);
                maud.Skills.Add(new Skill { Id = "ves_judgement", Name = "Judgement", Desc = "Ranged. Holy damage.", Aim = "foe", From = 1, To = 4, Power = 4, Equipped = true });
                maud.Skills.Add(new Skill { Id = "ves_divine_grace", Name = "Divine Grace", Desc = "Heal an ally.", Aim = "ally", Power = 6, Equipped = true });

                _bag.Add(new Item { Id = "trinket_sharpening_stone", Name = "Sharpening Stone", Desc = "+10% damage with melee skills.", Kind = "trinket" });
                _bag.Add(new Item { Id = "trinket_rosary", Name = "Vestal's Rosary", Desc = "Vestal only. +15% healing done.", Kind = "trinket", Only = new uint[] { 104 } });
                _bag.Add(new Item { Id = "combat_laudanum", Name = "Laudanum", Desc = "Removes horror. Reduces stress by 1.", Kind = "combat", Qty = 2 });
                _bag.Add(new Item { Id = "inn_whiskey", Name = "Whiskey", Desc = "Inn item. Reduces stress.", Kind = "inn" });
                // The two things the pretend Inn (tests/Bridge/ScriptedInn.cs) also lists, so the bag can lead to their rooms:
                // "4:lute" has the Inn's own key; the crate has another slot than the Inn says, so it is found by name.
                _bag.Add(new Item { Id = "lute", Name = "Lute Song", Desc = "Both heroes: +2 affinity.", Kind = "inn" });
                _bag.Add(new Item { Id = "crate", Name = "Iron Crate", Desc = "+2 cargo slots.", Kind = "stagecoach" });
            }

            private Unit Hero(uint id, string dataId, string name, string cls, string path, int rank, int hp)
            {
                var u = new Unit { Id = id, DataId = dataId, Name = name, Cls = cls, Path = path, Hero = true, Rank = rank, Hp = hp, HpMax = hp };
                _heroes.Add(u);
                return u;
            }

            private Unit Find(uint id) { return _heroes.Find(u => u.Id == id) ?? _enemies.Find(u => u.Id == id); }
            private Unit Current { get { return _fight && _index < _order.Count ? Find(_order[_index]) : null; } }

            // ------------------------------------------------------------ the fight

            public void StartFight()
            {
                if (_fight) return;
                _enemies.Clear();
                _enemies.Add(new Unit { Id = 201, DataId = "lost_soul", Name = "Lost Soul", Cls = "Lost Soul", Rank = 0, Hp = 13, HpMax = 13 });
                _enemies.Add(new Unit { Id = 202, DataId = "cultist_brawler", Name = "Cultist Brawler", Cls = "Cultist Brawler", Rank = 1, Hp = 22, HpMax = 22 });
                _enemies.Add(new Unit { Id = 203, DataId = "bone_archer", Name = "Bone Archer", Cls = "Bone Archer", Rank = 2, Hp = 15, HpMax = 15 });
                _fight = true;
                _round = 1; _turn = 0;
                _order = new List<uint> { 101, 201, 103, 102, 202, 104, 203 };
                _index = -1;
                _log("game: a fight starts");
                Advance();
            }

            public void EndFight(string why)
            {
                if (!_fight) return;
                _fight = false;
                _phase = "none";
                _pending = null;
                _enemies.Clear();
                _log("game: the fight is over (" + why + ")");
            }

            /// <summary>Moves the script along. Call between hub pumps.</summary>
            public void Tick()
            {
                if (!_fight) return;
                long now = _clock.NowMs;
                Unit cur = Current;
                if (_phase == "select" && cur != null && HostPlays(cur.Id) && now >= _phaseUntil)
                {
                    // Nobody at a controller owns this hero: the host "clicks" in the game itself.
                    Unit foe = _enemies.Where(e => e.Alive).OrderBy(e => e.Rank).FirstOrDefault();
                    Begin(() => { if (foe != null) Hit(cur, foe, 5); });
                }
                else if ((_phase == "acting" || _phase == "enemy") && now >= _phaseUntil)
                {
                    if (_phase == "enemy")
                    {
                        Unit target = _heroes.Where(h => h.Alive).OrderBy(h => (h.Id * 7 + (uint)_turn) % 5).First();
                        target.Hp = Math.Max(1, target.Hp - 3);
                        target.Stress = Math.Min(10, target.Stress + 1);
                        _log("game: " + cur.Name + " hits " + target.Name + " for 3");
                    }
                    else if (_pending != null) _pending();
                    _pending = null;
                    Advance();
                }
            }

            private void Begin(Action effect)
            {
                _pending = effect;
                _phase = "acting";
                _phaseUntil = _clock.NowMs + ActMs;
            }

            private void Hit(Unit by, Unit target, int power)
            {
                target.Hp = Math.Max(0, target.Hp - power);
                _log("game: " + by.Name + " hits " + target.Name + " for " + power + (target.Hp == 0 ? " (slain)" : ""));
                if (target.Hp > 0) return;
                target.Alive = false;
                int rank = 0;
                foreach (Unit e in _enemies.Where(e => e.Alive).OrderBy(e => e.Rank)) e.Rank = rank++;
            }

            private void Advance()
            {
                if (!_enemies.Any(e => e.Alive)) { EndFight("every enemy is down"); return; }
                for (int guard = 0; guard < 32; guard++)
                {
                    _index++;
                    if (_index >= _order.Count) { _index = 0; _round++; }
                    Unit u = Find(_order[_index]);
                    if (u == null || !u.Alive) continue;
                    _turn++;
                    _phase = u.Hero ? "select" : "enemy";
                    _phaseUntil = _clock.NowMs + (u.Hero ? HostThinkMs : EnemyThinkMs);
                    return;
                }
                EndFight("nobody left to act");
            }

            private List<uint> TargetsOf(Unit hero, Skill k)
            {
                if (k.Aim == "self") return new List<uint> { hero.Id };
                if (k.Aim == "ally") return _heroes.Where(h => h.Alive).Select(h => h.Id).ToList();
                return _enemies.Where(e => e.Alive && e.Rank + 1 >= k.From && e.Rank + 1 <= k.To).Select(e => e.Id).ToList();
            }

            public bool TryReadSnapshot(out CombatSnapshot snap, out string error)
            {
                error = null;
                snap = new CombatSnapshot { InCombat = _fight, GameMode = _fight ? "Combat" : "Road", IsBattleRunning = _fight };
                if (!_fight) return true;
                Unit cur = Current;
                bool select = _phase == "select" && cur != null && cur.Hero;
                snap.BattleState = select ? "SelectSkill" : "Presenting";
                snap.IsSelectState = select;
                snap.IsPresenting = !select;
                snap.Round = _round;
                snap.Turn = _turn;
                snap.CurrentActorId = cur == null ? 0 : cur.Id;
                snap.CurrentActorIsPlayerControlled = select;
                foreach (Unit u in _heroes.Concat(_enemies))
                    snap.Actors.Add(new ActorSnapshot
                    {
                        Id = u.Id, DataId = u.DataId, ClassName = u.Cls, Name = u.Name, Team = u.Hero ? HeroTeam : EnemyTeam, Position = u.Rank, Rank = u.Rank, Size = u.Name == "Bone Archer" ? 2 : 1,
                        Alive = u.Alive, Hp = u.Hp, HpMax = u.HpMax, Stress = u.Hero ? u.Stress : (float?)null, InParty = u.Hero, Controller = u.Hero ? "INPUT" : "AI"
                    });
                foreach (uint id in _order) { Unit u = Find(id); if (u != null && u.Alive) snap.TurnOrderIds.Add(id); }
                if (!select) return true;
                foreach (Skill k in cur.Skills.Where(k => k.Equipped))
                    snap.Skills.Add(new SkillSnapshot { SkillId = k.Id, DisplayName = k.Name, Valid = true, Validity = "VALID", TargetIds = TargetsOf(cur, k) });
                snap.Skills.Add(new SkillSnapshot { SkillId = "move", DisplayName = "Move", Valid = true, Validity = "VALID", IsMove = true,
                    TargetIds = _heroes.Where(h => h.Alive && h.Id != cur.Id).Select(h => h.Id).ToList() });
                if (cur.Combat != null)
                    snap.Skills.Add(new SkillSnapshot { SkillId = cur.Combat.Id, DisplayName = cur.Combat.Name, Valid = true, Validity = "VALID", IsCombatItem = true,
                        TargetIds = _heroes.Where(h => h.Alive).Select(h => h.Id).ToList() });
                snap.Skills.Add(new SkillSnapshot { SkillId = "pass", DisplayName = "Pass", Valid = true, Validity = "VALID", IsPass = true, TargetIds = new List<uint> { cur.Id } });
                return true;
            }

            public bool TryUseSkill(uint actor, string skill, uint target, out string error)
            {
                Unit cur = Current, to = Find(target);
                if (cur == null || cur.Id != actor || _phase != "select") { error = "it is not that hero's turn"; return false; }
                if (to == null) { error = "no such target"; return false; }
                if (skill == "move")
                {
                    if (!to.Hero || !to.Alive || to.Id == cur.Id) { error = "cannot move there"; return false; }
                    Begin(() => { int r = cur.Rank; cur.Rank = to.Rank; to.Rank = r; _log("game: " + cur.Name + " swaps places with " + to.Name); });
                }
                else if (cur.Combat != null && skill == cur.Combat.Id)
                {
                    if (!to.Hero || !to.Alive) { error = "cannot use that there"; return false; }
                    Begin(() => { to.Hp = Math.Min(to.HpMax, to.Hp + 7); cur.Combat = null; _log("game: " + cur.Name + " uses an item on " + to.Name); });
                }
                else
                {
                    Skill k = cur.Skills.Find(x => x.Id == skill && x.Equipped);
                    if (k == null || !TargetsOf(cur, k).Contains(target)) { error = "that skill cannot be used on that target"; return false; }
                    if (k.Aim == "foe") Begin(() => Hit(cur, to, k.Power));
                    else Begin(() => { to.Hp = Math.Min(to.HpMax, to.Hp + k.Power); _log("game: " + cur.Name + " uses " + k.Name + " on " + to.Name); });
                }
                error = null;
                return true;
            }

            public bool TryPass(uint actor, out string error)
            {
                Unit cur = Current;
                if (cur == null || cur.Id != actor || _phase != "select") { error = "it is not that hero's turn"; return false; }
                Begin(() => _log("game: " + cur.Name + " passes"));
                error = null;
                return true;
            }

            // ------------------------------------------------------------ sheets and the bag

            private static ItemLine Line(Item it, string key, int slot, IEnumerable<uint> usableBy)
            {
                if (it == null) return null;
                var line = new ItemLine { Key = key, Slot = slot, Id = it.Id, Name = it.Name, Description = it.Desc, Kind = it.Kind, Quantity = it.Qty };
                if (usableBy != null) line.UsableBy.AddRange(usableBy);
                return line;
            }

            public bool TryReadParty(out PartySnapshot snap, out string error)
            {
                error = null;
                bool open = !_fight;
                snap = new PartySnapshot { ManageOpen = open, SkillsOpen = open, ItemsOpen = open, ManageWhy = open ? null : "In a fight", GameMode = _fight ? "Combat" : "Road", GameType = "Harness" };
                foreach (Unit u in _heroes)
                {
                    var h = new HeroSheet
                    {
                        Id = u.Id, DataId = u.DataId, Name = u.Name, ClassName = u.Cls, PathName = u.Path, Alive = u.Alive, Position = u.Rank,
                        Hp = u.Hp, HpMax = u.HpMax, Stress = u.Stress, SkillSlots = 5, SkillsEquipped = u.Skills.Count(k => k.Equipped), TrinketSlots = 2, CombatSlots = 1
                    };
                    h.Stats.Add(new StatLine { Key = "speed", Label = "Speed", Value = (3 + u.Id % 5).ToString() });
                    h.Stats.Add(new StatLine { Key = "hp", Label = "Max HP", Value = u.HpMax.ToString() });
                    h.Quirks.Add(new QuirkLine { Id = "hard_noggin", Name = "Hard Noggin", Good = true, Description = "+15% stun resistance." });
                    if (u.Id == 101) h.Quirks.Add(new QuirkLine { Id = "nervous", Name = "Nervous", Good = false, Description = "+10% stress taken." });
                    foreach (Skill k in u.Skills)
                        h.Skills.Add(new SheetSkill { Id = k.Id, Name = k.Name, Equipped = k.Equipped, Mastered = k.Mastered, Locked = k.Locked, Description = k.Desc });
                    for (int i = 0; i < u.Trinkets.Length; i++) h.Trinkets.Add(Line(u.Trinkets[i], u.Trinkets[i] == null ? null : "t" + i + ":" + u.Trinkets[i].Id, i, null));
                    h.CombatItems.Add(Line(u.Combat, u.Combat == null ? null : "c0:" + u.Combat.Id, 0, null));
                    snap.Heroes.Add(h);
                }
                snap.Bag.Capacity = BagSlots;
                snap.Bag.Used = _bag.Count;
                for (int i = 0; i < _bag.Count; i++)
                {
                    Item it = _bag[i];
                    bool wearable = it.Kind == "trinket" || it.Kind == "combat";
                    snap.Bag.Items.Add(Line(it, i + ":" + it.Id, i, wearable ? _heroes.Where(h => h.Alive && (it.Only == null || it.Only.Contains(h.Id))).Select(h => h.Id) : null));
                }
                snap.Bag.Currencies.Add(new CurrencyLine { Id = "relics", Name = "Relics", Amount = 34 });
                snap.Bag.Currencies.Add(new CurrencyLine { Id = "baubles", Name = "Baubles", Amount = 120 });
                return true;
            }

            public bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error)
            {
                Unit u = _heroes.Find(h => h.Id == heroId);
                Skill k = u == null ? null : u.Skills.Find(x => x.Id == skillId);
                if (_fight) { error = "not during a fight"; return false; }
                if (k == null) { error = "no such skill"; return false; }
                if (k.Locked) { error = "that skill is locked"; return false; }
                if (k.Equipped == equipped) { error = equipped ? "already equipped" : "not equipped"; return false; }
                if (equipped && u.Skills.Count(x => x.Equipped) >= 5) { error = "no free skill slot"; return false; }
                k.Equipped = equipped;
                error = null;
                return true;
            }

            private bool ToBag(Item it)
            {
                Item stack = _bag.Find(b => b.Id == it.Id);
                if (stack != null) { stack.Qty++; return true; }
                if (_bag.Count >= BagSlots) return false;
                it.Qty = 1;
                _bag.Add(it);
                return true;
            }

            public bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error)
            {
                Unit u = _heroes.Find(h => h.Id == heroId);
                int index = -1;
                for (int i = 0; i < _bag.Count; i++) if (i + ":" + _bag[i].Id == bagKey) index = i;
                if (_fight) { error = "not during a fight"; return false; }
                if (u == null || index < 0) { error = "that item is not in the bag"; return false; }
                Item it = _bag[index];
                if ((it.Kind != "trinket" && it.Kind != "combat") || (it.Only != null && !it.Only.Contains(heroId))) { error = u.Name + " cannot use that"; return false; }
                Item old;
                if (it.Kind == "combat") old = u.Combat;
                else
                {
                    if (slot == null) slot = Array.IndexOf(u.Trinkets, null);
                    if (slot < 0 || slot >= u.Trinkets.Length) { error = "no free trinket slot"; return false; }
                    old = u.Trinkets[slot.Value];
                }
                var one = new Item { Id = it.Id, Name = it.Name, Desc = it.Desc, Kind = it.Kind, Only = it.Only };
                if (--it.Qty <= 0) _bag.RemoveAt(index);
                if (old != null && !ToBag(old)) { ToBag(one); error = "the bag is full"; return false; }
                if (it.Kind == "combat") u.Combat = one; else u.Trinkets[slot.Value] = one;
                error = null;
                return true;
            }

            public bool TryUnequipToBag(uint heroId, string what, int slot, out string error)
            {
                Unit u = _heroes.Find(h => h.Id == heroId);
                if (_fight) { error = "not during a fight"; return false; }
                if (u == null || (what != "combat" && (what != "trinket" || slot < 0 || slot >= u.Trinkets.Length))) { error = "no such slot"; return false; }
                Item old = what == "combat" ? u.Combat : u.Trinkets[slot];
                if (old == null) { error = "that slot is empty"; return false; }
                if (!ToBag(old)) { error = "the bag is full"; return false; }
                if (what == "combat") u.Combat = null; else u.Trinkets[slot] = null;
                error = null;
                return true;
            }
        }

        private static string Arg(List<string> a, string name)
        {
            int i = a.IndexOf(name);
            return i >= 0 && i + 1 < a.Count ? a[i + 1] : null;
        }

        private static int ServeV3(List<string> a)
        {
            int port = 26953, fightAfter = 20;
            if (Arg(a, "--port") != null) int.TryParse(Arg(a, "--port"), out port);
            if (Arg(a, "--fight-after") != null) int.TryParse(Arg(a, "--fight-after"), out fightAfter);
            bool autoAccept = a.Contains("--auto-accept"), legacyOff = a.Contains("--legacy-off");

            var page = ExperimentSession.LoadPage(typeof(Program).Assembly);
            if (page == null) { Console.WriteLine("page resource missing"); return 1; }

            var clock = new StopwatchClock();
            var session = new Session(new CryptoRandom(), clock);
            session.CreateHostSeat("Host");
            Action<string> log = s => { if (_verbose) Console.WriteLine("    " + s); };
            MiniServer server;
#pragma warning disable CS0618 // without --legacy-off the old token constructor is used on purpose, to show a version 1 link still being served
            server = legacyOff ? new MiniServer(page, s => log("web: " + s)) : new MiniServer(page, session.SessionToken, s => log("web: " + s));
#pragma warning restore CS0618
            server.ExtraGet = new DiceAssets(typeof(Program).Assembly).Get;
            var game = new ScriptedGame(clock, log);
            ScriptedJourney journey = a.Contains("--journey") ? new ScriptedJourney(clock, log) : null;
            var host = new ScriptedHost();
            if (Arg(a, "--host-votes") != null) host.Mode = Arg(a, "--host-votes");
            if (Arg(a, "--host-delay") != null) int.TryParse(Arg(a, "--host-delay"), out host.DelayMs);
            var hub = new CoopHub(session, clock, game, new ServerTransport(server), s => log("hub: " + s), null, game, journey);
            if (journey != null) journey.Retreat = () => game.EndFight("the party retreated");
            HubServerLink.Wire(hub, server);          // exactly as CoopBridge does
            // Screen share (docs/screen-share.md): the host's share page, as CoopBridge serves it. --share-test-picture lets
            // the share page's test picture through the "only the game window" check (there is no game window here).
            server.SharePage = ExperimentSession.LoadResource(typeof(Program).Assembly, "Web.page.share.html");
            hub.AllowTestPicture = a.Contains("--share-test-picture");
            foreach (var c in NetInfo.FindLanAddresses(new List<string>())) { hub.LanAddress = c.Address; break; }
            if (legacyOff) hub.AllowLegacyToken = false;
            hub.Detail = new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedDetail(game);
            var map = new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedMap();
            if (journey != null) hub.Map = new Dd2CouchCoopPlus.Plugin.Coop.Decisions.MapFeed(map);
            if (Arg(a, "--camp") != null) hub.Camp = new CampFeed(new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedCamp { Now = Arg(a, "--camp") }, session, log);
            if (Arg(a, "--inn") != null) hub.Inn = new InnFeed(new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedInn { At = Arg(a, "--inn") }, session, () => new Random().Next(1, 21));
            var loot = new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedLoot();
            if (Arg(a, "--loot") == "travelogue") { loot.Items.Clear(); loot.Title = "Travelogue"; loot.Text = "The story so far is on the Shared Screen."; }
            if (a.Contains("--loot")) hub.Loot = new LootFeed(loot, session);
            if (Arg(a, "--host-points") != null) hub.HostPointer = () => Arg(a, "--host-points");
            hub.Pc = new PcRemote(new Dd2CouchCoopPlus.Plugin.Coop.Testing.LogPc(log)) { GuestsMay = a.Contains("--guests-drive") };
            hub.TogglePanel = () => log("panel toggled");
            game.HostPlays = id => session.OwnerOf(id) == Session.HostSeat;

            try { server.Start(port); }
            catch (Exception e) { Console.WriteLine("could not listen on port " + port + ": " + e.Message); return 1; }

            bool running = true;
            var firstSeen = new Dictionary<int, long>();
            long fightAt = fightAfter > 0 ? clock.NowMs + fightAfter * 1000L : long.MaxValue;
            var pump = new Thread(() =>
            {
                while (running)
                {
                    try
                    {
                        Action job;
                        while (HubJobs.TryDequeue(out job)) job();
                        if (clock.NowMs >= fightAt) { fightAt = long.MaxValue; game.StartFight(); hub.RequestPoll(); }
                        bool was = game.InFight;
                        game.Tick();
                        if (was != game.InFight) hub.RequestPoll();
                        if (journey != null)
                        {
                            if (was && !game.InFight) journey.AfterFight();
                            journey.Tick();
                        }
                        hub.Pump();
                        if (map.Coach.Y < 1200f) { map.Coach.Y += 0.15f; map.Coach.X += 0.07f; } // a coach on its way to the next stop
                        if (journey != null) host.Tick(hub, session, clock, log);
                        if (autoAccept)
                        {
                            foreach (PendingDetail p in hub.GetPendingDetails().ToList())
                            {
                                long seen;
                                if (!firstSeen.TryGetValue(p.Id, out seen)) { firstSeen[p.Id] = clock.NowMs; continue; }
                                if (clock.NowMs - seen < 1000) continue;
                                JoinResult j = a.Contains("--host-phone") ? hub.ClaimHost(p.Id) : hub.ApprovePending(p.Id);
                                log("auto-accept: " + p.Name + " -> " + j.Code + " seat " + j.Seat);
                                if (j.Code == JoinCode.Seated && j.Seat == 2)
                                    foreach (uint hero in game.HeroIds.Take(2)) session.AssignHero(Session.HostSeat, hero, 2);
                            }
                        }
                    }
                    catch (Exception e) { Console.WriteLine("pump error: " + e); }
                    Thread.Sleep(5);
                }
            }) { IsBackground = true, Name = "hub-pump" };
            pump.Start();

            Console.WriteLine("JOIN " + hub.BuildJoinUrl("http://127.0.0.1:" + server.Port));
            Console.WriteLine("SHARE " + hub.BuildShareUrl(server.Port));
            Dd2CouchCoopPlus.Plugin.Remote.RelayLink relay = null;
            if (Arg(a, "--relay") != null)
            {
                relay = new Dd2CouchCoopPlus.Plugin.Remote.RelayLink(Arg(a, "--relay"), Dd2CouchCoopPlus.Plugin.Remote.RelayLink.NewSecret(), server.Port, Dd2CouchCoopPlus.Plugin.Remote.RelayLink.PageId(page), () => hub.KeyId, s => Console.WriteLine("RELAYLOG " + s));
                relay.LinkKeyText = () => hub.KeyText; // typed codes (dd2-62, docs/typed-code.md)
                hub.SetRouteHosts(new Dictionary<string, string> { { relay.Host, CoopHub.HowRelay } }); // was hub.ThroughRelay, removed from the hub in 0b3eab3
                server.SetRemoteAllowList(new[] { relay.Host }, new[] { relay.Origin });
                new Thread(() => relay.Run(CancellationToken.None)) { IsBackground = true }.Start();
                Console.WriteLine("RELAY " + hub.BuildJoinUrl(relay.BaseUrl));
            }
            // Typed codes at this PC's own address (docs/typed-code.md, "Home network"), as CoopBridge wires them.
            var homeCodes = new Dd2CouchCoopPlus.Plugin.Remote.TypedCodeDesk(Dd2CouchCoopPlus.Plugin.Remote.TypedCodeDesk.HomeRoom, () => hub.KeyText, _ => { }, s => Console.WriteLine("CODELOG " + s));
            server.CodeDoor = new CodeDoor(() => homeCodes.Code != null ? homeCodes : relay != null && relay.Linked ? relay.Codes : homeCodes);
            new Thread(() => { while (true) { Thread.Sleep(1000); homeCodes.Tick(); } }) { IsBackground = true, Name = "home-codes" }.Start();
            if (!legacyOff) Console.WriteLine("OLDLINK http://127.0.0.1:" + server.Port + "/?t=" + session.SessionToken);
            foreach (var c in NetInfo.FindLanAddresses(new List<string>()))
                Console.WriteLine("LAN " + hub.BuildJoinUrl("http://" + c.Address + ":" + server.Port));
            Console.WriteLine("READY " + (autoAccept ? "auto-accept on" : "nobody accepts joins (no --auto-accept)") + "; " +
                              (fightAfter > 0 ? "fight starts after " + fightAfter + " s" : "no automatic fight") + "; commands: fight, endfight, drop, quit");

            var done = new ManualResetEventSlim();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; done.Set(); };
            var input = new Thread(() =>
            {
                string line;
                while ((line = Console.ReadLine()) != null)
                {
                    line = line.Trim().ToLowerInvariant();
                    if (line == "quit") break;
                    if (line == "fight") HubJobs.Enqueue(() => { fightAt = long.MaxValue; game.StartFight(); hub.RequestPoll(); Console.WriteLine("OK fight"); });
                    else if (line == "endfight") HubJobs.Enqueue(() => { game.EndFight("console"); hub.RequestPoll(); Console.WriteLine("OK endfight"); });
                    else if (line == "newlink") HubJobs.Enqueue(() => { hub.RotateKey(); Console.WriteLine("NEWJOIN " + hub.BuildJoinUrl("http://127.0.0.1:" + server.Port)); Console.WriteLine("NEWKID " + hub.KeyId); });   // the F8 panel's New Link
                    else if (line == "typedcode" && relay != null) // typed codes (dd2-62): ask the relay, print the code once it is there
                    {
                        relay.Codes.Ask();
                        for (int i = 0; i < 100 && relay.Codes.Code == null && relay.Codes.Waiting; i++) Thread.Sleep(100);
                        Console.WriteLine("TYPEDCODE " + (relay.Codes.Code ?? "none " + relay.Codes.Problem));
                    }
                    else if (line == "homecode") { homeCodes.AskHere(); Console.WriteLine("HOMECODE " + homeCodes.Code); }   // the panel's Code to Type without a relay
                    else if (line == "loot open" || line == "loot close") { bool open = line == "loot open"; HubJobs.Enqueue(() => { loot.Open = open; Console.WriteLine("OK " + (open ? "loot open" : "loot close")); }); }
                    else if (line == "drop") Console.WriteLine("OK drop " + server.DropAll());
                    else if (line == "stopshare") HubJobs.Enqueue(() => Console.WriteLine("OK stopshare " + hub.StopShare()));   // the F8 panel's Stop
                    else if (line == "viewers") HubJobs.Enqueue(() => Console.WriteLine("VIEWERS " + string.Join(",", hub.GetViewers().Select(v => v.Id + ":" + v.Name + ":" + (v.Approved ? "in" : "waiting") + (v.Watching ? ":watching" : "")))));
                    else if (line.StartsWith("removeviewer ")) { int vid; int.TryParse(line.Substring(13).Trim(), out vid); HubJobs.Enqueue(() => Console.WriteLine("OK removeviewer " + hub.RemoveViewer(vid))); }
                    else if (journey != null && line.StartsWith("journey "))
                    {
                        string stage = line.Substring(8).Trim();
                        HubJobs.Enqueue(() => { journey.Go(stage); Console.WriteLine("OK journey " + stage); });
                    }
                    else if (journey != null && line.StartsWith("hostvotes "))
                    {
                        string mode = line.Substring(10).Trim();
                        HubJobs.Enqueue(() => { host.Mode = mode; Console.WriteLine("OK hostvotes " + mode); });
                    }
                    else if (journey != null && line.StartsWith("hostclick "))
                    {
                        string[] parts = line.Substring(10).Trim().Split(' ');
                        // Kind names are case-sensitive in the hub; the console line was lower-cased above.
                        string kind = new[] { "Fork", "NodeOption", "Region", "LeaveInn", "Embark", "Confession", "ConfessionConfirm", "DialogYes", "DialogNo", "Retreat" }
                            .FirstOrDefault(k => k.ToLowerInvariant() == parts[0]) ?? parts[0];
                        string option = parts.Length > 1 ? parts[1] : null;
                        HubJobs.Enqueue(() => Console.WriteLine("OK hostclick " + kind + " -> " + (hub.OnNativeDecision(kind, option) ? "swallowed" : "passed to the game")));
                    }
                    else if (line.Length > 0) Console.WriteLine("? " + line);
                }
                done.Set();   // end of input or "quit"
            }) { IsBackground = true, Name = "console" };
            input.Start();
            done.Wait();
            running = false;
            server.Stop();
            return 0;
        }
    }
}

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    internal sealed class LogPc : Dd2CouchCoopPlus.Plugin.Coop.IPcInput
    {
        private readonly System.Action<string> _log;
        public LogPc(System.Action<string> log) { _log = log; }
        public bool Ready { get { return true; } }
        public bool PanelOpen { get; set; }
        public void Move(int dx, int dy) { _log("pc move " + dx + " " + dy); }
        public void Wheel(int n) { }
        public bool Press(string key, bool down) { _log("pc " + (down ? "+" : "-") + key); return true; }
    }
}
