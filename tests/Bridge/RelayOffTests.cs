using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// dd2-63: same-Wi-Fi play does not need the relay. The real web server and the real relay line, with the relay
    /// address pointing at a port where nobody answers: the page, new connections and open connections keep working.
    /// </summary>
    public class RelayOffTests : IDisposable
    {
        private const string Kid = "AAAAAAAAAAA";
        private readonly MiniServer _server;
        private readonly List<string> _log = new List<string>();
        private readonly List<int> _opened = new List<int>(), _closed = new List<int>();

        public RelayOffTests()
        {
            _server = new MiniServer(Encoding.UTF8.GetBytes("<html>page</html>"), s => { lock (_log) _log.Add(s); });
            _server.KnownKeyId = k => k == Kid;
            _server.OnClientOpened += c => { lock (_opened) _opened.Add(c.Id); };
            _server.OnClientClosed += id => { lock (_closed) _closed.Add(id); };
            _server.Start(0);
        }

        public void Dispose() { _server.Stop(); }

        private static int DeadPort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;   // nobody listens here now
        }

        private string Head(TcpClient c, string request)
        {
            var s = c.GetStream();
            byte[] req = Encoding.ASCII.GetBytes(request);
            s.Write(req, 0, req.Length);
            var sb = new StringBuilder();
            while (sb.Length < 4096)
            {
                int b = s.ReadByte();
                if (b < 0) break;
                sb.Append((char)b);
                if (sb.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) break;
            }
            return sb.ToString();
        }

        private TcpClient Socket(out string head)
        {
            var c = new TcpClient();
            c.Connect(IPAddress.Loopback, _server.Port);
            c.ReceiveTimeout = 5000;
            head = Head(c, "GET /ws?kid=" + Kid + " HTTP/1.1\r\nHost: 127.0.0.1:" + _server.Port + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                + "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n\r\n");
            return c;
        }

        private int Page()
        {
            using (var c = new TcpClient())
            {
                c.Connect(IPAddress.Loopback, _server.Port);
                c.ReceiveTimeout = 5000;
                string head = Head(c, "GET / HTTP/1.1\r\nHost: 127.0.0.1:" + _server.Port + "\r\n\r\n");
                return head.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) ? int.Parse(head.Substring(9, 3)) : 0;
            }
        }

        [Fact]
        public void An_unreachable_relay_leaves_the_page_and_home_connections_alone()
        {
            var relayLog = new List<string>();
            string url = "http://127.0.0.1:" + DeadPort() + "/";
            var relay = new RelayLink(url, RelayLink.NewSecret(), _server.Port, "0123456789abcdef", () => Kid, s => { lock (relayLog) relayLog.Add(s); });
            _server.SetRemoteAllowList(new[] { relay.Host }, new[] { relay.Origin });   // as the bridge does once the relay is on

            string head;
            using (TcpClient before = Socket(out head))   // a phone that was already playing
            {
                Assert.StartsWith("HTTP/1.1 101", head);
                var cts = new CancellationTokenSource();
                var run = new Thread(() => relay.Run(cts.Token)) { IsBackground = true };
                run.Start();
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 8000) { lock (relayLog) if (relayLog.Count >= 2) break; Thread.Sleep(50); }
                lock (relayLog) Assert.True(relayLog.Count >= 2, "the relay line should have tried at least twice: " + string.Join(" | ", relayLog));
                Assert.False(relay.Linked);
                Assert.Null(relay.Fatal);   // it keeps trying: the relay may come back

                Assert.Equal(200, Page());
                using (TcpClient after = Socket(out head))   // a phone that joins now
                {
                    Assert.StartsWith("HTTP/1.1 101", head);
                    Thread.Sleep(200);
                    lock (_closed) Assert.Empty(_closed);   // nobody was dropped because of the relay
                    lock (_opened) Assert.Equal(2, _opened.Count);
                }

                cts.Cancel();
                Assert.True(run.Join(5000), "switching the relay off returns promptly");
                Assert.Equal(200, Page());
            }
        }

        [Fact]
        public void A_relay_address_that_is_not_a_relay_is_just_one_more_try_and_home_play_goes_on()
        {
            // Something answers on the port, but it is not a relay (a router page, a captive portal...).
            var junk = new TcpListener(IPAddress.Loopback, 0);
            junk.Start();
            int port = ((IPEndPoint)junk.LocalEndpoint).Port;
            var stop = false;
            var t = new Thread(() =>
            {
                while (!stop)
                {
                    try
                    {
                        using (var c = junk.AcceptTcpClient())
                        {
                            var s = c.GetStream();
                            var b = new byte[1024];
                            s.Read(b, 0, b.Length);
                            byte[] r = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nhi");
                            s.Write(r, 0, r.Length);
                        }
                    }
                    catch (Exception) { }
                }
            }) { IsBackground = true };
            t.Start();
            var relayLog = new List<string>();
            var relay = new RelayLink("http://127.0.0.1:" + port + "/", RelayLink.NewSecret(), _server.Port, "0123456789abcdef", () => Kid, s => { lock (relayLog) relayLog.Add(s); });
            var cts = new CancellationTokenSource();
            var run = new Thread(() => relay.Run(cts.Token)) { IsBackground = true };
            run.Start();
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 8000) { lock (relayLog) if (relayLog.Count >= 1) break; Thread.Sleep(50); }
                Assert.False(relay.Linked);
                Assert.Null(relay.Fatal);
                string head;
                using (Socket(out head)) Assert.StartsWith("HTTP/1.1 101", head);
                Assert.Equal(200, Page());
            }
            finally
            {
                cts.Cancel();
                stop = true;
                junk.Stop();
                run.Join(5000);
            }
        }
    }
}
