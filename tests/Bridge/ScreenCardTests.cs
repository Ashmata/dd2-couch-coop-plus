using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>A scripted Shared Screen: whatever <see cref="Up"/> holds is "on screen"; presses are recorded.</summary>
    public sealed class FakeScreens : IGameScreens
    {
        public ScreenRead Up;
        public bool Throws;
        public string Refusal;
        public readonly List<string> Calls = new List<string>();

        public ScreenRead Read()
        {
            if (Throws) throw new InvalidOperationException("boom");
            return Up;
        }

        public string Continue(ScreenRead s) { Calls.Add("continue " + s.Key); if (Refusal == null) Up = null; return Refusal; }
        public string Choose(ScreenRead s, string id) { Calls.Add("choose " + s.Key + " " + id); if (Refusal == null) Up = null; return Refusal; }

        public static ScreenRead Tutorial() { return new ScreenRead { Kind = ScreenKinds.Tutorial, Key = "tutorial:100", Title = "The Stagecoach", Text = "The Stagecoach is your <color=#fff>carriage</color>." }; }
        public static ScreenRead RunEnd() { return new ScreenRead { Kind = ScreenKinds.RunEnd, Key = "runEnd:1", Title = "Expedition failed", Lines = { "Score 120" } }; }
        public static ScreenRead Memory(uint hero)
        {
            return new ScreenRead
            {
                Kind = ScreenKinds.Memory, Key = "memory:" + hero, Title = "Choose a memory", Hero = hero, HeroName = "Vann",
                Options = { new ScreenOption { Id = "m1", Name = "Old Wound", Desc = "+5 HP" }, new ScreenOption { Id = "m2", Name = "Lost Love", Desc = "-stress" } }
            };
        }
    }

    public class ScreenCardTests
    {
        private static (Rig r, FakeScreens g) Make(bool party = false)
        {
            var r = party ? new Rig(party: new FakeParty()) : new Rig();
            var g = new FakeScreens();
            r.Hub.Screens = new ScreenFeed(g, r.S, r.Log.Add);
            r.Step(); // every phone gets its first (empty) "screens" now; later ones only when something changed
            return (r, g);
        }

        private static List<JsonElement> Cards(Rig r, int conn)
        {
            return r.Net.Last(conn, "screens").GetProperty("cards").EnumerateArray().ToList();
        }

        private static void Tick(Rig r) { r.Step(ScreenFeed.PollMs + 1); }

        [Fact]
        public void A_tutorial_shows_on_every_phone_and_anyone_closes_it()
        {
            var (r, g) = Make();
            g.Up = FakeScreens.Tutorial();
            Tick(r);
            foreach (int conn in new[] { Rig.HostConn, Rig.GuestConn })
            {
                var c = Cards(r, conn).Single();
                Assert.Equal("tutorial", c.GetProperty("kind").GetString());
                Assert.Equal("The Stagecoach is your carriage.", c.GetProperty("text").GetString());
                Assert.True(c.GetProperty("may").GetBoolean());
                Assert.Equal("Got it", c.GetProperty("button").GetString());
            }
            r.Say(Rig.GuestConn, new { type = "screen", key = "tutorial:100", verb = "continue" });
            r.Hub.Pump();
            Assert.Equal(new[] { "continue tutorial:100" }, g.Calls);
            Assert.True(r.Net.Last(Rig.GuestConn, "screennote").GetProperty("ok").GetBoolean());
            Tick(r);
            Assert.Empty(Cards(r, Rig.GuestConn));
        }

        [Fact]
        public void The_run_end_waits_until_every_phone_is_ready()
        {
            var (r, g) = Make();
            g.Up = FakeScreens.RunEnd();
            Tick(r);
            var c = Cards(r, Rig.GuestConn).Single();
            Assert.Equal("runEnd", c.GetProperty("kind").GetString());
            Assert.Equal(new[] { 1, 2 }, c.GetProperty("waiting").EnumerateArray().Select(x => x.GetInt32()));

            r.Say(Rig.GuestConn, new { type = "screen", key = "runEnd:1", verb = "ready" });
            Tick(r);
            Assert.Empty(g.Calls);
            c = Cards(r, Rig.HostConn).Single();
            Assert.Equal(new[] { 2 }, c.GetProperty("ready").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(new[] { 1 }, c.GetProperty("waiting").EnumerateArray().Select(x => x.GetInt32()));

            r.Say(Rig.GuestConn, new { type = "screen", key = "runEnd:1", verb = "unready" });
            r.Say(Rig.HostConn, new { type = "screen", key = "runEnd:1", verb = "ready" });
            Tick(r);
            Assert.Empty(g.Calls);
            r.Say(Rig.GuestConn, new { type = "screen", key = "runEnd:1", verb = "ready" });
            r.Hub.Pump();
            Assert.Equal(new[] { "continue runEnd:1" }, g.Calls);
        }

        [Fact]
        public void The_run_end_waits_for_a_dropped_player_until_the_host_plays_for_them_or_removes_them()
        {
            foreach (bool remove in new[] { true, false })
            {
                var (r, g) = Make();
                g.Up = FakeScreens.RunEnd();
                Tick(r);
                r.Hub.NetClosed(Rig.GuestConn);
                r.Say(Rig.HostConn, new { type = "screen", key = "runEnd:1", verb = "ready" });
                for (int i = 0; i < 30; i++) { r.Say(Rig.HostConn, new { type = "ping", n = 1 }); r.Step(1000); }
                Assert.Empty(g.Calls);
                Assert.Equal(new[] { 2 }, Cards(r, Rig.HostConn).Single().GetProperty("waiting").EnumerateArray().Select(x => x.GetInt32()));
                Assert.Contains("The end of the expedition waits for Quinn, who is away.", r.Hub.Panel.Status);
                if (remove) r.Hub.KickSeat(2, forget: true); else r.Hub.SetTakeover(2, true);
                Tick(r);
                Assert.Equal(new[] { "continue runEnd:1" }, g.Calls);
            }
        }

        [Fact]
        public void The_run_end_waits_for_the_host_too()
        {
            var (r, g) = Make();
            g.Up = FakeScreens.RunEnd();
            Tick(r);
            r.Hub.NetClosed(Rig.HostConn);
            Tick(r);
            r.Say(Rig.GuestConn, new { type = "screen", key = "runEnd:1", verb = "ready" });
            r.Hub.Pump();
            Assert.Empty(g.Calls);                                 // back on their phone, or a click on the PC
            r.Connect(8, r.HostToken, "Ash");
            r.Say(8, new { type = "screen", key = "runEnd:1", verb = "ready" });
            r.Hub.Pump();
            Assert.Equal(new[] { "continue runEnd:1" }, g.Calls);
        }

        [Fact]
        public void The_heros_owner_chooses_the_memory()
        {
            var (r, g) = Make();
            g.Up = FakeScreens.Memory(Fight.Vann); // Vann belongs to Quinn (seat 2)
            Tick(r);
            var host = Cards(r, Rig.HostConn).Single();
            Assert.False(host.GetProperty("may").GetBoolean());
            Assert.Equal("Quinn", host.GetProperty("chooserName").GetString());
            Assert.True(Cards(r, Rig.GuestConn).Single().GetProperty("may").GetBoolean());
            Assert.Equal(2, host.GetProperty("options").GetArrayLength());

            r.Say(Rig.HostConn, new { type = "screen", key = "memory:" + Fight.Vann, verb = "choose", option = "m1" });
            r.Hub.Pump();
            Assert.Empty(g.Calls);
            Assert.Equal("Quinn chooses this hero's memory", r.Net.Last(Rig.HostConn, "screennote").GetProperty("text").GetString());

            r.Say(Rig.GuestConn, new { type = "screen", key = "memory:" + Fight.Vann, verb = "choose", option = "m9" });
            r.Hub.Pump();
            Assert.Equal("That memory is no longer offered", r.Net.Last(Rig.GuestConn, "screennote").GetProperty("text").GetString());
            r.Say(Rig.GuestConn, new { type = "screen", key = "memory:" + Fight.Vann, verb = "choose", option = "m2" });
            r.Hub.Pump();
            Assert.Equal(new[] { "choose memory:" + Fight.Vann + " m2" }, g.Calls);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void An_away_owners_memory_waits_until_the_host_plays_for_them_or_removes_them(bool remove)
        {
            var (r, g) = Make();
            r.Hub.NetClosed(Rig.GuestConn);
            Tick(r);
            Assert.DoesNotContain("memory", r.Hub.Panel.Status ?? "");
            g.Up = FakeScreens.Memory(Fight.Vann);
            Tick(r);
            Assert.Contains("The memory waits for Quinn", r.Hub.Panel.Status);     // F8 says so as soon as the memory is up
            var host = Cards(r, Rig.HostConn).Single();
            Assert.False(host.GetProperty("may").GetBoolean());
            Assert.Contains("The memory waits for Quinn, who is away. Play for Them or Remove", host.GetProperty("text").GetString());
            r.Say(Rig.HostConn, new { type = "screen", key = "memory:" + Fight.Vann, verb = "choose", option = "m1" });
            r.Hub.Pump();
            Assert.Empty(g.Calls);

            if (remove) r.S.FreeSeat(1, 2); else r.S.SetTakeover(1, 2, true);
            Tick(r);
            host = Cards(r, Rig.HostConn).Single();
            Assert.True(host.GetProperty("may").GetBoolean());
            Assert.DoesNotContain("away", host.GetProperty("text").GetString());
            Assert.DoesNotContain("memory", r.Hub.Panel.Status ?? "");
            r.Say(Rig.HostConn, new { type = "screen", key = "memory:" + Fight.Vann, verb = "choose", option = "m1" });
            r.Hub.Pump();
            Assert.Single(g.Calls);
        }

        [Fact]
        public void A_screen_that_cannot_be_read_becomes_the_needs_a_click_card()
        {
            var (r, g) = Make();
            g.Throws = true;
            Tick(r);
            var c = Cards(r, Rig.GuestConn).Single();
            Assert.Equal("stuck", c.GetProperty("kind").GetString());
            Assert.Equal(ScreenFeed.StuckTitle, c.GetProperty("title").GetString());
            Assert.Equal("Continue", c.GetProperty("button").GetString());
            Assert.Contains(r.Log, l => l.Contains("screen read failed"));
            r.Say(Rig.GuestConn, new { type = "screen", key = c.GetProperty("key").GetString(), verb = "continue" });
            r.Hub.Pump();
            Assert.Equal(new[] { "continue stuck:read-error" }, g.Calls);

            // the adapter's own "up but unreadable" answer looks the same
            g.Throws = false;
            g.Up = ScreenFeed.Stuck("results");
            Tick(r);
            Assert.Equal(ScreenFeed.StuckTitle, Cards(r, Rig.HostConn).Single().GetProperty("title").GetString());
        }

        [Fact]
        public void A_press_on_a_screen_that_moved_on_is_refused_and_a_refusal_is_told()
        {
            var (r, g) = Make();
            g.Up = FakeScreens.Tutorial();
            Tick(r);
            g.Up = FakeScreens.RunEnd();
            r.Say(Rig.GuestConn, new { type = "screen", key = "tutorial:100", verb = "continue" });
            r.Hub.Pump();
            Assert.Empty(g.Calls);
            Assert.Equal("That screen has already moved on", r.Net.Last(Rig.GuestConn, "screennote").GetProperty("text").GetString());

            g.Up = FakeScreens.Tutorial();
            g.Refusal = "Finish what is open on the Shared Screen first";
            Tick(r);
            r.Say(Rig.GuestConn, new { type = "screen", key = "tutorial:100", verb = "continue" });
            r.Hub.Pump();
            var note = r.Net.Last(Rig.GuestConn, "screennote");
            Assert.False(note.GetProperty("ok").GetBoolean());
            Assert.Equal(g.Refusal, note.GetProperty("text").GetString());
        }

        [Fact]
        public void A_hero_death_is_told_to_the_owner_and_noted_for_everyone()
        {
            var (r, g) = Make();
            r.Game.Snap = Fight.Base();
            r.Step(1100);                                  // outside a fight the hub reads the game once a second
            r.Game.Snap = Fight.Base();
            r.Game.Snap.Actors.Single(a => a.Id == Fight.Vann).Alive = false;
            r.Step();
            Tick(r);
            var mine = Cards(r, Rig.GuestConn).Single();
            Assert.Equal("heroDeath", mine.GetProperty("kind").GetString());
            Assert.Equal("Vann has died", mine.GetProperty("title").GetString());
            Assert.Contains("Man-at-Arms", mine.GetProperty("text").GetString());
            Assert.Empty(Cards(r, Rig.HostConn));
            Assert.Contains(r.Net.Last(Rig.HostConn, "view").GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString() == "Vann has died (Quinn's hero)");

            // the same death is told once, even when the fight keeps listing the fallen hero
            r.Step();
            r.Step();
            r.S.AddNotice("later");
            r.Step();
            Assert.Single(r.Net.Last(Rig.HostConn, "view").GetProperty("notices").EnumerateArray().Where(n => n.GetProperty("text").GetString().StartsWith("Vann has died")));

            r.Say(Rig.GuestConn, new { type = "screen", key = "death:" + Fight.Vann, verb = "ok" });
            r.Hub.Pump();
            Tick(r);
            Assert.Empty(Cards(r, Rig.GuestConn));
        }

        [Fact]
        public void A_death_on_the_party_sheets_counts_too_and_the_card_expires()
        {
            var (r, g) = Make(party: true);
            r.Party.Snap.Heroes.First(h => h.Id == Fight.Vann).Alive = false;
            r.Step(1100);
            Tick(r);
            Assert.Equal("heroDeath", Cards(r, Rig.GuestConn).Single().GetProperty("kind").GetString());
            r.Step(ScreenFeed.DeathCardMs + 1);
            Tick(r);
            Assert.Empty(Cards(r, Rig.GuestConn));
        }

        [Fact]
        public void Without_screen_cards_the_screen_message_is_ignored()
        {
            var r = new Rig();
            r.Say(Rig.GuestConn, new { type = "screen", key = "x", verb = "continue" });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(Rig.GuestConn, "screennote"));
            Assert.Empty(r.Net.For(Rig.GuestConn, "screens"));
        }
    }
}
