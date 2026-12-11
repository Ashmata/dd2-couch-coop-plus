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
            Assert.Equal("https://name.trycloudflare.com/#k=" + a.Hub.KeyText, a.Hub.BuildJoinUrl("https://name.trycloudflare.com/"));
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
            Assert.False(hi.GetProperty("pin").GetBoolean());
            Assert.Equal(r.Link.Client(5).PeerId, sid);                   // sid is the server channel's own id
        }

        [Fact]
        public void Hi_says_when_a_pin_is_needed()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            Assert.True(r.Hub.SetPin("004200"));
            r.OpenSealed(5);
            Assert.True(r.Net.Last(5, "hi").GetProperty("pin").GetBoolean());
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

        [Fact]
        public void A_new_link_key_closes_sealed_connections_and_keeps_seats()
        {
            var r = new Rig(sealedLinks: true);
            string oldId = r.Hub.KeyId;
            r.Hub.RotateKey();
            Assert.NotEqual(oldId, r.Hub.KeyId);
            Assert.False(r.Hub.IsKnownKeyId(oldId));
            Assert.Single(r.Net.For(Rig.GuestConn, "bye"));
            Assert.Contains(Rig.GuestConn, r.Net.Closed);

            SealedChannel.TryParseKey(r.Hub.KeyText, out r.Link.Key);
            r.Hub.NetClosed(Rig.GuestConn);
            r.Connect(9, r.GuestToken, "Quinn");
            Assert.Equal(2, r.Net.Last(9, "welcome").GetProperty("seat").GetInt32());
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

    /// <summary>The PIN and the join limits. Run over sealed connections, as in real version 3 play.</summary>
    public class PinTests
    {
        private static string Status(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("status").GetString(); }
        private static string Message(Rig r, int conn) { return r.Net.Last(conn, "welcome").GetProperty("message").GetString(); }

        private static void Hello(Rig r, int conn, string pin, string token = "")
        {
            string sid = r.Link.Client(conn).PeerId;
            if (pin == null) r.Say(conn, new { type = "hello", token, name = "Quinn", peer = sid });
            else r.Say(conn, new { type = "hello", token, name = "Quinn", peer = sid, pin });
            r.Hub.Pump();
        }

        [Fact]
        public void Pins_are_six_digits_and_only_six_digits_are_accepted_as_a_pin()
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int i = 0; i < 300; i++)
            {
                string p = CoopHub.GeneratePin();
                Assert.Equal(6, p.Length);
                Assert.All(p, ch => Assert.InRange(ch, '0', '9'));
                seen.Add(p);
            }
            Assert.True(seen.Count > 290); // 300 draws from a million: repeats are rare

            var r = new Rig(seatEveryone: false);
            Assert.False(r.Hub.PinRequired);
            Assert.Null(r.Hub.Pin);
            Assert.False(r.Hub.SetPin("12345"));
            Assert.False(r.Hub.SetPin("1234567"));
            Assert.False(r.Hub.SetPin("12a456"));
            Assert.False(r.Hub.SetPin("١٢٣٤٥٦")); // digits, but not the ones on the host's screen
            Assert.False(r.Hub.PinRequired);
            Assert.True(r.Hub.SetPin("012345"));
            Assert.True(r.Hub.PinRequired);
            Assert.Equal("012345", r.Hub.Pin);
            Assert.True(r.Hub.SetPin(null));
            Assert.False(r.Hub.PinRequired);
            Assert.True(r.Hub.SetPin("012345"));
            Assert.True(r.Hub.SetPin(""));
            Assert.False(r.Hub.PinRequired);
        }

        [Fact]
        public void No_pin_set_means_nobody_is_asked()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Connect(5, "", "Quinn");
            Assert.Equal("pending", Status(r, 5));
        }

        [Fact]
        public void New_device_is_asked_then_told_wrong_then_let_through_on_the_same_connection()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetPin("004200");

            r.Connect(5, "", "Quinn");                       // no PIN offered
            var w = r.Net.Last(5, "welcome");
            Assert.Equal("pin", w.GetProperty("status").GetString());
            Assert.Equal(CoopHub.PinPrompt, w.GetProperty("message").GetString());
            Assert.Equal(5, w.GetProperty("triesLeft").GetInt32());
            Assert.Equal("", w.GetProperty("token").GetString());
            Assert.Empty(r.S.PendingJoins());

            Hello(r, 5, "111111");
            w = r.Net.Last(5, "welcome");
            Assert.Equal("pin", w.GetProperty("status").GetString());
            Assert.Equal("Wrong PIN. 4 tries left.", w.GetProperty("message").GetString());
            Assert.Equal(4, w.GetProperty("triesLeft").GetInt32());

            Hello(r, 5, "4200");                             // leading zeros matter
            Assert.Equal(3, r.Net.Last(5, "welcome").GetProperty("triesLeft").GetInt32());
            Hello(r, 5, "0042000");                          // so does length
            Assert.Equal(2, r.Net.Last(5, "welcome").GetProperty("triesLeft").GetInt32());
            Assert.Empty(r.S.PendingJoins());

            Hello(r, 5, "004200");
            w = r.Net.Last(5, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.False(w.TryGetProperty("triesLeft", out _));
            Assert.Single(r.S.PendingJoins());
            Assert.DoesNotContain(5, r.Net.Closed);

            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            Assert.Equal("seated", Status(r, 5));
        }

        [Fact]
        public void An_empty_pin_is_a_question_not_a_wrong_try()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetPin("123456");
            r.Connect(5, "", "Quinn");
            for (int i = 0; i < 10; i++) Hello(r, 5, "");
            Assert.Equal(5, r.Net.Last(5, "welcome").GetProperty("triesLeft").GetInt32());
            Assert.DoesNotContain(5, r.Net.Closed);
        }

        [Fact]
        public void Five_wrong_pins_on_one_connection_close_it()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetPin("123456");
            r.Connect(5, "", "Mallory", pin: "000000");
            for (int i = 0; i < 3; i++) Hello(r, 5, "00000" + i);
            Assert.DoesNotContain(5, r.Net.Closed);
            Assert.Equal(1, r.Net.Last(5, "welcome").GetProperty("triesLeft").GetInt32());
            Assert.Equal("Wrong PIN. 1 try left.", Message(r, 5));

            Hello(r, 5, "999999");
            Assert.Equal(0, r.Net.Last(5, "welcome").GetProperty("triesLeft").GetInt32());
            Assert.Equal(1008, r.Net.CloseCodes[5]);

            // Even the right PIN is not read on a closed connection.
            r.Net.Clear();
            Hello(r, 5, "123456");
            Assert.Empty(r.Net.For(5));
            Assert.Empty(r.S.PendingJoins());

            // A new connection starts with five again.
            r.Connect(6, "", "Mallory", pin: "123456");
            Assert.Equal("pending", Status(r, 6));
        }

        [Fact]
        public void Twenty_wrong_pins_pause_new_joins_for_a_minute_but_not_seated_players()
        {
            var r = new Rig(sealedLinks: true);
            r.Hub.SetPin("123456");
            int conn = 10;
            for (int i = 0; i < 20; i++)
            {
                if (i % 4 == 0) r.Connect(++conn, "", "Mallory", pin: "000000");
                else Hello(r, conn, "000000");
                Assert.Equal("pin", Status(r, conn));
            }
            Assert.Equal(60, r.Hub.JoinsPausedSeconds);
            Assert.Contains(r.Log, l => l.Contains("new joins paused"));

            // The right PIN does not help while paused.
            r.Connect(40, "", "Friend", pin: "123456");
            Assert.Equal("rejected", Status(r, 40));
            Assert.Contains("60 seconds", Message(r, 40));
            Assert.Empty(r.S.PendingJoins());
            // Nor does asking without one.
            r.Connect(41, "", "Friend");
            Assert.Equal("rejected", Status(r, 41));

            // Seated players carry on: orders work, and a reconnect with the device token gets its seat.
            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "pass", Fight.Vann)));
            r.Hub.NetClosed(Rig.GuestConn);
            r.Connect(42, r.GuestToken, "Quinn");
            Assert.Equal("seated", Status(r, 42));

            r.Step(30000);
            Assert.InRange(r.Hub.JoinsPausedSeconds, 29, 30);
            Hello(r, 40, "123456");
            Assert.Contains("30 seconds", Message(r, 40));

            r.Step(30000);
            Assert.Equal(0, r.Hub.JoinsPausedSeconds);
            Hello(r, 40, "123456");
            Assert.Equal("pending", Status(r, 40));
        }

        [Fact]
        public void Wrong_pins_older_than_ten_minutes_are_forgotten()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetPin("123456");
            int conn = 10;
            for (int i = 0; i < 19; i++)
            {
                if (i % 4 == 0) r.Connect(++conn, "", "Mallory", pin: "000000");
                else Hello(r, conn, "000000");
            }
            r.Step(CoopHub.PinWindowMs + 1000);
            r.Connect(50, "", "Mallory", pin: "000000");   // would have been the 20th
            Assert.Equal("pin", Status(r, 50));
            Assert.Equal(0, r.Hub.JoinsPausedSeconds);
            Hello(r, 50, "123456");
            Assert.Equal("pending", Status(r, 50));
        }

        [Fact]
        public void A_new_pin_or_no_pin_ends_the_pause()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetPin("123456");
            int conn = 10;
            for (int i = 0; i < 20; i++)
            {
                if (i % 4 == 0) r.Connect(++conn, "", "Mallory", pin: "000000");
                else Hello(r, conn, "000000");
            }
            Assert.True(r.Hub.JoinsPausedSeconds > 0);
            r.Hub.SetPin("654321");
            Assert.Equal(0, r.Hub.JoinsPausedSeconds);
            r.Connect(40, "", "Friend", pin: "654321");
            Assert.Equal("pending", Status(r, 40));
        }

        [Fact]
        public void A_device_with_a_valid_token_is_not_asked_seated_or_waiting()
        {
            var r = new Rig(sealedLinks: true);              // guest seated before any PIN existed
            r.Connect(5, "", "Dana");                         // waiting, also from before the PIN
            string waitingToken = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            r.Hub.SetPin("123456");

            r.Hub.NetClosed(Rig.GuestConn);
            r.Connect(8, r.GuestToken, "Quinn");               // no pin field at all
            Assert.Equal("seated", Status(r, 8));
            Assert.Equal(2, r.Net.Last(8, "welcome").GetProperty("seat").GetInt32());

            r.Connect(9, waitingToken, "Dana");
            Assert.Equal("pending", Status(r, 9));
            Assert.Single(r.S.PendingJoins());

            // A made-up token is no token: the PIN is asked.
            r.Connect(10, "00000000000000000000000000000000", "Eve");
            Assert.Equal("pin", Status(r, 10));
        }

        [Fact]
        public void The_pin_applies_to_version_1_connections_too_while_they_are_allowed()
        {
            var r = new Rig(seatEveryone: false);
            r.Hub.SetPin("123456");
            r.Connect(5, "", "Quinn");
            Assert.Equal("pin", Status(r, 5));
            r.Say(5, new { type = "hello", token = "", name = "Quinn", pin = "123456" });
            r.Hub.Pump();
            Assert.Equal("pending", Status(r, 5));
        }

        [Fact]
        public void A_ninth_waiting_device_is_declined_with_a_clear_message()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            for (int i = 0; i < CoopHub.MaxPendingJoins; i++)
            {
                r.Connect(10 + i, "", "Guest " + i);
                Assert.Equal("pending", Status(r, 10 + i));
            }
            r.Connect(30, "", "One too many");
            Assert.Equal("rejected", Status(r, 30));
            Assert.Equal(CoopHub.PendingFull, Message(r, 30));
            Assert.Equal(CoopHub.MaxPendingJoins, r.S.PendingJoins().Count);

            // Room again once the host deals with one.
            r.Hub.RejectPending(r.S.PendingJoins()[0].PendingId);
            Hello(r, 30, null);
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
        [InlineData("127.0.0.1", true, "198.51.100.23", "internet (tunnel)", "198.51.x.x")]
        [InlineData("127.0.0.1", true, "2001:db8:aa::1", "internet (tunnel)", "2001:db8:x:x")]
        [InlineData("127.0.0.1", true, "", "internet (tunnel)", "address not reported")]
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
            var now = new RemoteStatus[4];
            now[(int)RemoteRoute.Relay] = On("play.example.dev");
            now[(int)RemoteRoute.Router] = On("203.0.113.9:26953");
            now[(int)RemoteRoute.OwnPort] = On("my.name.example:8080");
            now[(int)RemoteRoute.Tunnel] = On("calm-fox.trycloudflare.com");
            var r = new Rig(seatEveryone: false, sealedLinks: true);
            r.Hub.SetRouteHosts(RemotePanelPresenter.RouteHosts(now));
            void Join(int conn, string name, string peer, bool proxy, string shown, string host)
            {
                string sid = r.OpenSealed(conn, peer, proxy, shown, host);
                r.Say(conn, new { type = "hello", token = "", name, peer = sid });
                r.Hub.Pump();
            }
            Join(5, "Relay", "127.0.0.1", true, "198.51.100.23", "play.example.dev");
            Join(6, "Tunnel", "127.0.0.1", true, "198.51.100.24", "CALM-FOX.trycloudflare.com");
            Join(7, "Router", "203.0.113.77", false, null, "203.0.113.9:26953");
            Join(8, "Own", "203.0.113.78", false, null, "my.name.example:8080");
            Join(9, "Couch", "192.168.1.50", false, null, "192.168.1.20:26953");
            Join(10, "Liar", "192.168.1.51", false, null, "play.example.dev");     // a home device naming the relay is still at home
            Join(11, "Odd", "127.0.0.1", true, "198.51.100.25", "203.0.113.9:26953"); // forwarded, but not by a forwarding way

            var d = r.Hub.GetPendingDetails();
            Assert.Equal(new[] { "internet (relay)", "internet (tunnel)", "internet (router)", "internet (own port forward)",
                "home network", "home network", "internet (tunnel)" }, d.Select(p => p.How));
            Assert.All(d.Take(4), p => Assert.True(RemotePanelPresenter.IsRemote(p.How)));
        }

        [Fact]
        public void Two_ways_on_one_address_or_a_way_that_is_off_name_no_way()
        {
            var now = new RemoteStatus[4];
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
            Join(6, "Tunnel", "127.0.0.1", true, "198.51.100.23");
            Join(7, "Direct", "203.0.113.77");
            r.Hub.NetConnected(8);                       // version 1: the old server event carries no address
            r.Hub.NetText(8, "{\"type\":\"hello\",\"token\":\"\",\"name\":\"Old\"}");
            r.Hub.Pump();

            var d = r.Hub.GetPendingDetails();
            Assert.Equal(r.Hub.Panel.Pending.Select(p => p.Id), d.Select(p => p.Id));
            Assert.Equal(new[] { "Couch", "Tunnel", "Direct", "Old" }, d.Select(p => p.Name));
            Assert.Equal(new[] { "home network", "internet (tunnel)", "internet (direct)", "unknown" }, d.Select(p => p.How));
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
            r.Hub.SetPin("123456");
            Assert.True(r.Hub.KickSeat(2, forget: true));
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();

            r.Connect(9, r.GuestToken, "Quinn");           // the old token no longer skips anything
            Assert.Equal("pin", r.Net.Last(9, "welcome").GetProperty("status").GetString());
            r.Connect(10, r.GuestToken, "Quinn", pin: "123456");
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
