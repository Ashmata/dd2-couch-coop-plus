using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class PcRemoteTests
    {
        private sealed class Pc : IPcInput
        {
            public readonly List<string> Log = new List<string>();
            public bool Ready { get; set; } = true;
            public bool PanelOpen { get; set; }
            public void Move(int dx, int dy) { Log.Add("move " + dx + " " + dy); }
            public void Wheel(int n) { Log.Add("wheel " + n); }
            public bool Press(string key, bool down) { if (key == "f4") return false; Log.Add((down ? "+" : "-") + key); return true; }
        }

        private static Dictionary<string, string> Msg(string keys, string tap = "", string dx = "0") { return new Dictionary<string, string> { ["keys"] = keys, ["tap"] = tap, ["dx"] = dx }; }

        [Fact]
        public void Held_keys_are_let_go_when_the_phone_goes_quiet_or_the_game_loses_focus()
        {
            var pc = new Pc();
            var r = new PcRemote(pc);
            r.Handle(1, Msg("w"), 0);
            r.Update(600);
            Assert.Equal(new[] { "+w" }, pc.Log);
            r.Update(700);
            Assert.Equal(new[] { "+w", "-w" }, pc.Log);
            r.Handle(1, Msg("w"), 1000);
            pc.Ready = false;
            r.Update(1001);
            Assert.Equal("-w", pc.Log[3]);
            Assert.False(r.Handle(1, Msg("w"), 1100));
            Assert.Equal(4, pc.Log.Count);
        }

        [Fact]
        public void A_tap_lasts_long_enough_to_count_and_moves_are_limited()
        {
            var pc = new Pc();
            var r = new PcRemote(pc);
            r.Handle(1, Msg("", "lmb f4", "99999"), 0);
            r.Update(50);
            Assert.Equal(new[] { "move 600 0", "+lmb" }, pc.Log);
            r.Update(80);
            Assert.Equal("-lmb", pc.Log[2]);
        }

        [Fact]
        public void Guests_need_the_hosts_yes_and_their_clicks_stay_theirs()
        {
            var pc = new Pc();
            var r = new PcRemote(pc);
            Assert.False(r.Handle(2, Msg("w", "lmb"), 0));
            Assert.Empty(pc.Log);
            r.GuestsMay = true;
            r.Handle(2, Msg("w"), 1000);
            Assert.Equal(1, r.Clicker(1000));                 // driving is not a click
            r.Handle(1, Msg("w"), 1010);
            r.Handle(2, Msg("", "lmb"), 1200);                // the guest lets go of W, the host still holds it
            Assert.Equal(new[] { "+w", "+lmb" }, pc.Log);
            Assert.Equal(2, r.Clicker(1300));
            Assert.Equal(1, r.Clicker(1600));
            r.Handle(1, Msg(""), 1650);
            Assert.Contains("-w", pc.Log);
            pc.Log.Clear();
            pc.PanelOpen = true;                              // the F8 panel lets people in: hands off
            r.Handle(2, Msg("d", "lmb enter"), 2000);
            Assert.DoesNotContain("+lmb", pc.Log);
            Assert.DoesNotContain("+enter", pc.Log);
            Assert.Contains("+d", pc.Log);
            r.GuestsMay = false;
            r.Update(2010);
            Assert.Contains("-d", pc.Log);
        }

        [Fact]
        public void The_hosts_phone_takes_seat_one_and_replaces_an_earlier_one()
        {
            var s = new Session(new FakeRandom(), new FakeClock());
            s.CreateHostSeat("Host");
            var first = s.ClaimHostSeat(s.RequestJoin(s.SessionToken, "Ash").PendingId);
            Assert.Equal(1, first.Seat);
            Assert.Equal("Ash", s.NameOf(1));
            var second = s.ClaimHostSeat(s.RequestJoin(s.SessionToken, "Ash").PendingId);
            Assert.Equal(JoinCode.Rejected, s.Reconnect(first.Token).Code);
            Assert.Equal(1, s.Reconnect(second.Token).Seat);
        }
    }
}
