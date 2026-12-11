using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public sealed class LocalInterface
    {
        public string Name;
        public IPAddress Address;
        public IPAddress Mask;
        public IPAddress Gateway; // may be null
    }

    public interface INetworkInfo
    {
        /// <summary>Up, non-loopback IPv4 interfaces; those with a default gateway first. Never throws.</summary>
        List<LocalInterface> GetInterfaces();
    }

    public sealed class SystemNetworkInfo : INetworkInfo
    {
        public List<LocalInterface> GetInterfaces()
        {
            var with = new List<LocalInterface>();
            var without = new List<LocalInterface>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        var props = ni.GetIPProperties();
                        IPAddress gw = null;
                        try
                        {
                            foreach (var g in props.GatewayAddresses)
                                if (g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                    !g.Address.Equals(IPAddress.Any)) { gw = g.Address; break; }
                        }
                        catch { }
                        foreach (var ua in props.UnicastAddresses)
                        {
                            if (ua.Address == null || ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            if (IPAddress.IsLoopback(ua.Address)) continue;
                            IPAddress mask = null;
                            try { mask = ua.IPv4Mask; } catch { } // not implemented on some Mono builds
                            if (mask == null || mask.Equals(IPAddress.Any)) mask = new IPAddress(new byte[] { 255, 255, 255, 0 });
                            var li = new LocalInterface { Name = ni.Name, Address = ua.Address, Mask = mask, Gateway = gw };
                            (gw != null ? with : without).Add(li);
                        }
                    }
                    catch { }
                }
            }
            catch { }
            with.AddRange(without);
            return with;
        }
    }

    public sealed class HttpCall
    {
        public string Method = "GET";
        public Uri Url;
        public List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public byte[] Body;
        public int TimeoutMs = 3000;
        public int MaxBytes = 262144;

        public string Header(string name)
        {
            foreach (var h in Headers) if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)) return h.Value;
            return null;
        }
    }

    public sealed class HttpReply
    {
        public int Status;
        public byte[] Body = new byte[0];
        public bool TooLarge;
        public string Error; // null when a complete reply was read
        public bool Completed { get { return Error == null && !TooLarge; } }
        public string Text { get { return Encoding.UTF8.GetString(Body ?? new byte[0]); } }

        public static HttpReply Of(int status, string text)
        {
            return new HttpReply { Status = status, Body = Encoding.UTF8.GetBytes(text ?? "") };
        }
        public static HttpReply Fail(string error) { return new HttpReply { Error = error }; }
    }

    /// <summary>Plain http to an IP-literal host. Implementations never throw.</summary>
    public interface IHttpTransport
    {
        HttpReply Send(HttpCall call);
    }

    /// <summary>
    /// Minimal HTTP/1.1 client on a raw socket: IP-literal hosts only (no DNS), no redirects, no TLS,
    /// hard time and size limits. Enough for router descriptions, SOAP and the helper's local metrics page.
    /// </summary>
    public sealed class SocketHttpTransport : IHttpTransport
    {
        private const int HeaderAllowance = 16384;

        public HttpReply Send(HttpCall c)
        {
            var r = new HttpReply();
            try
            {
                IPAddress ip;
                if (c == null || c.Url == null || !c.Url.IsAbsoluteUri || c.Url.Scheme != "http" ||
                    !IPAddress.TryParse(c.Url.Host, out ip))
                {
                    r.Error = "unsupported address";
                    return r;
                }
                var sw = Stopwatch.StartNew();
                using (var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
                {
                    var ar = s.BeginConnect(new IPEndPoint(ip, c.Url.Port), null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(c.TimeoutMs)) { r.Error = "connect timeout"; return r; }
                    s.EndConnect(ar);
                    s.NoDelay = true;

                    var head = new StringBuilder();
                    head.Append(c.Method).Append(' ').Append(c.Url.PathAndQuery).Append(" HTTP/1.1\r\n");
                    head.Append("Host: ").Append(c.Url.Host).Append(':').Append(c.Url.Port).Append("\r\n");
                    foreach (var h in c.Headers) head.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
                    if (c.Body != null) head.Append("Content-Length: ").Append(c.Body.Length).Append("\r\n");
                    head.Append("Connection: close\r\n\r\n");
                    byte[] hb = Encoding.ASCII.GetBytes(head.ToString());
                    byte[] all = hb;
                    if (c.Body != null && c.Body.Length > 0)
                    {
                        all = new byte[hb.Length + c.Body.Length];
                        Buffer.BlockCopy(hb, 0, all, 0, hb.Length);
                        Buffer.BlockCopy(c.Body, 0, all, hb.Length, c.Body.Length);
                    }
                    s.SendTimeout = Math.Max(1, c.TimeoutMs - (int)sw.ElapsedMilliseconds);
                    s.Send(all);

                    var ms = new MemoryStream();
                    var buf = new byte[8192];
                    int headerEnd = -1;
                    long contentLength = -1;
                    bool chunked = false;
                    while (true)
                    {
                        int left = c.TimeoutMs - (int)sw.ElapsedMilliseconds;
                        if (left <= 0) { r.Error = "timeout"; return r; }
                        s.ReceiveTimeout = left;
                        int got = s.Receive(buf);
                        if (got <= 0) break;
                        ms.Write(buf, 0, got);
                        if (ms.Length > (long)c.MaxBytes + HeaderAllowance) { r.TooLarge = true; return r; }
                        if (headerEnd < 0)
                        {
                            headerEnd = IndexOf(ms.GetBuffer(), (int)ms.Length, CrLfCrLf);
                            if (headerEnd < 0)
                            {
                                if (ms.Length > HeaderAllowance) { r.Error = "bad reply"; return r; }
                                continue;
                            }
                            string hs = Encoding.ASCII.GetString(ms.GetBuffer(), 0, headerEnd);
                            string[] lines = hs.Split(new[] { "\r\n" }, StringSplitOptions.None);
                            string[] st = lines[0].Split(' ');
                            if (st.Length < 2 || !st[0].StartsWith("HTTP/", StringComparison.Ordinal) ||
                                !int.TryParse(st[1], out r.Status)) { r.Error = "bad reply"; return r; }
                            for (int i = 1; i < lines.Length; i++)
                            {
                                int colon = lines[i].IndexOf(':');
                                if (colon <= 0) continue;
                                string k = lines[i].Substring(0, colon).Trim();
                                string v = lines[i].Substring(colon + 1).Trim();
                                if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (!long.TryParse(v, out contentLength) || contentLength < 0) { r.Error = "bad reply"; return r; }
                                }
                                else if (k.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
                                         v.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) chunked = true;
                            }
                            if (!chunked && contentLength > c.MaxBytes) { r.TooLarge = true; return r; }
                        }
                        long bodyLen = ms.Length - (headerEnd + 4);
                        if (!chunked && contentLength >= 0 && bodyLen >= contentLength) break;
                        if (chunked && ChunksFinished(ms.GetBuffer(), headerEnd + 4, (int)ms.Length)) break;
                    }
                    if (headerEnd < 0) { r.Error = "bad reply"; return r; }
                    int start = headerEnd + 4;
                    int len = (int)ms.Length - start;
                    if (!chunked && contentLength >= 0)
                    {
                        if (len < contentLength) { r.Error = "short reply"; return r; }
                        len = (int)contentLength;
                    }
                    var body = new byte[len];
                    Buffer.BlockCopy(ms.GetBuffer(), start, body, 0, len);
                    if (chunked)
                    {
                        body = Dechunk(body);
                        if (body == null) { r.Error = "bad reply"; return r; }
                    }
                    if (body.Length > c.MaxBytes) { r.TooLarge = true; return r; }
                    r.Body = body;
                }
            }
            catch (Exception e)
            {
                r.Error = e.GetType().Name;
                r.Body = new byte[0];
            }
            return r;
        }

        private static readonly byte[] CrLfCrLf = { 13, 10, 13, 10 };

        private static int IndexOf(byte[] hay, int length, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private static bool ChunksFinished(byte[] b, int start, int end)
        {
            int n = end - start;
            if (n == 5) return b[start] == '0' && b[start + 1] == 13 && b[start + 2] == 10 && b[start + 3] == 13 && b[start + 4] == 10;
            if (n < 7) return false;
            return b[end - 7] == 13 && b[end - 6] == 10 && b[end - 5] == '0' &&
                   b[end - 4] == 13 && b[end - 3] == 10 && b[end - 2] == 13 && b[end - 1] == 10;
        }

        private static byte[] Dechunk(byte[] b)
        {
            var o = new MemoryStream();
            int i = 0;
            while (i < b.Length)
            {
                int e = i;
                while (e + 1 < b.Length && !(b[e] == 13 && b[e + 1] == 10)) e++;
                if (e + 1 >= b.Length) return null;
                string line = Encoding.ASCII.GetString(b, i, e - i);
                int semi = line.IndexOf(';');
                if (semi >= 0) line = line.Substring(0, semi);
                int size;
                if (!int.TryParse(line.Trim(), System.Globalization.NumberStyles.AllowHexSpecifier,
                        System.Globalization.CultureInfo.InvariantCulture, out size) || size < 0) return null;
                i = e + 2;
                if (size == 0) break;
                if (i + size > b.Length) return null;
                o.Write(b, i, size);
                i += size + 2;
            }
            return o.ToArray();
        }
    }
}
