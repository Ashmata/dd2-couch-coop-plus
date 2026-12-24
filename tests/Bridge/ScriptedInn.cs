using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    /// <summary>A made-up Inn or road shop. Shared by the tests and the harness.</summary>
    public sealed class ScriptedInn : IGameInn
    {
        public string At;
        public int Relics = 41, Points = 3, Left;
        public bool ShopOpen;
        public readonly List<string> Bought = new List<string>();
        private readonly List<string> _mastered = new List<string>();

        public string Place() { return At; }
        public void Leave() { Left++; At = null; }

        public bool TryRead(out InnSnapshot s)
        {
            s = new InnSnapshot { Points = Points, Heroes = { [101] = "Odile", [102] = "Vann" }, Money = { ["relic"] = Relics }, MoneyNames = { ["relic"] = "Relics" } };
            s.Offers.Add(new InnOffer { Id = "shop:0:salve", Kind = "item", Name = "Healing Salve", Desc = "Heals 33% and removes [icon_bleed] from the target.", ItemId = "salve", Currency = "relic", Qty = 3, Cost = 8 });
            s.Offers.Add(new InnOffer { Id = "shop:1:ring", Kind = "item", Name = "Old Ring", Desc = "On hit: [token_block] (20%), [token_blind-line], [token_dodge+]", ItemId = "ring", Currency = "relic", Qty = 1, Cost = 30 });
            s.Offers[0].Sort = "combat"; s.Offers[1].Sort = "trinket";
            // A pet, as the game stocks it: no buy cost at all, so GameInnApi lists it as free (InnFeed.Free).
            if (Pet) s.Offers.Add(new InnOffer { Id = "shop:2:pet_dog", Kind = "coach", Sort = "pet", Name = "Faithful Hound", Desc = "Pet. +1 stress resist.", ItemId = "pet_dog", Currency = InnFeed.Free, Qty = 1, Cost = 0 });
            s.Places = Places;
            s.Recruits.AddRange(Reserve);
            s.Armor = 3; s.ArmorMax = 4; s.Wheels = 2; s.WheelsMax = 4;
            if (Songs > 0) s.Rest.Add(new InnRest { Key = "4:lute", ItemId = "lute", Name = "Lute Song", Desc = "Both heroes: +2 affinity.", Qty = Songs, Targets = 2 });
            s.Coach.Add(new InnCoach { Key = "slot:general:0", Kind = "general", ItemId = Fitted ? "crate" : null, Name = Fitted ? "Iron Crate" : "", Desc = "+2 cargo slots." });
            s.Coach.Add(new InnCoach { Key = "slot:general:1", Kind = "general", Name = "" });
            for (int i = 0; i < 2; i++) s.Coach.Add(new InnCoach { Key = "locked:general:" + i, Kind = "general", Name = "", Locked = true });
            foreach (string kind in new[] { "trophy", "pet", "flame" }) s.Coach.Add(new InnCoach { Key = "slot:" + kind + ":0", Kind = kind, Name = "" });
            if (!Fitted) s.Coach.Add(new InnCoach { Key = "bag:6:crate", Kind = "bag", ItemId = "crate", Name = "Iron Crate", Desc = "+2 cargo slots." });
            s.Offers.Add(new InnOffer { Id = "repair:wheels", Kind = "repair", Name = "Repair wheels", Desc = "Now 2 of 4.", Currency = "relic", Qty = 1, Cost = 6 });
            if (At == "hospital") s.Offers.Add(new InnOffer { Id = "heal:101", Kind = "heal", Hero = 101, Name = "Heal", Desc = "Now 9 of 28 health.", Currency = "relic", Qty = 1, Cost = 12 });
            s.Offers.RemoveAll(o => o.Id != "shop:0:salve" && Bought.Contains(o.Id));
            foreach (uint hero in new uint[] { 101, 102 })
                foreach (string k in new[] { "slice", "shot" })
                    if (!_mastered.Contains(hero + k)) s.Skills.Add(new InnSkill { Hero = hero, Id = k, Name = k == "slice" ? "Wicked Slice" : "Pistol Shot", Desc = "More damage.", Cost = 1 });
            return true;
        }

        public InnBuy Buy(string offer, int cost, out string error)
        {
            error = null;
            if (!ShopOpen) { ShopOpen = true; return InnBuy.Wait; }
            Relics -= cost;
            Bought.Add(offer);
            return InnBuy.Done;
        }

        /// <summary>The shop also has a pet on its shelf.</summary>
        public bool Pet;
        public int Songs = 2;
        public bool Fitted;
        /// <summary>How many more tries an Inn item has to wait for the Shared Screen.</summary>
        public int Covered;
        public InnBuy Rest(string key, List<uint> heroes, out string error) { error = null; if (Covered > 0) { Covered--; return InnBuy.Wait; } Songs--; Bought.Add("rest " + heroes.Count); return InnBuy.Done; }
        /// <summary>Why the open room must stay open; null = it closes.</summary>
        public string Stuck;
        /// <summary>Heroes in reserve, by id, and how many places are empty.</summary>
        public int Places;
        public readonly List<InnRecruit> Reserve = new List<InnRecruit>();
        public bool TryReadRecruit(uint hero, out HeroSheet sheet, out List<PickPath> paths)
        {
            sheet = new HeroSheet { Id = hero, HpMax = 30, SkillSlots = 5 };
            paths = new List<PickPath> { new PickPath { Id = "wanderer", Name = "Wanderer", Active = true } };
            return true;
        }
        public InnBuy Recruit(uint hero, out string error)
        {
            error = null;
            if (Covered > 0) { Covered--; return InnBuy.Wait; }
            Places--;
            Reserve.RemoveAll(x => x.Id == hero);
            Bought.Add("recruit " + hero);
            return InnBuy.Done;
        }
        public bool Clear(out string problem) { problem = Stuck; return Stuck == null; }
        public bool TryCoach(string key, out string error) { error = null; Fitted = key.StartsWith("bag:"); return true; }

        public bool TryMaster(uint hero, string skill, out string error) { error = null; Points--; _mastered.Add(hero + skill); return true; }
    }
}
