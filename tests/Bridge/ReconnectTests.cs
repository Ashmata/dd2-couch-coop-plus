using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// dd2-63: a guest whose line drops comes back to the same seat with its stored seat token, at home and through
    /// the relay, and home play does not depend on the relay being there.
    /// </summary>
    public class ReconnectTests
    {
        private const string RelayHost = "play.example.dev";
        private const string HomeHost = "192.168.1.20:26953";

        private static Rig RelayRig(string pin = "123456")
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetRouteHosts(new Dictionary<string, string> { { RelayHost, CoopHub.HowRelay } });
            if (pin != null) Assert.True(r.Hub.SetPin(pin));
            return r;
        }

        /// <summary>A sealed connection as the relay delivers it (RelayGuest: from this PC, forwarded, relay host name).</summary>
        private static void ViaRelay(Rig r, int conn, string token, string name, string pin = null)
        {
            string sid = r.OpenSealed(conn, "127.0.0.1", true, "198.51.100.23", RelayHost);
            if (pin == null) r.Say(conn, new { type = "hello", token, name, peer = sid });
            else r.Say(conn, new { type = "hello", token, name, peer = sid, pin });
            r.Hub.Pump();
        }

        private static void AtHome(Rig r, int conn, string token, string name, string pin = null)
        {
            string sid = r.OpenSealed(conn, "192.168.1.50", false, null, HomeHost);
            if (pin == null) r.Say(conn, new { type = "hello", token, name, peer = sid });
            else r.Say(conn, new { type = "hello", token, name, peer = sid, pin });
            r.Hub.Pump();
        }

        private static string Status(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("status").GetString(); }
        private static int SeatOf(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("seat").GetInt32(); }

        [Fact]
        public void Relay_guest_whose_line_closed_comes_back_to_the_same_seat_without_pin_or_accept()
        {
            var r = RelayRig();
            ViaRelay(r, 5, "", "Quinn", "123456");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            r.S.AssignHero(1, Fight.Vann, 2);
            r.Hub.NetClosed(5);                    // the relay closed the phone's line (RelayGuest gone)
            r.Hub.Pump();

            ViaRelay(r, 6, token, "Quinn");        // no PIN: the stored token is enough
            Assert.Equal("seated", Status(r, 6));
            Assert.Equal(2, SeatOf(r, 6));
            Assert.NotEmpty(r.Net.For(6, "view"));
            Assert.Empty(r.S.PendingJoins());
            Assert.Equal(2, r.S.OwnerOf(Fight.Vann));
            Assert.Contains(r.Log, l => l.Contains("conn 6 is seat 2") && l.Contains(CoopHub.HowRelay));
        }

        [Fact]
        public void Relay_guest_whose_line_died_silently_takes_its_seat_back_and_the_dead_line_is_retired()
        {
            var r = RelayRig();
            ViaRelay(r, 5, "", "Quinn", "123456");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            r.Net.Clear();

            ViaRelay(r, 6, token, "Quinn");        // the old line never said goodbye (phone went into a tunnel)
            Assert.Equal("seated", Status(r, 6));
            Assert.Equal(2, SeatOf(r, 6));
            Assert.Contains(5, r.Net.Closed);
            Assert.False(r.S.SeatExists(3));
            Assert.Empty(r.S.PendingJoins());
        }

        [Fact]
        public void Relay_guest_comes_back_on_home_wifi_with_the_same_token_when_the_relay_is_gone()
        {
            var r = RelayRig();
            ViaRelay(r, 5, "", "Quinn", "123456");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            r.Hub.NetClosed(5);
            r.Hub.SetRouteHosts(new Dictionary<string, string>());   // the relay failed: its way is gone from the panel
            r.Hub.Pump();

            AtHome(r, 7, token, "Quinn");
            Assert.Equal("seated", Status(r, 7));
            Assert.Equal(2, SeatOf(r, 7));
            Assert.Contains(r.Log, l => l.Contains("conn 7 is seat 2") && l.Contains("home network"));
        }

        [Fact]
        public void Home_guests_join_and_reconnect_with_the_relay_way_switched_off_or_failed()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);   // no relay was ever configured
            Assert.True(r.Hub.SetPin("123456"));
            AtHome(r, 5, "", "Couch", "123456");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            Assert.Equal("seated", Status(r, 5));

            r.Hub.SetRouteHosts(new Dictionary<string, string> { { RelayHost, CoopHub.HowRelay } });   // relay on
            r.Hub.SetRouteHosts(new Dictionary<string, string>());                                      // and gone again
            r.Hub.NetClosed(5);
            r.Hub.Pump();
            AtHome(r, 6, token, "Couch");
            Assert.Equal("seated", Status(r, 6));
            Assert.Equal(2, SeatOf(r, 6));
        }

        [Fact]
        public void Many_drops_in_a_row_never_make_a_second_seat()
        {
            var r = RelayRig();
            ViaRelay(r, 5, "", "Quinn", "123456");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            for (int conn = 6; conn < 16; conn++)
            {
                if (conn % 2 == 0) r.Hub.NetClosed(conn - 1);   // every other time the old line said goodbye first
                r.Hub.Pump();
                if (conn % 3 == 0) AtHome(r, conn, token, "Quinn");
                else ViaRelay(r, conn, token, "Quinn");
                Assert.Equal(2, SeatOf(r, conn));
            }
            Assert.False(r.S.SeatExists(3));
            Assert.Empty(r.S.PendingJoins());
        }
    }
}
