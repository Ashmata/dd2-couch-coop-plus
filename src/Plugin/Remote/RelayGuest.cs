using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>One guest from the relay, connected to our own web server on this PC: a very small WebSocket client.</summary>
    internal sealed class RelayGuest
    {
        private const int Most = 1024 * 1024;
        private readonly int _port;
        private readonly string _host, _kid, _from;
        private readonly Action<string> _text;
        private readonly Action<int> _gone;
        private readonly TcpClient _tcp = new TcpClient(AddressFamily.InterNetwork);
        private readonly object _send = new object();
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim();

        public RelayGuest(int port, string host, string kid, string from, Action<string> text, Action<int> gone)
        {
            IPAddress ip;
            _port = port; _host = host; _kid = kid; _text = text; _gone = gone;
            _from = IPAddress.TryParse(from, out ip) ? ip.ToString() : null;
        }

        public void Start() { new Thread(Run) { IsBackground = true, Name = "dd2ss-relay-guest" }.Start(); }

        public void Close()
        {
            try { _tcp.Close(); } catch (Exception) { }
            _ready.Set();
        }

        private void Run()
        {
            int code = 1011;
            try
            {
                _tcp.NoDelay = true;
                _tcp.SendTimeout = 5000;
                _tcp.Connect(IPAddress.Loopback, _port);
                Stream s = _tcp.GetStream();
                // Named and marked like any forwarded guest, so the server knows they come from the internet.
                Write(s, "GET /ws?kid=" + _kid + " HTTP/1.1\r\nHost: " + _host + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                    + "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: ZGQyLWNvdWNoLWRvb3ItMQ==\r\n"
                    + (_from == null ? "" : "CF-Connecting-IP: " + _from + "\r\n") + "\r\n");
                string head = Head(s);
                if (head.StartsWith("HTTP/1.1 403", StringComparison.Ordinal)) code = 1008; // an old link: the page says so
                if (!head.StartsWith("HTTP/1.1 101", StringComparison.Ordinal)) return;
                _ready.Set();
                var message = new MemoryStream();
                while (true)
                {
                    byte[] h = Exactly(s, 2);
                    long n = h[1] & 127;
                    if (n >= 126)
                    {
                        byte[] size = Exactly(s, n == 126 ? 2 : 8);
                        n = 0;
                        foreach (byte b in size) n = n << 8 | b;
                    }
                    if (n < 0 || n + message.Length > Most) return;
                    byte[] body = Exactly(s, (int)n);
                    int op = h[0] & 15;
                    if (op == 8) { code = n >= 2 ? body[0] << 8 | body[1] : 1000; return; }
                    if (op == 9) { Frame(10, body); continue; }
                    if (op > 2) continue;
                    message.Write(body, 0, body.Length);
                    if ((h[0] & 128) == 0) continue;
                    _text(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    message.SetLength(0);
                }
            }
            catch (Exception) { }
            finally
            {
                Close();
                _gone(code);
            }
        }

        public void Send(string text)
        {
            try
            {
                if (_ready.Wait(3000)) Frame(1, Encoding.UTF8.GetBytes(text));
            }
            catch (Exception) { Close(); }
        }

        /// <summary>A client must mark its frames as masked; on this PC an all-zero mask is enough.</summary>
        private void Frame(int op, byte[] body)
        {
            if (body.Length > 65535) throw new InvalidDataException();
            int head = body.Length < 126 ? 2 : 4;
            var f = new byte[head + 4 + body.Length];
            f[0] = (byte)(128 | op);
            f[1] = (byte)(128 | (head == 2 ? body.Length : 126));
            if (head == 4) { f[2] = (byte)(body.Length >> 8); f[3] = (byte)body.Length; }
            Buffer.BlockCopy(body, 0, f, head + 4, body.Length);
            lock (_send) _tcp.GetStream().Write(f, 0, f.Length);
        }

        /// <summary>One picture from our own server, or null. The server itself refuses anything but /icon/name/name.png.</summary>
        public static byte[] Picture(int port, string path)
        {
            if (!path.StartsWith("/icon/", StringComparison.Ordinal) || path.IndexOfAny(new[] { ' ', '\r', '\n' }) >= 0) return null;
            using (var tcp = new TcpClient(AddressFamily.InterNetwork))
            {
                tcp.ReceiveTimeout = tcp.SendTimeout = 5000;
                tcp.Connect(IPAddress.Loopback, port);
                Stream s = tcp.GetStream();
                Write(s, "GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n\r\n");
                string head = Head(s);
                if (!head.StartsWith("HTTP/1.1 200", StringComparison.Ordinal)) return null;
                foreach (string line in head.Split('\n'))
                {
                    int n;
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        return int.TryParse(line.Substring(15).Trim(), out n) && n >= 0 && n <= Most ? Exactly(s, n) : null;
                }
                return null;
            }
        }

        private static void Write(Stream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        /// <summary>Everything up to and including the blank line.</summary>
        private static string Head(Stream s)
        {
            var sb = new StringBuilder();
            while (sb.Length < 8192)
            {
                int c = s.ReadByte();
                if (c < 0) break;
                sb.Append((char)c);
                if (c == '\n' && sb.Length > 3 && sb[sb.Length - 3] == '\n') break;
            }
            return sb.ToString();
        }

        private static byte[] Exactly(Stream s, int n)
        {
            var b = new byte[n];
            for (int at = 0; at < n;)
            {
                int got = s.Read(b, at, n - at);
                if (got <= 0) throw new EndOfStreamException();
                at += got;
            }
            return b;
        }
    }
}
