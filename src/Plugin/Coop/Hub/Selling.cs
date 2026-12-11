using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>One stack in the shared bag the game would buy back, and what it pays.</summary>
    public sealed class SaleOffer
    {
        /// <summary>Same key as the bag in the view: "slot:itemId".</summary>
        public string Key, ItemId, Name;
        public int Qty;
        /// <summary>What the game pays for the whole stack, in <see cref="Currency"/> (an item id, e.g. relics).</summary>
        public int Price;
        public string Currency, CurrencyName;
    }

    /// <summary>What selling looks like right now. Null from <see cref="IGameSelling.Read"/> = selling is not open.</summary>
    public sealed class SaleRead
    {
        /// <summary>"inn" or "shop" (a road seller): only for the phone's words.</summary>
        public string Where;
        public List<SaleOffer> Items = new List<SaleOffer>();
    }

    /// <summary>
    /// Selling from the shared bag. Main thread only. <see cref="Read"/> is called often, so it must be cheap; it may
    /// throw when the game fails (the feed then says "The Shared Screen needs a click"). The real one is
    /// <c>Adapter/Selling/GameSellApi</c>.
    /// </summary>
    public interface IGameSelling
    {
        SaleRead Read();
        /// <summary>
        /// Sells that stack through the game's own sell (the bag slot's discard while selling is open). Null = done;
        /// else a sentence for the phone. <paramref name="sold"/> and <paramref name="got"/> are what really changed.
        /// </summary>
        string Sell(SaleOffer offer, out int sold, out int got);
    }

    /// <summary>
    /// Selling items for phones (task dd2-67). The bag is shared, so <b>anyone may sell any item that is in the bag</b>,
    /// the same rule as "anyone may give" for handing out bag items (docs/protocol.md, version 2). An item on a hero is
    /// not in the bag: its owner returns it first. While the host has switched spending to host-only, only the host
    /// sells (guests can still see the prices). One sale per request: the request names the key, the quantity and the
    /// price the phone saw, and is refused if any of them changed, so a double tap never sells twice. Game-free.
    ///
    /// Out, per seat: <c>{type:"selling", open, where, may, why, stuck, items:[{key,id,qty,price,cur,money}]}</c>.
    /// In: <c>{type:"sell", key, qty, price}</c>; answer <c>addonnote</c> with <c>about:"sell"</c>.
    /// </summary>
    public sealed class SellFeed
    {
        public const int PollMs = 700;
        public const string HostOnlyWhy = "Only the host sells while spending is host-only";
        public const string StuckWhy = "Selling could not be read. Sell on the Shared Screen";

        private readonly IGameSelling _game;
        private readonly Session _session;
        private readonly Action<string> _log;
        private SaleRead _read;
        private bool _stuck, _errorLogged;
        private string _sig;
        private long _next;

        /// <summary>Moves whenever what any seat sees may have changed.</summary>
        public int Rev { get; private set; }

        public SellFeed(IGameSelling game, Session session, Action<string> log = null)
        {
            _game = game;
            _session = session;
            _log = log ?? (s => { });
        }

        public bool Open { get { return _read != null || _stuck; } }

        public void Update(long now)
        {
            if (now < _next) return;
            _next = now + PollMs;
            bool stuck;
            SaleRead r = SafeRead(out stuck);
            string sig = Sig(r, stuck) + "\u0003" + _session.SpendingMode;
            if (sig == _sig) return;
            _sig = sig;
            _read = r;
            _stuck = stuck;
            Rev++;
        }

        private SaleRead SafeRead(out bool stuck)
        {
            stuck = false;
            try
            {
                SaleRead r = _game.Read();
                _errorLogged = false;
                return r;
            }
            catch (Exception e)
            {
                if (!_errorLogged) _log("selling read failed (logged once): " + e.GetType().Name + " " + e.Message);
                _errorLogged = true;
                stuck = true;
                return null;
            }
        }

        private static string Sig(SaleRead r, bool stuck)
        {
            if (stuck) return "stuck";
            if (r == null) return null;
            var parts = new List<string> { r.Where };
            foreach (SaleOffer o in r.Items) parts.Add(o.Key + "\u0001" + o.Qty + "\u0001" + o.Price + "\u0001" + o.Currency + "\u0001" + o.Name + "\u0001" + o.CurrencyName);
            return string.Join("\u0002", parts);
        }

        /// <summary>The seat may sell: anyone, unless spending is host-only (then the host).</summary>
        public bool May(int seat) { return seat == Session.HostSeat || _session.SpendingMode != SpendingMode.HostOnly; }

        public string JsonFor(int seat)
        {
            var j = new JsonOut().Obj().Str("type", "selling").Bool("open", Open);
            if (!Open) return j.EndObj().ToString();
            bool may = !_stuck && May(seat);
            j.Str("where", _read == null ? "" : _read.Where ?? "").Bool("may", may).Bool("stuck", _stuck)
             .Str("why", _stuck ? StuckWhy : may ? "" : HostOnlyWhy);
            if (_stuck) j.Str("title", ScreenFeed.StuckTitle);
            j.Key("items").Arr();
            if (_read != null)
                foreach (SaleOffer o in _read.Items)
                {
                    if (o == null || string.IsNullOrEmpty(o.Key) || o.Price <= 0) continue;
                    j.Obj().Str("key", o.Key).Str("id", o.ItemId ?? "").Num("qty", o.Qty).Num("price", o.Price)
                     .Str("cur", o.Currency ?? "").Str("money", TextClean.Plain(o.CurrencyName, o.Currency)).EndObj();
                }
            return j.EndArr().EndObj().ToString();
        }

        /// <summary>A phone's "sell". Returns (ok, sentence for that phone).</summary>
        public KeyValuePair<bool, string> Handle(int seat, Dictionary<string, string> m)
        {
            string key, qtyText, priceText;
            m.TryGetValue("key", out key);
            m.TryGetValue("qty", out qtyText);
            m.TryGetValue("price", out priceText);
            int qty, price;
            if (string.IsNullOrEmpty(key) || key.Length > 128 || !int.TryParse(qtyText, out qty) || !int.TryParse(priceText, out price))
                return No("That item is no longer in the bag");
            if (!May(seat)) return No(HostOnlyWhy);
            // Act on what the game says now, not on what the phone last saw.
            bool stuck;
            SaleRead now = SafeRead(out stuck);
            _next = 0;
            if (stuck) return No(StuckWhy);
            if (now == null) return No("Nobody is buying here");
            SaleOffer o = now.Items.Find(x => x.Key == key);
            if (o == null) return No("That item is no longer in the bag");
            if (o.Qty != qty) return No("That stack changed. Look again before selling");
            if (o.Price != price) return No("The price changed. Look again before selling");
            int sold, got;
            string error;
            try { error = _game.Sell(o, out sold, out got); }
            catch (Exception e) { _log("sell failed: " + e.GetType().Name + " " + e.Message); return No("The game reported an error. Use the Shared Screen"); }
            Rev++;
            if (error != null) return No(error);
            string what = TextClean.Plain(o.Name, o.ItemId);
            string text = _session.NameOf(seat) + " sold " + (sold > 1 ? sold + " × " : "") + what
                          + (got > 0 ? " for " + got + " " + TextClean.Plain(o.CurrencyName, o.Currency) : "");
            _session.AddNotice(text);
            _log("seat " + seat + " sold " + o.Key + " (" + sold + ", got " + got + ")");
            return new KeyValuePair<bool, string>(true, text);
        }

        private static KeyValuePair<bool, string> No(string text) { return new KeyValuePair<bool, string>(false, text); }
    }

    /// <summary>Wires <see cref="SellFeed"/> into the hub: one <c>selling</c> message per seat when it changed, and <c>sell</c> requests.</summary>
    public sealed partial class CoopHub
    {
        /// <summary>Null = no selling from phones (tests without it, or no game).</summary>
        public SellFeed Selling { get; set; }

        private readonly ExtrasFeed _sellingFeed = new ExtrasFeed();

        private void PumpSelling(long now)
        {
            if (Selling == null) return;
            Selling.Update(now);
            PushExtras(_sellingFeed, Selling.Rev, Selling.JsonFor);
        }

        private void SellMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0 || Selling == null) return;
            KeyValuePair<bool, string> r = Selling.Handle(c.Seat, m);
            AddonNote(c, "sell", r.Key, r.Value);
        }
    }
}
