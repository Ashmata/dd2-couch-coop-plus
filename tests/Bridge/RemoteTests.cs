using System;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Protocol version 3 in the hub: link key, sealed connections, the hi / hello / welcome handshake.</summary>
    public class SealedHubTests
    {
        [Fact]
        public void Link_key_is_new_per_hub_and_the_join_url_carries_it_in_the_fragment()
        {
            var a = new Rig(seatEveryone: false);
            var b = new Rig(seatEveryone: false);
            Assert.Equal(43, a.Hub.KeyText.Length);
            Assert.Equal(11, a.Hub.KeyId.Length);
            Assert.NotEqual(a.Hub.KeyText, b.Hub.KeyText);
            Assert.True(SealedChannel.TryParseKey(a.Hub.KeyText, out byte[] key));
            Assert.Equal(SealedChannel.KeyId(key), a.Hub.KeyId);
            Assert.True(a.Hub.IsKnownKeyId(a.Hub.KeyId));
            Assert.False(a.Hub.IsKnownKeyId(b.Hub.KeyId));
            Assert.False(a.Hub.IsKnownKeyId(null));
            Assert.False(a.Hub.IsKnownKeyId(""));
            Assert.False(a.Hub.IsKnownKeyId(a.Hub.KeyId + "A"));

            string want = "http://192.168.1.20:26953/#k=" + a.Hub.KeyText;
            Assert.Equal(want, a.Hub.BuildJoinUrl("http://192.168.1.20:26953"));
            Assert.Equal(want, a.Hub.BuildJoinUrl("http://192.168.1.20:26953/"));
            Assert.Equal(want, a.Hub.BuildJoinUrl(" http://192.168.1.20:26953// "));
            Assert.Equal(want, a.Hub.BuildJoinUrl("http://192.168.1.20:26953/?t=oldtoken"));
            Assert.Equal(want, a.Hub.BuildJoinUrl("http://192.168.1.20:26953/#k=stale"));
            Assert.Equal("https://name.example.dev/#k=" + a.Hub.KeyText, a.Hub.BuildJoinUrl("https://name.example.dev/"));
            Assert.Null(a.Hub.BuildJoinUrl(null));
            Assert.Null(a.Hub.BuildJoinUrl("  "));
            Assert.DoesNotContain("?", a.Hub.BuildJoinUrl("http://h:1"));
        }

        [Fact]
        public void Server_speaks_first_with_a_sealed_hi_naming_its_connection_id()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            string sid = r.OpenSealed(5);

            Assert.Single(r.Link.Wire);                                  // nothing but the hi
            Assert.DoesNotContain("\"", r.Link.Wire[0].Value);           // and it is not readable on the wire
            var hi = r.Net.Last(5, "hi");
            Assert.Equal(3, hi.GetProperty("protocol").GetInt32());
            Assert.Equal(new[] { "e", "protocol", "sid", "type" }, hi.EnumerateObject().Select(p => p.Name).OrderBy(n => n, System.StringComparer.Ordinal));   // nothing else to answer before the hello
            Assert.Equal(r.Link.Client(5).PeerId, sid);                   // sid is the server channel's own id
        }

        [Fact]
        public void Welcome_echoes_the_clients_connection_id_and_says_protocol_3()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Connect(5, "", "Quinn");
            var w = r.Net.Last(5, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(r.Link.Client(5).LocalId, w.GetProperty("echo").GetString());
            Assert.Equal(3, w.GetProperty("protocol").GetInt32());
        }

        [Theory]
        [InlineData("AAAAAAAAAAA")]
        [InlineData("")]
        [InlineData(null)]
        public void Hello_that_does_not_name_this_connection_closes_it(string peer)
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.OpenSealed(5);
            if (peer == null) r.Say(5, new { type = "hello", token = "", name = "Mallory" });
            else r.Say(5, new { type = "hello", token = "", name = "Mallory", peer });
            r.Hub.Pump();

            Assert.Empty(r.Net.For(5, "welcome"));
            Assert.Equal(1008, r.Net.CloseCodes[5]);
            Assert.Empty(r.S.PendingJoins());
        }

        [Fact]
        public void A_recorded_hello_from_another_connection_is_refused()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            string oldSid = r.OpenSealed(5);
            r.Say(5, new { type = "hello", token = "", name = "Quinn", peer = oldSid });
            r.Hub.Pump();
            Assert.Single(r.S.PendingJoins());

            // The same words on a new connection: the id it names belongs to the old one.
            r.OpenSealed(6);
            r.Say(6, new { type = "hello", token = "", name = "Quinn", peer = oldSid });
            r.Hub.Pump();
            Assert.Contains(6, r.Net.Closed);
            Assert.Single(r.S.PendingJoins());
        }

        [Theory]
        [InlineData("this is not a sealed frame")]
        [InlineData("{\"type\":\"hello\",\"token\":\"\",\"name\":\"x\"}")]
        [InlineData("")]
        public void A_frame_that_does_not_open_closes_the_connection_and_nothing_else_is_read(string garbage)
        {
            var r = new Rig(sealedLinks: true);
            r.Hub.NetText(Rig.GuestConn, garbage);
            r.Hub.Pump();
            Assert.Equal(1008, r.Net.CloseCodes[Rig.GuestConn]);
            Assert.Contains(r.Log, l => l.Contains("does not open"));

            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "ping", n = 1 });
            r.Hub.Pump();
            Assert.Empty(r.Net.For(Rig.GuestConn));
        }

        [Fact]
        public void A_replayed_frame_closes_the_connection()
        {
            var r = new Rig(sealedLinks: true);
            string frame = r.Link.Seal(Rig.GuestConn, "{\"type\":\"ping\",\"n\":1}");
            r.Hub.NetText(Rig.GuestConn, frame);
            r.Hub.Pump();
            Assert.Single(r.Net.For(Rig.GuestConn, "pong"));
            r.Hub.NetText(Rig.GuestConn, frame);
            r.Hub.Pump();
            Assert.Contains(Rig.GuestConn, r.Net.Closed);
        }

        [Fact]
        public void Bad_frame_log_lines_are_rate_limited()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 10; i < 20; i++)
            {
                r.OpenSealed(i);
                r.Hub.NetText(i, "garbage");
                r.Hub.Pump();
            }
            Assert.Single(r.Log, l => l.Contains("does not open"));
            r.Clock.NowMs += 6000;
            r.OpenSealed(30);
            r.Hub.NetText(30, "garbage");
            r.Hub.Pump();
            Assert.Contains(r.Log, l => l.Contains("does not open") && l.Contains("9 similar"));
        }

        [Fact]
        public void No_hello_within_five_seconds_closes_and_nothing_counts_before_the_hello()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            string sid = r.OpenSealed(5);
            r.Say(5, new { type = "ping", n = 1 });
            r.Step(4000);
            Assert.Empty(r.Net.For(5, "pong"));
            Assert.DoesNotContain(5, r.Net.Closed);
            r.Step(1100);
            Assert.Equal(1008, r.Net.CloseCodes[5]);

            // One that did say hello in time stays.
            string sid2 = r.OpenSealed(6);
            r.Say(6, new { type = "hello", token = "", name = "Quinn", peer = sid2 });
            r.Step(6000);
            Assert.DoesNotContain(6, r.Net.Closed);
            Assert.NotEqual(sid, sid2);
        }

        [Fact]
        public void Version_1_connections_work_only_while_allowed()
        {
            var r = new Rig(seatEveryone: false);
            Assert.True(r.Hub.AllowLegacyToken); // default for now; the wiring task turns it off
            r.Connect(5, "", "Quinn");
            var w = r.Net.Last(5, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(1, w.GetProperty("protocol").GetInt32());
            Assert.False(w.TryGetProperty("echo", out _));

            r.Hub.AllowLegacyToken = false;
            r.Connect(6, "", "Old link");
            Assert.Equal(1008, r.Net.CloseCodes[6]);
            Assert.Empty(r.Net.For(6));
            Assert.Single(r.S.PendingJoins());
        }

        [Fact]
        public void Both_server_events_subscribed_by_mistake_do_not_reset_a_sealed_connection()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            string sid = r.OpenSealed(5);
            r.Hub.NetConnected(5); // the id-only event for the same connection
            r.Say(5, new { type = "hello", token = "", name = "Quinn", peer = sid });
            r.Hub.Pump();
            Assert.Equal("pending", r.Net.Last(5, "welcome").GetProperty("status").GetString());
        }

        /// <summary>The F8 panel's New Link (CoopHub.RotateKey): every old link stops, people already in keep their place.</summary>
        [Fact]
        public void A_new_link_key_closes_sealed_connections_refuses_the_old_key_and_keeps_seats()
        {
            var r = new Rig(sealedLinks: true);
            r.Connect(5, "", "Dana");                                    // waiting for the host when the link changes
            string waitingToken = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            string oldId = r.Hub.KeyId, oldText = r.Hub.KeyText, oldUrl = r.Hub.BuildJoinUrl("https://play.example.dev/g/room/");
            r.Net.Clear();
            r.Hub.RotateKey();
            Assert.NotEqual(oldId, r.Hub.KeyId);
            Assert.NotEqual(oldText, r.Hub.KeyText);
            Assert.False(r.Hub.IsKnownKeyId(oldId));                     // the web server turns the old link away at the door
            Assert.True(r.Hub.IsKnownKeyId(r.Hub.KeyId));
            Assert.NotEqual(oldUrl, r.Hub.BuildJoinUrl("https://play.example.dev/g/room/"));
            Assert.EndsWith("#k=" + r.Hub.KeyText, r.Hub.BuildJoinUrl("https://play.example.dev/g/room/"));
            foreach (int conn in new[] { Rig.HostConn, Rig.GuestConn, 5 })
            {
                Assert.Equal("The host made a new link. Ask the host for it.", r.Net.For(conn, "bye").Single().GetProperty("message").GetString());
                Assert.Equal(1000, r.Net.CloseCodes[conn]);
                r.Hub.NetClosed(conn);
            }
            r.Hub.Pump();

            // Belt and braces: an old-key page that got past the door all the same cannot read the hub, nor the hub it.
            Assert.True(SealedChannel.TryParseKey(oldText, out byte[] oldKey));
            SealedChannel old = SealedChannel.ForClient(oldKey);
            r.Hub.NetOpened(new ClientInfo { Id = 8, Sealed = true, PeerAddress = "192.168.1.50", DisplayRemote = "192.168.1.50" });
            r.Hub.Pump();
            Assert.False(old.TryOpen(r.Link.Wire.Last(f => f.Key == 8).Value, out _, out _));   // the hub's hi, sealed with the new key
            r.Hub.NetText(8, old.Seal("{\"type\":\"hello\",\"token\":\"" + r.GuestToken + "\",\"name\":\"Quinn\"}"));
            r.Hub.Pump();
            Assert.Equal(1008, r.Net.CloseCodes[8]);
            Assert.Single(r.Link.Wire, f => f.Key == 8);                 // nothing after the hi: no welcome, no view
            r.Hub.NetClosed(8);
            r.Net.Clear();

            // With the new link: the seated device is back in its seat with no new Accept, the waiting one is still waiting,
            // and a stranger starts where every stranger starts.
            SealedChannel.TryParseKey(r.Hub.KeyText, out r.Link.Key);
            r.Connect(9, r.GuestToken, "Quinn");
            var w = r.Net.Last(9, "welcome");
            Assert.Equal("seated", w.GetProperty("status").GetString());
            Assert.Equal(2, w.GetProperty("seat").GetInt32());
            Assert.Equal(2, r.S.OwnerOf(Fight.Vann));
            Assert.NotEmpty(r.Net.For(9, "view"));
            r.Connect(10, waitingToken, "Dana");                         // the new link gives a waiting device its place in the list back, nothing more
            Assert.Equal("pending", r.Net.Last(10, "welcome").GetProperty("status").GetString());
            Assert.Equal(0, r.Net.Last(10, "welcome").GetProperty("seat").GetInt32());
            Assert.Empty(r.Net.For(10, "view"));
            Assert.Single(r.S.PendingJoins());
            r.Connect(11, "", "Stranger");
            Assert.Equal("pending", r.Net.Last(11, "welcome").GetProperty("status").GetString());
            Assert.Empty(r.Net.For(11, "view"));
            Assert.Equal(2, r.S.PendingJoins().Count);
        }

        /// <summary>The same play-through over a plain and over a sealed connection: one set of handlers.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Sealed_and_plain_connections_drive_the_same_handlers(bool sealedLinks)
        {
            var r = new Rig(party: new FakeParty(), sealedLinks: sealedLinks);
            Assert.Equal(sealedLinks, r.Link.IsSealed(Rig.GuestConn));

            // ping
            r.Say(Rig.GuestConn, new { type = "ping", n = 7 });
            r.Hub.Pump();
            Assert.Equal(7, r.Net.Last(Rig.GuestConn, "pong").GetProperty("n").GetInt32());

            // management outside a fight
            Assert.True(r.View(Rig.GuestConn).GetProperty("manage").GetProperty("open").GetBoolean());
            Assert.Equal("ok", Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte")));
            Assert.Equal("notYours", Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Dismas, skill: "riposte")));

            // a fight: the guest's hero acts, the host's does not answer to the guest
            r.Show(Fight.Select(Fight.Vann));
            Assert.True(r.View(Rig.GuestConn).GetProperty("turn").GetProperty("youMayAct").GetBoolean());
            Assert.False(r.View(Rig.HostConn).GetProperty("turn").GetProperty("youMayAct").GetBoolean());
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "tap1")));
            Assert.Equal(new[] { "skill 271 slice 279" }, r.Game.Calls);
            Assert.True(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "tap1").GetProperty("duplicate").GetBoolean());
            Assert.Single(r.Game.Calls);

            // rename, then a second device takes the seat over
            r.Say(Rig.GuestConn, new { type = "rename", name = "Clayton" });
            r.Hub.Pump();
            Assert.Equal("Clayton", r.S.NameOf(2));
            r.Connect(9, r.GuestToken, "x");
            Assert.Equal("seated", r.Net.Last(9, "welcome").GetProperty("status").GetString());
            Assert.Single(r.Net.For(Rig.GuestConn, "bye"));
            Assert.Contains(Rig.GuestConn, r.Net.Closed);

            // on the wire the sealed run never shows JSON, the plain run always does
            Assert.All(r.Link.Wire, f => Assert.Equal(!sealedLinks, f.Value.StartsWith("{")));
        }

        [Fact]
        public void A_plain_and_a_sealed_controller_can_share_one_session()
        {
            var r = new Rig(sealedLinks: true);           // host conn 1 and guest conn 2 are sealed
            r.Hub.NetConnected(7);                        // a version 1 device joins as well
            r.Hub.NetText(7, "{\"type\":\"hello\",\"token\":\"\",\"name\":\"Old phone\"}");
            r.Hub.Pump();
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            Assert.Equal(3, r.Net.Last(7, "welcome").GetProperty("seat").GetInt32());

            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal(r.View(7).GetProperty("v").GetUInt64(), r.View(Rig.GuestConn).GetProperty("v").GetUInt64());
            Assert.StartsWith("{", r.Link.Wire.Last(f => f.Key == 7).Value);
            Assert.False(r.Link.Wire.Last(f => f.Key == Rig.GuestConn).Value.StartsWith("{"));
        }
    }

    /// <summary>
    /// The way in: the link key, then the host's Accept, and nothing else. Run over sealed connections, as in real version 3 play.
    /// </summary>
    public class JoinGateTests
    {
        private static string Status(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("status").GetString(); }
        private static string Message(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("message").GetString(); }

        private static void Hello(Rig r, int conn, string token = "")
        {
            string sid = r.Link.Client(conn).PeerId;
            r.Say(conn, new { type = "hello", token, name = "Quinn", peer = sid });
            r.Hub.Pump();
        }

        [Fact]
        public void A_stranger_with_the_link_waits_for_the_host_with_no_seat_no_view_and_no_say()
        {
            var r = new Rig(sealedLinks: true);
            r.Show(Fight.Select(Fight.Vann));
            r.Net.Clear();

            r.Connect(5, "", "Mallory");
            var w = r.Net.Last(5, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(0, w.GetProperty("seat").GetInt32());
            Assert.Single(r.S.PendingJoins());
            Assert.False(r.S.SeatExists(3));

            // The game goes on for the people in it; the one waiting is sent nothing and can do nothing.
            r.Show(Fight.Select(Fight.Vann, turn: 2));
            Assert.NotEmpty(r.Net.For(Rig.GuestConn, "view"));
            Assert.All(r.Net.For(5), m => Assert.Contains(m.GetProperty("type").GetString(), new[] { "hi", "welcome" }));
            ulong v = r.TurnV(Rig.GuestConn);
            r.Say(5, new { type = "act", id = "x1", v, kind = "pass", hero = Fight.Vann });
            r.Say(5, new { type = "watch", on = true });
            r.Say(5, new { type = "qr", @base = "https://play.example.dev/g/room/" });
            r.Say(5, new { type = "join", id = r.S.PendingJoins()[0].PendingId, ok = true });   // it cannot let itself in
            r.Step();
            Assert.Empty(r.Net.For(5, "view"));
            Assert.All(r.Net.For(5), m => Assert.Contains(m.GetProperty("type").GetString(), new[] { "hi", "welcome", "result" }));
            Assert.All(r.Net.For(5, "result"), m => Assert.NotEqual("ok", Rig.Code(m)));   // the order is refused in words, nothing more
            Assert.Empty(r.Game.Calls);
            Assert.Equal("pending", Status(r, 5));
            Assert.Single(r.S.PendingJoins());

            // Saying hello again, on this connection or a new one, is still the same one request.
            Hello(r, 5);
            r.Connect(6, w.GetProperty("token").GetString(), "Mallory");
            Assert.Equal("pending", Status(r, 5));
            Assert.Equal("pending", Status(r, 6));
            Assert.Single(r.S.PendingJoins());

            // Only the host's Accept seats it; a refusal ends it for that device.
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            Assert.Equal("seated", Status(r, 6));
            Assert.Equal(3, r.Net.Last(6, "welcome").GetProperty("seat").GetInt32());
            Assert.NotEmpty(r.Net.For(6, "view"));
        }

        [Fact]
        public void A_refused_device_stays_refused_and_gets_nothing()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Connect(5, "", "Mallory");
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            Assert.True(r.Hub.RejectPending(r.S.PendingJoins()[0].PendingId));
            Assert.Equal("rejected", Status(r, 5));
            r.Hub.NetClosed(5);

            r.Connect(6, token, "Mallory");
            Assert.Equal("rejected", Status(r, 6));
            Assert.Empty(r.S.PendingJoins());
            Assert.Empty(r.Net.For(6, "view"));
        }

        [Fact]
        public void A_refused_device_stays_refused_on_a_new_link()
        {
            var r = new Rig(sealedLinks: true);
            r.Connect(5, "", "Mallory");
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            Assert.True(r.Hub.RejectPending(r.S.PendingJoins()[0].PendingId));
            r.Hub.NetClosed(5);

            r.Hub.RotateKey();
            foreach (int conn in new[] { Rig.HostConn, Rig.GuestConn }) r.Hub.NetClosed(conn);
            r.Hub.Pump();
            SealedChannel.TryParseKey(r.Hub.KeyText, out r.Link.Key);
            r.Net.Clear();
            r.Connect(6, token, "Mallory");                              // the new link reached them too: the host's No still stands
            Assert.Equal("rejected", Status(r, 6));
            Assert.Empty(r.S.PendingJoins());
            Assert.Empty(r.Net.For(6, "view"));
        }

        [Fact]
        public void A_device_with_a_valid_token_is_not_asked_again_seated_or_waiting()
        {
            var r = new Rig(sealedLinks: true);
            r.Connect(5, "", "Dana");
            string waitingToken = r.Net.Last(5, "welcome").GetProperty("token").GetString();

            r.Hub.NetClosed(Rig.GuestConn);
            r.Connect(8, r.GuestToken, "Quinn");
            Assert.Equal("seated", Status(r, 8));
            Assert.Equal(2, r.Net.Last(8, "welcome").GetProperty("seat").GetInt32());

            r.Connect(9, waitingToken, "Dana");
            Assert.Equal("pending", Status(r, 9));
            Assert.Single(r.S.PendingJoins());

            // A made-up token is no token: that device is a stranger and waits for the host.
            r.Connect(10, "00000000000000000000000000000000", "Eve");
            Assert.Equal("pending", Status(r, 10));
            Assert.NotEqual("00000000000000000000000000000000", r.Net.Last(10, "welcome").GetProperty("token").GetString());
            Assert.Equal(2, r.S.PendingJoins().Count);
            Assert.Empty(r.Net.For(10, "view"));
        }

        [Fact]
        public void Version_1_connections_wait_for_the_host_too_while_they_are_allowed()
        {
            var r = new Rig(seatEveryone: false);
            r.Connect(5, "", "Quinn");
            Assert.Equal("pending", Status(r, 5));
            Assert.Single(r.S.PendingJoins());
            Assert.Empty(r.Net.For(5, "view"));
        }

        [Fact]
        public void Half_an_emoji_in_a_name_does_not_stop_the_phones()
        {
            var r = new Rig(sealedLinks: true);
            r.Net.Clear();
            // Exactly what a page sends for a name cut in the middle of an emoji, and one that is nothing but such a half.
            r.SayRaw(Rig.GuestConn, "{\"type\":\"rename\",\"name\":\"Quinn \\ud83d\"}");
            r.Step();
            Assert.NotEmpty(r.Net.For(Rig.HostConn, "view"));
            Assert.NotEmpty(r.Net.For(Rig.GuestConn, "view"));
            Assert.DoesNotContain(r.Log, l => l.Contains("too large") || l.Contains("ERROR"));
            Assert.StartsWith("Quinn", r.S.NameOf(2));
        }

        [Fact]
        public void Json_never_carries_half_a_character()
        {
            // Not a Theory: the test runner itself mangles half characters in its parameters.
            foreach (var x in new[] { new[] { "a\ud83d", "a\ufffd" }, new[] { "\udd25b", "\ufffdb" }, new[] { "ok \ud83d\udd25", "ok \ud83d\udd25" } })
            {
                Assert.True(string.Equals(x[1], MiniJson.Whole(x[0]), StringComparison.Ordinal));
                Assert.True(string.Equals("\"" + x[1] + "\"", MiniJson.Quote(x[0]), StringComparison.Ordinal));
            }
        }

        [Fact]
        public void A_long_name_is_never_cut_inside_an_emoji()
        {
            var r = new Rig(seatEveryone: false);
            r.Connect(5, "", new string('a', Session.MaxNameLength - 1) + "\ud83d\udd25");
            Assert.Equal(new string('a', Session.MaxNameLength - 1), r.S.PendingJoins()[0].Name);
        }

        [Fact]
        public void One_address_cannot_take_all_the_waiting_places()
        {
            var r = new Rig(sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxWaitingPerPlace; i++) r.Connect(10 + i, "", "Mallory " + i, "192.168.1.66");
            r.Connect(20, "", "Mallory", "192.168.1.66");
            Assert.Equal("rejected", Status(r, 20));
            r.Connect(21, "", "Dana", "192.168.1.70");                     // someone else still gets to ask
            Assert.Equal("pending", Status(r, 21));
            r.Hub.NetClosed(Rig.GuestConn);
            r.Connect(22, r.GuestToken, "Quinn", "192.168.1.66");          // and a player who is in always comes back
            Assert.Equal("seated", Status(r, 22));
        }

        private static void ViaRelay(Rig r, int conn, string name, string address, string token = "")
        {
            string sid = r.OpenSealed(conn, "127.0.0.1", true, address);
            r.Say(conn, new { type = "hello", token, name, peer = sid });
            r.Hub.Pump();
        }

        [Fact]
        public void Asking_and_leaving_again_and_again_from_one_address_does_not_lock_others_out()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < 20; i++)
            {
                ViaRelay(r, 10 + i, "Mallory " + i, "203.0.113.9");
                r.Hub.NetClosed(10 + i);
                r.Step(1);
            }
            Assert.Equal(CoopHub.MaxWaitingPerPlace, r.S.PendingJoins().Count);
            ViaRelay(r, 50, "Dana", "198.51.100.7");
            Assert.Equal("pending", Status(r, 50));
        }

        [Fact]
        public void Two_addresses_together_cannot_lock_others_out_either()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < 20; i++)
            {
                ViaRelay(r, 10 + i, "Mallory " + i, i % 2 == 0 ? "203.0.113.9" : "192.0.2.44");
                r.Hub.NetClosed(10 + i);
                r.Step(1);
            }
            Assert.Equal(CoopHub.MaxWaiting, r.S.PendingJoins().Count);
            ViaRelay(r, 50, "Dana", "198.51.100.7");
            Assert.Equal("pending", Status(r, 50));
            Assert.Equal(CoopHub.MaxWaiting, r.S.PendingJoins().Count);
        }

        [Fact]
        public void Single_requests_from_eight_homes_are_never_pushed_out()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxWaiting; i++) { ViaRelay(r, 10 + i, "Guest " + i, "203.0.113." + (10 + i)); r.Hub.NetClosed(10 + i); r.Step(1); }
            ViaRelay(r, 50, "Dana", "198.51.100.7");
            Assert.Equal("rejected", Status(r, 50));
            ViaRelay(r, 51, "Guest 3 without a token", "203.0.113.13");     // its own sleeping request makes room
            Assert.Equal("pending", Status(r, 51));
            Assert.Equal(CoopHub.MaxWaiting, r.S.PendingJoins().Count);
        }

        [Fact]
        public void A_waiting_phone_that_comes_back_keeps_one_place_and_its_old_line_is_closed()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            ViaRelay(r, 10, "Quinn", "203.0.113.9");
            string token = r.Net.Last(10, "welcome").GetProperty("token").GetString();
            for (int i = 11; i < 20; i++) ViaRelay(r, i, "Quinn", "203.0.113.9", token);   // the relay has not noticed that the old lines are dead
            Assert.Single(r.S.PendingJoins());
            for (int i = 10; i < 19; i++) Assert.Contains(i, r.Net.Closed);
            Assert.DoesNotContain(19, r.Net.Closed);
            r.Hub.NetClosed(10);
            Assert.True(r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId).Code == JoinCode.Seated);
            Assert.Equal("seated", Status(r, 19));
        }

        [Theory]
        [InlineData("203.0.113.1", "203.0.114.2")]                       // same provider: both show as 203.0.x.x
        [InlineData("2001:db8:0:1::5", "2001:db8:0:2::5")]
        public void Strangers_with_the_same_provider_are_not_counted_as_one_household(string full, string other)
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxWaitingPerPlace; i++) ViaRelay(r, 10 + i, "Guest " + i, full);
            ViaRelay(r, 30, "Same house", full);
            Assert.Equal("rejected", Status(r, 30));
            ViaRelay(r, 31, "Dana", other);
            Assert.Equal("pending", Status(r, 31));
            Assert.DoesNotContain(r.Hub.GetPendingDetails(), d => d.From.Contains("113") || d.From.Contains("::"));   // shown shortened, as before
        }

        [Fact]
        public void One_house_on_ipv6_counts_as_one_whatever_address_each_phone_took()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxWaitingPerPlace; i++) ViaRelay(r, 10 + i, "Guest " + i, "2001:db8:0:1::" + (i + 1));
            ViaRelay(r, 30, "One more", "2001:db8:0:1:ffff::9");
            Assert.Equal("rejected", Status(r, 30));
        }

        [Fact]
        public void A_refused_connection_is_closed_after_it_was_told_and_a_waiting_one_is_not()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Connect(5, "", "Mallory");
            r.Connect(6, "", "Quinn");
            Assert.True(r.Hub.RejectPending(r.S.PendingJoins()[0].PendingId));
            Assert.DoesNotContain(5, r.Net.Closed);
            r.Step(CoopHub.RefusedCloseMs);
            Assert.Contains(5, r.Net.Closed);
            Assert.DoesNotContain(6, r.Net.Closed);
        }

        [Fact]
        public void A_ninth_waiting_device_is_declined_with_a_clear_message()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxPendingJoins; i++)
            {
                r.Connect(10 + i, "", "Guest " + i, "192.168.1." + (60 + i));
                Assert.Equal("pending", Status(r, 10 + i));
            }
            r.Connect(30, "", "One too many");
            Assert.Equal("rejected", Status(r, 30));
            Assert.Equal(CoopHub.PendingFull, Message(r, 30));
            Assert.Equal(CoopHub.MaxPendingJoins, r.S.PendingJoins().Count);

            // Room again once the host deals with one.
            r.Hub.RejectPending(r.S.PendingJoins()[0].PendingId);
            Hello(r, 30);
            Assert.Equal("pending", Status(r, 30));
        }
    }

    /// <summary>What the host sees about a device, and removing one.</summary>
    public class DeviceTests
    {
        [Theory]
        [InlineData("127.0.0.1", false, "127.0.0.1", "this PC", "this PC")]
        [InlineData("::1", false, "::1", "this PC", "this PC")]
        [InlineData("192.168.1.50", false, "192.168.1.50", "home network", "192.168.1.50")]
        [InlineData("10.0.0.7", false, "10.0.0.7", "home network", "10.0.0.7")]
        [InlineData("172.20.3.4", false, "172.20.3.4", "home network", "172.20.3.4")]
        [InlineData("::ffff:192.168.1.50", false, "", "home network", "192.168.1.50")]
        [InlineData("fe80::1", false, "", "home network", "fe80::1")]
        [InlineData("203.0.113.77", false, "203.0.113.77", "internet (direct)", "203.0.x.x")]
        [InlineData("172.32.0.1", false, "", "internet (direct)", "172.32.x.x")]
        [InlineData("100.64.1.2", false, "", "internet (direct)", "100.64.x.x")]
        [InlineData("2001:db8:1:2::9", false, "", "internet (direct)", "2001:db8:x:x")]
        [InlineData("127.0.0.1", true, "198.51.100.23", "internet (proxy)", "198.51.x.x")]
        [InlineData("127.0.0.1", true, "2001:db8:aa::1", "internet (proxy)", "2001:db8:x:x")]
        [InlineData("127.0.0.1", true, "", "internet (proxy)", "address not reported")]
        [InlineData("", false, "", "unknown", "")]
        [InlineData(null, false, null, "unknown", "")]
        public void Addresses_are_described_for_the_accept_prompt(string peer, bool viaProxy, string display, string how, string from)
        {
            CoopHub.DescribeAddress(peer, viaProxy, display, out string gotHow, out string gotFrom);
            Assert.Equal(how, gotHow);
            Assert.Equal(from, gotFrom);
        }

        [Fact]
        public void Each_guest_is_labelled_by_the_way_it_actually_came_in()
        {
            // Every way on at once, as the bridge reports them; same Wi-Fi needs no route.
            RemoteStatus On(params string[] hosts) => new RemoteStatus { Phase = RemotePhase.On, AllowedHosts = hosts };
            var now = new RemoteStatus[3];
            now[(int)RemoteRoute.Relay] = On("play.example.dev");
            now[(int)RemoteRoute.Router] = On("203.0.113.9:26953");
            now[(int)RemoteRoute.OwnPort] = On("my.name.example:8080");
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetRouteHosts(RemotePanelPresenter.RouteHosts(now));
            void Join(int conn, string name, string peer, bool proxy, string shown, string host)
            {
                string sid = r.OpenSealed(conn, peer, proxy, shown, host);
                r.Say(conn, new { type = "hello", token = "", name, peer = sid });
                r.Hub.Pump();
            }
            Join(5, "Relay", "127.0.0.1", true, "198.51.100.23", "play.example.dev");
            Join(6, "Relay2", "127.0.0.1", true, "198.51.100.24", "PLAY.example.dev");        // the Host's letter case does not matter
            Join(7, "Router", "203.0.113.77", false, null, "203.0.113.9:26953");
            Join(8, "Own", "203.0.113.78", false, null, "my.name.example:8080");
            Join(9, "Couch", "192.168.1.50", false, null, "192.168.1.20:26953");
            Join(10, "Liar", "192.168.1.51", false, null, "play.example.dev");     // a home device naming the relay is still at home
            Join(11, "Odd", "127.0.0.1", true, "198.51.100.25", "203.0.113.9:26953"); // forwarded, but not by a forwarding way

            var d = r.Hub.GetPendingDetails();
            Assert.Equal(new[] { "internet (relay)", "internet (relay)", "internet (router)", "internet (own port forward)",
                "home network", "home network", "internet (proxy)" }, d.Select(p => p.How));
            Assert.All(d.Take(4), p => Assert.True(RemotePanelPresenter.IsRemote(p.How)));
        }

        [Fact]
        public void Two_ways_on_one_address_or_a_way_that_is_off_name_no_way()
        {
            var now = new RemoteStatus[3];
            now[(int)RemoteRoute.Router] = new RemoteStatus { Phase = RemotePhase.On, AllowedHosts = new[] { "203.0.113.9:26953" } };
            now[(int)RemoteRoute.OwnPort] = new RemoteStatus { Phase = RemotePhase.On, AllowedHosts = new[] { "203.0.113.9:26953" } };
            now[(int)RemoteRoute.Relay] = new RemoteStatus { Phase = RemotePhase.Failed, AllowedHosts = new[] { "play.example.dev" } };
            var map = RemotePanelPresenter.RouteHosts(now);
            Assert.Equal("internet (direct)", map["203.0.113.9:26953"]);
            Assert.False(map.ContainsKey("play.example.dev"));
        }

        [Fact]
        public void Pending_details_say_how_each_device_reached_this_pc()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            void Join(int conn, string name, string peer, bool proxy = false, string shown = null)
            {
                string sid = r.OpenSealed(conn, peer, proxy, shown);
                r.Say(conn, new { type = "hello", token = "", name, peer = sid });
                r.Hub.Pump();
            }
            Join(5, "Couch", "192.168.1.50");
            Join(6, "Proxy", "127.0.0.1", true, "198.51.100.23");
            Join(7, "Direct", "203.0.113.77");
            r.Hub.NetConnected(8);                       // version 1: the old server event carries no address
            r.Hub.NetText(8, "{\"type\":\"hello\",\"token\":\"\",\"name\":\"Old\"}");
            r.Hub.Pump();

            var d = r.Hub.GetPendingDetails();
            Assert.Equal(r.Hub.Panel.Pending.Select(p => p.Id), d.Select(p => p.Id));
            Assert.Equal(new[] { "Couch", "Proxy", "Direct", "Old" }, d.Select(p => p.Name));
            Assert.Equal(new[] { "home network", "internet (proxy)", "internet (direct)", "unknown" }, d.Select(p => p.How));
            Assert.Equal(new[] { "192.168.1.50", "198.51.x.x", "203.0.x.x", "" }, d.Select(p => p.From));
            Assert.Same(d, r.Hub.GetPendingDetails());   // nothing changed: no new list for the panel to chew on

            r.Hub.ApprovePending(d[0].Id);
            var after = r.Hub.GetPendingDetails();
            Assert.Equal(3, after.Count);
            Assert.DoesNotContain(after, p => p.Name == "Couch");

            var seats = r.Hub.GetSeatDetails();
            Assert.Equal(2, seats.Count);
            Assert.True(seats[0].IsHost);
            Assert.False(seats[0].CanKick);
            Assert.Equal("Couch", seats[1].Name);
            Assert.Equal("home network", seats[1].How);
            Assert.Equal("192.168.1.50", seats[1].From);
            Assert.True(seats[1].Connected && seats[1].CanKick);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Kick_says_bye_closes_and_marks_away_and_the_device_may_come_back(bool sealedLinks)
        {
            var r = new Rig(sealedLinks: sealedLinks);
            Assert.True(r.Hub.KickSeat(2));

            Assert.Equal(CoopHub.Kicked, r.Net.Last(Rig.GuestConn, "bye").GetProperty("message").GetString());
            Assert.Equal(1000, r.Net.CloseCodes[Rig.GuestConn]);
            Assert.Equal(SeatState.Away, r.S.StateOf(2));
            Assert.False(r.Hub.GetSeatDetails().Single(s => s.Seat == 2).Connected);
            Assert.Equal(2, r.S.OwnerOf(Fight.Vann));     // the seat keeps its heroes

            // The kicked connection is not heard any more, and gets no more views.
            r.Net.Clear();
            r.Say(Rig.GuestConn, new { type = "ping", n = 1 });
            r.Show(Fight.Select(Fight.Vann));
            Assert.Empty(r.Net.For(Rig.GuestConn));
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();

            // Not forgotten: the token still opens the seat.
            r.Connect(9, r.GuestToken, "Quinn");
            Assert.Equal("seated", r.Net.Last(9, "welcome").GetProperty("status").GetString());
            Assert.Equal(2, r.Net.Last(9, "welcome").GetProperty("seat").GetInt32());
        }

        [Fact]
        public void Kick_with_forget_makes_the_device_join_and_be_accepted_again()
        {
            var r = new Rig(sealedLinks: true);
            Assert.True(r.Hub.KickSeat(2, forget: true));
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();

            r.Connect(10, r.GuestToken, "Quinn");          // the old token no longer skips anything
            var w = r.Net.Last(10, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.NotEqual(r.GuestToken, w.GetProperty("token").GetString());
            Assert.Empty(r.Net.For(10, "view"));

            // The old seat was freed: its heroes went to the host and the accepted device gets a clean seat 2, not a second seat.
            Assert.False(r.S.SeatExists(2));
            Assert.Equal(Session.HostSeat, r.S.OwnerOf(Fight.Vann));
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            Assert.Equal(2, r.Net.Last(10, "welcome").GetProperty("seat").GetInt32());
            Assert.False(r.S.SeatExists(3));
            Assert.Equal(Session.HostSeat, r.S.OwnerOf(Fight.Vann));
        }

        [Fact]
        public void The_host_seat_and_empty_seats_cannot_be_kicked()
        {
            var r = new Rig();
            Assert.False(r.Hub.KickSeat(Session.HostSeat));
            Assert.False(r.Hub.KickSeat(4));
            Assert.False(r.Hub.KickSeat(0));
            Assert.Empty(r.Net.Closed);
            Assert.DoesNotContain(r.Net.For(Rig.HostConn), m => m.GetProperty("type").GetString() == "bye");
        }

        [Fact]
        public void Kick_closes_every_connection_of_the_seat_and_works_with_none()
        {
            var r = new Rig();
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();
            Assert.True(r.Hub.KickSeat(2));               // nobody connected: still fine
            Assert.Empty(r.Net.Closed);
        }
    }
}
