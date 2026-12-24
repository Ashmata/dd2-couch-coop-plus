using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The player screen's messages: pass a hero on, ask for one, answer. Quinn (guest) plays Vann, Ash (host) the rest.</summary>
    public class HeroMoveTests
    {
        private static JsonElement HeroIn(Rig r, int conn, uint id)
        {
            return JsonDocument.Parse(r.Net.Views[conn]).RootElement.GetProperty("heroes").EnumerateArray().Single(h => h.GetProperty("id").GetUInt32() == id);
        }

        private static JsonElement[] Asks(Rig r, int conn) { return JsonDocument.Parse(r.Net.Views[conn]).RootElement.GetProperty("asks").EnumerateArray().ToArray(); }

        [Fact]
        public void A_guest_asks_the_host_says_yes_and_the_guest_passes_it_back()
        {
            var r = new Rig();
            r.Show(Fight.Base());
            r.Step();
            r.Say(Rig.GuestConn, new { type = "hero", verb = "ask", hero = Fight.Dismas });
            r.Step();
            Assert.Equal("Asked Ash.", r.Net.Last(Rig.GuestConn, "heronote").GetProperty("text").GetString());
            var mine = Asks(r, Rig.HostConn).Single();
            Assert.True(mine.GetProperty("answer").GetBoolean());
            Assert.False(Asks(r, Rig.GuestConn).Single().GetProperty("answer").GetBoolean());
            Assert.Contains("Quinn asks Ash for Dismas", r.S.GetViewFor(1).Notices.Select(n => n.Text));

            r.Say(Rig.HostConn, new { type = "hero", verb = "answer", id = mine.GetProperty("id").GetInt32(), yes = true });
            r.Step();
            Assert.Equal(2, HeroIn(r, Rig.GuestConn, Fight.Dismas).GetProperty("owner").GetInt32());
            Assert.Equal(1, HeroIn(r, Rig.GuestConn, Fight.Dismas).GetProperty("was").GetInt32());
            Assert.Empty(Asks(r, Rig.HostConn));

            r.Say(Rig.GuestConn, new { type = "hero", verb = "move", hero = Fight.Dismas, seat = 1 });
            r.Step();
            Assert.Equal(1, r.S.OwnerOf(Fight.Dismas));
        }

        [Fact]
        public void A_guest_cannot_take_and_the_host_can_force()
        {
            var r = new Rig();
            r.Show(Fight.Base());
            r.Step();
            r.Say(Rig.GuestConn, new { type = "hero", verb = "move", hero = Fight.Dismas, seat = 2 });
            r.Step();
            Assert.False(r.Net.Last(Rig.GuestConn, "heronote").GetProperty("ok").GetBoolean());
            Assert.Equal(1, r.S.OwnerOf(Fight.Dismas));
            r.Say(Rig.HostConn, new { type = "hero", verb = "move", hero = Fight.Vann, seat = 1 });
            r.Step();
            Assert.Equal(1, r.S.OwnerOf(Fight.Vann));
            r.Say(Rig.HostConn, new { type = "hero", verb = "move", hero = Fight.Vann, seat = 9 });
            r.Say(Rig.HostConn, new { type = "hero", verb = "nonsense" });
            r.Step();
            Assert.Equal(1, r.S.OwnerOf(Fight.Vann));
        }

        [Fact]
        public void A_hero_on_their_turn_goes_over_when_the_turn_is_done()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.Step();
            r.Say(Rig.HostConn, new { type = "hero", verb = "move", hero = Fight.Vann, seat = 1 });
            r.Step();
            Assert.Equal(2, r.S.OwnerOf(Fight.Vann));
            Assert.Equal(1, HeroIn(r, Rig.GuestConn, Fight.Vann).GetProperty("next").GetInt32());
            r.Show(Fight.Busy(Fight.EnemyA));
            r.Step();
            Assert.Equal(1, r.S.OwnerOf(Fight.Vann));
        }

        [Fact]
        public void A_slow_phone_is_told_apart_and_does_not_flicker()
        {
            var r = new Rig();
            r.Say(Rig.GuestConn, new { type = "ping", n = 1, ms = 700 });
            r.Step();
            bool Slow() => JsonDocument.Parse(r.Net.Views[Rig.HostConn]).RootElement.GetProperty("seats").EnumerateArray().Single(s => s.GetProperty("seat").GetInt32() == 2).GetProperty("slow").GetBoolean();
            Assert.True(Slow());
            r.Say(Rig.GuestConn, new { type = "ping", n = 2, ms = 300 });
            r.Step();
            Assert.True(Slow());
            r.Say(Rig.GuestConn, new { type = "ping", n = 3, ms = 80 });
            r.Step();
            Assert.False(Slow());
        }
    }
}
