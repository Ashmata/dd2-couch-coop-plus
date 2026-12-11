using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>"Same Wi-Fi" off: the home address is refused, this PC and the internet allow-list keep working.</summary>
    public class HomeNetworkSwitchTests : IDisposable
    {
        private readonly MiniServer _server;

        public HomeNetworkSwitchTests()
        {
            _server = new MiniServer(Encoding.UTF8.GetBytes("<html>page</html>"), s => { });
            _server.Start(0);
        }

        public void Dispose() { _server.Stop(); }

        private int Get(IPAddress to, string host)
        {
            using (var c = new TcpClient())
            {
                c.Connect(to, _server.Port);
                c.ReceiveTimeout = 5000;
                var s = c.GetStream();
                byte[] req = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
                s.Write(req, 0, req.Length);
                var buf = new byte[12];
                int got = 0, n;
                while (got < 12 && (n = s.Read(buf, got, 12 - got)) > 0) got += n;
                string head = Encoding.ASCII.GetString(buf, 0, got);
                return head.StartsWith("HTTP/1.1 ") ? int.Parse(head.Substring(9, 3)) : 0;
            }
        }

        /// <summary>A home-network address of this machine, or null if it has none (then that half is not testable here).</summary>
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
        public void Switched_off_this_pc_and_the_internet_list_still_work()
        {
            _server.AllowHomeNetwork = false;
            Assert.Equal(200, Get(IPAddress.Loopback, "127.0.0.1:" + _server.Port));
            Assert.Equal(200, Get(IPAddress.Loopback, "localhost:" + _server.Port));
            _server.SetRemoteAllowList(new[] { "relay.example" }, new[] { "https://relay.example" });
            Assert.Equal(200, Get(IPAddress.Loopback, "relay.example"));
        }

        [Fact]
        public void Switched_off_the_home_address_is_refused_and_back_on_it_works()
        {
            IPAddress home = HomeAddress();
            if (home == null) return; // no home network on this machine
            string host = home + ":" + _server.Port;
            Assert.Equal(200, Get(home, host));
            _server.AllowHomeNetwork = false;
            Assert.NotEqual(200, Get(home, host));
            _server.AllowHomeNetwork = true;
            Assert.Equal(200, Get(home, host));
        }
    }
}
