using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    /// <summary>A pretend loot window.</summary>
    public sealed class ScriptedLoot : IGameLoot
    {
        public bool Open { get; set; } = true;
        public int Left;
        public string Title = "Victory", Text;
        public readonly List<LootItem> Items = new List<LootItem>
        {
            new LootItem { Key = "0:relic", ItemId = "relic", Name = "Relics", Desc = "Money.", Qty = 12, Fits = true },
            new LootItem { Key = "1:ring", ItemId = "ring", Name = "Iron Ring", Desc = "+10% damage.", Qty = 1, Fits = true },
            new LootItem { Key = "2:milk", ItemId = "milk", Name = "Milk", Desc = "Heals.", Qty = 2, Fits = false }
        };
        public bool TryRead(out LootSnapshot snap) { snap = new LootSnapshot { Title = Title, Text = Text, Gains = { "+1 mastery point" }, Items = new List<LootItem>(Items) }; return true; }
        public string Take(string key) { LootItem x = Items.Find(i => i.Key == key); if (!x.Fits) return "There is no room for it in the bag"; Items.Remove(x); return null; }
        public string TakeAll() { Items.Clear(); Open = false; return null; }
        public string Leave() { Left++; Open = false; return null; }
    }
}
