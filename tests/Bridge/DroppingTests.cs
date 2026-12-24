using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>A scripted bag: drops are recorded and really leave it.</summary>
    public sealed class FakeDrop : IGameDrop
    {
        public DropRead Up = new DropRead
        {
            Items =
            {
                new BagStack { ItemId = "bandage", Name = "<b>Bandage</b>", Qty = 4 }, new BagStack { ItemId = "bandage", Name = "Bandage", Qty = 1 },
                new BagStack { ItemId = "bell", Name = "Bell", Qty = 1 }, new BagStack { ItemId = "trophy", Name = "Trophy", Qty = 1, Why = "This is the last trophy" },
            }
        };
        public bool Throws, Busy;
        public readonly List<string> Calls = new List<string>();

        public DropRead Read()
        {
            if (Throws) throw new InvalidOperationException("boom");
            return Up == null ? null : new DropRead { Why = Up.Why, Items = Up.Items.Select(x => new BagStack { ItemId = x.ItemId, Name = x.Name, Qty = x.Qty, Why = x.Why }).ToList() };
        }

        public InnBuy Drop(string id, int n, out int dropped, out string error)
        {
            dropped = 0; error = null;
            if (Busy) return InnBuy.Wait;
            Calls.Add(id + " x" + n);
            foreach (BagStack s in Up.Items.Where(x => x.ItemId == id).OrderBy(x => x.Qty)) { int k = Math.Min(n - dropped, s.Qty); s.Qty -= k; dropped += k; }
            Up.Items.RemoveAll(x => x.Qty == 0);
            return dropped > 0 ? InnBuy.Done : InnBuy.Failed;
        }
    }

    public class DroppingTests
    {
        private static (Rig r, FakeDrop g) Make()
        {
            var r = new Rig();
            var g = new FakeDrop();
            r.Hub.Dropping = new DropFeed(g, r.S, r.Log.Add);
            r.Step(DropFeed.PollMs + 1);
            return (r, g);
        }

        private static JsonElement Last(Rig r, int conn = Rig.GuestConn) { return r.Net.Last(conn, "drop"); }
        private static int Stamp(Rig r) { return Last(r).GetProperty("stamp").GetInt32(); }
        private static string Items(Rig r) { return string.Join(",", Last(r).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetString() + " " + x.GetProperty("n").GetInt32() + "/" + x.GetProperty("have").GetInt32())); }
        private static int[] Votes(Rig r) { return Last(r).GetProperty("votes").EnumerateArray().Select(x => x.GetInt32()).ToArray(); }

        private static string Say(Rig r, int conn, string verb, string item = null, int n = 1, int list = 0)
        {
            r.Say(conn, new { type = "drop", verb, item, n, list });
            r.Step();
            JsonElement a = r.Net.Last(conn, "addonnote");
            Assert.Equal("drop", a.GetProperty("about").GetString());
            return a.GetProperty("text").GetString();
        }

        [Fact]
        public void Anyone_adds_and_nothing_is_dropped_until_more_than_half_say_so()
        {
            var (r, g) = Make();
            Assert.Equal("", Say(r, Rig.GuestConn, "add", "bandage", 4));
            Assert.Equal("", Say(r, Rig.HostConn, "add", "bell"));
            Assert.Equal("bandage 4/5,bell 1/1", Items(r));
            Say(r, Rig.GuestConn, "vote", list: Stamp(r));
            for (int i = 0; i < 60; i++) { foreach (int c in new[] { Rig.HostConn, Rig.GuestConn }) r.Say(c, new { type = "ping", n = 1 }); r.Step(1000); }
            Assert.Empty(g.Calls);
            Assert.Equal(new[] { 2 }, Votes(r));
            Assert.Equal("Quinn wants to drop this", r.Hub.Dropping.HostView().Status);       // the Shared Screen asks the host
            Say(r, Rig.HostConn, "vote", list: Stamp(r));
            r.Step(1000);
            Assert.Equal(new[] { "bandage x4", "bell x1" }, g.Calls);
            Assert.Equal("", Items(r));
            Assert.Null(r.Hub.Dropping.HostView());
            Assert.Contains(r.S.GetViewFor(1).Notices, x => x.Text == "Dropped: Bandage x4, Bell");
            r.Step(60000);
            Assert.Equal(2, g.Calls.Count);                                                   // once
        }

        [Fact]
        public void A_changed_list_starts_the_vote_again_and_an_old_vote_does_not_count()
        {
            var (r, g) = Make();
            Say(r, Rig.GuestConn, "add", "bell");
            int old = Stamp(r);
            Say(r, Rig.GuestConn, "vote", list: old);
            Say(r, Rig.GuestConn, "add", "bandage");
            Assert.Empty(Votes(r));
            Assert.Equal("The list just changed. Have another look", Say(r, Rig.HostConn, "vote", list: old));
            Say(r, Rig.HostConn, "vote", list: Stamp(r));
            Assert.Null(r.Hub.Dropping.HostView());                                           // the host has said yes: nothing on the Shared Screen
            Say(r, Rig.GuestConn, "wait");
            Assert.Empty(Votes(r));
            Say(r, Rig.GuestConn, "take", "bandage");
            Say(r, Rig.GuestConn, "take", "bell", 5);
            Assert.Equal("", Items(r));
            Assert.Equal("The list is empty", Say(r, Rig.HostConn, "vote", list: Stamp(r)));
            r.Step(5000);
            Assert.Empty(g.Calls);
        }

        // What is dropped is gone for good: a lost connection may lower the number of votes needed, never drop anything itself.
        [Theory]
        [InlineData("away")]
        [InlineData("takeover")]
        [InlineData("remove")]
        public void A_player_who_drops_out_starts_the_vote_again(string how)
        {
            var (r, g) = Make();
            Say(r, Rig.GuestConn, "add", "bell");
            int old = Stamp(r);
            Say(r, Rig.HostConn, "vote", list: old);
            if (how == "away") r.Hub.NetClosed(Rig.GuestConn); else if (how == "takeover") r.S.SetTakeover(1, 2, true); else r.S.FreeSeat(1, 2);
            for (int i = 0; i < 5; i++) { r.Say(Rig.HostConn, new { type = "ping", n = 1 }); r.Step(1000); }
            Assert.Empty(g.Calls);
            JsonElement now = Last(r, Rig.HostConn);
            Assert.Equal(0, now.GetProperty("votes").GetArrayLength());
            Assert.Equal(1, now.GetProperty("need").GetInt32());
            Assert.Equal("The list just changed. Have another look", Say(r, Rig.HostConn, "vote", list: old));
            Assert.Equal("", Say(r, Rig.HostConn, "vote", list: now.GetProperty("stamp").GetInt32()));
            r.Step(1000);
            Assert.Equal(new[] { "bell x1" }, g.Calls);
        }

        [Fact]
        public void A_player_the_host_plays_for_has_no_say()
        {
            var (r, g) = Make();
            Say(r, Rig.GuestConn, "add", "bell");
            r.S.SetTakeover(1, 2, true);
            r.Step(1000);
            Assert.Equal("The host is playing for you, so the host votes", Say(r, Rig.GuestConn, "vote", list: Stamp(r)));
            Assert.Empty(Votes(r));
            Say(r, Rig.HostConn, "vote", list: Stamp(r));
            r.Step(1000);
            Assert.Equal(new[] { "bell x1" }, g.Calls);
        }

        [Fact]
        public void Only_what_is_in_the_bag_and_may_go_can_be_listed()
        {
            var (r, g) = Make();
            Assert.Equal("This is the last trophy", Say(r, Rig.GuestConn, "add", "trophy"));
            Assert.Equal("That item is no longer in the bag", Say(r, Rig.GuestConn, "add", "ghost"));
            Say(r, Rig.GuestConn, "add", "bandage", 99);
            Assert.Equal("bandage 5/5", Items(r));
            Assert.Equal("All of it is in the list", Say(r, Rig.GuestConn, "add", "bandage"));
            Say(r, Rig.GuestConn, "vote", list: Stamp(r));
            g.Up.Items.RemoveAll(x => x.Qty == 4);                                            // given to a hero meanwhile
            r.Step(1000);
            Assert.Equal("bandage 1/1", Items(r));
            Assert.Empty(Votes(r));
        }

        [Fact]
        public void A_fight_stops_the_vote_and_keeps_the_list_and_a_busy_Shared_Screen_is_waited_for()
        {
            var (r, g) = Make();
            Say(r, Rig.GuestConn, "add", "bell");
            Say(r, Rig.GuestConn, "vote", list: Stamp(r));
            g.Up.Why = "Not during a fight";
            r.Step(1000);
            Assert.Empty(Votes(r));
            Assert.Equal("bell 1/1", Items(r));
            Assert.Equal("Not during a fight", Say(r, Rig.HostConn, "vote", list: Stamp(r)));
            g.Up.Why = null;
            g.Busy = true;
            r.Step(1000);
            foreach (int c in new[] { Rig.HostConn, Rig.GuestConn }) Say(r, c, "vote", list: Stamp(r));
            r.Step(1000); r.Step(1000);
            Assert.True(Last(r).GetProperty("busy").GetBoolean());
            Assert.Equal("Dropping. One moment", Say(r, Rig.GuestConn, "take", "bell"));
            g.Busy = false;
            r.Step(1000);
            Assert.Equal(new[] { "bell x1" }, g.Calls);

            Say(r, Rig.GuestConn, "add", "bandage");
            g.Busy = true;
            foreach (int c in new[] { Rig.HostConn, Rig.GuestConn }) Say(r, c, "vote", list: Stamp(r));
            for (int i = 0; i < 30; i++) r.Step(1000);
            Assert.False(Last(r).GetProperty("busy").GetBoolean());                           // given up, still in the list
            Assert.Equal("bandage 1/5", Items(r));
            Assert.Single(g.Calls);
        }

        [Fact]
        public void A_bag_that_cannot_be_read_drops_nothing_and_no_expedition_empties_the_list()
        {
            var (r, g) = Make();
            Say(r, Rig.GuestConn, "add", "bell");
            g.Throws = true;
            r.Step(1000);
            Assert.Equal(DropFeed.StuckWhy, Last(r).GetProperty("why").GetString());
            Assert.Equal(DropFeed.StuckWhy, Say(r, Rig.GuestConn, "vote", list: Stamp(r)));
            g.Throws = false;
            r.Step(1000);
            Assert.Equal("bell 1/1", Items(r));
            DropRead was = g.Up;
            g.Up = null;
            r.Step(1000);
            Assert.False(Last(r).GetProperty("open").GetBoolean());
            g.Up = was;
            r.Step(1000);
            Assert.Equal("", Items(r));
        }
    }
}
