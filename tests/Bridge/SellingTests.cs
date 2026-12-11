using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>A scripted seller: <see cref="Up"/> is what the game would buy (null = not open); sales are recorded.</summary>
    public sealed class FakeSelling : IGameSelling
    {
        public SaleRead Up;
        public bool Throws;
        public string Refusal;
        public readonly List<string> Calls = new List<string>();

        public SaleRead Read()
        {
            if (Throws) throw new InvalidOperationException("boom");
            if (Up == null) return null;
            // A fresh copy each time, like a real read.
            var r = new SaleRead { Where = Up.Where };
            foreach (SaleOffer o in Up.Items) r.Items.Add(new SaleOffer { Key = o.Key, ItemId = o.ItemId, Name = o.Name, Qty = o.Qty, Price = o.Price, Currency = o.Currency, CurrencyName = o.CurrencyName });
            return r;
        }

        public string Sell(SaleOffer o, out int sold, out int got)
        {
            Calls.Add("sell " + o.Key + " " + o.Qty + " " + o.Price);
            sold = got = 0;
            if (Refusal != null) return Refusal;
            sold = o.Qty;
            got = o.Price;
            Up.Items.RemoveAll(x => x.Key == o.Key);
            return null;
        }

        public static FakeSelling AtInn()
        {
            return new FakeSelling
            {
                Up = new SaleRead
                {
                    Where = "inn",
                    Items =
                    {
                        new SaleOffer { Key = "0:trinket_bell", ItemId = "trinket_bell", Name = "<b>Bell</b>", Qty = 1, Price = 12, Currency = "relics", CurrencyName = "Relics" },
                        new SaleOffer { Key = "3:combat_bandage", ItemId = "combat_bandage", Name = "Bandage", Qty = 3, Price = 9, Currency = "relics", CurrencyName = "Relics" },
                    }
                }
            };
        }
    }

    public class SellingTests
    {
        private static (Rig r, FakeSelling g) Make(FakeSelling g = null)
        {
            var r = new Rig();
            g = g ?? FakeSelling.AtInn();
            r.Hub.Selling = new SellFeed(g, r.S, r.Log.Add);
            r.Step(SellFeed.PollMs + 1);
            return (r, g);
        }

        private static JsonElement Selling(Rig r, int conn) { return r.Net.Last(conn, "selling"); }

        private static JsonElement Note(Rig r, int conn) { return r.Net.Last(conn, "addonnote"); }

        [Fact]
        public void Every_phone_sees_the_prices_while_selling_is_open()
        {
            var (r, _) = Make();
            foreach (int conn in new[] { Rig.HostConn, Rig.GuestConn })
            {
                var s = Selling(r, conn);
                Assert.True(s.GetProperty("open").GetBoolean());
                Assert.True(s.GetProperty("may").GetBoolean());
                Assert.Equal("inn", s.GetProperty("where").GetString());
                var items = s.GetProperty("items").EnumerateArray().ToList();
                Assert.Equal(2, items.Count);
                Assert.Equal("0:trinket_bell", items[0].GetProperty("key").GetString());
                Assert.Equal(12, items[0].GetProperty("price").GetInt32());
                Assert.Equal("Relics", items[0].GetProperty("money").GetString());
                Assert.Equal(3, items[1].GetProperty("qty").GetInt32());
            }
        }

        [Fact]
        public void A_guest_sells_a_bag_item_and_everyone_is_told()
        {
            var (r, g) = Make();
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step(SellFeed.PollMs + 1);
            Assert.Equal(new[] { "sell 0:trinket_bell 1 12" }, g.Calls);
            var n = Note(r, Rig.GuestConn);
            Assert.True(n.GetProperty("ok").GetBoolean());
            Assert.Equal("sell", n.GetProperty("about").GetString());
            Assert.Equal("Quinn sold Bell for 12 Relics", n.GetProperty("text").GetString());
            Assert.Contains(r.S.GetViewFor(Session.HostSeat).Notices, x => x.Text.Contains("Quinn sold Bell for 12 Relics"));
            Assert.Single(Selling(r, Rig.HostConn).GetProperty("items").EnumerateArray());
        }

        [Fact]
        public void A_double_tap_sells_once()
        {
            var (r, g) = Make();
            r.Say(Rig.GuestConn, new { type = "sell", key = "3:combat_bandage", qty = 3, price = 9 });
            r.Say(Rig.GuestConn, new { type = "sell", key = "3:combat_bandage", qty = 3, price = 9 });
            r.Step();
            Assert.Single(g.Calls);
            var notes = r.Net.For(Rig.GuestConn, "addonnote");
            Assert.Equal(2, notes.Count);
            Assert.Equal("Quinn sold 3 × Bandage for 9 Relics", notes[0].GetProperty("text").GetString());
            Assert.False(notes[1].GetProperty("ok").GetBoolean());
            Assert.Equal("That item is no longer in the bag", notes[1].GetProperty("text").GetString());
        }

        [Fact]
        public void A_changed_price_or_stack_is_refused_and_nothing_is_sold()
        {
            var (r, g) = Make();
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 10 });
            r.Step();
            Assert.Equal("The price changed. Look again before selling", Note(r, Rig.GuestConn).GetProperty("text").GetString());
            r.Say(Rig.GuestConn, new { type = "sell", key = "3:combat_bandage", qty = 2, price = 9 });
            r.Step();
            Assert.Equal("That stack changed. Look again before selling", Note(r, Rig.GuestConn).GetProperty("text").GetString());
            Assert.Empty(g.Calls);
        }

        [Fact]
        public void Host_only_spending_leaves_selling_to_the_host()
        {
            var (r, g) = Make();
            r.S.SetSpendingMode(Session.HostSeat, SpendingMode.HostOnly);
            r.Step(SellFeed.PollMs + 1);
            Assert.False(Selling(r, Rig.GuestConn).GetProperty("may").GetBoolean());
            Assert.Equal(SellFeed.HostOnlyWhy, Selling(r, Rig.GuestConn).GetProperty("why").GetString());
            Assert.True(Selling(r, Rig.HostConn).GetProperty("may").GetBoolean());
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step();
            Assert.False(Note(r, Rig.GuestConn).GetProperty("ok").GetBoolean());
            Assert.Empty(g.Calls);
            r.Say(Rig.HostConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step();
            Assert.True(Note(r, Rig.HostConn).GetProperty("ok").GetBoolean());
            Assert.Single(g.Calls);
        }

        [Fact]
        public void Closed_selling_says_so_and_sells_nothing()
        {
            var (r, g) = Make(new FakeSelling());
            Assert.False(Selling(r, Rig.GuestConn).GetProperty("open").GetBoolean());
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step();
            Assert.Equal("Nobody is buying here", Note(r, Rig.GuestConn).GetProperty("text").GetString());
            Assert.Empty(g.Calls);
        }

        [Fact]
        public void A_read_that_throws_shows_the_needs_a_click_line_not_a_broken_screen()
        {
            var g = FakeSelling.AtInn();
            g.Throws = true;
            var (r, _) = Make(g);
            var s = Selling(r, Rig.GuestConn);
            Assert.True(s.GetProperty("open").GetBoolean());
            Assert.True(s.GetProperty("stuck").GetBoolean());
            Assert.False(s.GetProperty("may").GetBoolean());
            Assert.Equal(ScreenFeed.StuckTitle, s.GetProperty("title").GetString());
            Assert.Equal(0, s.GetProperty("items").GetArrayLength());
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step();
            Assert.Equal(SellFeed.StuckWhy, Note(r, Rig.GuestConn).GetProperty("text").GetString());
            Assert.Empty(g.Calls);
            Assert.Single(r.Log, x => x.StartsWith("selling read failed"));
            g.Throws = false;                                   // the game recovers: the prices come back
            r.Step(SellFeed.PollMs + 1);
            Assert.False(Selling(r, Rig.GuestConn).GetProperty("stuck").GetBoolean());
        }

        [Fact]
        public void A_game_refusal_reaches_the_phone_and_nobody_is_told_of_a_sale()
        {
            var g = FakeSelling.AtInn();
            g.Refusal = "The game is asking something on the Shared Screen";
            var (r, _) = Make(g);
            int before = r.S.GetViewFor(Session.HostSeat).Notices.Count;
            r.Say(Rig.GuestConn, new { type = "sell", key = "0:trinket_bell", qty = 1, price = 12 });
            r.Step();
            Assert.Equal(g.Refusal, Note(r, Rig.GuestConn).GetProperty("text").GetString());
            Assert.Equal(before, r.S.GetViewFor(Session.HostSeat).Notices.Count);
        }
    }
}
