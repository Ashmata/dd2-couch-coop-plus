using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    public class PortMapperTests
    {
        private sealed class Rig
        {
            public FakeNet Net = new FakeNet();
            public FakeSsdp Ssdp = new FakeSsdp();
            public FakeHttp Http = new FakeHttp();
            public FakeIgd Igd = new FakeIgd();
            public FakePmp Pmp = new FakePmp();
            public long Now;
            public List<string> Log = new List<string>();
            public PortMapper Mapper;

            public Rig(bool upnp = true)
            {
                if (upnp) Ssdp.Replies.Add(Igd.Reply());
                Http.Handlers.Add(Igd.Handle);
                Mapper = new PortMapper(new PortMapperOptions { Port = 26953 }, Net, Ssdp, Http, Pmp, () => Now, s => { lock (Log) Log.Add(s); });
            }
        }

        [Fact]
        public void Upnp_success_request_shapes_and_result()
        {
            var g = new Rig();
            var r = g.Mapper.MapBlocking(CancellationToken.None);

            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(PortMapMethod.Upnp, r.Method);
            Assert.Equal(T.PublicIp, r.ExternalIp.ToString());
            Assert.Equal(26953, r.ExternalPort);
            Assert.Equal(26953, r.InternalPort);
            Assert.Equal(3600, r.LeaseSeconds);
            Assert.False(r.Permanent);
            Assert.True(r.Verified);
            Assert.Equal(AddressClass.Public, r.AddressClass);
            Assert.Equal("Your router opened port 26953 for this PC.", r.Explanation);
            Assert.Equal(Ssdp.GatewayTargets, g.Ssdp.LastTargets);

            var e = g.Igd.Mappings[26953];
            Assert.Equal("192.168.1.50", e.Client);
            Assert.Equal(26953, e.InternalPort);
            Assert.Equal(3600, e.Lease);
            Assert.Equal("DD2 Couch Co-op+", e.Description);

            // Order: external address, add, verify.
            var actions = g.Igd.SoapCalls.Select(c => c.Header("SOAPAction")).ToArray();
            Assert.Equal(new[]
            {
                "\"urn:schemas-upnp-org:service:WANIPConnection:1#GetExternalIPAddress\"",
                "\"urn:schemas-upnp-org:service:WANIPConnection:1#AddPortMapping\"",
                "\"urn:schemas-upnp-org:service:WANIPConnection:1#GetSpecificPortMappingEntry\""
            }, actions);
            var add = g.Igd.SoapCalls[1];
            Assert.Equal("POST", add.Method);
            Assert.Equal("http://192.168.1.1:5000/ctl/IPConn", add.Url.ToString());
            Assert.Equal("text/xml; charset=\"utf-8\"", add.Header("Content-Type"));
            Assert.Equal(
                "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                "<s:Body><u:AddPortMapping xmlns:u=\"urn:schemas-upnp-org:service:WANIPConnection:1\">" +
                "<NewRemoteHost></NewRemoteHost><NewExternalPort>26953</NewExternalPort><NewProtocol>TCP</NewProtocol>" +
                "<NewInternalPort>26953</NewInternalPort><NewInternalClient>192.168.1.50</NewInternalClient><NewEnabled>1</NewEnabled>" +
                "<NewPortMappingDescription>DD2 Couch Co-op+</NewPortMappingDescription><NewLeaseDuration>3600</NewLeaseDuration>" +
                "</u:AddPortMapping></s:Body></s:Envelope>",
                Encoding.UTF8.GetString(add.Body));
        }

        [Fact]
        public void Conflict_718_moves_to_an_alternative_port()
        {
            var g = new Rig();
            g.Igd.ConflictPorts.Add(26953);
            g.Igd.ConflictPorts.Add(26954);
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(26955, r.ExternalPort);
            Assert.Equal(26953, r.InternalPort);
            Assert.Equal(26953, g.Igd.Mappings[26955].InternalPort);
            Assert.Equal(new[] { 26953, 26954, 26955 }, g.Igd.AddCalls.Select(c => c.Key).ToArray());
        }

        [Fact]
        public void Conflict_on_all_five_ports_fails_politely()
        {
            var g = new Rig();
            for (int p = 26953; p <= 26960; p++) g.Igd.ConflictPorts.Add(p);
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.True(r.RouterAnswered);
            Assert.Equal(5, g.Igd.AddCalls.Count); // requested + 4 alternatives
            Assert.Equal("Your router refused to open a port automatically.", r.Explanation);
            Assert.Empty(g.Igd.Mappings);
        }

        [Fact]
        public void Error_725_retries_with_permanent_lease_and_removal_still_works()
        {
            var g = new Rig();
            g.Igd.OnlyPermanent = true;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.True(r.Permanent);
            Assert.Equal(0, r.LeaseSeconds);
            Assert.Contains("until it is removed", r.Explanation);
            Assert.Equal(new[] { 3600, 0 }, g.Igd.AddCalls.Select(c => c.Value).ToArray());
            Assert.Equal(-1, g.Mapper.NextRenewAtMs); // nothing to renew

            g.Now = 10L * 3600 * 1000;
            g.Mapper.Tick();
            Assert.Equal(2, g.Igd.AddCalls.Count);

            Assert.True(g.Mapper.RemoveAll());
            Assert.Empty(g.Igd.Mappings);
            Assert.Equal(new[] { 26953 }, g.Igd.DeleteCalls.ToArray());
        }

        [Fact]
        public void Other_router_error_is_not_retried_on_other_ports()
        {
            var g = new Rig();
            g.Igd.FailAdds = true;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Single(g.Igd.AddCalls);
            Assert.Contains("501", r.Detail);
        }

        [Fact]
        public void Mapping_that_points_at_another_device_is_treated_as_taken()
        {
            var g = new Rig();
            g.Igd.ReportWrongClient = true;
            g.Mapper.Options.AlternativePorts = 1;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Equal(2, g.Igd.AddCalls.Count);
        }

        [Theory]
        [InlineData("<root><device><serviceList><service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType>")] // truncated
        [InlineData("this is not xml at all")]
        [InlineData("<root><device><friendlyName>printer</friendlyName></device></root>")] // no WAN service
        [InlineData("<!DOCTYPE r [<!ENTITY x \"y\">]><root/>")]
        public void Malformed_or_useless_description_is_survived(string xml)
        {
            var g = new Rig();
            g.Igd.DescriptionOverride = xml;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Empty(g.Igd.SoapCalls);
            Assert.Equal("Your router would not open a port automatically.", r.Explanation);
        }

        [Fact]
        public void Malformed_soap_reply_is_survived()
        {
            var g = new Rig();
            g.Http.Handlers.Insert(0, c => c.Method == "POST" ? HttpReply.Of(200, "<s:Envelope><s:Body><oops") : null);
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Contains("not valid XML", r.Detail);
        }

        [Fact]
        public void Oversized_description_is_refused_and_limit_is_256k()
        {
            var g = new Rig();
            g.Igd.DescriptionReplyOverride = new HttpReply { TooLarge = true };
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Empty(g.Igd.SoapCalls);
            var get = g.Http.Calls.First(c => c.Method == "GET");
            Assert.Equal(262144, get.MaxBytes);
            Assert.InRange(get.TimeoutMs, 1, 5000);
        }

        [Theory]
        [InlineData("http://192.168.2.1:5000/rootDesc.xml")]   // other subnet
        [InlineData("http://93.184.216.34/rootDesc.xml")]      // internet
        [InlineData("https://192.168.1.1/rootDesc.xml")]       // not plain http
        [InlineData("http://router.local/rootDesc.xml")]       // a name, not an address
        [InlineData("http://127.0.0.1:26953/rootDesc.xml")]    // ourselves
        [InlineData("http://user:pw@192.168.1.1/rootDesc.xml")]
        [InlineData("file:///c:/windows/win.ini")]
        [InlineData("not a url")]
        public void Description_address_outside_the_subnet_is_never_fetched(string location)
        {
            var g = new Rig(upnp: false);
            g.Ssdp.Replies.Add(new SsdpReply { From = T.Ip("192.168.1.1"), Location = location });
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.Empty(g.Http.Calls);
        }

        [Fact]
        public void Control_url_pointing_elsewhere_is_refused()
        {
            var g = new Rig();
            g.Igd.ControlPath = "http://93.184.216.34/ctl";
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.DoesNotContain(g.Http.Calls, c => c.Method == "POST");
        }

        [Fact]
        public void Description_parsing_prefers_wanip2_and_honours_relative_urls()
        {
            var iface = new FakeNet().List[0];
            string why;
            string xml = "<root><URLBase>http://192.168.1.1:49152/</URLBase><device><serviceList>" +
                         "<service><serviceType>urn:schemas-upnp-org:service:WANPPPConnection:1</serviceType><controlURL>/ppp</controlURL></service>" +
                         "<service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:2</serviceType><controlURL>ip2/ctl</controlURL></service>" +
                         "</serviceList></device></root>";
            var svc = UpnpIgd.ParseDescription(xml, new Uri("http://192.168.1.1:5000/desc/root.xml"), iface, out why);
            Assert.Equal("urn:schemas-upnp-org:service:WANIPConnection:2", svc.ServiceType);
            Assert.Equal("http://192.168.1.1:49152/ip2/ctl", svc.ControlUrl.ToString());

            // A URLBase outside the home network is ignored in favour of the description address.
            xml = xml.Replace("http://192.168.1.1:49152/", "http://8.8.8.8/");
            svc = UpnpIgd.ParseDescription(xml, new Uri("http://192.168.1.1:5000/desc/root.xml"), iface, out why);
            Assert.Equal("http://192.168.1.1:5000/desc/ip2/ctl", svc.ControlUrl.ToString());
        }

        [Fact]
        public void Lease_is_renewed_at_half_time()
        {
            var g = new Rig();
            g.Now = 1000;
            g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(1000 + 1800 * 1000, g.Mapper.NextRenewAtMs);

            g.Now = 1000 + 1800 * 1000 - 1;
            g.Mapper.Tick();
            Assert.Single(g.Igd.AddCalls);

            g.Now += 1;
            g.Mapper.Tick();
            Assert.Equal(2, g.Igd.AddCalls.Count);
            Assert.Equal(new KeyValuePair<int, int>(26953, 3600), g.Igd.AddCalls[1]);
            Assert.Equal(1, g.Mapper.Result.RenewCount);
            Assert.Equal(g.Now + 1800 * 1000, g.Mapper.NextRenewAtMs);

            g.Mapper.Tick(); // not due again
            Assert.Equal(2, g.Igd.AddCalls.Count);
        }

        [Fact]
        public void Failed_renewal_retries_then_reports_the_loss_when_the_lease_runs_out()
        {
            var g = new Rig();
            g.Mapper.MapBlocking(CancellationToken.None);
            g.Igd.FailAdds = true;
            g.Now = 1800 * 1000;
            g.Mapper.Tick();
            Assert.Equal(PortMapState.Mapped, g.Mapper.Result.State);
            Assert.Equal(g.Now + 30000, g.Mapper.NextRenewAtMs);

            g.Igd.FailAdds = false; // recovers
            g.Now += 30000;
            g.Mapper.Tick();
            Assert.Equal(1, g.Mapper.Result.RenewCount);

            g.Igd.FailAdds = true;
            g.Now += 3600 * 1000 + 1; // past the end of the lease
            g.Mapper.Tick();
            Assert.Equal(PortMapState.Failed, g.Mapper.Result.State);
            Assert.Equal("Your router stopped keeping the port open.", g.Mapper.Result.Explanation);
            Assert.Equal(-1, g.Mapper.NextRenewAtMs);
        }

        [Fact]
        public void RemoveAll_deletes_the_mapping_and_is_idempotent()
        {
            var g = new Rig();
            Assert.True(g.Mapper.RemoveAll()); // nothing yet: fine
            g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Single(g.Igd.Mappings);

            Assert.True(g.Mapper.RemoveAll());
            Assert.Empty(g.Igd.Mappings);
            Assert.Equal(PortMapState.Removed, g.Mapper.Result.State);
            Assert.True(g.Mapper.Result.RemovalConfirmed);
            var del = g.Igd.SoapCalls.Last();
            Assert.EndsWith("#DeletePortMapping\"", del.Header("SOAPAction"));
            Assert.Contains("<NewRemoteHost></NewRemoteHost><NewExternalPort>26953</NewExternalPort><NewProtocol>TCP</NewProtocol>", Encoding.UTF8.GetString(del.Body));

            Assert.True(g.Mapper.RemoveAll());
            Assert.True(g.Mapper.RemoveAll());
            Assert.Single(g.Igd.DeleteCalls);
            g.Mapper.Tick(); // harmless after removal
        }

        [Fact]
        public void RemoveAll_is_bounded_when_the_router_hangs()
        {
            var g = new Rig();
            g.Mapper.MapBlocking(CancellationToken.None);
            g.Http.Handlers.Insert(0, c => { Thread.Sleep(8000); return null; });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.False(g.Mapper.RemoveAll());
            Assert.InRange(sw.ElapsedMilliseconds, 2500, 4500);
            Assert.False(g.Mapper.Result.RemovalConfirmed);
        }

        [Fact]
        public void Cancelled_while_mapping_leaves_nothing_behind()
        {
            var g = new Rig();
            var cts = new CancellationTokenSource();
            // Cancel just after the router accepted the mapping.
            g.Http.Handlers.Insert(0, c => { if (c.Header("SOAPAction") != null && c.Header("SOAPAction").Contains("GetSpecific")) cts.Cancel(); return null; });
            var r = g.Mapper.MapBlocking(cts.Token);
            Assert.Equal(PortMapState.Removed, r.State);
            Assert.Empty(g.Igd.Mappings);
        }

        [Fact]
        public void Start_is_async_and_polled()
        {
            var g = new Rig();
            g.Mapper.Start();
            Assert.True(T.WaitUntil(() => g.Mapper.Result.State == PortMapState.Mapped));
            g.Mapper.Start(); // no-op
            Assert.True(g.Mapper.RemoveAll());
            Assert.Empty(g.Igd.Mappings);
        }

        [Fact]
        public void Double_nat_and_carrier_nat_are_classified_and_explained()
        {
            var g = new Rig();
            g.Igd.ExternalIp = "192.168.0.14";
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(AddressClass.PrivateRange, r.AddressClass);
            Assert.Contains("double NAT", r.Explanation);

            g = new Rig();
            g.Igd.ExternalIp = "100.72.1.9";
            r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(AddressClass.CarrierGradeNat, r.AddressClass);
            Assert.Contains("internet provider", r.Explanation);

            g = new Rig();
            g.Igd.ExternalIp = "0.0.0.0";
            r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(AddressClass.Unknown, r.AddressClass);
        }

        [Fact]
        public void Nothing_answers_gives_the_plain_explanation()
        {
            var g = new Rig(upnp: false);
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.False(r.RouterAnswered);
            Assert.Equal("Your router would not open a port automatically.", r.Explanation);
            Assert.Equal(1, g.Ssdp.Searches);

            g.Net.List.Clear();
            r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Contains("not seem to be connected", r.Explanation);
        }

        [Fact]
        public void Natpmp_is_the_second_try_with_renewal_and_removal()
        {
            var g = new Rig(upnp: false);
            g.Pmp.Present = true;
            g.Pmp.ForceExternalPort = 40123;
            g.Pmp.GrantLifetime = 1200;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(PortMapMethod.NatPmp, r.Method);
            Assert.Equal(T.PublicIp, r.ExternalIp.ToString());
            Assert.Equal(40123, r.ExternalPort);
            Assert.Equal(1200, r.LeaseSeconds);
            Assert.Equal(new byte[] { 0, 0 }, g.Pmp.Requests[0]);
            Assert.Equal(NatPmp.EncodeMapRequest(true, 26953, 26953, 3600), g.Pmp.Requests[1]);
            Assert.Equal(600 * 1000, g.Mapper.NextRenewAtMs);

            g.Now = 600 * 1000;
            g.Mapper.Tick();
            Assert.Equal(NatPmp.EncodeMapRequest(true, 26953, 40123, 1200), g.Pmp.Requests[2]);
            Assert.Equal(1, g.Mapper.Result.RenewCount);

            Assert.True(g.Mapper.RemoveAll());
            Assert.Equal(NatPmp.EncodeMapRequest(true, 26953, 0, 0), g.Pmp.Requests[3]);
            Assert.Empty(g.Pmp.Mappings);
        }

        [Theory]
        [InlineData(2, 0)]
        [InlineData(0, 2)]
        [InlineData(0, 4)]
        public void Natpmp_refusals_fail_with_router_answered(int addressResult, int mapResult)
        {
            var g = new Rig(upnp: false);
            g.Pmp.Present = true;
            g.Pmp.AddressResult = addressResult;
            g.Pmp.MapResult = mapResult;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, r.State);
            Assert.True(r.RouterAnswered);
            Assert.Contains("NAT-PMP", r.Detail);
        }

        [Fact]
        public void Upnp_wins_over_natpmp_when_both_exist()
        {
            var g = new Rig();
            g.Pmp.Present = true;
            var r = g.Mapper.MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapMethod.Upnp, r.Method);
            Assert.Empty(g.Pmp.Requests);
        }
    }
}
