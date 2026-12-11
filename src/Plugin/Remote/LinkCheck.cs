using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>
    /// Waits until a fresh tunnel address really answers. First the address must exist: that is asked of the domain's own
    /// name servers, because asking the home router too early makes it remember "no such address" for a minute, for the
    /// phones too. Then the link itself is opened twice. Any answer that is not a gateway error (5xx) came through the
    /// tunnel: our server refuses the name until remote play is on, and that is answer enough.
    /// </summary>
    public sealed class LinkCheck
    {
        private const int MostMs = 45000, BlindMs = 12000;
        private static readonly string[] NameServers = { "kevin.ns.cloudflare.com", "marjory.ns.cloudflare.com" }; // trycloudflare.com's own
        private readonly Action<string> _log;

        public LinkCheck(Action<string> log) { _log = log ?? (s => { }); }

        /// <summary>Blocking; call off the main thread. False = it could not be confirmed in time.</summary>
        public bool Wait(string host, CancellationToken ct)
        {
            int start = Environment.TickCount, good = 0;
            bool named = false;
            string last = "";
            for (int n = 0; !ct.IsCancellationRequested && unchecked(Environment.TickCount - start) < MostMs; n++)
            {
                if (n > 0 && ct.WaitHandle.WaitOne(600)) return false;
                int took = unchecked(Environment.TickCount - start);
                if (!named)
                {
                    bool? there = Exists(host, NameServers[n % NameServers.Length]);
                    if (there != true && (there == false || took < BlindMs)) { last = there == false ? "not in DNS yet" : "name server did not answer"; continue; }
                    named = true; // or nobody can tell us here: after a while, just try
                }
                int status = Open(host, out last);
                good = status > 0 && status < 500 ? good + 1 : 0;
                if (good < 2) continue;
                _log("link tested: it answers, " + unchecked(Environment.TickCount - start) / 100 / 10.0 + " s after the tunnel connected");
                return true;
            }
            if (!ct.IsCancellationRequested) _log("link could not be tested: " + last);
            return false;
        }

        private static int Open(string host, out string said)
        {
            try
            {
#pragma warning disable SYSLIB0014 // what net472 / Unity Mono offer without extra references
                var req = (HttpWebRequest)WebRequest.Create("https://" + host + "/health");
#pragma warning restore SYSLIB0014
                req.Timeout = req.ReadWriteTimeout = 5000;
                req.AllowAutoRedirect = false;
                req.KeepAlive = false;
                using (var r = (HttpWebResponse)req.GetResponse()) { said = "HTTP " + (int)r.StatusCode; return (int)r.StatusCode; }
            }
            catch (WebException e)
            {
                using (var r = e.Response as HttpWebResponse)
                {
                    said = r == null ? e.Status.ToString() : "HTTP " + (int)r.StatusCode;
                    return r == null ? 0 : (int)r.StatusCode;
                }
            }
            catch (Exception e) { said = e.GetType().Name; return 0; }
        }

        /// <summary>One plain DNS question for an IPv4 address. Null = no usable answer.</summary>
        private static bool? Exists(string host, string server)
        {
            try
            {
                IPAddress to = Array.Find(Dns.GetHostAddresses(server), a => a.AddressFamily == AddressFamily.InterNetwork);
                if (to == null) return null;
                byte[] q = Question(host, (ushort)new Random().Next(1, 65535));
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.ReceiveTimeout = 2000;
                    s.Connect(new IPEndPoint(to, 53));
                    s.Send(q);
                    var r = new byte[1500];
                    return Answer(q, r, s.Receive(r));
                }
            }
            catch (Exception) { return null; }
        }

        public static byte[] Question(string host, ushort id)
        {
            var q = new byte[host.Length + 18];
            q[0] = (byte)(id >> 8); q[1] = (byte)id; q[5] = 1;
            int at = 12;
            foreach (string part in host.Split('.'))
            {
                q[at++] = (byte)part.Length;
                foreach (char c in part) q[at++] = (byte)c;
            }
            q[at + 2] = 1; q[at + 4] = 1; // the root's empty name, then type A, class IN
            return q;
        }

        /// <summary>true = it has an address, false = it does not (yet), null = not an answer to this question.</summary>
        public static bool? Answer(byte[] q, byte[] r, int n)
        {
            if (n < 12 || r[0] != q[0] || r[1] != q[1] || (r[2] & 0x80) == 0) return null;
            int code = r[3] & 15;
            if (code == 3) return false;
            return code == 0 ? (r[6] | r[7]) != 0 : (bool?)null;
        }
    }
}
