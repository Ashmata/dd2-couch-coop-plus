using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// The watch link (docs/screen-share.md): a device that only watches never gets a seat; it always waits for the
    /// host's Accept (no setting skips that), then may watch the screen share and ask for the normal join link's QR code.
    /// Also: only the game window may be shared.
    /// </summary>
    public class WatcherTests
    {
        private const int ShareConn = 9, Tv = 50;

        private static Rig Table()
        {
            var r = new Rig(sealedLinks: true);
            r.Hub.LanAddress = "192.168.1.20";
            return r;
        }

        private static void OpenShare(Rig r, string src = "window:777:0", string surface = "window")
        {
            if (r.Hub.GameWindowId == null) r.Hub.GameWindowId = "window:777:0";   // the bridge always sets it before a share window opens
            SealedChannel.TryParseKey(r.Hub.ShareKeyText, out byte[] shareKey);
            r.Link.OpenWith(ShareConn, shareKey);
            r.Hub.NetOpened(new ClientInfo { Id = ShareConn, Sealed = true, ShareTool = true, PeerAddress = "127.0.0.1", Host = "127.0.0.1:1" });
            r.Hub.Pump();
            r.Say(ShareConn, new { type = "hello", peer = r.Net.Last(ShareConn, "hi").GetProperty("sid").GetString(), role = "share" });
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, src, surface });
            r.Step();
        }

        /// <summary>Opens the watch link on a new device and says hello as a watcher.</summary>
        private static JsonElement WatchLink(Rig r, int conn, string name = "Quinn's TV", string token = "", string address = "203.0.113.9")
        {
            r.Link.Open(conn);
            r.Hub.NetOpened(new ClientInfo { Id = conn, Sealed = true, PeerAddress = address, DisplayRemote = address });
            r.Hub.Pump();
            string sid = r.Net.Last(conn, "hi").GetProperty("sid").GetString();
            r.Say(conn, new { type = "hello", peer = sid, role = "watch", name, token });
            r.Hub.Pump();
            return r.Net.Last(conn, "welcome");
        }

        [Fact]
        public void A_waiting_watcher_that_comes_back_keeps_its_one_place()
        {
            var r = Table();
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            int id = r.Hub.GetViewers().Single().Id;
            for (int i = 1; i < 8; i++)
            {
                var w = WatchLink(r, Tv + i, token: token);
                Assert.Equal("pending", w.GetProperty("status").GetString());
                Assert.Contains(Tv + i - 1, r.Net.Closed);
            }
            r.Hub.NetClosed(Tv);                                                     // the old lines end later
            Assert.Equal(id, r.Hub.GetViewers().Single().Id);
            Assert.True(r.Hub.ApproveViewer(id));
            Assert.Equal("watch", r.Net.Last(Tv + 7, "welcome").GetProperty("status").GetString());
        }

        // Play test 2026-12-23: a watcher's line dropped for a moment. Remove still ends the picture at once.
        [Fact]
        public void A_watchers_picture_survives_a_dropped_line_but_not_the_hosts_remove()
        {
            var r = Table();
            OpenShare(r);
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            Assert.True(r.Hub.ApproveViewer(r.Hub.GetViewers().Single().Id));
            r.Say(Tv, new { type = "watch", on = true });
            r.Hub.Pump();
            int w = r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32();
            r.Say(ShareConn, new { type = "peer", w, state = "connected" });
            r.Hub.NetClosed(Tv);
            r.Step(5000);
            Assert.Equal("watch", WatchLink(r, Tv + 1, token: token).GetProperty("status").GetString());
            r.Say(Tv + 1, new { type = "watch", on = true, keep = w });
            r.Step(60000);
            Assert.Empty(r.Net.For(ShareConn, "gone"));
            Assert.Equal(1, r.Hub.ShareState.Watching);
            r.Say(Tv + 1, new { type = "ping", n = 1 });
            Assert.True(r.Hub.RemoveViewer(r.Hub.GetViewers().Single().Id));
            r.Step();
            Assert.Equal(w, r.Net.Last(ShareConn, "gone").GetProperty("w").GetInt32());
        }

        // Review 2026-12-24: while their line was down, a watcher was not in F8 and could not be removed.
        [Fact]
        public void A_watcher_whose_line_dropped_can_still_be_removed()
        {
            var r = Table();
            OpenShare(r);
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            r.Hub.ApproveViewer(r.Hub.GetViewers().Single().Id);
            r.Say(Tv, new { type = "watch", on = true });
            r.Hub.Pump();
            int w = r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32();
            r.Say(ShareConn, new { type = "peer", w, state = "connected" });
            r.Hub.NetClosed(Tv);
            r.Step(1000);
            r.Say(ShareConn, new { type = "peer", w, state = "connecting" });          // the picture broke off with the Wi-Fi
            r.Step(1000);
            Assert.Empty(r.Net.For(ShareConn, "gone"));
            Assert.True(r.Hub.GetViewers().Single().Lost);
            Assert.True(r.Hub.RemoveViewer(r.Hub.GetViewers().Single().Id));
            r.Step();
            Assert.Single(r.Net.For(ShareConn, "gone"));
            Assert.Empty(r.Hub.GetViewers());
            Assert.Equal("pending", WatchLink(r, Tv + 1, token: token).GetProperty("status").GetString());
        }

        [Fact]
        public void Four_waiting_phones_and_a_watcher_from_one_house_all_fit()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < 4; i++) r.Connect(20 + i, "", "Guest " + i, "203.0.113.9");
            Assert.Equal("pending", WatchLink(r, Tv).GetProperty("status").GetString());
        }

        [Fact]
        public void A_watcher_with_the_link_waits_in_the_accept_list_and_gets_nothing_until_the_host_accepts()
        {
            var r = Table();
            OpenShare(r);
            r.Net.Clear();
            var w = WatchLink(r, Tv);
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(0, w.GetProperty("seat").GetInt32());
            var pending = r.Hub.Panel.Pending.Single();
            Assert.True(pending.Watch);
            Assert.True(pending.Id > CoopHub.ViewerIdBase);
            Assert.True(r.Hub.GetPendingDetails().Single().Watch);
            Assert.Empty(r.S.PendingJoins());                                        // not a player join
            Assert.False(r.Hub.GetViewers().Single().Approved);

            // The link alone shows nothing: no screen share, no join code, no game state, whatever it asks for and however often.
            r.Say(Tv, new { type = "watch", on = true });
            r.Say(Tv, new { type = "qr", @base = "https://play.example/g/abcdefghijklmnop/" });
            r.Say(Tv, new { type = "join", id = pending.Id, ok = true });           // it cannot accept itself
            r.Say(Tv, new { type = "hello", role = "watch", name = "Quinn's TV" });   // nor does asking again help
            r.Show(Fight.Select(Fight.Vann));
            r.Step(1000);
            Assert.All(r.Net.For(Tv), m => Assert.Contains(m.GetProperty("type").GetString(), new[] { "hi", "welcome" }));
            Assert.All(r.Net.For(Tv, "welcome"), m => Assert.Equal("pending", m.GetProperty("status").GetString()));
            Assert.Empty(r.Net.For(ShareConn, "want"));
            Assert.Single(r.Hub.Panel.Pending);
            Assert.False(r.Hub.GetViewers().Single().Approved);

            Assert.Equal(JoinCode.Seated, r.Hub.ApprovePending(pending.Id).Code);
            Assert.Equal("watch", r.Net.Last(Tv, "welcome").GetProperty("status").GetString());
            Assert.Empty(r.Hub.Panel.Pending);
            r.Step();
            Assert.Empty(r.Net.For(Tv, "view"));                                     // never game state
            Assert.Equal(2, r.S.GetViewFor(Session.HostSeat).Seats.Count);           // no seat taken
            var v = r.Hub.GetViewers().Single();
            Assert.True(v.Approved);
            Assert.Equal("Quinn's TV", v.Name);
        }

        [Fact]
        public void An_admitted_watcher_watches_like_a_player_and_cannot_act()
        {
            var r = Table();
            OpenShare(r);
            WatchLink(r, Tv);
            r.Hub.ApprovePending(r.Hub.Panel.Pending.Single().Id);
            r.Step();
            Assert.True(r.Net.Last(Tv, "share").GetProperty("on").GetBoolean());
            r.Say(Tv, new { type = "watch", on = true });
            r.Hub.Pump();
            var want = r.Net.Last(ShareConn, "want");
            Assert.Equal(0, want.GetProperty("seat").GetInt32());
            Assert.True(want.GetProperty("viewer").GetBoolean());
            Assert.True(want.GetProperty("remote").GetBoolean());
            Assert.Equal("Quinn's TV", want.GetProperty("name").GetString());
            int w = want.GetProperty("w").GetInt32();
            r.Say(ShareConn, new { type = "rtc", w, kind = "offer", sdp = "v=0 offer" });
            r.Say(Tv, new { type = "rtc", w, kind = "answer", sdp = "v=0 answer" });
            r.Hub.Pump();
            Assert.Equal("offer", r.Net.Last(Tv, "rtc").GetProperty("kind").GetString());
            Assert.Equal("answer", r.Net.Last(ShareConn, "rtc").GetProperty("kind").GetString());

            r.Say(Tv, new { type = "signal", kind = "react", react = "go" });
            r.Say(Tv, new { type = "act", id = "x1", v = 1, kind = "pass", hero = Fight.Vann });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(Rig.GuestConn, "signal"));
            Assert.Equal("notYours", r.Net.Last(Tv, "result").GetProperty("code").GetString());
            Assert.Empty(r.Game.Calls);
        }

        [Fact]
        public void A_refused_watcher_is_not_asked_again_and_a_removed_one_stops_at_once()
        {
            var r = Table();
            OpenShare(r);
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            Assert.True(r.Hub.RejectPending(r.Hub.Panel.Pending.Single().Id));
            Assert.Equal("rejected", r.Net.Last(Tv, "welcome").GetProperty("status").GetString());
            Assert.Equal("rejected", WatchLink(r, Tv + 1, token: token).GetProperty("status").GetString());
            Assert.Empty(r.Hub.Panel.Pending);

            WatchLink(r, Tv + 2, "Mara's laptop");
            int id = r.Hub.Panel.Pending.Single().Id;
            r.Hub.ApprovePending(id);
            r.Step();
            r.Say(Tv + 2, new { type = "watch", on = true });
            r.Hub.Pump();
            int w = r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32();
            Assert.True(r.Hub.RemoveViewer(id));
            r.Step();
            Assert.Equal(CoopHub.ViewerRemoved, r.Net.Last(Tv + 2, "bye").GetProperty("message").GetString());
            Assert.Equal(w, r.Net.Last(ShareConn, "gone").GetProperty("w").GetInt32());
            Assert.Empty(r.Hub.GetViewers());
        }

        [Fact]
        public void An_admitted_device_comes_back_without_asking()
        {
            var r = Table();
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            r.Hub.ApprovePending(r.Hub.Panel.Pending.Single().Id);
            r.Hub.NetClosed(Tv);
            r.Step();
            Assert.Empty(r.Hub.GetViewers());
            var again = WatchLink(r, Tv + 1, token: token);                          // no second Accept
            Assert.Equal("watch", again.GetProperty("status").GetString());
            Assert.Equal(token, again.GetProperty("token").GetString());
        }

        [Fact]
        public void Nothing_can_be_set_to_let_a_watcher_in_without_the_hosts_accept()
        {
            // The old "Watchers need" choice is gone for good: the hub has nothing to set, so a settings file cannot switch Accept off.
            Assert.Null(typeof(CoopHub).Assembly.GetType("Dd2CouchCoopPlus.Plugin.Coop.WatchGate"));
            Assert.DoesNotContain(typeof(CoopHub).GetMembers(), m => m.Name.Contains("WatchGate") || m.Name.Contains("Gate"));

            // A made-up or someone else's token is no way round it either: only a token the host accepted admits.
            var r = Table();
            Assert.Equal("pending", WatchLink(r, Tv, token: "00000000000000000000000000000000").GetProperty("status").GetString());
            Assert.Equal("pending", WatchLink(r, Tv + 1, token: r.GuestToken).GetProperty("status").GetString());   // a player's seat token is not a watch pass
            Assert.Equal(2, r.Hub.Panel.Pending.Count);
            Assert.DoesNotContain(r.Hub.GetViewers(), v => v.Approved);
        }

        [Fact]
        public void One_waiting_watcher_too_many_is_declined_and_players_can_still_ask()
        {
            var r = Table();
            for (int i = 0; i < CoopHub.MaxPendingViewers; i++)
                Assert.Equal("pending", WatchLink(r, Tv + i, "TV " + i).GetProperty("status").GetString());
            var w = WatchLink(r, Tv + 20, "One too many");
            Assert.Equal("rejected", w.GetProperty("status").GetString());
            Assert.Equal(CoopHub.PendingFull, w.GetProperty("message").GetString());
            Assert.Equal(CoopHub.MaxPendingViewers, r.Hub.GetViewers().Count);
            Assert.DoesNotContain(r.Hub.GetViewers(), v => v.Approved);

            r.Connect(Tv + 30, "", "Dana");                                // a player still gets to ask
            Assert.Equal("pending", r.Net.Last(Tv + 30, "welcome").GetProperty("status").GetString());

            // Room again once the host deals with one.
            Assert.True(r.Hub.RejectPending(r.Hub.GetViewers()[0].Id));
            Assert.Equal("pending", WatchLink(r, Tv + 21, "Now there is room").GetProperty("status").GetString());
        }

        [Fact]
        public void A_new_link_leaves_the_hosts_screen_share_running_and_an_accepted_watcher_comes_back_without_asking()
        {
            var r = Table();
            OpenShare(r);
            string token = WatchLink(r, Tv).GetProperty("token").GetString();
            r.Hub.ApprovePending(r.Hub.Panel.Pending.Single().Id);
            string refused = WatchLink(r, Tv + 4, "Refused").GetProperty("token").GetString();
            Assert.True(r.Hub.RejectPending(r.Hub.Panel.Pending.Single().Id));
            r.Hub.NetClosed(Tv + 4);
            string waiting = WatchLink(r, Tv + 1, "Not let in yet").GetProperty("token").GetString();
            r.Step();
            r.Net.Clear();

            r.Hub.RotateKey();
            Assert.Empty(r.Net.For(ShareConn, "bye"));                               // the share page has a key of its own: it carries on
            Assert.DoesNotContain(ShareConn, r.Net.Closed);
            Assert.True(r.Hub.ShareState.On);
            Assert.True(r.Hub.ShareState.PageOpen);
            Assert.Contains(Tv, r.Net.Closed);                                       // every device on the old link is cut off
            Assert.Contains(Tv + 1, r.Net.Closed);
            r.Hub.NetClosed(Tv);
            r.Hub.NetClosed(Tv + 1);
            r.Step();

            SealedChannel.TryParseKey(r.Hub.KeyText, out r.Link.Key);
            Assert.Equal("watch", WatchLink(r, Tv + 2, token: token).GetProperty("status").GetString());   // accepted before: no second Accept
            r.Step();
            Assert.True(r.Net.Last(Tv + 2, "share").GetProperty("on").GetBoolean());
            Assert.Equal("pending", WatchLink(r, Tv + 3, "Stranger").GetProperty("status").GetString());   // anyone else waits, as always
            Assert.Equal("pending", WatchLink(r, Tv + 5, "Not let in yet", waiting).GetProperty("status").GetString());   // still waiting: its place in the list, nothing more
            Assert.Equal("rejected", WatchLink(r, Tv + 6, "Refused", refused).GetProperty("status").GetString());         // the host's No still stands
            r.Step();
            Assert.Empty(r.Net.For(Tv + 3, "share"));
            Assert.Empty(r.Net.For(Tv + 5, "share"));
            Assert.Empty(r.Net.For(Tv + 6, "share"));
            Assert.Equal(2, r.Hub.Panel.Pending.Count);
        }

        [Fact]
        public void A_watcher_gets_the_normal_join_link_as_a_qr_code_and_nobody_else_does()
        {
            var r = Table();
            r.Say(Rig.GuestConn, new { type = "qr", @base = "https://play.example/g/abcdefghijklmnop/" });
            WatchLink(r, Tv);
            r.Say(Tv, new { type = "qr", @base = "https://play.example/g/abcdefghijklmnop/" });   // not admitted yet
            r.Hub.Pump();
            Assert.Empty(r.Net.For(Rig.GuestConn, "joinqr"));
            Assert.Empty(r.Net.For(Tv, "joinqr"));
            r.Hub.ApprovePending(r.Hub.Panel.Pending.Single().Id);
            r.Say(Tv, new { type = "qr", @base = "https://play.example/g/abcdefghijklmnop/" });
            r.Say(Tv, new { type = "qr", @base = "https://evil.example/#k=x/" });
            r.Say(Tv, new { type = "qr", @base = "javascript:alert(1)/" });
            r.Hub.Pump();
            var qr = r.Net.For(Tv, "joinqr").Single();
            Assert.Equal("https://play.example/g/abcdefghijklmnop/#k=" + r.Hub.KeyText, qr.GetProperty("link").GetString());   // the link key, nothing stronger
            int n = qr.GetProperty("size").GetInt32();
            var rows = qr.GetProperty("rows").EnumerateArray().Select(x => x.GetString()).ToList();
            Assert.Equal(n, rows.Count);
            Assert.All(rows, row => Assert.Matches("^[01]+$", row));
            Assert.All(rows, row => Assert.Equal(n, row.Length));
            Assert.True(CoopHub.JoinBaseOk("http://192.168.1.20:26970/"));
            Assert.False(CoopHub.JoinBaseOk("http://192.168.1.20:26970/?a=1/"));
        }

        [Fact]
        public void Only_the_game_window_is_ever_shared()
        {
            var r = Table();
            r.Hub.GameWindowId = "window:777:0";
            OpenShare(r, src: "window:123:0");                                     // another window that matched the title
            Assert.Equal(CoopHub.NotTheGame, r.Net.Last(ShareConn, "refused").GetProperty("text").GetString());
            Assert.False(r.Hub.ShareState.On);
            Assert.False(r.Net.Last(Rig.GuestConn, "share").GetProperty("on").GetBoolean());
            r.Say(Rig.GuestConn, new { type = "watch", on = true });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(ShareConn, "want"));

            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = false, src = "screen:0:0", surface = "monitor" });
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, src = "", surface = "test" });
            r.Step();
            Assert.False(r.Hub.ShareState.On);
            Assert.Equal(3, r.Net.For(ShareConn, "refused").Count);

            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, src = "window:777:0", surface = "window" });
            r.Step();
            Assert.True(r.Hub.ShareState.On);
            Assert.True(r.Net.Last(Rig.GuestConn, "share").GetProperty("on").GetBoolean());

            r.Hub.AllowTestPicture = true;                                           // the harness's test picture
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, src = "", surface = "test" });
            r.Step();
            Assert.True(r.Hub.ShareState.On);
            Assert.Equal(3, r.Net.For(ShareConn, "refused").Count);
        }
    }
}
