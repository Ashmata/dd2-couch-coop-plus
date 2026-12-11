using System;
using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    public sealed class LootItem { public string Key, ItemId, Name, Desc; public int Qty; public bool Fits; }

    public sealed class LootSnapshot
    {
        public string Title;
        /// <summary>Shown when there is nothing to take; null = the usual words.</summary>
        public string Text;
        /// <summary>What the party already has from it: mastery points, flame, armor.</summary>
        public List<string> Gains = new List<string>();
        public List<LootItem> Items = new List<LootItem>();
    }

    /// <summary>The game's loot window, and the travelogue on arriving at the Inn (a window with nothing in it, only Continue). Main thread only; nothing throws. The real one is GameLootApi.</summary>
    public interface IGameLoot
    {
        /// <summary>Called often, so it must be cheap.</summary>
        bool Open { get; }
        bool TryRead(out LootSnapshot snap);
        /// <summary>Null = done.</summary>
        string Take(string key);
        string TakeAll();
        /// <summary>Closes the window; what is still in it is lost.</summary>
        string Leave();
    }

    /// <summary>
    /// The spoils after a fight (and every other loot window) for the phones. The bag is shared, so anyone may take things;
    /// one player's press is enough to leave the rest behind and carry on (Ashmata, 2026-12-08). Game-free.
    /// </summary>
    public sealed class LootFeed
    {
        public const int PollMs = 300;
        private readonly IGameLoot _game;
        private readonly Session _session;
        private LootSnapshot _snap;
        private bool _open;
        private long _next;

        public string Json { get; private set; }
        public int Rev { get; private set; }

        public LootFeed(IGameLoot game, Session session) { _game = game; _session = session; }

        private void Read()
        {
            LootSnapshot s;
            if (!_game.Open) _snap = null;
            else if (_game.TryRead(out s)) _snap = s;
        }

        public void Update(long now, IIconIndex icons)
        {
            bool open = _game.Open;
            if (open != _open) { _open = open; _next = 0; }
            if (!open && Json == null || now < _next) return;
            _next = now + PollMs;
            Read();
            string json = Build(icons);
            if (json == Json) return;
            Json = json;
            Rev++;
        }

        private string Build(IIconIndex icons)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "loot").Bool("open", _snap != null);
            if (_snap == null) return j.EndObj().ToString();
            j.Str("title", TextClean.Plain(_snap.Title, "Loot")).Str("text", TextClean.Plain(_snap.Text)).Key("gains").Arr();
            foreach (string g in _snap.Gains) j.Val(TextClean.Plain(g));
            j.EndArr().Key("items").Arr();
            foreach (LootItem x in _snap.Items)
            {
                j.Obj().Str("key", x.Key).Str("name", TextClean.Plain(x.Name)).Str("desc", TextClean.Capped(x.Desc, 400)).Num("qty", x.Qty).Bool("fits", x.Fits);
                string icon = icons == null ? null : IconStore.Key(CoopView.ItemIcon, x.ItemId);
                if (icon != null && icons.Has(icon)) j.Str("icon", IconStore.Url(icon));
                j.EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }

        public string Handle(int seat, Dictionary<string, string> m)
        {
            string verb, key, error;
            m.TryGetValue("verb", out verb);
            m.TryGetValue("key", out key);
            Read();
            _next = 0;
            if (_snap == null) error = "The loot is gone";
            else if (verb == "all")
            {
                error = _game.TakeAll();
                if (error == null) _session.AddNotice(_session.NameOf(seat) + " took everything that fits");
            }
            else if (verb == "take")
            {
                LootItem x = _snap.Items.Find(i => i.Key == key);
                error = x == null ? "That is already taken" : _game.Take(key);
                if (error == null) _session.AddNotice(_session.NameOf(seat) + " took " + TextClean.Plain(x.Name) + (x.Qty > 1 ? " x" + x.Qty : ""));
            }
            else if (verb == "leave")
            {
                // Only what the player was looking at: a late press must not throw away the next window's loot.
                int n = _snap.Items.Count;
                if (n > 0 && key != n + ":" + _snap.Items[0].Key) error = "The loot changed. Press again to leave it.";
                else
                {
                    error = _game.Leave();
                    if (error == null && n > 0) _session.AddNotice(_session.NameOf(seat) + " left the rest behind");
                }
            }
            else return null;
            return new JsonOut().Obj().Str("type", "lootnote").Str("text", error ?? "").EndObj().ToString();
        }
    }
}
