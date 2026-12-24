using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    public class RemoteAccessTests
    {
        internal sealed class Rig : IDisposable
        {
            public FakeNet Net = new FakeNet();
            public FakeSsdp Ssdp = new FakeSsdp();
            public FakeIgd Igd = new FakeIgd();
            public FakePmp Pmp = new FakePmp();
            public FakeHttp Http = new FakeHttp();
            public string StunAnswer = T.PublicIp;
            public FakeLookup Lookup = new FakeLookup { Address = T.PublicIp };
            public bool HairpinWorks;
            /// <summary>Holds the "what is my address" answer back, so a test can act while the route is still working.</summary>
            public ManualResetEventSlim StunHold;
            public List<string> Probes = new List<string>();
            public RemoteAccessOptions Options = new RemoteAccessOptions();
            public RemoteAccess Remote;

            public Rig(RemoteMode mode, bool upnp = true, int avoidPort = 0)
            {
                Options.Mode = mode;
                if (upnp) Ssdp.Replies.Add(Igd.Reply());
                Http.Handlers.Add(Igd.Handle);
                var mapper = new PortMapper(new PortMapperOptions { Port = 26953, AvoidExternalPort = avoidPort == 0 ? null : (System.Func<int>)(() => avoidPort) }, Net, Ssdp, Http, Pmp, null, null);
                var pub = new PublicAddress(new PublicAddressOptions
                {
                    StunServers = new List<string> { "stun.test:3478" },
                    StunQuery = (h, p, t, c) => { if (StunHold != null) StunHold.Wait(c); return StunAnswer == null ? null : T.Ip(StunAnswer); },
                    Lookups = new List<IPublicIpLookup> { Lookup }
                }, null);
                Remote = new RemoteAccess(Options, mapper, pub, Net, null,
                    (h, p, t) => { lock (Probes) Probes.Add(h + ":" + p); return HairpinWorks; });
            }

            public RemoteStatus Run()
            {
                Remote.Start();
                Assert.True(T.WaitUntil(() => Remote.Status.Phase == RemotePhase.On || Remote.Status.Phase == RemotePhase.Failed), "did not settle: " + Remote.Status.Step);
                return Remote.Status;
            }

            public void Dispose() { Remote.Stop(); if (StunHold != null) StunHold.Set(); }
        }

        [Fact]
        public void A_relay_that_never_answers_is_not_shown_as_on()
        {
            // No internet, a network that blocks it, or the relay down: "on" with a link would send the friends to a dead page.
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();   // nothing listens here now
            using (var g = new Rig(RemoteMode.Relay))
            {
                g.Options.RelayFirstWaitMs = 300;
                g.Options.Relay = () => new RelayLink("http://127.0.0.1:" + port + "/", RelayLink.NewSecret(), 26953, "0123456789abcdef", () => "BBBBBBBBBBB", s => { });
                g.Remote.Start();
                Assert.True(T.WaitUntil(() => g.Remote.Status.Step == RemoteAccess.RelayNotYet, 8000), "status: " + g.Remote.Status.Phase + " " + g.Remote.Status.Step);
                Assert.Equal(RemotePhase.Working, g.Remote.Status.Phase);
                Assert.Null(g.Remote.Status.BaseUrl);
                Thread.Sleep(1500);   // it keeps trying, and stays that way
                Assert.Equal(RemotePhase.Working, g.Remote.Status.Phase);
            }
        }

        [Fact]
        public void Off_before_start()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                var s = g.Remote.Status;
                Assert.Equal(RemotePhase.Off, s.Phase);
                Assert.Empty(s.AllowedHosts);
                Assert.Empty(s.AllowedOrigins);
                Assert.Null(s.BaseUrl);
                g.Remote.Stop(); // harmless
            }
        }

        [Fact]
        public void Router_way_public_upnp_success_goes_direct()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.HairpinWorks = true;
                var s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(RemoteMethod.DirectUpnp, s.Method);
                Assert.Equal(new[] { "93.184.216.34:26953" }, s.AllowedHosts);
                Assert.Equal(new[] { "http://93.184.216.34:26953" }, s.AllowedOrigins);
                Assert.Equal("http://93.184.216.34:26953/", s.BaseUrl);
                Assert.Equal("192.168.1.50", s.LanAddress);
                Assert.Equal(26953, s.PublicPort);
                Assert.Equal(Reachability.LooksReachable, s.Reachability);
                Assert.Contains(RemoteAccess.WarnHomeAddressVisible, s.Warnings);
                Assert.DoesNotContain(RemoteAccess.WarnUnconfirmed, s.Warnings);
                Assert.Equal(new[] { "93.184.216.34:26953" }, g.Probes.ToArray());
                Assert.Single(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Hairpin_failure_is_inconclusive_not_a_failure()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.HairpinWorks = false;
                var s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(Reachability.Inconclusive, s.Reachability);
                Assert.Contains("Could not confirm that the port is reachable; ask your friend to try the link.", s.Warnings);
            }
        }

        [Fact]
        public void Direct_on_an_alternative_port_lists_that_exact_port()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Igd.ConflictPorts.Add(26953);
                var s = g.Run();
                Assert.Equal(new[] { "93.184.216.34:26954" }, s.AllowedHosts);
                Assert.Equal("http://93.184.216.34:26954/", s.BaseUrl);
                Assert.Equal(26953, s.Port);
            }
        }

        [Fact]
        public void Router_way_behind_carrier_nat_fails_and_removes_the_mapping()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Igd.ExternalIp = "100.70.3.3";
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Null(s.BaseUrl);
                Assert.Empty(s.AllowedHosts);
                Assert.NotNull(s.Instructions);
                Assert.Empty(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Router_address_not_matching_stun_fails_and_removes_the_mapping()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Igd.ExternalIp = "8.8.4.4"; // public-looking, but not what the internet sees
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Contains("not the device facing the internet", s.Step);
                Assert.Null(s.BaseUrl);
                Assert.Empty(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Router_way_public_address_that_cannot_be_cross_checked_is_accepted_with_a_warning()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.StunAnswer = null;
                g.Lookup.Address = null;
                var s = g.Run();
                Assert.Equal(RemoteMethod.DirectUpnp, s.Method);
                Assert.Contains(RemoteAccess.WarnAddressUnchecked, s.Warnings);
            }
        }

        [Fact]
        public void Router_way_natpmp_public_goes_direct()
        {
            using (var g = new Rig(RemoteMode.DirectOnly, upnp: false))
            {
                g.Pmp.Present = true;
                var s = g.Run();
                Assert.Equal(RemoteMethod.DirectNatPmp, s.Method);
                Assert.Equal(new[] { "93.184.216.34:26953" }, s.AllowedHosts);
            }
        }

        [Fact]
        public void Router_way_without_upnp_or_natpmp_fails_and_offers_instructions()
        {
            using (var g = new Rig(RemoteMode.DirectOnly, upnp: false))
            {
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.False(string.IsNullOrEmpty(s.Step));
                Assert.Equal(T.PublicIp, s.PublicAddress);
                Assert.Empty(s.AllowedHosts);
                Assert.Empty(s.AllowedOrigins);
                Assert.Null(s.BaseUrl);
                Assert.NotNull(s.Instructions);
                Assert.Contains(s.Instructions.Steps, x => x.Contains("192.168.1.50") && x.Contains("TCP") && x.Contains("26953"));
            }
        }

        [Fact]
        public void Relay_way_never_touches_the_router()
        {
            // No relay address: the route says so and stops there. It never falls back to opening a port.
            using (var g = new Rig(RemoteMode.Relay))
            {
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Equal(RemoteAccess.NoRelayAddress, s.Step);
                Assert.Null(s.BaseUrl);
                Assert.Equal(0, g.Ssdp.Searches);
                Assert.Empty(g.Igd.SoapCalls);
                Assert.Empty(g.Http.Calls);
                Assert.Empty(g.Pmp.Requests);
            }
        }

        [Fact]
        public void The_default_way_is_the_relay()
        {
            Assert.Equal(RemoteMode.Relay, new RemoteAccessOptions().Mode);
        }

        [Fact]
        public void Router_way_behind_double_nat_fails_with_the_steps_and_removes_the_mapping()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Igd.ExternalIp = "10.1.2.3";
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Contains("double NAT", s.Step);
                Assert.NotNull(s.Instructions);
                Assert.Null(s.BaseUrl);
                Assert.Empty(s.AllowedHosts);
                Assert.Empty(g.Igd.Mappings);
                Assert.Equal(new[] { 26953 }, g.Igd.DeleteCalls.ToArray());
            }
        }

        [Fact]
        public void Manual_makes_no_network_changes_and_uses_the_detected_address()
        {
            using (var g = new Rig(RemoteMode.Manual))
            {
                var s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(RemoteMethod.Manual, s.Method);
                Assert.Equal(new[] { "93.184.216.34:26953" }, s.AllowedHosts);
                Assert.Equal(new[] { "http://93.184.216.34:26953" }, s.AllowedOrigins);
                Assert.Equal("192.168.1.50", s.LanAddress);
                Assert.Equal(26953, s.Port);
                Assert.Equal(T.PublicIp, s.PublicAddress);
                Assert.NotNull(s.Instructions);
                Assert.Contains(RemoteAccess.WarnUnconfirmed, s.Warnings);
                Assert.Equal(0, g.Ssdp.Searches);
                Assert.Empty(g.Http.Calls);
                Assert.Empty(g.Pmp.Requests);
            }
        }

        [Fact]
        public void Manual_accepts_a_typed_host_and_port()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                Assert.True(g.Remote.UseManualAddress(" MyHome.Example.ORG ", 8080));
                Assert.True(T.WaitUntil(() => g.Remote.Status.Phase == RemotePhase.On));
                var s = g.Remote.Status;
                Assert.Equal(RemoteMethod.Manual, s.Method);
                Assert.Equal(new[] { "myhome.example.org:8080" }, s.AllowedHosts);
                Assert.Equal(new[] { "http://myhome.example.org:8080" }, s.AllowedOrigins);
                Assert.Equal("http://myhome.example.org:8080/", s.BaseUrl);
                Assert.Equal(Reachability.Inconclusive, s.Reachability);
                Assert.Empty(g.Probes); // names are not probed

                // Port 80: browsers leave it out of Host and Origin.
                Assert.True(g.Remote.UseManualAddress("93.184.216.34", 80));
                Assert.True(T.WaitUntil(() => g.Remote.Status.Phase == RemotePhase.On));
                s = g.Remote.Status;
                Assert.Equal(new[] { "93.184.216.34:80", "93.184.216.34" }, s.AllowedHosts);
                Assert.Equal("http://93.184.216.34/", s.BaseUrl);
            }
        }

        [Theory]
        [InlineData("http://x.example")]
        [InlineData("x.example/path")]
        [InlineData("x.example:99")]
        [InlineData("a b")]
        [InlineData("")]
        [InlineData("1.2.3")]
        [InlineData("999.1.1.1")]
        [InlineData("-bad.example")]
        [InlineData("x.example\r\nHost: evil")]
        [InlineData("[::1]")]
        public void Manual_rejects_odd_hosts(string host)
        {
            Assert.Null(RemoteAccess.NormalizeHost(host));
            using (var g = new Rig(RemoteMode.Manual))
            {
                Assert.False(g.Remote.UseManualAddress(host, 26953));
                Assert.Equal(RemotePhase.Off, g.Remote.Status.Phase);
            }
        }

        [Fact]
        public void Manual_without_any_address_asks_for_one()
        {
            using (var g = new Rig(RemoteMode.Manual))
            {
                g.StunAnswer = null;
                g.Lookup.Address = null;
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Contains("Type it in", s.Step);
                Assert.NotNull(s.Instructions);
                Assert.Empty(s.AllowedHosts);
            }
        }

        [Fact]
        public void Stop_removes_the_mapping_and_clears_the_allow_list()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Run();
                Assert.Single(g.Igd.Mappings);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                g.Remote.Stop();
                Assert.True(sw.ElapsedMilliseconds < 3500);
                var s = g.Remote.Status;
                Assert.Equal(RemotePhase.Off, s.Phase);
                Assert.Empty(s.AllowedHosts);
                Assert.Empty(s.AllowedOrigins);
                Assert.Null(s.BaseUrl);
                Assert.Empty(g.Igd.Mappings);
                g.Remote.Stop();
                Assert.Single(g.Igd.DeleteCalls);

                // And it can be switched on again.
                Assert.Equal(RemotePhase.On, g.Run().Phase);
                Assert.Single(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Stop_while_working_undoes_everything()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.StunHold = new ManualResetEventSlim(false); // the address check does not come back
                g.Remote.Start();
                Assert.True(T.WaitUntil(() => g.Remote.Status.Step == "Checking your internet address…"), g.Remote.Status.Step);
                Assert.Equal(RemotePhase.Working, g.Remote.Status.Phase);
                Assert.Single(g.Igd.Mappings); // the router had already opened the port
                g.Remote.Stop();
                Assert.Empty(g.Igd.Mappings);
                g.StunHold.Set();
                Thread.Sleep(200);
                Assert.Equal(RemotePhase.Off, g.Remote.Status.Phase); // the worker cannot overwrite Off afterwards
                Assert.Empty(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Instructions_are_generic_and_filled_in()
        {
            var i = PortForwardInstructions.Build("192.168.1.50", 26953, "192.168.1.1", T.PublicIp);
            Assert.False(string.IsNullOrEmpty(i.Title));
            Assert.InRange(i.Steps.Count, 5, 12);
            Assert.Contains("http://192.168.1.1", i.Steps[0]);
            Assert.Contains(i.Steps, s => s.Contains("protocol TCP") && s.Contains("external (outside) port 26953") && s.Contains("internal address 192.168.1.50"));
            Assert.Contains(i.Steps, s => s.Contains(T.PublicIp));
            foreach (string vendor in new[] { "TP-Link", "Netgear", "ASUS", "Fritz", "Linksys", "D-Link" })
                Assert.DoesNotContain(i.Steps, s => s.IndexOf(vendor, StringComparison.OrdinalIgnoreCase) >= 0);

            var bare = PortForwardInstructions.Build(null, 26953, null, null);
            Assert.DoesNotContain(bare.Steps, s => s.Contains("http://"));
            Assert.Contains(bare.Steps, s => s.Contains("could not be detected"));
        }
    }
}
