using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// Built-in screen share (docs/screen-share.md): the share page talks to the hub under its own key, and the hub
    /// passes offers, answers and candidates between it and each seated guest who asked to watch, and nobody else.
    /// </summary>
    public class ScreenShareTests
    {
        private const int ShareConn = 9;
        private const string Offer = "v=0\r\no=- 1 2 IN IP4 127.0.0.1\r\ns=-\r\nm=video 9 UDP/TLS/RTP/SAVPF 96\r\n";
        private const string Hidden = "candidate:1 1 udp 2122260223 4b1e9c3a-1f2e-4d5c-9a8b-7c6d5e4f3a2b.local 54321 typ host generation 0";

        private static Rig Seated()
        {
            var r = new Rig(sealedLinks: true);
            r.Hub.LanAddress = "192.168.1.20";
            return r;
        }

        private const string Game = "window:4242:0";

        /// <summary>Opens the share page's connection the way MiniServer reports it and completes the hello.</summary>
        private static void OpenShare(Rig r, bool on = true, bool app = true)
        {
            r.Hub.GameWindowId = Game;                                               // the bridge always sets it before a share window opens
            SealedChannel.TryParseKey(r.Hub.ShareKeyText, out byte[] shareKey);
            r.Link.OpenWith(ShareConn, shareKey);
            r.Hub.NetOpened(new ClientInfo { Id = ShareConn, Sealed = true, ShareTool = true, PeerAddress = "127.0.0.1", DisplayRemote = "127.0.0.1", Host = "127.0.0.1:26970" });
            r.Hub.Pump();
            var hi = r.Net.Last(ShareConn, "hi");
            Assert.True(hi.GetProperty("share").GetBoolean());
            r.Say(ShareConn, new { type = "hello", peer = hi.GetProperty("sid").GetString(), role = "share" });
            r.Hub.Pump();
            if (on) r.Say(ShareConn, new { type = "state", on = true, audio = true, app, w = 1920, h = 1080, surface = "window", src = Game });
            r.Step();
        }

        private static int Watch(Rig r, int conn)
        {
            r.Say(conn, new { type = "watch", on = true });
            r.Hub.Pump();
            return r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32();
        }

        [Fact]
        public void The_share_page_has_a_key_of_its_own_and_is_welcomed_with_stun_only()
        {
            var r = Seated();
            Assert.NotEqual(r.Hub.KeyText, r.Hub.ShareKeyText);
            Assert.True(r.Hub.IsShareKeyId(r.Hub.ShareKeyId));
            Assert.False(r.Hub.IsShareKeyId(r.Hub.KeyId));
            Assert.False(r.Hub.IsKnownKeyId(r.Hub.ShareKeyId));
            Assert.StartsWith("http://127.0.0.1:26970/share#s=", r.Hub.BuildShareUrl(26970));
            OpenShare(r, on: false);
            var welcome = r.Net.Last(ShareConn, "sharewelcome");
            Assert.Equal(r.Link.Client(ShareConn).LocalId, welcome.GetProperty("echo").GetString());
            Assert.Equal(CoopHub.MaxWatchers, welcome.GetProperty("max").GetInt32());
            var ice = welcome.GetProperty("ice").EnumerateArray().Select(x => x.GetProperty("urls").GetString()).ToList();
            Assert.NotEmpty(ice);
            Assert.All(ice, u => Assert.StartsWith("stun:", u));                       // no TURN (docs/screen-share.md)
            Assert.True(r.Hub.ShareState.PageOpen);
            Assert.False(r.Hub.ShareState.On);
            Assert.Equal("Screen share: page open, not sharing", CoopHub.ShareLine(r.Hub.ShareState));
        }

        [Fact]
        public void A_share_hello_that_does_not_name_the_connection_closes_it()
        {
            var r = Seated();
            SealedChannel.TryParseKey(r.Hub.ShareKeyText, out byte[] shareKey);
            r.Link.OpenWith(ShareConn, shareKey);
            r.Hub.NetOpened(new ClientInfo { Id = ShareConn, Sealed = true, ShareTool = true, PeerAddress = "127.0.0.1", Host = "127.0.0.1:1" });
            r.Hub.Pump();
            r.Say(ShareConn, new { type = "hello", peer = "AAAAAAAAAAA", role = "share" });
            r.Hub.Pump();
            Assert.Contains(ShareConn, r.Net.Closed);
            Assert.Empty(r.Net.For(ShareConn, "sharewelcome"));
        }

        [Fact]
        public void Seated_phones_hear_that_the_host_shares_and_a_watch_flows_both_ways()
        {
            var r = Seated();
            OpenShare(r);
            var told = r.Net.Last(Rig.GuestConn, "share");
            Assert.True(told.GetProperty("on").GetBoolean());
            Assert.True(told.GetProperty("app").GetBoolean());
            Assert.True(r.Net.Last(Rig.HostConn, "share").GetProperty("on").GetBoolean());   // the host's own phone too

            int w = Watch(r, Rig.GuestConn);
            var want = r.Net.Last(ShareConn, "want");
            Assert.Equal(2, want.GetProperty("seat").GetInt32());
            Assert.Equal("Quinn", want.GetProperty("name").GetString());
            Assert.False(want.GetProperty("remote").GetBoolean());                   // 192.168.1.50: same home network
            Assert.True(r.Net.Last(Rig.GuestConn, "sharenote").GetProperty("ok").GetBoolean());

            r.Say(ShareConn, new { type = "rtc", w, kind = "offer", sdp = Offer });
            r.Say(ShareConn, new { type = "rtc", w, kind = "cand", c = Hidden, mid = "0", ml = 0 });
            r.Hub.Pump();
            var got = r.Net.For(Rig.GuestConn, "rtc");
            Assert.Equal("offer", got[0].GetProperty("kind").GetString());
            Assert.Equal(Offer, got[0].GetProperty("sdp").GetString());
            Assert.All(got[0].GetProperty("ice").EnumerateArray(), x => Assert.StartsWith("stun:", x.GetProperty("urls").GetString()));
            // The hidden ".local" candidate as it came, plus a copy with the PC's home address for phones that cannot look it up.
            var cands = got.Where(x => x.GetProperty("kind").GetString() == "cand").Select(x => x.GetProperty("c").GetString()).ToList();
            Assert.Equal(new[] { Hidden, Hidden.Replace("4b1e9c3a-1f2e-4d5c-9a8b-7c6d5e4f3a2b.local", "192.168.1.20") }, cands);
            Assert.Empty(r.Net.For(Rig.HostConn, "rtc"));                           // nobody else gets it

            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "answer", sdp = "v=0 answer" });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "cand", c = "candidate:2 1 udp 1 192.168.1.50 5000 typ host", mid = "0", ml = 0 });
            r.Hub.Pump();
            var back = r.Net.For(ShareConn, "rtc");
            Assert.Equal("answer", back[0].GetProperty("kind").GetString());
            Assert.Equal("v=0 answer", back[0].GetProperty("sdp").GetString());
            Assert.Equal("cand", back[1].GetProperty("kind").GetString());

            r.Say(ShareConn, new { type = "peer", w, state = "connected" });
            r.Step();
            Assert.Equal(1, r.Hub.ShareState.Watching);
            Assert.Equal(1, r.Net.Last(Rig.GuestConn, "share").GetProperty("watching").GetInt32());
            Assert.Equal("Screen share: SHARING, game sound, 1 guest watching", CoopHub.ShareLine(r.Hub.ShareState));
            var list = r.Net.Last(ShareConn, "watchers").GetProperty("list").EnumerateArray().ToList();
            Assert.Single(list);
            Assert.Equal("connected", list[0].GetProperty("state").GetString());
        }

        [Fact]
        public void The_watchers_own_decoding_report_rides_along_field_by_field_and_bad_fields_are_dropped()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, ms = 20, fps = 14, drop = 3, dec = "h264", dhw = 0, dimpl = "OpenH264", ua = "firefox", mob = 0 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, fps = CoopHub.MaxViewFps + 1, drop = -1, dec = "h264; rm -rf", dhw = 2, dimpl = "a<b>", ua = "Mozilla/5.0 (Windows NT 10.0; Win64) 203.0.113.9", mob = 5 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, fps = "fast", drop = CoopHub.MaxViewDrop + 1, dec = "av1", dhw = 1, dimpl = new string('x', 33), ua = "safari", mob = 1 });
            r.Hub.Pump();
            var got = r.Net.For(ShareConn, "rtc");
            Assert.Equal(3, got.Count);
            Assert.Equal(14, got[0].GetProperty("fps").GetInt32());
            Assert.Equal(3, got[0].GetProperty("drop").GetInt32());
            Assert.Equal("h264", got[0].GetProperty("dec").GetString());
            Assert.Equal(0, got[0].GetProperty("dhw").GetInt32());
            Assert.Equal("OpenH264", got[0].GetProperty("dimpl").GetString());
            Assert.Equal("firefox", got[0].GetProperty("ua").GetString());
            Assert.Equal(0, got[0].GetProperty("mob").GetInt32());
            foreach (string k in new[] { "fps", "drop", "dec", "dhw", "dimpl", "ua", "mob" })
                Assert.False(got[1].TryGetProperty(k, out _), "the bad field " + k + " is dropped");   // and the user agent text never passes
            Assert.Equal(880, got[1].GetProperty("vw").GetInt32());                                        // the view itself still goes through
            Assert.False(got[2].TryGetProperty("fps", out _));
            Assert.False(got[2].TryGetProperty("drop", out _));
            Assert.False(got[2].TryGetProperty("dimpl", out _));
            Assert.Equal("av1", got[2].GetProperty("dec").GetString());
            Assert.Equal(1, got[2].GetProperty("dhw").GetInt32());
            Assert.Equal("safari", got[2].GetProperty("ua").GetString());
        }

        private static List<string> StatLogs(Rig r) { return r.Log.Where(l => l.StartsWith("screen share env") || l.StartsWith("screen share capture") || l.StartsWith("screen share stats") || l.StartsWith("screen share snapshot") || l.StartsWith("screen share log")).ToList(); }

        [Fact]
        public void The_share_pages_diagnostics_reach_the_game_log_named_by_seat_never_by_name_and_rate_capped()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            r.Say(ShareConn, new { type = "slog", k = "env", line = "browser=edge 158 cores=16 capture=1920x1080@30.0 hwenc4k30=av1:no,vp9:no,h264:hw" });
            r.Say(ShareConn, new { type = "slog", k = "cap", line = "preview showed 29.8 fps over 4 s" });
            r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "q=sharp fps=15 qlr=cpu impl=OpenH264 hwenc=sw" });
            r.Hub.Pump();
            var logs = StatLogs(r);
            Assert.Equal(3, logs.Count);
            Assert.Equal("screen share env: browser=edge 158 cores=16 capture=1920x1080@30.0 hwenc4k30=av1:no,vp9:no,h264:hw", logs[0]);
            Assert.Equal("screen share capture: preview showed 29.8 fps over 4 s", logs[1]);
            Assert.Equal("screen share stats seat 2: q=sharp fps=15 qlr=cpu impl=OpenH264 hwenc=sw", logs[2]);
            Assert.DoesNotContain(logs, l => l.Contains("Quinn"));

            // One line per watcher per 9 s: a second one at once, or 5 s later, is dropped; 10 s later it is written.
            r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "second" });
            r.Clock.NowMs += 5000;
            r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "third" });
            r.Hub.Pump();
            Assert.Equal(3, StatLogs(r).Count);
            r.Clock.NowMs += 5000;
            r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "fourth" });
            r.Hub.Pump();
            Assert.EndsWith("seat 2: fourth", StatLogs(r).Last());

            // A snapshot when the limit changes has its own cap (4 s) and its own words.
            r.Say(ShareConn, new { type = "slog", k = "change", w, line = "limit none->cpu q=sharp" });
            r.Say(ShareConn, new { type = "slog", k = "change", w, line = "flap" });
            r.Hub.Pump();
            Assert.Equal("screen share snapshot seat 2: limit none->cpu q=sharp", StatLogs(r).Last());
            Assert.Equal(1, StatLogs(r).Count(l => l.StartsWith("screen share snapshot")));

            // Not a known kind, not a watch of ours, an empty line: nothing is written.
            int before = StatLogs(r).Count;
            r.Say(ShareConn, new { type = "slog", k = "other", w, line = "x" });
            r.Say(ShareConn, new { type = "slog", k = "watch", w = w + 9, line = "nobody" });
            r.Say(ShareConn, new { type = "slog", k = "change", w = w + 9, line = "nobody" });
            r.Say(ShareConn, new { type = "slog", k = "env", line = "   " });
            r.Hub.Pump();
            Assert.Equal(before, StatLogs(r).Count);
            // Only the share page may send it: a phone's slog goes nowhere.
            r.Say(Rig.GuestConn, new { type = "slog", k = "env", line = "from a phone" });
            r.Hub.Pump();
            Assert.Equal(before, StatLogs(r).Count);
        }

        [Fact]
        public void A_diagnostics_line_is_cut_cleaned_and_loses_addresses_and_key_like_tokens()
        {
            var r = Seated();
            OpenShare(r);
            string key = r.Hub.ShareKeyText;
            r.Say(ShareConn, new { type = "slog", k = "env", line = "ip=192.168.1.20 v6=2001:db8:0:1:2:3:4:5 key=" + key + " tab\there é ok" });
            r.Hub.Pump();
            string line = StatLogs(r).Single();
            Assert.DoesNotContain("192.168.1.20", line);
            Assert.DoesNotContain("2001:db8", line);
            Assert.DoesNotContain(key, line);
            Assert.DoesNotContain("\t", line);
            Assert.Contains("x.x.x.x", line);
            Assert.Contains("ok", line);

            r.Clock.NowMs += 5000;
            r.Say(ShareConn, new { type = "slog", k = "cap", line = new string('a', 20) + " " + new string('b', CoopHub.MaxShareLogChars * 2) });
            r.Hub.Pump();
            Assert.True(StatLogs(r).Last().Length <= "screen share capture: ".Length + CoopHub.MaxShareLogChars);
            Assert.Equal("a ...", CoopHub.CleanLogLine("a " + new string('z', 40)));       // 32+ character tokens are masked
        }

        [Fact]
        public void The_diagnostics_stop_after_their_budget_with_one_note()
        {
            var r = Seated();
            OpenShare(r);
            Assert.Equal(CoopHub.ShareLogBudget, r.Hub.ShareLogLeft);
            r.Hub.ShareLogLeft = 4;
            for (int i = 0; i < 9; i++)
            {
                r.Clock.NowMs += CoopHub.ShareLogStartMs + 1;
                r.Say(ShareConn, new { type = "slog", k = "cap", line = "n " + i });
                r.Hub.Pump();
            }
            var logs = StatLogs(r);
            Assert.Equal(4, logs.Count);                                             // three lines, then the one note, then silence
            Assert.Contains("no more", logs.Last());
        }

        [Fact]
        public void A_long_watch_is_logged_every_ten_seconds_at_first_then_once_a_minute()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            int written = 0;
            for (int i = 0; i < CoopHub.ShareLogFirstLines + 3; i++)
            {
                r.Clock.NowMs += 10000;
                r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "n " + i });
                r.Hub.Pump();
                written = StatLogs(r).Count;
            }
            Assert.Equal(CoopHub.ShareLogFirstLines, written);                       // after the first 60, a line every 10 s is too often
            r.Clock.NowMs += 60000;
            r.Say(ShareConn, new { type = "slog", k = "watch", w, line = "later" });
            r.Hub.Pump();
            Assert.Equal(written + 1, StatLogs(r).Count);
        }

        [Fact]
        public void The_watchers_picture_size_reaches_the_share_page_and_nothing_else()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, extra = "dropped" });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 0, vh = 495 });                     // no size
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 3840, vh = CoopHub.MaxViewSide + 1 }); // too big
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = "wide", vh = 495 });
            r.Say(Rig.HostConn, new { type = "rtc", w, kind = "view", vw = 100, vh = 100 });                     // not this phone's watch
            r.Hub.Pump();
            var got = r.Net.For(ShareConn, "rtc");
            Assert.Single(got);
            Assert.Equal("view", got[0].GetProperty("kind").GetString());
            Assert.Equal(w, got[0].GetProperty("w").GetInt32());
            Assert.Equal(880, got[0].GetProperty("vw").GetInt32());
            Assert.Equal(495, got[0].GetProperty("vh").GetInt32());
            Assert.False(got[0].TryGetProperty("extra", out _));
            Assert.False(got[0].TryGetProperty("ms", out _));

            // The watcher's own delay (jitter buffer + decoding) rides along when it is a sane number.
            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, ms = 42 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, ms = CoopHub.MaxViewMs + 1 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, ms = -3 });
            r.Hub.Pump();
            got = r.Net.For(ShareConn, "rtc");
            Assert.Equal(3, got.Count);
            Assert.Equal(42, got[0].GetProperty("ms").GetInt32());
            Assert.False(got[1].TryGetProperty("ms", out _));
            Assert.False(got[2].TryGetProperty("ms", out _));

            // show: 0 or 1 only (the tab went to the background and came back).
            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, show = 0 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, show = 1 });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "view", vw = 880, vh = 495, show = 7 });
            r.Hub.Pump();
            got = r.Net.For(ShareConn, "rtc");
            Assert.Equal(0, got[0].GetProperty("show").GetInt32());
            Assert.Equal(1, got[1].GetProperty("show").GetInt32());
            Assert.False(got[2].TryGetProperty("show", out _));
        }

        [Fact]
        public void Messages_for_another_watch_or_with_bad_fields_are_dropped()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            r.Net.Clear();
            r.Say(Rig.HostConn, new { type = "rtc", w, kind = "answer", sdp = "not yours" });       // the host phone is not watching
            r.Say(Rig.GuestConn, new { type = "rtc", w = w + 7, kind = "answer", sdp = "wrong w" });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "offer", sdp = "a phone cannot offer" });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "cand", c = new string('x', CoopHub.MaxCandidateChars + 1) });
            r.Say(Rig.GuestConn, new { type = "rtc", w, kind = "cand", c = "candidate:x", ml = 99 });
            r.Say(ShareConn, new { type = "rtc", w = w + 7, kind = "offer", sdp = Offer });
            r.Say(ShareConn, new { type = "rtc", w, kind = "offer", sdp = new string('x', CoopHub.MaxSdpChars + 1) });
            r.Say(ShareConn, new { type = "rtc", w, kind = "dance" });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(ShareConn, "rtc"));
            Assert.Empty(r.Net.For(Rig.GuestConn, "rtc"));
            Assert.Empty(r.Net.For(Rig.HostConn, "rtc"));
        }

        [Fact]
        public void Nobody_watches_while_the_host_is_not_sharing_and_a_waiting_device_is_ignored()
        {
            var r = Seated();
            r.Say(Rig.GuestConn, new { type = "watch", on = true });
            r.Hub.Pump();
            Assert.Equal(CoopHub.ShareNotOn, r.Net.Last(Rig.GuestConn, "sharenote").GetProperty("text").GetString());
            Assert.Empty(r.Net.For(Rig.GuestConn, "share"));                        // the share page never came: phones hear nothing

            OpenShare(r, on: false);
            r.Say(Rig.GuestConn, new { type = "watch", on = true });
            r.Hub.Pump();
            Assert.Equal(CoopHub.ShareNotOn, r.Net.Last(Rig.GuestConn, "sharenote").GetProperty("text").GetString());

            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, surface = "window", src = Game });
            r.Connect(5, "", "Stranger");                                            // waiting for Accept: no seat
            r.Say(5, new { type = "watch", on = true });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(ShareConn, "want"));
            Assert.Empty(r.Net.For(5, "sharenote"));
            Assert.Empty(r.Net.For(5, "share"));
        }

        [Fact]
        public void Everyone_at_the_table_may_watch_up_to_the_limit_one_watch_per_phone()
        {
            var r = Seated();
            OpenShare(r);
            int first = Watch(r, Rig.GuestConn);
            int again = Watch(r, Rig.GuestConn);                                     // the same phone again: the old one ends
            Assert.NotEqual(first, again);
            Assert.Equal(first, r.Net.Last(ShareConn, "gone").GetProperty("w").GetInt32());
            Watch(r, Rig.HostConn);
            foreach (var (conn, name) in new[] { (20, "Odile"), (21, "Mara") })
            {
                r.Connect(conn, "", name);
                r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
                r.Step();
                Watch(r, conn);
            }
            Assert.Equal(Session.MaxSeats, r.Hub.ShareState.Joining);                 // every seat watches
            Assert.True(CoopHub.MaxWatchers >= Session.MaxSeats);                    // room for watchers without a seat too

            r.Hub.WatchLimit = 2;                                                    // a lower limit is honoured
            r.Say(20, new { type = "watch", on = false });
            r.Say(20, new { type = "watch", on = true });
            r.Hub.Pump();
            Assert.Contains("2 devices are watching already", r.Net.Last(20, "sharenote").GetProperty("text").GetString());
        }

        [Fact]
        public void Removing_a_guest_ends_their_watch_at_once()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            Assert.True(r.Hub.KickSeat(2, forget: true));
            r.Step();
            var gone = r.Net.Last(ShareConn, "gone");
            Assert.Equal(w, gone.GetProperty("w").GetInt32());
            Assert.Equal(0, r.Hub.ShareState.Joining + r.Hub.ShareState.Watching);

            r.Connect(30, r.HostToken, "Ash");                                       // the host's second phone
            int w2 = Watch(r, 30);                                                   // never connected: nothing to keep
            r.Hub.NetClosed(30);
            r.Step();
            Assert.Equal(w2, r.Net.Last(ShareConn, "gone").GetProperty("w").GetInt32());

            r.Connect(31, r.HostToken, "Ash");
            int w3 = Watch(r, 31);
            r.Say(31, new { type = "watch", on = false });
            r.Hub.Pump();
            Assert.Equal(w3, r.Net.Last(ShareConn, "gone").GetProperty("w").GetInt32());
        }

        private static int Gone(Rig r, int w) { return r.Net.For(ShareConn, "gone").Count(x => x.GetProperty("w").GetInt32() == w); }

        // Play test 2026-12-23: the line through the relay dropped for a moment and took the picture with it.
        [Fact]
        public void A_picture_goes_on_when_its_line_drops_and_the_same_device_comes_back()
        {
            var r = Seated();
            OpenShare(r);
            r.Connect(30, r.HostToken, "Ash");
            int w = Watch(r, 30);
            r.Say(ShareConn, new { type = "peer", w, state = "connected" });
            r.Hub.NetClosed(30);
            r.Step(CoopHub.WatchKeepMs - 1000);
            Assert.Equal(0, Gone(r, w));
            r.Connect(31, r.HostToken, "Ash");
            r.Say(31, new { type = "watch", on = true, keep = w });
            r.Step(60000);
            Assert.Equal(0, Gone(r, w));                                             // the same picture, no new offer
            Assert.Equal(w, r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32());
            r.Say(31, new { type = "rtc", w, kind = "view", vw = 640, vh = 360 });
            r.Hub.Pump();
            Assert.Equal("view", r.Net.Last(ShareConn, "rtc").GetProperty("kind").GetString());

            r.Connect(32, r.HostToken, "Ash");                                       // a new line while the old one still looks open
            r.Step();
            Assert.Equal(0, Gone(r, w));
            int next = Watch(r, 32);                                                 // a reloaded page: a new picture, the old one ends
            Assert.NotEqual(w, next);
            Assert.Equal(1, Gone(r, w));

            r.Say(ShareConn, new { type = "peer", w = next, state = "connected" });
            r.Hub.NetClosed(32);
            r.Step(); r.Step(CoopHub.WatchKeepMs);                                   // nobody came back
            Assert.Equal(1, Gone(r, next));
        }

        [Fact]
        public void A_kept_picture_is_only_for_its_own_device_and_ends_at_once_on_remove_new_link_and_stop()
        {
            foreach (string end in new[] { "other", "remove", "kick", "link", "stop" })
            {
                var r = Seated();
                OpenShare(r);
                int w = Watch(r, Rig.GuestConn);
                r.Say(ShareConn, new { type = "peer", w, state = "connected" });
                r.Hub.NetClosed(Rig.GuestConn);
                r.Step();
                Assert.Equal(0, Gone(r, w));
                if (end == "other")                                                  // someone else names it: they get their own
                {
                    r.Say(Rig.HostConn, new { type = "watch", on = true, keep = w });
                    r.Hub.Pump();
                    Assert.NotEqual(w, r.Net.Last(ShareConn, "want").GetProperty("w").GetInt32());
                    r.Say(Rig.HostConn, new { type = "rtc", w, kind = "view", vw = 640, vh = 360 });
                    r.Hub.Pump();
                    Assert.Empty(r.Net.For(ShareConn, "rtc"));
                    continue;
                }
                if (end == "remove") r.Hub.KickSeat(2, forget: true);
                else if (end == "kick") r.Hub.KickSeat(2);
                else if (end == "link") r.Hub.RotateKey();
                else r.Hub.StopShare();
                Assert.Equal(1, Gone(r, w));
                Assert.Equal(0, r.Hub.ShareState.Watching);
            }
        }

        [Fact]
        public void Stopping_or_closing_the_share_page_ends_every_watch_and_tells_the_phones()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            r.Say(ShareConn, new { type = "state", on = false });
            r.Step();
            var end = r.Net.Last(Rig.GuestConn, "rtc");
            Assert.Equal("end", end.GetProperty("kind").GetString());
            Assert.Equal(w, end.GetProperty("w").GetInt32());
            Assert.Equal(CoopHub.ShareStopped, end.GetProperty("why").GetString());
            Assert.False(r.Net.Last(Rig.GuestConn, "share").GetProperty("on").GetBoolean());

            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = false, surface = "window", src = Game });
            r.Step();
            Assert.Equal("Screen share: SHARING, sound (whole PC?), 0 guests watching", CoopHub.ShareLine(r.Hub.ShareState));
            int w2 = Watch(r, Rig.GuestConn);
            r.Hub.NetClosed(ShareConn);
            r.Step();
            end = r.Net.Last(Rig.GuestConn, "rtc");
            Assert.Equal(w2, end.GetProperty("w").GetInt32());
            Assert.Equal("end", end.GetProperty("kind").GetString());
            Assert.False(r.Net.Last(Rig.GuestConn, "share").GetProperty("on").GetBoolean());
            Assert.False(r.Hub.ShareState.PageOpen);
            Assert.Equal("Screen share: not open", CoopHub.ShareLine(r.Hub.ShareState));
        }

        [Fact]
        public void Stop_in_the_F8_panel_stops_the_share_page_and_every_watch_at_once()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            Assert.True(r.Hub.StopShare());
            r.Step();
            Assert.Equal("stop", r.Net.Last(ShareConn, "stop").GetProperty("type").GetString());
            var end = r.Net.Last(Rig.GuestConn, "rtc");
            Assert.Equal("end", end.GetProperty("kind").GetString());
            Assert.Equal(w, end.GetProperty("w").GetInt32());
            Assert.False(r.Net.Last(Rig.GuestConn, "share").GetProperty("on").GetBoolean());
            Assert.False(r.Hub.ShareState.On);
            Assert.False(r.Hub.StopShare());                 // nothing left to stop
        }

        [Fact]
        public void A_second_share_page_replaces_the_first()
        {
            var r = Seated();
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            SealedChannel.TryParseKey(r.Hub.ShareKeyText, out byte[] shareKey);
            r.Link.OpenWith(10, shareKey);
            r.Hub.NetOpened(new ClientInfo { Id = 10, Sealed = true, ShareTool = true, PeerAddress = "127.0.0.1", Host = "127.0.0.1:1" });
            r.Hub.Pump();
            Assert.Equal("The screen share was opened in another tab.", r.Net.Last(ShareConn, "bye").GetProperty("message").GetString());
            Assert.Contains(ShareConn, r.Net.Closed);
            Assert.Equal("end", r.Net.Last(Rig.GuestConn, "rtc").GetProperty("kind").GetString());
            Assert.Equal(w, r.Net.Last(Rig.GuestConn, "rtc").GetProperty("w").GetInt32());
        }

        [Fact]
        public void An_internet_guest_is_marked_remote_and_gets_no_home_address_copy()
        {
            var r = Seated();
            OpenShare(r);
            r.Link.Open(40);
            r.Hub.NetOpened(new ClientInfo { Id = 40, Sealed = true, PeerAddress = "203.0.113.9", DisplayRemote = "203.0.113.9" });
            r.Hub.Pump();
            r.Say(40, new { type = "hello", token = r.GuestToken, name = "Quinn", peer = r.Net.Last(40, "hi").GetProperty("sid").GetString() });
            r.Step();
            int w = Watch(r, 40);
            Assert.True(r.Net.Last(ShareConn, "want").GetProperty("remote").GetBoolean());
            r.Say(ShareConn, new { type = "rtc", w, kind = "cand", c = Hidden, mid = "0", ml = 0 });
            r.Hub.Pump();
            Assert.Single(r.Net.For(40, "rtc").Where(x => x.GetProperty("kind").GetString() == "cand"));
        }

        [Fact]
        public void Only_the_game_window_is_accepted_and_F8_says_why_when_it_is_not()
        {
            var r = Seated();
            OpenShare(r, on: false);
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, surface = "window", src = "window:777:0" });   // another window
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, surface = "monitor", src = Game });          // a whole screen
            r.Hub.Pump();
            Assert.False(r.Hub.ShareState.On);
            Assert.Equal(2, r.Net.For(ShareConn, "refused").Count);
            Assert.Equal(CoopHub.NotTheGame, r.Hub.ShareProblem);
            Assert.Empty(r.Net.For(Rig.GuestConn, "share").Where(x => x.GetProperty("on").GetBoolean()));

            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, surface = "window", src = Game });
            r.Hub.Pump();
            Assert.True(r.Hub.ShareState.On);
            Assert.Null(r.Hub.ShareProblem);                                         // the game window: the problem is gone

            // The share page saw it first (another source, the whole PC's sound) or could not pick the window by itself.
            r.Say(ShareConn, new { type = "notgame", why = "the shared source changed" });
            r.Hub.Pump();
            Assert.Equal(CoopHub.NotTheGame, r.Hub.ShareState.Problem);
            r.Say(ShareConn, new { type = "autofail", why = "NotAllowedError" });
            r.Hub.Pump();
            Assert.Equal(CoopHub.AutoPickFailed, r.Hub.ShareProblem);
            r.Hub.ClearShareProblem();                                               // Restart in F8
            Assert.Null(r.Hub.ShareProblem);
        }

        [Fact]
        public void The_check_compares_window_ids_not_titles_and_remembers_the_refused_id_for_the_log()
        {
            var r = Seated();
            OpenShare(r, on: false);
            // A look-alike window named like the game (title text is never trusted): refused by its id.
            r.Say(ShareConn, new { type = "state", on = true, audio = true, app = true, surface = "window", src = "window:778:0", title = "Darkest Dungeon II" });
            r.Hub.Pump();
            Assert.False(r.Hub.ShareState.On);
            Assert.Equal(CoopHub.NotTheGame, r.Hub.ShareProblem);
            Assert.Equal("window:778:0", r.Hub.RefusedSource);
            r.Hub.ClearShareProblem();                                               // the automatic retry
            Assert.Null(r.Hub.RefusedSource);
            r.Hub.SetShareProblem(CoopHub.PickedOther);                              // the retry gave up
            Assert.Equal(CoopHub.PickedOther, r.Hub.ShareState.Problem);
            Assert.Contains("press Share My Screen again", CoopHub.PickedOther);   // the share window is closed by then: there is no Restart button
        }

        [Fact]
        public void Without_the_game_windows_handle_nothing_is_accepted_except_the_test_picture_where_allowed()
        {
            var r = Seated();
            OpenShare(r, on: false);
            r.Hub.GameWindowId = null;
            r.Say(ShareConn, new { type = "state", on = true, surface = "window", src = "window:4242:0" });
            r.Say(ShareConn, new { type = "state", on = true, surface = "test", src = "test" });
            r.Hub.Pump();
            Assert.False(r.Hub.ShareState.On);
            r.Hub.AllowTestPicture = true;                                           // the harness and checks only
            r.Say(ShareConn, new { type = "state", on = true, surface = "test", src = "test" });
            r.Hub.Pump();
            Assert.True(r.Hub.ShareState.On);
        }

        [Fact]
        public void F8_sets_the_quality_and_reads_what_reaches_each_watcher()
        {
            var r = Seated();
            Assert.False(r.Hub.SetShareQuality("sharp"));                            // no share page yet: nothing to tell
            OpenShare(r);
            int w = Watch(r, Rig.GuestConn);
            Assert.False(r.Hub.SetShareQuality("ultra"));
            Assert.True(r.Hub.SetShareQuality("sharp60"));
            Assert.Equal("sharp60", r.Net.Last(ShareConn, "quality").GetProperty("q").GetString());
            Assert.Equal("sharp60", r.Hub.ShareState.Quality);

            r.Say(ShareConn, new { type = "stats", q = "uhd", up = "Sending 6.1 Mbit/s", warn = "Your upload is the limit\u0007" });
            r.Say(ShareConn, new { type = "wstat", w, line = "1080p, 30 fps, 40 ms" });
            r.Say(ShareConn, new { type = "wstat", w = w + 9, line = "nobody" });
            r.Hub.Pump();
            var s = r.Hub.ShareState;
            Assert.Equal("uhd", s.Quality);
            Assert.Equal("Sending 6.1 Mbit/s", s.Upload);
            Assert.Equal("Your upload is the limit", s.Warn);                         // control characters never reach F8
            var line = Assert.Single(s.Lines);
            Assert.Equal("1080p, 30 fps, 40 ms", line.Stat);
            Assert.False(line.Remote);

            r.Say(ShareConn, new { type = "state", on = false });
            r.Hub.Pump();
            Assert.Null(r.Hub.ShareState.Upload);                                    // not sharing: no stale numbers
        }

        [Fact]
        public void The_share_window_opens_off_screen_locked_to_the_game_title()
        {
            string a = ShareBrowser.Arguments(@"C:\p", "Darkest Dungeon II", "http://127.0.0.1:1/share#s=x&auto=1");
            Assert.Contains("--window-position=" + ShareBrowser.Parked + "," + ShareBrowser.Parked, a);
            Assert.Contains("\"" + ShareBrowser.AutoSelectSwitch + "Darkest Dungeon II\"", a);
            Assert.Contains(ShareBrowser.SoundOnSwitch, a);
            Assert.Contains("--disable-renderer-backgrounding", a);
            Assert.Contains("--disable-features=CalculateNativeWinOcclusion", a);       // one switch, nothing that touches the GPU or the encoder
            Assert.DoesNotContain("--enable-features", a);
            Assert.DoesNotContain("gpu", a.ToLowerInvariant());
            Assert.False(ShareBrowser.TitleUsable("Darkest \"Dungeon\""));
        }
    }

    /// <summary>The share route and the share key exist only for this PC itself.</summary>
    public class ScreenShareServerTests : IDisposable
    {
        private readonly MiniServer _server;
        private readonly List<ClientInfo> _opened = new List<ClientInfo>();
        private readonly List<string> _log = new List<string>();
        private const string ShareKid = "SHAREkid_01", LinkKid = "LINKkid_001";

        public ScreenShareServerTests()
        {
            _server = new MiniServer(Encoding.UTF8.GetBytes("<html>page</html>"), s => { lock (_log) _log.Add(s); });
            _server.SharePage = Encoding.UTF8.GetBytes("<html>share</html>");
            _server.ShareKeyId = kid => kid == ShareKid;
            _server.KnownKeyId = kid => kid == LinkKid;
            _server.OnClientOpened += info => { lock (_opened) _opened.Add(info); };
            _server.Start(0);
        }

        public void Dispose() { _server.Stop(); }

        private string Ask(IPAddress to, string host, string path, bool upgrade = false)
        {
            using (var c = new TcpClient())
            {
                c.Connect(to, _server.Port);
                c.ReceiveTimeout = 5000;
                var s = c.GetStream();
                string req = "GET " + path + " HTTP/1.1\r\nHost: " + host + "\r\n" +
                    (upgrade ? "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" : "") + "\r\n";
                byte[] b = Encoding.ASCII.GetBytes(req);
                s.Write(b, 0, b.Length);
                var buf = new byte[4096];
                int got = 0, n;
                try { while (got < buf.Length && (n = s.Read(buf, got, buf.Length - got)) > 0) { got += n; if (upgrade && Encoding.ASCII.GetString(buf, 0, got).Contains("\r\n\r\n")) break; } }
                catch (System.IO.IOException) { }
                return Encoding.UTF8.GetString(buf, 0, got);
            }
        }

        private static int Code(string reply) { return reply.StartsWith("HTTP/1.1 ") ? int.Parse(reply.Substring(9, 3)) : 0; }

        private static IPAddress HomeAddress()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in ni.GetIPProperties().UnicastAddresses)
                        if (u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address)) return u.Address;
                }
            }
            catch { }
            return null;
        }

        [Fact]
        public void The_share_page_is_served_to_this_pc_only()
        {
            string ok = Ask(IPAddress.Loopback, "127.0.0.1:" + _server.Port, "/share");
            Assert.Equal(200, Code(ok));
            Assert.Contains("<html>share</html>", ok);
            Assert.Contains("Content-Security-Policy: " + MiniServer.SharePageCsp, ok);
            Assert.Equal(200, Code(Ask(IPAddress.Loopback, "localhost:" + _server.Port, "/share")));
            _server.SetRemoteAllowList(new[] { "relay.example" }, new[] { "https://relay.example" });
            Assert.Equal(200, Code(Ask(IPAddress.Loopback, "relay.example", "/")));       // a relay guest gets the controller page
            Assert.Equal(404, Code(Ask(IPAddress.Loopback, "relay.example", "/share")));  // but never the share page
            IPAddress home = HomeAddress();
            if (home != null) Assert.Equal(404, Code(Ask(home, home + ":" + _server.Port, "/share")));
        }

        [Fact]
        public void The_share_key_opens_only_from_this_pc_and_is_marked()
        {
            string first = Ask(IPAddress.Loopback, "127.0.0.1:" + _server.Port, "/ws?kid=" + ShareKid, true);
            lock (_log) Assert.True(Code(first) == 101, first + " | " + string.Join(" | ", _log));
            _server.SetRemoteAllowList(new[] { "relay.example" }, new string[0]);
            Assert.Equal(403, Code(Ask(IPAddress.Loopback, "relay.example", "/ws?kid=" + ShareKid, true)));
            IPAddress home = HomeAddress();
            if (home != null) Assert.Equal(403, Code(Ask(home, home + ":" + _server.Port, "/ws?kid=" + ShareKid, true)));
            Assert.Equal(101, Code(Ask(IPAddress.Loopback, "127.0.0.1:" + _server.Port, "/ws?kid=" + LinkKid, true)));
            for (int i = 0; i < 50; i++) { lock (_opened) if (_opened.Count >= 2) break; Thread.Sleep(20); }
            lock (_opened)
            {
                Assert.Equal(2, _opened.Count);
                Assert.True(_opened[0].ShareTool);
                Assert.False(_opened[1].ShareTool);
                Assert.True(_opened[1].Sealed);
            }
        }
    }
}
