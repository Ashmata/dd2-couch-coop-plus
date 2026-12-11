using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    public class AddressTests
    {
        [Theory]
        [InlineData("93.184.216.34", AddressClass.Public)]
        [InlineData("8.8.8.8", AddressClass.Public)]
        [InlineData("172.15.255.255", AddressClass.Public)]
        [InlineData("172.32.0.1", AddressClass.Public)]
        [InlineData("100.63.255.255", AddressClass.Public)]
        [InlineData("100.128.0.1", AddressClass.Public)]
        [InlineData("10.0.0.1", AddressClass.PrivateRange)]
        [InlineData("172.16.0.1", AddressClass.PrivateRange)]
        [InlineData("172.31.255.254", AddressClass.PrivateRange)]
        [InlineData("192.168.0.1", AddressClass.PrivateRange)]
        [InlineData("169.254.10.10", AddressClass.PrivateRange)]
        [InlineData("100.64.0.1", AddressClass.CarrierGradeNat)]
        [InlineData("100.127.255.254", AddressClass.CarrierGradeNat)]
        [InlineData("0.0.0.0", AddressClass.Unknown)]
        [InlineData("127.0.0.1", AddressClass.Unknown)]
        [InlineData("224.0.0.1", AddressClass.Unknown)]
        [InlineData("255.255.255.255", AddressClass.Unknown)]
        [InlineData("198.18.0.1", AddressClass.Unknown)]
        [InlineData("203.0.113.9", AddressClass.Unknown)]
        [InlineData("", AddressClass.Unknown)]
        [InlineData("not an address", AddressClass.Unknown)]
        [InlineData("1.2.3", AddressClass.Unknown)]
        public void Classification_table(string ip, AddressClass expected)
        {
            Assert.Equal(expected, AddressClassifier.Classify(ip));
        }

        [Fact]
        public void Null_address_is_unknown()
        {
            Assert.Equal(AddressClass.Unknown, AddressClassifier.Classify((IPAddress)null));
            Assert.Equal(AddressClass.Unknown, AddressClassifier.Classify(IPAddress.IPv6Loopback));
        }

        [Theory]
        [InlineData("1.2.3.4", true)]
        [InlineData("255.255.255.255", true)]
        [InlineData("01.2.3.4", false)]
        [InlineData("1.2.3.256", false)]
        [InlineData("1.2.3.4 ", false)]
        [InlineData("1.2.3.4\n<script>", false)]
        [InlineData("0x1.2.3.4", false)]
        [InlineData("1.2.3", false)]
        [InlineData("16909060", false)]
        [InlineData("1.2.3.4.5", false)]
        [InlineData("-1.2.3.4", false)]
        public void Strict_ipv4_parsing(string s, bool ok)
        {
            IPAddress a;
            Assert.Equal(ok, AddressClassifier.TryParseIPv4Strict(s, out a));
        }

        [Fact]
        public void Subnet_test()
        {
            var mask = T.Ip("255.255.255.0");
            Assert.True(AddressClassifier.SameSubnet(T.Ip("192.168.1.1"), T.Ip("192.168.1.50"), mask));
            Assert.False(AddressClassifier.SameSubnet(T.Ip("192.168.2.1"), T.Ip("192.168.1.50"), mask));
            Assert.False(AddressClassifier.SameSubnet(T.Ip("192.168.2.1"), T.Ip("192.168.1.50"), T.Ip("0.0.0.0")));
        }

        [Theory]
        [InlineData("93.184.216.34\n", "93.184.216.34")]
        [InlineData("  93.184.216.34  ", "93.184.216.34")]
        [InlineData("192.168.1.1", null)]
        [InlineData("<html>93.184.216.34</html>", null)]
        [InlineData("93.184.216.34, 1.1.1.1", null)]
        [InlineData("", null)]
        public void Lookup_reply_is_validated_strictly(string reply, string expected)
        {
            var a = PublicAddress.ParseLookupReply(reply);
            Assert.Equal(expected, a == null ? null : a.ToString());
        }
    }

    public class NatPmpTests
    {
        [Fact]
        public void Encodes_requests()
        {
            Assert.Equal(new byte[] { 0, 0 }, NatPmp.EncodeExternalAddressRequest());
            Assert.Equal(new byte[] { 0, 2, 0, 0, 0x69, 0x49, 0x69, 0x4A, 0, 0, 0x0E, 0x10 },
                NatPmp.EncodeMapRequest(true, 26953, 26954, 3600));
            Assert.Equal(new byte[] { 0, 1, 0, 0, 0, 80, 0, 0, 0, 0, 0, 0 }, NatPmp.EncodeMapRequest(false, 80, 0, 0));
        }

        [Fact]
        public void Decodes_external_address()
        {
            NatPmpAddressReply r;
            Assert.True(NatPmp.TryDecodeExternalAddress(new byte[] { 0, 128, 0, 0, 0, 0, 1, 2, 93, 184, 216, 34 }, out r));
            Assert.Equal(0, r.ResultCode);
            Assert.Equal(258u, r.Epoch);
            Assert.Equal("93.184.216.34", r.ExternalAddress.ToString());
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void Decodes_result_codes(int code)
        {
            NatPmpAddressReply a;
            Assert.True(NatPmp.TryDecodeExternalAddress(new byte[] { 0, 128, 0, (byte)code, 0, 0, 0, 1 }, out a));
            Assert.Equal(code, a.ResultCode);
            Assert.Null(a.ExternalAddress);
            NatPmpMapReply m;
            Assert.True(NatPmp.TryDecodeMap(new byte[] { 0, 130, 0, (byte)code, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, true, out m));
            Assert.Equal(code, m.ResultCode);
            Assert.False(string.IsNullOrEmpty(NatPmp.DescribeResult(code)));
        }

        [Fact]
        public void Decodes_map_reply_and_rejects_garbage()
        {
            NatPmpMapReply m;
            Assert.True(NatPmp.TryDecodeMap(new byte[] { 0, 130, 0, 0, 0, 0, 0, 5, 0x69, 0x49, 0x69, 0x4A, 0, 0, 0x0E, 0x10 }, true, out m));
            Assert.Equal(26953, m.InternalPort);
            Assert.Equal(26954, m.ExternalPort);
            Assert.Equal(3600u, m.LifetimeSeconds);

            Assert.False(NatPmp.TryDecodeMap(null, true, out m));
            Assert.False(NatPmp.TryDecodeMap(new byte[] { 0, 130, 0, 0 }, true, out m));           // short
            Assert.False(NatPmp.TryDecodeMap(new byte[] { 0, 130, 0, 0, 0, 0, 0, 5, 1, 2 }, true, out m)); // success but truncated
            Assert.False(NatPmp.TryDecodeMap(new byte[16] { 0, 129, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true, out m)); // UDP reply to TCP request
            Assert.False(NatPmp.TryDecodeMap(new byte[16] { 1, 130, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true, out m)); // wrong version
            NatPmpAddressReply a;
            Assert.False(NatPmp.TryDecodeExternalAddress(new byte[] { 0, 128, 0, 0, 0, 0, 0, 1, 1, 2 }, out a));
        }

        [Fact]
        public void Udp_transport_talks_to_a_loopback_gateway()
        {
            using (var gw = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                int port = ((IPEndPoint)gw.Client.LocalEndPoint).Port;
                var t = Task.Run(() =>
                {
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] q = gw.Receive(ref ep);
                    Assert.Equal(new byte[] { 0, 0 }, q);
                    byte[] r = { 0, 128, 0, 0, 0, 0, 0, 1, 93, 184, 216, 34 };
                    gw.Send(r, r.Length, ep);
                });
                byte[] reply = new UdpNatPmpTransport(port).Exchange(IPAddress.Loopback, IPAddress.Loopback,
                    NatPmp.EncodeExternalAddressRequest(), 2000, CancellationToken.None);
                NatPmpAddressReply a;
                Assert.True(NatPmp.TryDecodeExternalAddress(reply, out a));
                Assert.Equal("93.184.216.34", a.ExternalAddress.ToString());
                t.Wait(2000);
            }
        }

        [Fact]
        public void Udp_transport_gives_up_within_its_budget()
        {
            using (var silent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                int port = ((IPEndPoint)silent.Client.LocalEndPoint).Port;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.Null(new UdpNatPmpTransport(port).Exchange(IPAddress.Loopback, IPAddress.Loopback, new byte[] { 0, 0 }, 600, CancellationToken.None));
                Assert.InRange(sw.ElapsedMilliseconds, 400, 2500);
            }
        }
    }

    public class StunTests
    {
        [Fact]
        public void Request_shape()
        {
            byte[] id = Stun.NewTransactionId();
            Assert.Equal(12, id.Length);
            byte[] q = Stun.BuildBindingRequest(id);
            Assert.Equal(20, q.Length);
            Assert.Equal(new byte[] { 0, 1, 0, 0, 0x21, 0x12, 0xA4, 0x42 }, q.AsSpan(0, 8).ToArray());
            Assert.Equal(id, q.AsSpan(8, 12).ToArray());
            Assert.NotEqual(id, Stun.NewTransactionId());
        }

        [Fact]
        public void Parses_xor_mapped_address_rfc5769_style()
        {
            byte[] id = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
            // 192.0.2.1:32853 XORed with the magic cookie gives e1 12 a6 43 and port a1 47 (RFC 5769 section 2.2).
            var r = new List<byte> { 0x01, 0x01, 0x00, 0x0C, 0x21, 0x12, 0xA4, 0x42 };
            r.AddRange(id);
            r.AddRange(new byte[] { 0x00, 0x20, 0x00, 0x08, 0x00, 0x01, 0xA1, 0x47, 0xE1, 0x12, 0xA6, 0x43 });
            IPAddress a; int port;
            Assert.True(Stun.TryParseBindingResponse(r.ToArray(), r.Count, id, out a, out port));
            Assert.Equal("192.0.2.1", a.ToString());
            Assert.Equal(32853, port);
        }

        [Fact]
        public void Parses_plain_mapped_address_and_skips_unknown_attributes()
        {
            byte[] id = new byte[12];
            var r = new List<byte> { 0x01, 0x01, 0x00, 0x14, 0x21, 0x12, 0xA4, 0x42 };
            r.AddRange(id);
            r.AddRange(new byte[] { 0x80, 0x22, 0x00, 0x03, (byte)'a', (byte)'b', (byte)'c', 0 }); // SOFTWARE, padded
            r.AddRange(new byte[] { 0x00, 0x01, 0x00, 0x08, 0x00, 0x01, 0x12, 0x34, 93, 184, 216, 34 });
            IPAddress a; int port;
            Assert.True(Stun.TryParseBindingResponse(r.ToArray(), r.Count, id, out a, out port));
            Assert.Equal("93.184.216.34", a.ToString());
            Assert.Equal(0x1234, port);
        }

        [Fact]
        public void Rejects_bad_responses()
        {
            byte[] id = new byte[12];
            byte[] q = Stun.BuildBindingRequest(id);
            byte[] good = FakeStunServer.BuildResponse(q, T.Ip("93.184.216.34"), 5000, true);
            IPAddress a; int port;
            Assert.True(Stun.TryParseBindingResponse(good, good.Length, id, out a, out port));

            var wrongId = (byte[])good.Clone(); wrongId[9] ^= 1;
            Assert.False(Stun.TryParseBindingResponse(wrongId, wrongId.Length, id, out a, out port));
            var wrongCookie = (byte[])good.Clone(); wrongCookie[4] = 0;
            Assert.False(Stun.TryParseBindingResponse(wrongCookie, wrongCookie.Length, id, out a, out port));
            var errorType = (byte[])good.Clone(); errorType[1] = 0x11;
            Assert.False(Stun.TryParseBindingResponse(errorType, errorType.Length, id, out a, out port));
            var badLen = (byte[])good.Clone(); badLen[23] = 200;
            Assert.False(Stun.TryParseBindingResponse(badLen, badLen.Length, id, out a, out port));
            Assert.False(Stun.TryParseBindingResponse(good, 19, id, out a, out port));
            Assert.False(Stun.TryParseBindingResponse(q, q.Length, id, out a, out port)); // no address attribute
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Query_against_loopback_server(bool xor)
        {
            using (var s = new FakeStunServer { UseXor = xor })
            {
                var a = Stun.Query("127.0.0.1", s.Port, 2000, CancellationToken.None);
                Assert.Equal(T.PublicIp, a == null ? null : a.ToString());
            }
        }

        [Fact]
        public void Query_ignores_replies_for_another_transaction_and_times_out()
        {
            using (var s = new FakeStunServer { WrongTransaction = true })
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.Null(Stun.Query("127.0.0.1", s.Port, 700, CancellationToken.None));
                Assert.InRange(sw.ElapsedMilliseconds, 500, 3000);
            }
        }

        [Fact]
        public void PublicAddress_uses_stun_first_and_cross_checks()
        {
            using (var s = new FakeStunServer())
            {
                var look = new FakeLookup { Address = T.PublicIp };
                var pa = new PublicAddress(new PublicAddressOptions
                {
                    StunServers = new List<string> { "127.0.0.1:1", "127.0.0.1:" + s.Port }, // first one is dead
                    StunTimeoutMs = 400,
                    Lookups = new List<IPublicIpLookup> { look }
                }, null);
                pa.Start();
                Assert.True(T.WaitUntil(() => pa.Result.State == PublicAddressState.Done));
                var r = pa.Result;
                Assert.Equal(T.PublicIp, r.StunAddress.ToString());
                Assert.Equal(T.PublicIp, r.LookupAddress.ToString());
                Assert.Equal(T.PublicIp, r.Best.ToString());
                Assert.False(r.SourcesDisagree);
                Assert.Equal(AddressAgreement.Match, r.CompareWithRouter(T.Ip(T.PublicIp)));
                Assert.Equal(AddressAgreement.Mismatch, r.CompareWithRouter(T.Ip("10.0.0.2")));
                Assert.Equal(AddressAgreement.Unknown, r.CompareWithRouter(null));
            }
        }

        [Fact]
        public void PublicAddress_with_nothing_answering_reports_unknown_without_throwing()
        {
            var pa = new PublicAddress(new PublicAddressOptions
            {
                StunServers = new List<string> { "bad host:xx", "" },
                StunQuery = (h, p, t, c) => { throw new InvalidOperationException(); },
                Lookups = new List<IPublicIpLookup> { new FakeLookup() }
            }, null);
            var r = pa.DiscoverBlocking(CancellationToken.None);
            Assert.Equal(PublicAddressState.Done, r.State);
            Assert.Null(r.Best);
            Assert.Equal(AddressAgreement.Unknown, r.CompareWithRouter(T.Ip(T.PublicIp)));
            Assert.Contains("Could not find", r.Explanation);
        }

        [Fact]
        public void PublicAddress_falls_back_to_lookup_and_flags_disagreement()
        {
            var o = new PublicAddressOptions { StunQuery = (h, p, t, c) => null, Lookups = new List<IPublicIpLookup> { new FakeLookup { Address = "8.8.4.4" } } };
            var r = new PublicAddress(o, null).DiscoverBlocking(CancellationToken.None);
            Assert.Null(r.StunAddress);
            Assert.Equal("8.8.4.4", r.Best.ToString());

            o.StunQuery = (h, p, t, c) => T.Ip(T.PublicIp);
            r = new PublicAddress(o, null).DiscoverBlocking(CancellationToken.None);
            Assert.Equal(T.PublicIp, r.Best.ToString());
            Assert.True(r.SourcesDisagree);
        }
    }

    public class XmlAndHttpTests
    {
        [Fact]
        public void Parses_elements_prefixes_entities_cdata()
        {
            var d = TinyXml.Parse("<?xml version=\"1.0\"?><!-- c --><a:root xmlns:a=\"x\" attr=\"1>2\"><b> hi &amp; &#65;&lt; </b><c/><d><![CDATA[<raw>]]></d></a:root>");
            Assert.NotNull(d);
            Assert.Equal("root", d.Children[0].Name);
            Assert.Equal("hi & A<", d.Find("b").Text);
            Assert.Equal("", d.Find("c").Text);
            Assert.Equal("<raw>", d.Find("D").Text);
        }

        [Theory]
        [InlineData("")]
        [InlineData("just text")]
        [InlineData("<a><b></a></b>")]
        [InlineData("<a>")]
        [InlineData("<a></a></a>")]
        [InlineData("<a><b")]
        [InlineData("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/x\">]><a>&e;</a>")]
        [InlineData("<a><!-- never closed </a>")]
        [InlineData("< ></ >")]
        public void Malformed_xml_gives_null(string xml)
        {
            Assert.Null(TinyXml.Parse(xml));
        }

        [Fact]
        public void Deep_or_huge_documents_are_refused()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 200; i++) sb.Append("<a>");
            for (int i = 0; i < 200; i++) sb.Append("</a>");
            Assert.Null(TinyXml.Parse(sb.ToString()));
            sb.Clear();
            sb.Append("<r>");
            for (int i = 0; i < TinyXml.MaxNodes + 5; i++) sb.Append("<x/>");
            sb.Append("</r>");
            Assert.Null(TinyXml.Parse(sb.ToString()));
        }

        [Fact]
        public void Ssdp_search_and_reply_parsing()
        {
            string m = Ssdp.BuildSearch(Ssdp.GatewayTargets[0]);
            Assert.StartsWith("M-SEARCH * HTTP/1.1\r\n", m);
            Assert.Contains("HOST: 239.255.255.250:1900\r\n", m);
            Assert.Contains("MAN: \"ssdp:discover\"\r\n", m);
            Assert.Contains("ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n", m);
            Assert.EndsWith("\r\n\r\n", m);
            Assert.Equal(5, Ssdp.GatewayTargets.Length);

            var r = Ssdp.ParseReply("HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=120\r\nLocation: http://192.168.1.1:5000/rootDesc.xml\r\nst: upnp:rootdevice\r\n\r\n", T.Ip("192.168.1.1"));
            Assert.Equal("http://192.168.1.1:5000/rootDesc.xml", r.Location);
            Assert.Equal("upnp:rootdevice", r.SearchTarget);
            Assert.Null(Ssdp.ParseReply("NOTIFY * HTTP/1.1\r\nLOCATION: http://192.168.1.1/x\r\n\r\n", null));
            Assert.Null(Ssdp.ParseReply("HTTP/1.1 404 Not Found\r\nLOCATION: http://192.168.1.1/x\r\n\r\n", null));
            Assert.Null(Ssdp.ParseReply("HTTP/1.1 200 OK\r\n\r\n", null));
            Assert.Null(Ssdp.ParseReply(null, null));
        }

        /// <summary>A one-shot HTTP server on loopback that sends a canned raw reply.</summary>
        private static int Serve(byte[] raw, List<string> requests = null, bool keepOpen = false)
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            Task.Run(() =>
            {
                try
                {
                    using (var c = l.AcceptTcpClient())
                    {
                        var s = c.GetStream();
                        var buf = new byte[8192];
                        var sb = new StringBuilder();
                        while (true)
                        {
                            int n = s.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                            string t = sb.ToString();
                            int he = t.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                            if (he < 0) continue;
                            var m = System.Text.RegularExpressions.Regex.Match(t, "Content-Length: (\\d+)");
                            int need = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                            if (t.Length - he - 4 >= need) break;
                        }
                        if (requests != null) requests.Add(sb.ToString());
                        try { s.Write(raw, 0, raw.Length); s.Flush(); } catch { }
                        if (keepOpen) Thread.Sleep(3000);
                    }
                }
                catch { }
                finally { l.Stop(); }
            });
            return port;
        }

        private static byte[] A(string s) { return Encoding.ASCII.GetBytes(s); }

        [Fact]
        public void Socket_http_get_with_content_length_on_a_kept_open_connection()
        {
            var reqs = new List<string>();
            int port = Serve(A("HTTP/1.1 200 OK\r\nContent-Type: text/xml\r\nContent-Length: 5\r\n\r\nhelloEXTRA"), reqs, keepOpen: true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = new SocketHttpTransport().Send(new HttpCall { Url = new Uri("http://127.0.0.1:" + port + "/a/b?c=1"), TimeoutMs = 2500 });
            Assert.True(r.Completed, r.Error);
            Assert.Equal(200, r.Status);
            Assert.Equal("hello", r.Text);
            Assert.True(sw.ElapsedMilliseconds < 2000, "must not wait for the server to close");
            Assert.StartsWith("GET /a/b?c=1 HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n", reqs[0]);
            Assert.Contains("Connection: close\r\n", reqs[0]);
        }

        [Fact]
        public void Socket_http_post_sends_body_and_reads_chunked_reply()
        {
            var reqs = new List<string>();
            int port = Serve(A("HTTP/1.1 500 Internal Server Error\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n4;x=y\r\ndefg\r\n0\r\n\r\n"), reqs, keepOpen: true);
            var c = new HttpCall { Method = "POST", Url = new Uri("http://127.0.0.1:" + port + "/ctl"), Body = A("<x/>"), TimeoutMs = 2500 };
            c.Headers.Add(new KeyValuePair<string, string>("SOAPAction", "\"urn:x#Y\""));
            var r = new SocketHttpTransport().Send(c);
            Assert.True(r.Completed, r.Error);
            Assert.Equal(500, r.Status);
            Assert.Equal("abcdefg", r.Text);
            Assert.Contains("SOAPAction: \"urn:x#Y\"\r\n", reqs[0]);
            Assert.Contains("Content-Length: 4\r\n", reqs[0]);
            Assert.EndsWith("\r\n\r\n<x/>", reqs[0]);
        }

        [Fact]
        public void Socket_http_refuses_oversized_replies()
        {
            // Declared too large: refused from the header alone.
            int port = Serve(A("HTTP/1.1 200 OK\r\nContent-Length: 999999\r\n\r\nxxxx"));
            var r = new SocketHttpTransport().Send(new HttpCall { Url = new Uri("http://127.0.0.1:" + port + "/"), MaxBytes = 1000, TimeoutMs = 2000 });
            Assert.True(r.TooLarge);
            Assert.False(r.Completed);
            Assert.Empty(r.Body);

            // No length declared: refused once the stream passes the limit.
            var big = new byte[100000];
            for (int i = 0; i < big.Length; i++) big[i] = (byte)'x';
            var raw = new List<byte>(A("HTTP/1.1 200 OK\r\n\r\n"));
            raw.AddRange(big);
            port = Serve(raw.ToArray());
            r = new SocketHttpTransport().Send(new HttpCall { Url = new Uri("http://127.0.0.1:" + port + "/"), MaxBytes = 1000, TimeoutMs = 2000 });
            Assert.True(r.TooLarge);
        }

        [Fact]
        public void Socket_http_never_throws_and_times_out()
        {
            var t = new SocketHttpTransport();
            Assert.NotNull(t.Send(null).Error);
            Assert.NotNull(t.Send(new HttpCall { Url = new Uri("https://127.0.0.1/") }).Error);
            Assert.NotNull(t.Send(new HttpCall { Url = new Uri("http://example.invalid/") }).Error); // names are never resolved
            Assert.NotNull(t.Send(new HttpCall { Url = new Uri("http://127.0.0.1:1/"), TimeoutMs = 1500 }).Error);

            int port = Serve(A("HTTP/1.1 200 OK\r\nContent-Length: 50\r\n\r\npartial"), null, keepOpen: true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = t.Send(new HttpCall { Url = new Uri("http://127.0.0.1:" + port + "/"), TimeoutMs = 600 });
            Assert.NotNull(r.Error);
            Assert.InRange(sw.ElapsedMilliseconds, 400, 2500);

            port = Serve(A("garbage that is not http\r\n\r\n"));
            Assert.NotNull(t.Send(new HttpCall { Url = new Uri("http://127.0.0.1:" + port + "/"), TimeoutMs = 1500 }).Error);
        }
    }
}
