using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    /// <summary>A made-up hero selection and Altar of Hope. Shared by the tests and the harness.</summary>
    public sealed class ScriptedCamp : IGameCamp
    {
        public string Now;
        public readonly PickSnapshot Pick = new PickSnapshot { Slots = { 0, 0, 0, 0 } };
        public readonly List<string> Calls = new List<string>();
        public int Candles = 5, Have = 1, Put;
        private readonly HashSet<string> _skills = new HashSet<string> { "s1" };
        private string _path = "wanderer";

        public ScriptedCamp()
        {
            string[] names = { "Highwayman", "Plague Doctor", "Grave Robber", "Man-at-Arms", "Leper", "Hellion" };
            for (int i = 0; i < names.Length; i++) Pick.Heroes.Add(new PickHero { Id = (uint)(501 + i), DataId = "h" + i, Name = "Hero " + (i + 1), ClassName = names[i] });
        }

        private bool Did(string call, out string error) { error = null; Calls.Add(call); return true; }
        public string Screen() { return Now; }
        public bool TryReadHeroes(out PickSnapshot snap)
        {
            snap = new PickSnapshot { Slots = new List<uint>(Pick.Slots), Heroes = Pick.Heroes, Confirmed = Pick.Confirmed };
            return true;
        }
        public bool TryReadHero(uint id, out HeroSheet sheet, out List<PickPath> paths)
        {
            sheet = new HeroSheet { Id = id, HpMax = 33, SkillSlots = 5, Fit = new[] { 40, 40, 100, 60 }, Reach = new[] { 60, 60, 60, 20 }, Aid = "1234", Goal = "Visit the Academic's Study 4+ times", Quote = "Faith is a fire that kindles the penitent heart!" };
            sheet.Roles.AddRange(new[] { "Back Rank", "Ranged Dmg", "Healer", "Defensive Support" });
            sheet.Stats.Add(new StatLine { Key = "speed", Label = "Speed", Value = "5" });
            foreach (string r in new[] { "Stun", "Blight", "Bleed", "Burn", "Disease", "Move", "Debuff", "Death" }) sheet.Stats.Add(new StatLine { Key = "resist." + r.ToLowerInvariant(), Label = r + " resist", Value = r == "Death" ? "60%" : "20%" });
            for (int i = 1; i <= 6; i++) sheet.Skills.Add(new SheetSkill { Id = "s" + i, Name = "Skill " + i, Description = "Target: +1 Combo; Performer: Forward 1", Damage = i % 3 == 0 ? "" : "4-7 DMG, 5% CRIT", From = "34", To = i % 3 == 0 ? "1234" : "12", Friendly = i % 3 == 0, Cooldown = i == 4 ? 2 : 0, Equipped = _skills.Contains("s" + i), Locked = i == 6 });
            sheet.Quirks.Add(new QuirkLine { Id = "q", Name = "Quick Reflexes", Good = true, Description = "+2 Speed" });
            paths = new List<PickPath> { new PickPath { Id = "wanderer", Name = "Wanderer", Lines = new List<string> { "Wanderer", "Vestal Path", "\"To seek is to find.\"", "Turn Start: +2: Reach the 2nd Inn" }, Active = _path == "wanderer" }, new PickPath { Id = "rogue", Name = "Rogue", Lines = new List<string> { "Stronger at the back." }, Active = _path == "rogue" } };
            return true;
        }
        public bool TryPlace(int slot, uint hero, out string error) { int from = Pick.Slots.IndexOf(hero); if (from >= 0) Pick.Slots[from] = Pick.Slots[slot]; Pick.Slots[slot] = hero; return Did("place " + slot + " " + hero, out error); }
        /// <summary>Set = the game will not set out, and says this.</summary>
        public string Refuse;
        public bool TryEmbark(out string error)
        {
            if (Refuse != null) { error = Refuse; return false; }
            Pick.Confirmed = true;
            return Did("embark", out error);
        }
        /// <summary>A reward card that needs this many more looks before it is gone.</summary>
        public int Reward;
        /// <summary>Each purchase shows a reward card that needs this many looks to close (the Working Fields).</summary>
        public int BuyShows;
        public bool CloseReward() { return Reward > 0 && Reward-- > 0; }
        public bool TryShowHero(uint hero, out string error) { return Did("show " + hero, out error); }
        public bool TrySetPath(uint hero, string path, out string error) { _path = path; return Did("path " + path, out error); }
        public bool TrySetSkill(uint hero, string skill, bool on, out string error) { if (on) _skills.Add(skill); else _skills.Remove(skill); return Did("skill " + skill + " " + on, out error); }
        public bool TryReadAltar(out AltarSnapshot snap)
        {
            snap = new AltarSnapshot { Candles = Candles, Leaving = Pick.Confirmed };
            var a = new AltarArea { Id = "city", Name = "The Living City" };
            a.Entries.Add(new AltarEntry { Id = "track:leper", Name = "Leper", Next = "A new path: Tempest", Have = Have, Total = 4, Cost = 3 - Put, CanBuy = Candles >= 3 - Put, CanGive = Candles > 0, Spent = Have * 3 + Put, Goal = 20, Marks = { 3, 6, 12, 20 } });
            a.Entries.Add(new AltarEntry { Id = "track:hellion", Name = "Hellion", Have = 4, Total = 4, Spent = 20, Goal = 20, Marks = { 3, 6, 12, 20 } });
            snap.Areas.Add(a);
            var f = new AltarArea { Id = "fields", Name = "The Working Fields" };
            string[] kinds = { "Trinkets", "Combat Items", "Stagecoach Items", "Inn Items" };
            for (int i = 0; i < 4; i++) f.Entries.Add(new AltarEntry { Id = "table:t" + i, Name = kinds[i], Next = "One random new item of this kind", Have = 7 + i, Total = 30, Cost = 2, CanBuy = Candles >= 2 });
            snap.Areas.Add(f);
            snap.Areas.Add(new AltarArea { Id = "mountain", Name = "The Mountain", Locked = true, Why = "Finish a confession first" });
            return true;
        }
        public bool TryBuy(string id, int cost, int give, out string got, out string error) { if (CloseReward()) { got = null; error = "Closing the last reward. " + CampFeed.Soon; return false; } if (BuyShows > 0) Reward = BuyShows; Candles -= give; if (give < cost) Put += give; else { Put = 0; Have++; } got = "A new path: Tempest"; return Did("buy " + id + " " + cost, out error); }
        public bool TryShowArea(string id, out string error) { return Did("area " + id, out error); }
    }
}
