using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>STUN binding request (RFC 5389) over UDP: just enough to learn our public IPv4 address.</summary>
    public static class Stun
    {
        public const uint MagicCookie = 0x2112A442;
        private const int AttrMappedAddress = 0x0001;
        private const int AttrXorMappedAddress = 0x0020;

        public static byte[] NewTransactionId()
        {
            var id = new byte[12];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(id);
            return id;
        }

        public static byte[] BuildBindingRequest(byte[] transactionId)
        {
            var b = new byte[20];
            b[0] = 0x00; b[1] = 0x01;            // Binding Request
            b[2] = 0; b[3] = 0;                  // no attributes
            b[4] = 0x21; b[5] = 0x12; b[6] = 0xA4; b[7] = 0x42;
            Buffer.BlockCopy(transactionId, 0, b, 8, 12);
            return b;
        }

        /// <summary>Returns the mapped IPv4 address/port from a Binding Success Response matching our transaction, else false.</summary>
        public static bool TryParseBindingResponse(byte[] r, int length, byte[] transactionId, out IPAddress address, out int port)
        {
            address = null; port = 0;
            if (r == null || length < 20 || length > r.Length) return false;
            if (r[0] != 0x01 || r[1] != 0x01) return false; // Binding Success Response
            int bodyLen = (r[2] << 8) | r[3];
            if ((bodyLen & 3) != 0 || 20 + bodyLen > length) return false;
            if (r[4] != 0x21 || r[5] != 0x12 || r[6] != 0xA4 || r[7] != 0x42) return false;
            for (int i = 0; i < 12; i++) if (r[8 + i] != transactionId[i]) return false;

            IPAddress plain = null; int plainPort = 0;
            int p = 20, end = 20 + bodyLen;
            while (p + 4 <= end)
            {
                int type = (r[p] << 8) | r[p + 1];
                int len = (r[p + 2] << 8) | r[p + 3];
                int v = p + 4;
                if (v + len > end) return false;
                if ((type == AttrXorMappedAddress || type == AttrMappedAddress) && len >= 8 && r[v + 1] == 0x01)
                {
                    int pt = (r[v + 2] << 8) | r[v + 3];
                    var a = new[] { r[v + 4], r[v + 5], r[v + 6], r[v + 7] };
                    if (type == AttrXorMappedAddress)
                    {
                        pt ^= 0x2112;
                        a[0] ^= 0x21; a[1] ^= 0x12; a[2] ^= 0xA4; a[3] ^= 0x42;
                        address = new IPAddress(a);
                        port = pt;
                        return true; // preferred form
                    }
                    plain = new IPAddress(a);
                    plainPort = pt;
                }
                p = v + ((len + 3) & ~3);
            }
            if (plain == null) return false;
            address = plain; port = plainPort;
            return true;
        }

        /// <summary>One query to one server ("host" may be a name or an IPv4 literal). Null on any failure. Never throws.</summary>
        public static IPAddress Query(string host, int port, int timeoutMs, CancellationToken ct)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                IPAddress target;
                if (!IPAddress.TryParse(host, out target))
                {
                    // Dns has no timeout of its own: run it aside and stop waiting when our time is up.
                    var dns = Task.Run(() => Dns.GetHostAddresses(host));
                    try { if (!dns.Wait(timeoutMs, ct)) return null; } catch { return null; }
                    target = null;
                    foreach (var a in dns.Result) if (a.AddressFamily == AddressFamily.InterNetwork) { target = a; break; }
                    if (target == null) return null;
                }
                if (target.AddressFamily != AddressFamily.InterNetwork) return null;
                byte[] id = NewTransactionId();
                byte[] req = BuildBindingRequest(id);
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Bind(new IPEndPoint(IPAddress.Any, 0));
                    var ep = new IPEndPoint(target, port);
                    var buf = new byte[1024];
                    int wait = 500;
                    while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < timeoutMs)
                    {
                        s.SendTo(req, ep);
                        long until = Math.Min(timeoutMs, sw.ElapsedMilliseconds + wait);
                        while (!ct.IsCancellationRequested)
                        {
                            int left = (int)(until - sw.ElapsedMilliseconds);
                            if (left <= 0) break;
                            if (!s.Poll(Math.Min(left, 200) * 1000, SelectMode.SelectRead)) continue;
                            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            int got;
                            try { got = s.ReceiveFrom(buf, ref from); }
                            catch (SocketException) { break; }
                            IPAddress mapped; int mport;
                            if (TryParseBindingResponse(buf, got, id, out mapped, out mport)) return mapped;
                        }
                        wait *= 2;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
