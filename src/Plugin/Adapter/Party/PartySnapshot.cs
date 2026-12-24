using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Party
{
    /// <summary>
    /// Plain read model of the party's character sheets and the shared bag at one moment.
    /// Holds no game types, so it is safe to hand to other layers. See docs/party-adapter.md.
    /// </summary>
    public sealed class PartySnapshot
    {
        /// <summary>True when the game currently allows at least skill loadout changes. See the two finer flags.</summary>
        public bool ManageOpen;
        /// <summary>Short sentence for the player when something is closed ("In a fight"). Null when everything is open.</summary>
        public string ManageWhy;
        /// <summary>Skills may be equipped and unequipped right now.</summary>
        public bool SkillsOpen;
        /// <summary>Trinkets and combat items may be moved between heroes and the bag right now.</summary>
        public bool ItemsOpen;
        /// <summary>Why items are closed while skills are open (null otherwise).</summary>
        public string ItemsWhy;

        /// <summary>Evidence: the game's mode and game type names at the moment of reading.</summary>
        public string GameMode;
        public string GameType;

        public List<HeroSheet> Heroes = new List<HeroSheet>();
        public BagSnapshot Bag = new BagSnapshot();
        /// <summary>Non-fatal problems hit while reading (a field left at its default).</summary>
        public List<string> Warnings = new List<string>();

        public HeroSheet FindHero(uint id)
        {
            for (int i = 0; i < Heroes.Count; i++) if (Heroes[i].Id == id) return Heroes[i];
            return null;
        }

        public List<string> ToLines()
        {
            var lines = new List<string>();
            lines.Add($"party ManageOpen={ManageOpen} SkillsOpen={SkillsOpen} ItemsOpen={ItemsOpen} why=\"{ManageWhy ?? ""}\" itemsWhy=\"{ItemsWhy ?? ""}\" " +
                      $"gameMode={GameMode ?? "?"} gameType={GameType ?? "?"} heroes={Heroes.Count}");
            foreach (HeroSheet h in Heroes) h.AppendLines(lines);
            Bag.AppendLines(lines);
            foreach (string w in Warnings) lines.Add("  warning: " + w);
            return lines;
        }
    }

    public sealed class HeroSheet
    {
        public uint Id;
        public string DataId;
        public string Name;
        public string ClassName;
        public string PathName;
        public bool Alive = true;
        /// <summary>Position in the party line as the game stores it (evidence only; -1 = unknown).</summary>
        public int Position = -1;
        public int Hp;
        public int HpMax;
        public int Stress;
        public List<StatLine> Stats = new List<StatLine>();
        /// <summary>The game's Rank and Target circles, index 0 = rank 1: how many of the equipped skills work from / reach it, 0..100. Null = unknown.</summary>
        public int[] Fit, Reach;
        /// <summary>Own ranks the equipped skills can help (the green frames), e.g. "1234".</summary>
        public string Aid = "";
        /// <summary>The game's short helper lines: "Back Rank", "Healer".</summary>
        public List<string> Roles = new List<string>();
        public string Goal, Quote;
        public List<QuirkLine> Quirks = new List<QuirkLine>();
        /// <summary>How this hero stands with the others of the party, in party order (the game's Relationships page, key R).</summary>
        public List<BondLine> Bonds = new List<BondLine>();
        /// <summary>Every skill the hero has available on the character sheet, equipped or not.</summary>
        public List<SheetSkill> Skills = new List<SheetSkill>();
        /// <summary>How many skills may be equipped at once (normally 5).</summary>
        public int SkillSlots;
        public int SkillsEquipped;
        /// <summary>Number of trinket slots; <see cref="Trinkets"/> always has exactly this many entries (null = empty slot).</summary>
        public int TrinketSlots;
        public List<ItemLine> Trinkets = new List<ItemLine>();
        /// <summary>Number of combat item slots (normally 1); <see cref="CombatItems"/> has this many entries (null = empty).</summary>
        public int CombatSlots;
        public List<ItemLine> CombatItems = new List<ItemLine>();

        /// <summary>The first combat item slot, which is all the protocol shows. Null when empty.</summary>
        public ItemLine CombatItem { get { return CombatItems.Count > 0 ? CombatItems[0] : null; } }

        internal void AppendLines(List<string> lines)
        {
            lines.Add($"  hero id={Id} dataId={DataId} name=\"{Name}\" class=\"{ClassName}\" path=\"{PathName}\" alive={Alive} pos={Position} hp={Hp}/{HpMax} stress={Stress} " +
                      $"skills={SkillsEquipped}/{SkillSlots} equipped of {Skills.Count} known, trinketSlots={TrinketSlots} combatSlots={CombatSlots}");
            var sb = new StringBuilder("    stats:");
            foreach (StatLine s in Stats) sb.Append(" [").Append(s.Label).Append(" = ").Append(s.Value).Append(s.Raw != null ? " (raw " + s.Raw + ")" : "").Append(']');
            lines.Add(sb.ToString());
            foreach (QuirkLine q in Quirks) lines.Add($"    quirk {(q.Good ? "good" : "bad ")} id={q.Id} name=\"{q.Name}\" desc=\"{q.Description}\"");
            foreach (BondLine b in Bonds) lines.Add($"    bond with={b.Hero} \"{b.Label}\" tone={b.Tone} formed={b.Formed} score={b.Score}/{b.Max} desc=\"{b.Description}\"");
            foreach (SheetSkill k in Skills)
                lines.Add($"    skill {(k.Equipped ? "EQUIPPED" : "spare   ")} id={k.Id} name=\"{k.Name}\" mastered={k.Mastered} locked={k.Locked} desc=\"{k.Description}\"");
            for (int i = 0; i < Trinkets.Count; i++) lines.Add($"    trinket slot {i}: {(Trinkets[i] == null ? "(empty)" : Trinkets[i].ToString())}");
            for (int i = 0; i < CombatItems.Count; i++) lines.Add($"    combat slot {i}: {(CombatItems[i] == null ? "(empty)" : CombatItems[i].ToString())}");
        }
    }

    public sealed class StatLine
    {
        /// <summary>Stable key, e.g. "speed" or "resist.bleed".</summary>
        public string Key;
        public string Label;
        public string Value;
        /// <summary>The number the game returned, unformatted (evidence; may be null).</summary>
        public string Raw;
    }

    public sealed class QuirkLine
    {
        public string Id;
        public string Name;
        public bool Good;
        public string Description;
    }

    /// <summary>One hero's relationship with another: a formed one ("Respectful") or how far they are from one ("Friendly", 15 of 20).</summary>
    public sealed class BondLine
    {
        public uint Hero;
        public string Label;
        /// <summary>1 good, -1 bad, 0 neutral.</summary>
        public int Tone;
        /// <summary>True: a real relationship is active. False: only the affinity score so far.</summary>
        public bool Formed;
        public int Score, Max;
        /// <summary>The game's tooltip: what it means and the chances at the next Inn. May be empty for a moment.</summary>
        public string Description;
    }

    public sealed class SheetSkill
    {
        public string Id;
        public string Name;
        public bool Equipped;
        /// <summary>The skill has been upgraded (mastered).</summary>
        public bool Mastered;
        /// <summary>The game will not let this skill's equipped state be changed.</summary>
        public bool Locked;
        /// <summary>Plain text, at most 300 characters.</summary>
        public string Description;
        /// <summary>Damage and crit in the game's words; empty when it does none.</summary>
        public string Damage;
        /// <summary>Ranks it is used from and ranks it reaches, e.g. "34" and "12".</summary>
        public string From = "", To = "";
        /// <summary>Friendly: To is the own party. Self: only the hero.</summary>
        public bool Friendly, Self;
        public int Cooldown;
    }

    /// <summary>One item, either in the bag or on a hero.</summary>
    public sealed class ItemLine
    {
        /// <summary>
        /// Bag items: slot index + ":" + item id, valid for this snapshot only.
        /// Hero items: "t" or "c" + slot index + ":" + item id.
        /// </summary>
        public string Key;
        /// <summary>Slot index inside its inventory.</summary>
        public int Slot;
        public string Id;
        public string Name;
        /// <summary>Plain text, at most 300 characters.</summary>
        public string Description;
        /// <summary>"trinket", "combat", "inn", "stagecoach" or "other".</summary>
        public string Kind;
        public int Quantity;
        /// <summary>Hero ids the game says may equip this right now (bag trinkets and combat items only).</summary>
        public List<uint> UsableBy = new List<uint>();
        /// <summary>Hero items only: the game forbids taking this item off (for example a cursed trinket).</summary>
        public bool CannotUnequip;

        public override string ToString()
        {
            return $"key={Key} id={Id} name=\"{Name}\" kind={Kind} qty={Quantity}" +
                   (UsableBy.Count > 0 ? " usableBy=[" + string.Join(",", UsableBy) + "]" : "") +
                   (CannotUnequip ? " CANNOT-UNEQUIP" : "") + $" desc=\"{Description}\"";
        }
    }

    public sealed class CurrencyLine
    {
        public string Id;
        public string Name;
        public int Amount;
    }

    public sealed class BagSnapshot
    {
        /// <summary>Slot limit and filled slots exactly as the game's own bag counter reads them.</summary>
        public int Capacity;
        public int Used;
        public List<ItemLine> Items = new List<ItemLine>();
        public List<CurrencyLine> Currencies = new List<CurrencyLine>();

        public ItemLine Find(string key)
        {
            for (int i = 0; i < Items.Count; i++) if (Items[i].Key == key) return Items[i];
            return null;
        }

        internal void AppendLines(List<string> lines)
        {
            lines.Add($"  bag used={Used} capacity={Capacity} items={Items.Count} currencies={Currencies.Count}");
            foreach (CurrencyLine c in Currencies) lines.Add($"    currency id={c.Id} name=\"{c.Name}\" amount={c.Amount}");
            foreach (ItemLine i in Items) lines.Add("    item " + i);
        }
    }
}
