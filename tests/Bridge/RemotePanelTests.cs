using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Qr;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>What the host panel's "Remote play" section shows for each state of the remote library, and the join link's length.</summary>
    public class RemotePanelTests
    {
        private static RemotePanelInput In(RemoteStatus s, bool wanted = true)
        {
            return new RemotePanelInput { Status = s, Wanted = wanted, Route = RemoteRoute.Router, LanAddress = "192.168.1.20", Port = 26953 };
        }

        [Fact]
        public void No_remote_library_means_not_available()
        {
            Assert.False(RemotePanelPresenter.Build(null).Available);
            Assert.False(RemotePanelPresenter.Build(new RemotePanelInput()).Available);
            Assert.Equal("Not available", RemotePanelPresenter.Build(null).Summary);
        }

        [Fact]
        public void Off_explains_and_offers_the_steps_with_this_pc_filled_in()
        {
            var m = RemotePanelPresenter.Build(In(new RemoteStatus { Phase = RemotePhase.Off, Port = 26953 }, wanted: false));
            Assert.True(m.Available);
            Assert.Equal(RemotePanelState.Off, m.State);
            Assert.Equal("Off", m.Summary);
            Assert.Equal(RemotePanelPresenter.OffLine, Assert.Single(m.Lines));
            Assert.Equal("Direct through your router", m.ModeLabel);
            Assert.Null(m.Pin);
            Assert.Null(m.Link);
            Assert.NotEmpty(m.InstructionSteps);
            Assert.StartsWith("1. ", m.InstructionSteps[0]);
            Assert.Contains(m.InstructionSteps, x => x.Contains("192.168.1.20") && x.Contains("26953") && x.Contains("TCP"));
        }

        [Fact]
        public void The_hosts_switch_wins_over_a_library_that_has_not_stopped_yet()
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Tunnel, BaseUrl = "https://a.trycloudflare.com/" };
            var m = RemotePanelPresenter.Build(new RemotePanelInput { Status = on, Wanted = false, Pin = "123456", Link = "x" });
            Assert.Equal(RemotePanelState.Off, m.State);
            Assert.Null(m.Pin);
            Assert.Null(m.Link);
            Assert.Null(m.Headline);
        }

        [Fact]
        public void Between_the_press_and_the_first_step_it_reads_getting_ready()
        {
            var m = RemotePanelPresenter.Build(In(new RemoteStatus { Phase = RemotePhase.Off }));
            Assert.Equal(RemotePanelState.Working, m.State);
            Assert.Equal("Getting ready…", Assert.Single(m.Lines));
        }

        [Fact]
        public void Working_shows_the_librarys_step_word_for_word_and_no_pin_or_link()
        {
            var i = In(new RemoteStatus { Phase = RemotePhase.Working, Step = "Asking your router to open a port…" });
            i.Pin = "482913";
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal(RemotePanelState.Working, m.State);
            Assert.Equal("Asking your router to open a port…", Assert.Single(m.Lines));
            Assert.Null(m.Pin);
            Assert.Null(m.Link);
        }

        [Theory]
        [InlineData(RemoteMethod.DirectUpnp, "Direct connection through your router")]
        [InlineData(RemoteMethod.DirectNatPmp, "Direct connection through your router")]
        [InlineData(RemoteMethod.Tunnel, "Private tunnel (Cloudflare)")]
        [InlineData(RemoteMethod.Manual, "Your own port forward")]
        public void On_names_the_method_in_plain_words(RemoteMethod method, string words)
        {
            var m = RemotePanelPresenter.Build(In(new RemoteStatus { Phase = RemotePhase.On, Method = method }));
            Assert.Equal(RemotePanelState.On, m.State);
            Assert.Equal("Reachable from the internet", m.Headline);
            Assert.Equal(words, m.MethodText);
        }

        [Fact]
        public void On_shows_pin_link_warnings_and_only_connected_outside_devices()
        {
            var s = new RemoteStatus
            {
                Phase = RemotePhase.On, Method = RemoteMethod.DirectUpnp,
                Warnings = new[] { RemoteAccess.WarnHomeAddressVisible, RemoteAccess.WarnUnconfirmed }
            };
            var i = In(s);
            i.Pin = "048291";
            i.Link = "http://93.184.216.34:26953/#k=abc";
            i.Seats = new List<SeatDetail>
            {
                new SeatDetail { Seat = 1, Name = "Host", IsHost = true, Connected = true, How = "this PC" },
                new SeatDetail { Seat = 2, Name = "Sofa", Connected = true, How = "home network", From = "192.168.1.50", CanKick = true },
                new SeatDetail { Seat = 3, Name = "Quinn", Connected = true, How = "internet (tunnel)", From = "73.12.x.x", CanKick = true },
                new SeatDetail { Seat = 4, Name = "Gone", Connected = false, How = "internet (direct)", From = "203.0.x.x", CanKick = true },
            };
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal("048 291", m.Pin);
            Assert.Equal(i.Link, m.Link);
            Assert.Equal(new[] { RemoteAccess.WarnHomeAddressVisible, RemoteAccess.WarnUnconfirmed }, m.Warnings);
            var d = Assert.Single(m.Devices);
            Assert.Equal(3, d.Seat);
            Assert.Equal("Quinn", d.Name);
            Assert.Equal("internet (tunnel), 73.12.x.x", d.Where);
            Assert.Null(m.Alert);

            i.JoinsPausedSeconds = 42;
            Assert.Equal("Too many wrong PINs. New players can join again in 42 s.", RemotePanelPresenter.Build(i).Alert);
        }

        [Fact]
        public void Failed_gives_the_librarys_reason_and_its_own_steps()
        {
            var s = new RemoteStatus
            {
                Phase = RemotePhase.Failed, Step = "Your router would not open a port automatically.",
                Instructions = PortForwardInstructions.Build("10.0.0.7", 26954, "10.0.0.1", "93.184.216.34")
            };
            var m = RemotePanelPresenter.Build(In(s));
            Assert.Equal(RemotePanelState.Failed, m.State);
            Assert.Equal("Not connected", m.Summary);
            Assert.Equal("Your router would not open a port automatically.", m.Alert);
            Assert.Null(m.Pin);
            Assert.Contains(m.InstructionSteps, x => x.Contains("10.0.0.7") && x.Contains("26954"));
            Assert.Contains(m.InstructionSteps, x => x.Contains("http://10.0.0.1"));
            Assert.Equal(s.Instructions.Title, m.InstructionsTitle);
        }

        [Fact]
        public void The_arrows_go_round_all_four_ways()
        {
            var seen = new List<RemoteRoute>();
            RemoteRoute r = RemoteRoute.Relay;
            for (int n = 0; n < 4; n++) { seen.Add(r); r = RemotePanelPresenter.StepRoute(r, 1); }
            Assert.Equal(RemoteRoute.Relay, r);
            Assert.Equal(4, seen.Distinct().Count());
            Assert.Equal(RemoteRoute.Tunnel, RemotePanelPresenter.StepRoute(RemoteRoute.Relay, -1));
            Assert.Equal(new[] { "Auto Relay (Recommended)", "Direct through your router", "I forwarded a port myself", "Cloudflare tunnel (your own copy)" }, seen.Select(RemotePanelPresenter.RouteLabel));
            Assert.All(seen, x => Assert.False(string.IsNullOrEmpty(RemotePanelPresenter.RouteHint(x))));
            Assert.All(seen, x => Assert.False(string.IsNullOrEmpty(RemotePanelPresenter.RouteTech(x))));
        }

        [Fact]
        public void The_tunnel_says_the_player_installs_cloudflared_and_where_the_mod_looks()
        {
            Assert.Contains("install Cloudflare's program (cloudflared) yourself", RemotePanelPresenter.RouteHint(RemoteRoute.Tunnel));
            string tech = RemotePanelPresenter.RouteTech(RemoteRoute.Tunnel);
            Assert.Contains("Program Files\\cloudflared", tech);
            Assert.Contains("WinGet", tech);
            Assert.Contains("PATH", tech);
            Assert.Contains("Tunnel program", tech);
        }

        private static RemotePanelInput Ways(RemoteRoute inView, RemoteStatus[] routes, bool[] switches, RoutesSummary sum)
        {
            return new RemotePanelInput { Status = routes[(int)inView], Overall = sum, Wanted = true, Route = inView, Switches = switches, Routes = routes, Link = "https://shown.example/#k=x", Pin = "123456" };
        }

        [Fact]
        public void The_link_comes_only_from_the_way_in_view()
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay };
            var failed = new RemoteStatus { Phase = RemotePhase.Failed, Step = RemoteAccess.NoRelayAddress };
            var off = new RemoteStatus { Phase = RemotePhase.Off };
            var routes = new[] { failed, on, off, off };
            routes[1] = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.DirectUpnp, Warnings = new[] { RemoteAccess.WarnHomeAddressVisible } };
            var switches = new[] { true, true, false, false };
            var sum = new RoutesSummary { Phase = RemotePhase.On };

            // The relay is in view but failed: no link, a plain reason, and no other way's link or warnings in its place.
            var i = Ways(RemoteRoute.Relay, routes, switches, sum);
            i.Link = null;
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal(RemotePanelState.On, m.State);
            Assert.Null(m.Link);
            Assert.Null(m.MethodText);
            Assert.Empty(m.Warnings);
            Assert.Contains(RemoteAccess.NoRelayAddress, m.ShownNote);
            Assert.Contains("Auto Relay", m.ShownNote);
            Assert.Equal("Not connected: " + RemoteAccess.NoRelayAddress, m.RouteState);
            Assert.Equal("048 291".Length, m.Pin.Length); // the PIN still shows: another way is on

            // The router is in view and on: its link, its words, its warnings.
            m = RemotePanelPresenter.Build(Ways(RemoteRoute.Router, routes, switches, sum));
            Assert.Equal("https://shown.example/#k=x", m.Link);
            Assert.Equal("Direct connection through your router", m.MethodText);
            Assert.Equal(new[] { RemoteAccess.WarnHomeAddressVisible }, m.Warnings);
            Assert.Null(m.ShownNote);
            Assert.True(m.RouteOn);
            Assert.Equal(4, m.RouteLines.Count);
            Assert.Equal("Cloudflare tunnel (your own copy): Switched off", m.RouteLines[3]);
        }

        [Fact]
        public void Every_failure_is_listed_when_nothing_connected()
        {
            var sum = new RoutesSummary { Phase = RemotePhase.Failed, Step = "Auto Relay (Recommended): " + RemoteAccess.NoRelayAddress + " Cloudflare tunnel (your own copy): " + TunnelHelper.MissingText };
            var failed = new RemoteStatus { Phase = RemotePhase.Failed, Step = TunnelHelper.MissingText };
            var routes = new[] { new RemoteStatus { Phase = RemotePhase.Failed, Step = RemoteAccess.NoRelayAddress }, new RemoteStatus(), new RemoteStatus(), failed };
            var m = RemotePanelPresenter.Build(Ways(RemoteRoute.Tunnel, routes, new[] { true, false, false, true }, sum));
            Assert.Equal(RemotePanelState.Failed, m.State);
            Assert.Equal(sum.Step, m.Alert);
            Assert.Null(m.Pin);
        }

        [Fact]
        public void A_switched_off_way_in_view_says_so()
        {
            var routes = new[] { new RemoteStatus { Phase = RemotePhase.Off }, new RemoteStatus { Phase = RemotePhase.Off }, new RemoteStatus { Phase = RemotePhase.Off }, new RemoteStatus { Phase = RemotePhase.Off } };
            var i = Ways(RemoteRoute.Tunnel, routes, new[] { true, false, false, false }, new RoutesSummary { Phase = RemotePhase.Off });
            i.Wanted = false;
            var m = RemotePanelPresenter.Build(i);
            Assert.False(m.RouteOn);
            Assert.Equal("Switched off", m.RouteState);
            Assert.Equal("Auto Relay (Recommended): On when you start remote play", m.RouteLines[0]);
        }

        [Fact]
        public void Accept_prompt_says_how_and_from_where()
        {
            Assert.Equal("Quinn's phone — internet (tunnel), 73.12.x.x", RemotePanelPresenter.PendingLine("Quinn's phone", "internet (tunnel)", "73.12.x.x"));
            Assert.Equal("Sofa — home network, 192.168.1.50", RemotePanelPresenter.PendingLine("Sofa", "home network", "192.168.1.50"));
            Assert.Equal("this PC", RemotePanelPresenter.WhereText("this PC", "this PC"));
            Assert.Equal("internet (tunnel), address not reported", RemotePanelPresenter.WhereText("internet (tunnel)", "address not reported"));
            Assert.Equal("connection unknown", RemotePanelPresenter.WhereText("unknown", ""));
            Assert.Equal("connection unknown", RemotePanelPresenter.WhereText(null, null));
            Assert.True(RemotePanelPresenter.IsRemote("internet (direct)"));
            Assert.False(RemotePanelPresenter.IsRemote("home network"));
            Assert.False(RemotePanelPresenter.IsRemote(null));
        }

        [Fact]
        public void The_words_match_what_the_hub_really_reports()
        {
            string how, from;
            CoopHub.DescribeAddress("127.0.0.1", true, "73.12.9.9", out how, out from);
            Assert.True(RemotePanelPresenter.IsRemote(how));
            Assert.Equal("internet (tunnel), 73.12.x.x", RemotePanelPresenter.WhereText(how, from));
            CoopHub.DescribeAddress("203.0.113.9", false, null, out how, out from);
            Assert.True(RemotePanelPresenter.IsRemote(how));
            CoopHub.DescribeAddress("192.168.1.50", false, null, out how, out from);
            Assert.False(RemotePanelPresenter.IsRemote(how));
            CoopHub.DescribeAddress("127.0.0.1", false, null, out how, out from);
            Assert.False(RemotePanelPresenter.IsRemote(how));
        }

        [Theory]
        [InlineData("", null, 0)]
        [InlineData("   ", null, 0)]
        [InlineData("93.184.216.34", "93.184.216.34", 0)]
        [InlineData(" 93.184.216.34:8080 ", "93.184.216.34", 8080)]
        [InlineData("My.Name.Example", "my.name.example", 0)]
        [InlineData("http://93.184.216.34:26953/", "93.184.216.34", 26953)]
        [InlineData("https://my.name.example/#k=whatever", "my.name.example", 0)]
        public void Typed_address_accepted(string text, string host, int port)
        {
            Assert.True(RemotePanelPresenter.TryParseAddress(text, out string h, out int p));
            Assert.Equal(host, h);
            Assert.Equal(port, p);
        }

        [Theory]
        [InlineData("93.184.216")]
        [InlineData("93.184.216.34:")]
        [InlineData("93.184.216.34:0")]
        [InlineData("93.184.216.34:70000")]
        [InlineData("93.184.216.34:80a")]
        [InlineData("my name")]
        [InlineData("ftp://host")]
        [InlineData("[2001:db8::1]:80")]
        public void Typed_address_refused(string text)
        {
            Assert.False(RemotePanelPresenter.TryParseAddress(text, out string h, out int p));
            Assert.Null(h);
            Assert.Equal(0, p);
        }

        [Fact]
        public void Pin_is_spaced_for_reading_out()
        {
            Assert.Equal("482 913", RemotePanelPresenter.SpacedPin("482913"));
            Assert.Equal("000 007", RemotePanelPresenter.SpacedPin("000007"));
            Assert.Null(RemotePanelPresenter.SpacedPin(null));
            Assert.Null(RemotePanelPresenter.SpacedPin(""));
        }

        // ---- the join link must fit a QR code (QrMatrix.MaxBytes = 213) ----

        [Fact]
        public void Every_link_the_mod_makes_by_itself_fits_a_code()
        {
            var hub = new Rig(seatEveryone: false).Hub;
            // Worst cases: the longest name a tunnel can have (one 63-letter label), the longest IPv4 with the longest port.
            string tunnel = hub.BuildJoinUrl("https://" + new string('w', 63) + ".trycloudflare.com/");
            string direct = hub.BuildJoinUrl("http://255.255.255.255:65535/");
            Assert.Equal(8 + 63 + 18 + 4 + 43, tunnel.Length);
            Assert.True(tunnel.Length <= QrMatrix.MaxBytes);
            Assert.True(QrMatrix.TryEncode(tunnel, out bool[,] a) && a != null);
            Assert.True(QrMatrix.TryEncode(direct, out bool[,] b) && b != null);
        }

        [Fact]
        public void A_very_long_name_of_the_hosts_own_does_not_fit_and_is_reported_not_thrown()
        {
            var hub = new Rig(seatEveryone: false).Hub;
            string label = new string('a', 60);
            string name = string.Join(".", label, label, label, "example");
            Assert.True(RemotePanelPresenter.TryParseAddress(name + ":65535", out string host, out int port));
            string link = hub.BuildJoinUrl("http://" + host + ":" + port + "/");
            Assert.True(link.Length > QrMatrix.MaxBytes);
            Assert.False(QrMatrix.TryEncode(link, out bool[,] modules));
            Assert.Equal("Link too long for a code. Click the link to copy it:", RemotePanelPresenter.QrTooLong);
        }

        [Fact]
        public void Before_the_host_says_yes_the_panel_names_the_relay_the_game_would_call()
        {
            var off = new RemoteStatus { Phase = RemotePhase.Off };
            Assert.Equal("play.example.com", RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Relay, RelayHost = "play.example.com" }).RelayHost);
            Assert.Null(RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Tunnel, RelayHost = "play.example.com" }).RelayHost);
            // Whatever way is in view: the relay's switch decides.
            Assert.Equal("play.example.com", RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Tunnel, Switches = new[] { true, false, false, true }, RelayHost = "play.example.com" }).RelayHost);
            Assert.Null(RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Relay, Switches = new[] { false, true, false, false }, RelayHost = "play.example.com" }).RelayHost);
        }
    }
}
