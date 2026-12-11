using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>A phone that comes back gets the pings of the last 30 seconds it missed, once.</summary>
    public class MissedSignalTests
    {
        private static void Ping(Rig r, int conn, string react)
        {
            r.Say(conn, new { type = "signal", kind = "react", react });
            r.Hub.Pump();
        }

        private static string[] Texts(Rig r, int conn) { return r.Net.For(conn, "signal").Select(s => s.GetProperty("text").GetString()).ToArray(); }

        private static void Drop(Rig r, int conn)
        {
            r.Hub.NetClosed(conn);
            r.Hub.Pump();
        }

        [Fact]
        public void Pings_sent_while_the_line_was_down_arrive_once_after_reconnecting()
        {
            var r = new Rig();
            Drop(r, Rig.GuestConn);
            Ping(r, Rig.HostConn, "careful");
            r.Step(10000);
            Ping(r, Rig.HostConn, "go");
            r.Step(2000);

            r.Connect(7, r.GuestToken, "Quinn");
            Assert.Equal(new[] { "Ash: Careful!", "Ash: Go!" }, Texts(r, 7));
            var first = r.Net.For(7, "signal")[0];
            Assert.True(first.GetProperty("missed").GetBoolean());
            Assert.Equal(12, first.GetProperty("ago").GetInt32());
            Assert.Equal(2, r.Net.For(7, "signal")[1].GetProperty("ago").GetInt32());
            // the view first, then the missed pings
            int view = r.Net.Sent.FindIndex(p => p.Key == 7 && p.Value.Contains("\"type\":\"view\""));
            int sig = r.Net.Sent.FindIndex(p => p.Key == 7 && p.Value.Contains("\"type\":\"signal\""));
            Assert.True(view >= 0 && view < sig);

            r.Step(); r.Step();
            Assert.Equal(2, r.Net.For(7, "signal").Count);   // not again on later pumps

            Drop(r, 7);
            r.Connect(8, r.GuestToken, "Quinn");
            Assert.Empty(r.Net.For(8, "signal"));               // and not again on the next return
        }

        [Fact]
        public void Pings_older_than_thirty_seconds_are_left_out()
        {
            var r = new Rig();
            Drop(r, Rig.GuestConn);
            Ping(r, Rig.HostConn, "careful");
            r.Step(CoopHub.MissedSignalMs - 5000);
            Ping(r, Rig.HostConn, "go");
            r.Step(5001);
            r.Connect(7, r.GuestToken, "Quinn");
            Assert.Equal(new[] { "Ash: Go!" }, Texts(r, 7));
        }

        [Fact]
        public void Pings_that_reached_the_phone_and_its_own_pings_are_not_repeated()
        {
            var r = new Rig();
            Ping(r, Rig.HostConn, "nice");                     // the guest saw this one live
            Ping(r, Rig.GuestConn, "help");                    // the guest's own
            Assert.Single(r.Net.For(Rig.GuestConn, "signal"));
            Drop(r, Rig.GuestConn);
            r.Step(1000);
            r.Connect(7, r.GuestToken, "Quinn");
            Assert.Empty(r.Net.For(7, "signal"));
        }

        [Fact]
        public void A_device_seated_for_the_first_time_gets_no_old_pings()
        {
            var r = new Rig();
            Ping(r, Rig.HostConn, "careful");
            Ping(r, Rig.GuestConn, "go");
            r.Connect(9, "", "Mallory");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            Assert.Equal("seated", r.Net.Last(9, "welcome").GetProperty("status").GetString());
            Assert.Empty(r.Net.For(9, "signal"));
            Drop(r, 9);
            string token = r.Net.Last(9, "welcome").GetProperty("token").GetString();
            r.Connect(10, token, "Mallory");
            Assert.Empty(r.Net.For(10, "signal"));           // what was before its first seat is never "missed"
        }

        [Fact]
        public void A_line_that_died_silently_gets_what_the_page_says_it_never_showed()
        {
            var r = new Rig();
            Ping(r, Rig.HostConn, "nice");
            int saw = r.Net.Last(Rig.GuestConn, "signal").GetProperty("id").GetInt32();
            Ping(r, Rig.HostConn, "careful");                  // sent into the dead line: the phone never showed it
            r.Step(3000);
            r.Connect(7, r.GuestToken, "Quinn");              // a page without "signalSeen": the hub thinks it arrived
            Assert.Empty(r.Net.For(7, "signal"));

            Ping(r, Rig.HostConn, "go");                       // goes to conn 7, which dies silently too
            r.Step(1000);
            // A page that keeps the newest id it showed says so in its hello: the first one.
            r.Hub.NetConnected(8);
            r.Say(8, new { type = "hello", token = r.GuestToken, name = "Quinn", signalSeen = saw });
            r.Hub.Pump();
            Assert.Contains(7, r.Net.Closed);                   // the dead line was retired
            Assert.Equal(new[] { "Ash: Careful!", "Ash: Go!" }, Texts(r, 8));
        }

        [Fact]
        public void A_ping_not_yet_delivered_when_the_phone_returns_arrives_exactly_once()
        {
            var r = new Rig();
            Drop(r, Rig.GuestConn);
            r.Say(Rig.HostConn, new { type = "signal", kind = "react", react = "wait" });
            // the hub reads the ping and the guest's hello in the same pump
            r.Hub.NetConnected(7);
            r.Say(7, new { type = "hello", token = r.GuestToken, name = "Quinn" });
            r.Hub.Pump();
            r.Step();
            Assert.Equal(new[] { "Ash: Wait!" }, Texts(r, 7));
        }

        [Fact]
        public void A_page_that_says_it_saw_more_than_was_sent_gets_nothing_odd()
        {
            var r = new Rig();
            Drop(r, Rig.GuestConn);
            Ping(r, Rig.HostConn, "go");
            r.Hub.NetConnected(7);
            r.Say(7, new { type = "hello", token = r.GuestToken, name = "Quinn", signalSeen = 999 });
            r.Hub.Pump();
            Assert.Equal(new[] { "Ash: Go!" }, Texts(r, 7));   // a number it cannot have seen is ignored
        }
    }
}
