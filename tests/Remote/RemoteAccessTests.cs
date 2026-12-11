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
            public TunnelRig Tun;
            public string StunAnswer = T.PublicIp;
            public FakeLookup Lookup = new FakeLookup { Address = T.PublicIp };
            public bool HairpinWorks, LinkWorks = true;
            public string LinkAsked;
            public RemoteStatus StatusWhileAsked;
            public List<string> Probes = new List<string>();
            public RemoteAccessOptions Options = new RemoteAccessOptions();
            public RemoteAccess Remote;

            public Rig(RemoteMode mode, bool upnp = true, bool helper = true, int avoidPort = 0)
            {
                Options.Mode = mode;
                Tun = new TunnelRig(helper);
                if (upnp) Ssdp.Replies.Add(Igd.Reply());
                Tun.Http.Handlers.Add(Igd.Handle);
                var mapper = new PortMapper(new PortMapperOptions { Port = 26953, AvoidExternalPort = avoidPort == 0 ? null : (System.Func<int>)(() => avoidPort) }, Net, Ssdp, Tun.Http, Pmp, null, null);
                var pub = new PublicAddress(new PublicAddressOptions
                {
                    StunServers = new List<string> { "stun.test:3478" },
                    StunQuery = (h, p, t, c) => StunAnswer == null ? null : T.Ip(StunAnswer),
                    Lookups = new List<IPublicIpLookup> { Lookup }
                }, null);
                Remote = new RemoteAccess(Options, mapper, pub, Tun.Tunnel, Net, null,
                    (h, p, t) => { lock (Probes) Probes.Add(h + ":" + p); return HairpinWorks; }, (h, c) => { LinkAsked = h; StatusWhileAsked = Remote.Status; return LinkWorks; });
            }

            public RemoteStatus Run()
            {
                Remote.Start();
                Assert.True(T.WaitUntil(() => Remote.Status.Phase == RemotePhase.On || Remote.Status.Phase == RemotePhase.Failed), "did not settle: " + Remote.Status.Step);
                return Remote.Status;
            }

            public void Dispose() { Remote.Stop(); Tun.Dispose(); }
        }

        [Fact]
        public void Off_before_start()
        {
            using (var g = new Rig(RemoteMode.Auto))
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
        public void Auto_public_upnp_success_goes_direct()
        {
            using (var g = new Rig(RemoteMode.Auto))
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
                Assert.Empty(g.Tun.Runner.Starts);
            }
        }

        [Fact]
        public void Hairpin_failure_is_inconclusive_not_a_failure()
        {
            using (var g = new Rig(RemoteMode.Auto))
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

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_tunnel_link_is_tested_before_anyone_sees_it(bool works)
        {
            using (var g = new Rig(RemoteMode.TunnelOnly))
            {
                g.LinkWorks = works;
                var s = g.Run();
                Assert.Equal("calm-river-test.trycloudflare.com", g.LinkAsked);
                Assert.Equal(RemotePhase.Working, g.StatusWhileAsked.Phase);
                Assert.Null(g.StatusWhileAsked.BaseUrl);
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(!works, Array.IndexOf(s.Warnings, RemoteAccess.WarnTunnelUnchecked) >= 0);
            }
        }

        [Fact]
        public void Dns_answers_are_read()
        {
            byte[] q = LinkCheck.Question("a.bc", 0x1234);
            Assert.Equal(new byte[] { 0x12, 0x34, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1, (byte)'a', 2, (byte)'b', (byte)'c', 0, 0, 1, 0, 1 }, q);
            Assert.True(LinkCheck.Answer(q, new byte[] { 0x12, 0x34, 0x84, 0, 0, 1, 0, 2, 0, 0, 0, 0 }, 12));
            Assert.False(LinkCheck.Answer(q, new byte[] { 0x12, 0x34, 0x84, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, 12));
            Assert.Null(LinkCheck.Answer(q, new byte[] { 0x12, 0x35, 0x84, 0, 0, 1, 0, 2, 0, 0, 0, 0 }, 12));
        }

        [Fact]
        public void Auto_double_nat_removes_the_mapping_and_uses_the_tunnel()
        {
            using (var g = new Rig(RemoteMode.Auto))
            {
                g.Igd.ExternalIp = "192.168.0.14";
                var s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(RemoteMethod.Tunnel, s.Method);
                Assert.Equal(new[] { "calm-river-test.trycloudflare.com" }, s.AllowedHosts);
                Assert.Equal(new[] { "https://calm-river-test.trycloudflare.com" }, s.AllowedOrigins);
                Assert.Equal("https://calm-river-test.trycloudflare.com/", s.BaseUrl);
                Assert.DoesNotContain(RemoteAccess.WarnHomeAddressVisible, s.Warnings);
                Assert.Contains(RemoteAccess.WarnTunnelThirdParty, s.Warnings);
                Assert.Empty(g.Igd.Mappings);
                Assert.Equal(new[] { 26953 }, g.Igd.DeleteCalls.ToArray());
                Assert.Empty(g.Probes); // no self-test for the tunnel
            }
        }

        [Fact]
        public void Auto_carrier_nat_uses_the_tunnel()
        {
            using (var g = new Rig(RemoteMode.Auto))
            {
                g.Igd.ExternalIp = "100.70.3.3";
                var s = g.Run();
                Assert.Equal(RemoteMethod.Tunnel, s.Method);
                Assert.Empty(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Auto_router_address_not_matching_stun_uses_the_tunnel()
        {
            using (var g = new Rig(RemoteMode.Auto))
            {
                g.Igd.ExternalIp = "8.8.4.4"; // public-looking, but not what the internet sees
                var s = g.Run();
                Assert.Equal(RemoteMethod.Tunnel, s.Method);
                Assert.Empty(g.Igd.Mappings);
            }
        }

        [Fact]
        public void Auto_public_address_that_cannot_be_cross_checked_is_accepted_with_a_warning()
        {
            using (var g = new Rig(RemoteMode.Auto))
            {
                g.StunAnswer = null;
                g.Lookup.Address = null;
                var s = g.Run();
                Assert.Equal(RemoteMethod.DirectUpnp, s.Method);
                Assert.Contains(RemoteAccess.WarnAddressUnchecked, s.Warnings);
            }
        }

        [Fact]
        public void Auto_upnp_unavailable_uses_the_tunnel()
        {
            using (var g = new Rig(RemoteMode.Auto, upnp: false))
            {
                var s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(RemoteMethod.Tunnel, s.Method);
                Assert.Equal(T.PublicIp, s.PublicAddress);
                Assert.Single(g.Tun.Runner.Starts);
            }
        }

        [Fact]
        public void Auto_natpmp_public_goes_direct()
        {
            using (var g = new Rig(RemoteMode.Auto, upnp: false))
            {
                g.Pmp.Present = true;
                var s = g.Run();
                Assert.Equal(RemoteMethod.DirectNatPmp, s.Method);
                Assert.Equal(new[] { "93.184.216.34:26953" }, s.AllowedHosts);
            }
        }

        [Fact]
        public void Helper_missing_fails_and_offers_instructions()
        {
            using (var g = new Rig(RemoteMode.Auto, upnp: false, helper: false))
            {
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.True(s.HelperMissing);
                Assert.Equal("Your router would not open a port automatically. " + TunnelHelper.MissingText, s.Step);
                Assert.Empty(s.AllowedHosts);
                Assert.Empty(s.AllowedOrigins);
                Assert.Null(s.BaseUrl);
                Assert.NotNull(s.Instructions);
                Assert.Contains(s.Instructions.Steps, x => x.Contains("192.168.1.50") && x.Contains("TCP") && x.Contains("26953"));
            }
        }

        [Fact]
        public void Tampered_helper_fails_with_the_reinstall_message()
        {
            using (var g = new Rig(RemoteMode.TunnelOnly))
            {
                g.Tun.Options.PinnedSha256 = new string('0', 64);
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.True(s.HelperTampered);
                Assert.Equal(TunnelHelper.TamperedText, s.Step);
            }
        }

        [Fact]
        public void TunnelOnly_never_touches_the_router()
        {
            using (var g = new Rig(RemoteMode.TunnelOnly))
            {
                var s = g.Run();
                Assert.Equal(RemoteMethod.Tunnel, s.Method);
                Assert.Equal(0, g.Ssdp.Searches);
                Assert.Empty(g.Igd.SoapCalls);
            }
        }

        [Fact]
        public void DirectOnly_never_starts_the_helper()
        {
            using (var g = new Rig(RemoteMode.DirectOnly))
            {
                g.Igd.ExternalIp = "10.1.2.3";
                var s = g.Run();
                Assert.Equal(RemotePhase.Failed, s.Phase);
                Assert.Contains("double NAT", s.Step);
                Assert.NotNull(s.Instructions);
                Assert.Empty(g.Tun.Runner.Starts);
                Assert.Empty(g.Igd.Mappings);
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
                Assert.Empty(g.Tun.Http.Calls);
                Assert.Empty(g.Pmp.Requests);
                Assert.Empty(g.Tun.Runner.Starts);
            }
        }

        [Fact]
        public void Manual_accepts_a_typed_host_and_port()
        {
            using (var g = new Rig(RemoteMode.Auto))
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
            using (var g = new Rig(RemoteMode.Auto))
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
        public void Stop_kills_the_helper()
        {
            using (var g = new Rig(RemoteMode.TunnelOnly))
            {
                g.Run();
                var p = g.Tun.Runner.Last;
                Assert.False(p.Killed);
                g.Remote.Stop();
                Assert.True(p.Killed);
                Assert.Equal(RemotePhase.Off, g.Remote.Status.Phase);
                Assert.Empty(g.Remote.Status.AllowedHosts);
                Assert.Empty(g.Tun.TempEntries());
            }
        }

        [Fact]
        public void Stop_while_working_undoes_everything()
        {
            using (var g = new Rig(RemoteMode.Auto, upnp: false))
            {
                g.Tun.Options.StartTimeoutMs = 20000;
                g.Tun.Metrics.HostnameForAttempt = i => "";
                g.Remote.Start();
                Assert.True(T.WaitUntil(() => g.Tun.Runner.Count == 1));
                Assert.Equal(RemotePhase.Working, g.Remote.Status.Phase);
                Assert.Equal("Starting the tunnel helper…", g.Remote.Status.Step);
                g.Remote.Stop();
                Assert.True(g.Tun.Runner.Last.Killed);
                Thread.Sleep(200);
                Assert.Equal(RemotePhase.Off, g.Remote.Status.Phase); // the worker cannot overwrite Off afterwards
            }
        }

        [Fact]
        public void Helper_dying_later_turns_the_status_to_failed()
        {
            using (var g = new Rig(RemoteMode.TunnelOnly))
            {
                g.Run();
                g.Tun.Runner.Last.Exited = true;
                Assert.True(T.WaitUntil(() => g.Remote.Status.Phase == RemotePhase.Failed, 4000));
                var s = g.Remote.Status;
                Assert.StartsWith("The tunnel helper stopped unexpectedly.", s.Step);
                Assert.Empty(s.AllowedHosts);

                // Start() after a failure retries cleanly.
                Assert.Equal(RemotePhase.On, g.Run().Phase);
                Assert.Equal(2, g.Tun.Runner.Count);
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
