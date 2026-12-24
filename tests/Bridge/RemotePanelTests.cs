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
            Assert.Equal("Direct through your router", m.ShownLabel);
            Assert.Null(m.Link);
            Assert.NotEmpty(m.InstructionSteps);
            Assert.StartsWith("1. ", m.InstructionSteps[0]);
            Assert.Contains(m.InstructionSteps, x => x.Contains("192.168.1.20") && x.Contains("26953") && x.Contains("TCP"));
        }

        [Fact]
        public void The_hosts_switch_wins_over_a_library_that_has_not_stopped_yet()
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay, BaseUrl = "https://play.example.dev/g/room/" };
            var m = RemotePanelPresenter.Build(new RemotePanelInput { Status = on, Wanted = false, Link = "x" });
            Assert.Equal(RemotePanelState.Off, m.State);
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
        public void Working_shows_the_librarys_step_word_for_word_and_no_link()
        {
            var i = In(new RemoteStatus { Phase = RemotePhase.Working, Step = "Asking your router to open a port…" });
            i.Link = "http://93.184.216.34:26953/#k=abc";
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal(RemotePanelState.Working, m.State);
            Assert.Equal("Asking your router to open a port…", Assert.Single(m.Lines));
            Assert.Null(m.Link);
        }

        [Theory]
        [InlineData(RemoteMethod.DirectUpnp, "Direct connection through your router")]
        [InlineData(RemoteMethod.DirectNatPmp, "Direct connection through your router")]
        [InlineData(RemoteMethod.Relay, "Auto Relay")]
        [InlineData(RemoteMethod.Manual, "Your own port forward")]
        public void On_names_the_method_in_plain_words(RemoteMethod method, string words)
        {
            var m = RemotePanelPresenter.Build(In(new RemoteStatus { Phase = RemotePhase.On, Method = method }));
            Assert.Equal(RemotePanelState.On, m.State);
            Assert.Equal("Reachable from the internet", m.Headline);
            Assert.Equal(words, m.MethodText);
        }

        [Fact]
        public void On_shows_link_warnings_and_only_connected_outside_devices()
        {
            var s = new RemoteStatus
            {
                Phase = RemotePhase.On, Method = RemoteMethod.DirectUpnp,
                Warnings = new[] { RemoteAccess.WarnHomeAddressVisible, RemoteAccess.WarnUnconfirmed }
            };
            var i = In(s);
            i.Link = "http://93.184.216.34:26953/#k=abc";
            i.Seats = new List<SeatDetail>
            {
                new SeatDetail { Seat = 1, Name = "Host", IsHost = true, Connected = true, How = "this PC" },
                new SeatDetail { Seat = 2, Name = "Sofa", Connected = true, How = "home network", From = "192.168.1.50", CanKick = true },
                new SeatDetail { Seat = 3, Name = "Quinn", Connected = true, How = "internet (relay)", From = "73.12.x.x", CanKick = true },
                new SeatDetail { Seat = 4, Name = "Gone", Connected = false, How = "internet (direct)", From = "203.0.x.x", CanKick = true },
            };
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal(i.Link, m.Link);
            Assert.Equal(new[] { RemoteAccess.WarnHomeAddressVisible, RemoteAccess.WarnUnconfirmed }, m.Warnings);
            var d = Assert.Single(m.Devices);
            Assert.Equal(3, d.Seat);
            Assert.Equal("Quinn", d.Name);
            Assert.Equal("internet (relay), 73.12.x.x", d.Where);
            Assert.Null(m.Alert);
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
            Assert.Null(m.Link);
            Assert.Contains(m.InstructionSteps, x => x.Contains("10.0.0.7") && x.Contains("26954"));
            Assert.Contains(m.InstructionSteps, x => x.Contains("http://10.0.0.1"));
            Assert.Equal(s.Instructions.Title, m.InstructionsTitle);
        }

        [Fact]
        public void The_invite_link_arrows_go_round_all_three_ways()
        {
            var seen = new List<RemoteRoute>();
            RemoteRoute r = RemoteRoute.Relay;
            for (int n = 0; n < 3; n++) { seen.Add(r); r = RemotePanelPresenter.StepRoute(r, 1); }
            Assert.Equal(RemoteRoute.Relay, r);
            Assert.Equal(3, seen.Distinct().Count());
            Assert.Equal(RemoteRoute.OwnPort, RemotePanelPresenter.StepRoute(RemoteRoute.Relay, -1));
            Assert.Equal(new[] { "Auto Relay (Recommended)", "Direct through your router", "I forwarded a port myself" }, seen.Select(RemotePanelPresenter.RouteLabel));
            Assert.All(seen, x => Assert.False(string.IsNullOrEmpty(RemotePanelPresenter.RouteHint(x))));
            Assert.All(seen, x => Assert.False(string.IsNullOrEmpty(RemotePanelPresenter.RouteTech(x))));
        }

        [Fact]
        public void No_way_is_called_a_tunnel_any_more()
        {
            foreach (RemoteRoute r in RemoteRoutes.All)
                foreach (string words in new[] { RemotePanelPresenter.RouteLabel(r), RemotePanelPresenter.RouteHint(r), RemotePanelPresenter.RouteTech(r), RemotePanelPresenter.RouteHow(r) })
                {
                    Assert.DoesNotContain("tunnel", words, System.StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("cloudflare", words, System.StringComparison.OrdinalIgnoreCase);
                }
        }

        private static RemotePanelInput Ways(RemoteRoute shown, RemoteStatus[] routes, bool[] switches, RoutesSummary sum)
        {
            return new RemotePanelInput { Status = routes[(int)shown], Overall = sum, Wanted = true, Route = shown, Switches = switches, Routes = routes, Link = "https://shown.example/#k=x" };
        }

        [Fact]
        public void A_relay_line_that_dropped_is_marked_so_the_panel_can_show_it_in_red()
        {
            var routes = AllOff();
            routes[0] = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay, Warnings = new[] { RemoteAccess.WarnRelayAway } };
            var m = RemotePanelPresenter.Build(Ways(RemoteRoute.Relay, routes, new[] { true, false, false }, new RoutesSummary { Phase = RemotePhase.On }));
            Assert.True(m.LinkDown);
            Assert.Equal(new[] { RemoteAccess.WarnRelayAway }, m.Warnings);
            routes[0].Warnings = new string[0];
            Assert.False(RemotePanelPresenter.Build(Ways(RemoteRoute.Relay, routes, new[] { true, false, false }, new RoutesSummary { Phase = RemotePhase.On })).LinkDown);
        }

        private static RemoteStatus[] AllOff()
        {
            return new[] { new RemoteStatus { Phase = RemotePhase.Off }, new RemoteStatus { Phase = RemotePhase.Off }, new RemoteStatus { Phase = RemotePhase.Off } };
        }

        // ---- "Remote Play: How It Connects": Auto Relay in view, the two direct ways under "Advanced" ----

        [Fact]
        public void By_default_only_auto_relay_is_on_and_there_is_nothing_to_choose()
        {
            var i = Ways(RemoteRoute.Relay, AllOff(), new[] { true, false, false }, new RoutesSummary { Phase = RemotePhase.Off });
            i.Wanted = false;
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal("Auto Relay (Recommended)", m.Relay.Label);
            Assert.True(m.Relay.On);
            Assert.Equal("On when you start remote play", m.Relay.State);
            Assert.False(m.Relay.Bad);
            Assert.Contains("relay", m.Relay.Hint);
            Assert.Contains("WebSocket relay", m.Relay.Tech);
            Assert.False(m.Router.On);
            Assert.False(m.OwnPort.On);
            Assert.Equal("Switched off", m.Router.State);
            Assert.Equal("Switched off", m.OwnPort.State);
            Assert.Empty(m.DirectOn);       // nothing to name under the closed fold
            Assert.False(m.ShownChoice);    // and no chooser: the invite can only be the relay's
            Assert.Equal("Auto Relay (Recommended)", m.ShownLabel);
            Assert.Equal(0, m.ShownIndex);
            Assert.Equal(3, m.ShownCount);
        }

        [Fact]
        public void A_direct_way_that_is_on_is_named_outside_the_closed_fold_and_the_chooser_appears()
        {
            var routes = AllOff();
            routes[0] = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay };
            routes[1] = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.DirectUpnp };
            var m = RemotePanelPresenter.Build(Ways(RemoteRoute.Relay, routes, new[] { true, true, false }, new RoutesSummary { Phase = RemotePhase.On }));
            Assert.Equal(new[] { "Direct through your router (Connected)" }, m.DirectOn);
            Assert.True(m.ShownChoice);
            // Switching the router way on did not move the invite: it is still the relay's link.
            Assert.Equal("Auto Relay (Recommended)", m.ShownLabel);
            Assert.Equal("Auto Relay", m.MethodText);
            Assert.Equal("https://shown.example/#k=x", m.Link);

            // Both direct ways on, remote play not started: both are named.
            routes = AllOff();
            var i = Ways(RemoteRoute.Relay, routes, new[] { false, true, true }, new RoutesSummary { Phase = RemotePhase.Off });
            i.Wanted = false;
            m = RemotePanelPresenter.Build(i);
            Assert.Equal(new[] { "Direct through your router (On when you start remote play)", "I forwarded a port myself (On when you start remote play)" }, m.DirectOn);
            Assert.True(m.ShownChoice);
            Assert.False(m.Relay.On);
            Assert.Equal("Switched off", m.Relay.State);
        }

        [Fact]
        public void A_link_shown_from_a_direct_way_keeps_the_chooser_in_reach_even_when_that_way_is_off()
        {
            // Saved earlier: the invite shows the router's link, and the router way has since been switched off.
            var i = Ways(RemoteRoute.Router, AllOff(), new[] { true, false, false }, new RoutesSummary { Phase = RemotePhase.Off });
            i.Wanted = false;
            var m = RemotePanelPresenter.Build(i);
            Assert.Empty(m.DirectOn);
            Assert.True(m.ShownChoice);
            Assert.Equal("Direct through your router", m.ShownLabel);
            Assert.Equal(1, m.ShownIndex);
        }

        [Fact]
        public void The_advanced_warning_says_what_the_direct_ways_do()
        {
            Assert.Equal("Advanced: Direct Connection (Untested)", RemotePanelPresenter.AdvancedTitle);
            string w = RemotePanelPresenter.AdvancedWarning;
            Assert.Contains("port open on your router", w);
            Assert.Contains("reached from the internet", w);
            Assert.Contains("plain http (not encrypted)", w);
            Assert.Contains("someone on the network path could change it", w);
            Assert.Contains("Game messages stay encrypted", w);
            Assert.Contains("less tested than Auto Relay", w);
            Assert.Contains("if Auto Relay works, leave these off", w);
            // What it says is what the library does: a direct way's link is plain http to this PC's own address.
            Assert.Equal(RemoteAccess.WarnPlainHttp, "The direct link is not encrypted by the browser (no padlock). Controller messages are still sealed with the key in the link.");
        }

        [Fact]
        public void The_link_comes_only_from_the_way_the_host_chose_to_show()
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay };
            var failed = new RemoteStatus { Phase = RemotePhase.Failed, Step = RemoteAccess.NoRelayAddress };
            var off = new RemoteStatus { Phase = RemotePhase.Off };
            var routes = new[] { failed, on, off };
            routes[1] = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.DirectUpnp, Warnings = new[] { RemoteAccess.WarnHomeAddressVisible } };
            var switches = new[] { true, true, false };
            var sum = new RoutesSummary { Phase = RemotePhase.On };

            // The relay's link is the one shown but the relay failed: no link, a plain reason, and no other way's link or warnings in its place.
            var i = Ways(RemoteRoute.Relay, routes, switches, sum);
            i.Link = null;
            var m = RemotePanelPresenter.Build(i);
            Assert.Equal(RemotePanelState.On, m.State);
            Assert.Null(m.Link);
            Assert.Null(m.MethodText);
            Assert.Empty(m.Warnings);
            Assert.Contains(RemoteAccess.NoRelayAddress, m.ShownNote);
            Assert.Contains("Auto Relay", m.ShownNote);
            Assert.Contains("\"Invite link from\" under Players & Settings, \"Remote Play: How It Connects\"", m.ShownNote);
            Assert.DoesNotContain("arrows under", m.ShownNote);
            Assert.Equal("Not connected: " + RemoteAccess.NoRelayAddress, m.Relay.State);
            Assert.True(m.Relay.Bad);
            Assert.True(m.ShownChoice); // the chooser the note points at is there

            // The host chose the router's link and the router is on: its link, its words, its warnings.
            m = RemotePanelPresenter.Build(Ways(RemoteRoute.Router, routes, switches, sum));
            Assert.Equal("https://shown.example/#k=x", m.Link);
            Assert.Equal("Direct connection through your router", m.MethodText);
            Assert.Equal(new[] { RemoteAccess.WarnHomeAddressVisible }, m.Warnings);
            Assert.Null(m.ShownNote);
            Assert.True(m.Router.On);
            Assert.Equal("Connected", m.Router.State);
            Assert.Equal("Switched off", m.OwnPort.State);
            Assert.Equal(new[] { "Direct through your router (Connected)" }, m.DirectOn);
        }

        [Fact]
        public void Every_failure_is_listed_when_nothing_connected()
        {
            const string noPort = "Your router would not open a port automatically.";
            var sum = new RoutesSummary { Phase = RemotePhase.Failed, Step = "Auto Relay (Recommended): " + RemoteAccess.NoRelayAddress + " Direct through your router: " + noPort };
            var failed = new RemoteStatus { Phase = RemotePhase.Failed, Step = noPort };
            var routes = new[] { new RemoteStatus { Phase = RemotePhase.Failed, Step = RemoteAccess.NoRelayAddress }, failed, new RemoteStatus() };
            var m = RemotePanelPresenter.Build(Ways(RemoteRoute.Router, routes, new[] { true, true, false }, sum));
            Assert.Equal(RemotePanelState.Failed, m.State);
            Assert.Equal(sum.Step, m.Alert);
            Assert.Null(m.Link);
            Assert.Equal(new[] { "Direct through your router (Not connected: " + noPort + ")" }, m.DirectOn);
            Assert.True(m.Router.Bad);
        }

        [Fact]
        public void With_no_way_switched_on_the_panel_says_so_and_switches_nothing_on()
        {
            // What a 1.0.1 settings file with only the Cloudflare tunnel on becomes (tests/Remote/RemoteRoutesTests.cs).
            var sum = new RoutesSummary { Phase = RemotePhase.Failed, Step = RemoteRoutes.NoneOn };
            var m = RemotePanelPresenter.Build(Ways(RemoteRoute.Relay, AllOff(), new[] { false, false, false }, sum));
            Assert.Equal(RemotePanelState.Failed, m.State);
            Assert.Equal(RemoteRoutes.NoneOn, m.Alert);
            Assert.False(m.Relay.On);
            Assert.False(m.Router.On);
            Assert.False(m.OwnPort.On);
            Assert.Empty(m.DirectOn);
            Assert.Null(m.Link);
        }

        [Fact]
        public void Accept_prompt_says_how_and_from_where()
        {
            Assert.Equal("Quinn's phone: internet (relay), 73.12.x.x", RemotePanelPresenter.PendingLine("Quinn's phone", "internet (relay)", "73.12.x.x"));
            Assert.Equal("Sofa: home network, 192.168.1.50", RemotePanelPresenter.PendingLine("Sofa", "home network", "192.168.1.50"));
            Assert.Equal("this PC", RemotePanelPresenter.WhereText("this PC", "this PC"));
            Assert.Equal("internet (relay), address not reported", RemotePanelPresenter.WhereText("internet (relay)", "address not reported"));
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
            Assert.Equal("internet (proxy), 73.12.x.x", RemotePanelPresenter.WhereText(how, from)); // before the Host names the relay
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

        // ---- the join link must fit a QR code (QrMatrix.MaxBytes = 213) ----

        [Fact]
        public void Every_link_the_mod_makes_by_itself_fits_a_code()
        {
            var hub = new Rig(seatEveryone: false).Hub;
            // Worst cases: the relay's link with its 16-letter room, the longest IPv4 with the longest port.
            string relay = hub.BuildJoinUrl(new RelayLink("https://play.ashmatonia.dev/", RelayLink.NewSecret(), 26953, "0123456789abcdef", () => "kid", null).BaseUrl);
            string direct = hub.BuildJoinUrl("http://255.255.255.255:65535/");
            Assert.StartsWith("https://play.ashmatonia.dev/g/", relay);
            Assert.True(relay.Length <= QrMatrix.MaxBytes, relay.Length.ToString());
            Assert.True(QrMatrix.TryEncode(relay, out bool[,] a) && a != null);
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
            Assert.Null(RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Router, RelayHost = "play.example.com" }).RelayHost);
            // Whichever way's link is shown: the relay's switch decides.
            Assert.Equal("play.example.com", RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.OwnPort, Switches = new[] { true, false, true }, RelayHost = "play.example.com" }).RelayHost);
            Assert.Null(RemotePanelPresenter.Build(new RemotePanelInput { Status = off, Route = RemoteRoute.Relay, Switches = new[] { false, true, false }, RelayHost = "play.example.com" }).RelayHost);
        }
    }
}
