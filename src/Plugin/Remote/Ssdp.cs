using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public sealed class SsdpReply
    {
        public IPAddress From;
        public string Location;
        public string SearchTarget;
    }

    public interface ISsdpTransport
    {
        /// <summary>Sends M-SEARCH for each target from the given local address and collects replies for waitMs. Never throws.</summary>
        List<SsdpReply> Search(IPAddress localAddress, string[] searchTargets, int waitMs, CancellationToken ct);
    }

    public static class Ssdp
    {
        public static readonly string[] GatewayTargets =
        {
            "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
            "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
            "urn:schemas-upnp-org:service:WANIPConnection:1",
            "urn:schemas-upnp-org:service:WANIPConnection:2",
            "urn:schemas-upnp-org:service:WANPPPConnection:1"
        };

        public static string BuildSearch(string target)
        {
            return "M-SEARCH * HTTP/1.1\r\n" +
                   "HOST: 239.255.255.250:1900\r\n" +
                   "MAN: \"ssdp:discover\"\r\n" +
                   "MX: 2\r\n" +
                   "ST: " + target + "\r\n\r\n";
        }

        /// <summary>Returns null unless this is a 200 reply carrying a LOCATION header.</summary>
        public static SsdpReply ParseReply(string text, IPAddress from)
        {
            if (text == null || text.Length > 4096) return null;
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;
            string[] st = lines[0].Trim().Split(' ');
            if (st.Length < 2 || !st[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase) || st[1] != "200") return null;
            var r = new SsdpReply { From = from };
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c <= 0) continue;
                string k = lines[i].Substring(0, c).Trim();
                string v = lines[i].Substring(c + 1).Trim();
                if (k.Equals("LOCATION", StringComparison.OrdinalIgnoreCase)) r.Location = v;
                else if (k.Equals("ST", StringComparison.OrdinalIgnoreCase)) r.SearchTarget = v;
            }
            return string.IsNullOrEmpty(r.Location) ? null : r;
        }
    }

    public sealed class UdpSsdpTransport : ISsdpTransport
    {
        public List<SsdpReply> Search(IPAddress localAddress, string[] searchTargets, int waitMs, CancellationToken ct)
        {
            var found = new List<SsdpReply>();
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Bind(new IPEndPoint(localAddress, 0));
                    try { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2); } catch { }
                    try { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localAddress.GetAddressBytes()); } catch { }
                    var group = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                    for (int round = 0; round < 2; round++)
                        foreach (string t in searchTargets)
                        {
                            byte[] b = Encoding.ASCII.GetBytes(Ssdp.BuildSearch(t));
                            try { s.SendTo(b, group); } catch { }
                        }
                    var sw = Stopwatch.StartNew();
                    var buf = new byte[4096];
                    while (!ct.IsCancellationRequested)
                    {
                        int left = waitMs - (int)sw.ElapsedMilliseconds;
                        if (left <= 0) break;
                        // Short slices so cancellation is noticed promptly.
                        if (!s.Poll(Math.Min(left, 200) * 1000, SelectMode.SelectRead)) continue;
                        EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                        int got;
                        try { got = s.ReceiveFrom(buf, ref ep); }
                        catch (SocketException) { continue; }
                        var from = ((IPEndPoint)ep).Address;
                        var r = Ssdp.ParseReply(Encoding.ASCII.GetString(buf, 0, got), from);
                        if (r != null && found.Count < 32) found.Add(r);
                    }
                }
            }
            catch { }
            return found;
        }
    }
}
