using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Play for them and Remove from the host's phone: the F8 panel's seat jobs, same code paths, same rules.</summary>
    public class HostPhoneSeatsTests
    {
        private static Rig Sealed() { return new Rig(sealedLinks: true); }

        [Fact]
        public void The_host_phone_plays_for_a_guest_and_gives_back()
        {
            var r = Sealed();
            r.Say(Rig.HostConn, new { type = "playFor", seat = 2, on = true });
            r.Hub.Pump();
            Assert.True(r.S.IsTakenOver(2));
            var note = r.Net.Last(Rig.HostConn, "hostnote");
            Assert.True(note.GetProperty("ok").GetBoolean());
            Assert.Equal("You play for Quinn now.", note.GetProperty("text").GetString());
            // the hero can now be ordered by the host, exactly as after the panel's Play for Them
            Assert.True(r.S.CanAct(Session.HostSeat, Fight.Vann));
            // the new seat picture reaches the host's phone
            r.Step();
            var seats = r.Net.Last(Rig.HostConn, "view").GetProperty("seats").EnumerateArray().ToList();
            Assert.True(seats.Single(s => s.GetProperty("seat").GetInt32() == 2).GetProperty("takeover").GetBoolean());

            r.Say(Rig.HostConn, new { type = "playFor", seat = 2, on = false });
            r.Hub.Pump();
            Assert.False(r.S.IsTakenOver(2));
            Assert.Equal("Quinn has control again.", r.Net.Last(Rig.HostConn, "hostnote").GetProperty("text").GetString());
        }

        [Fact]
        public void The_host_phone_removes_a_guest_and_frees_the_seat()
        {
            var r = Sealed();
            r.Say(Rig.HostConn, new { type = "remove", seat = 2 });
            r.Hub.Pump();
            Assert.Equal(CoopHub.Kicked, r.Net.Last(Rig.GuestConn, "bye").GetProperty("message").GetString());
            Assert.Contains(Rig.GuestConn, r.Net.Closed);
            Assert.False(r.S.SeatExists(2));                          // the seat is free
            Assert.Equal(Session.HostSeat, r.S.OwnerOf(Fight.Vann));  // and its heroes went to the host
            var note = r.Net.Last(Rig.HostConn, "hostnote");
            Assert.True(note.GetProperty("ok").GetBoolean());
            Assert.Equal("Quinn was removed. Their heroes are yours now.", note.GetProperty("text").GetString());
            Assert.DoesNotContain(Rig.HostConn, r.Net.Closed);
            r.Step();
            var seats = r.Net.Last(Rig.HostConn, "view").GetProperty("seats").EnumerateArray().ToList();
            Assert.DoesNotContain(seats, s => s.GetProperty("seat").GetInt32() == 2);

            // the forgotten phone comes back as a new device: it waits for Accept, it is not seated by its old token
            r.Connect(Rig.GuestConn + 1, r.GuestToken, "Quinn");
            Assert.Equal("pending", r.Net.Last(Rig.GuestConn + 1, "welcome").GetProperty("status").GetString());
        }

        [Fact]
        public void An_away_player_can_be_removed_too()
        {
            var r = Sealed();
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();
            Assert.Equal(SeatState.Away, r.S.StateOf(2));
            r.Say(Rig.HostConn, new { type = "remove", seat = 2 });
            r.Hub.Pump();
            Assert.False(r.S.SeatExists(2));
            Assert.Equal(Session.HostSeat, r.S.OwnerOf(Fight.Vann));
        }

        [Fact]
        public void Guests_cannot_play_for_or_remove_anyone()
        {
            var r = Sealed();
            r.Say(Rig.GuestConn, new { type = "remove", seat = 2 });
            r.Say(Rig.GuestConn, new { type = "playFor", seat = 2, on = true });
            r.Hub.Pump();
            Assert.False(r.S.IsTakenOver(2));
            Assert.Empty(r.Net.Closed);
            Assert.Empty(r.Net.For(Rig.GuestConn, "hostnote"));
        }

        [Fact]
        public void The_host_seat_and_missing_seats_are_refused_with_a_sentence()
        {
            var r = Sealed();
            r.Say(Rig.HostConn, new { type = "remove", seat = 1 });
            r.Hub.Pump();
            Assert.Equal("That is your own seat.", r.Net.Last(Rig.HostConn, "hostnote").GetProperty("text").GetString());
            r.Say(Rig.HostConn, new { type = "playFor", seat = 3, on = true });
            r.Hub.Pump();
            var note = r.Net.Last(Rig.HostConn, "hostnote");
            Assert.False(note.GetProperty("ok").GetBoolean());
            Assert.Equal("That player is not here any more.", note.GetProperty("text").GetString());
            r.Say(Rig.HostConn, new { type = "remove", seat = 99 });
            r.Hub.Pump();
            Assert.Equal("That player is not here any more.", r.Net.Last(Rig.HostConn, "hostnote").GetProperty("text").GetString());
            Assert.Empty(r.Net.Closed);
        }

        [Fact]
        public void A_plain_version_1_link_cannot_use_them()
        {
            var r = new Rig();
            r.Say(Rig.HostConn, new { type = "remove", seat = 2 });
            r.Say(Rig.HostConn, new { type = "playFor", seat = 2, on = true });
            r.Hub.Pump();
            Assert.Empty(r.Net.Closed);
            Assert.False(r.S.IsTakenOver(2));
        }
    }
}
