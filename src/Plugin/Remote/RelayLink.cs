using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>
    /// The mod's line to the relay (relay/README.md). It calls out, so no router settings are needed. For every guest at
    /// the relay it opens a connection to our own web server on this PC and passes the sealed messages along unread.
    /// </summary>
    public sealed class RelayLink
    {
        public const string Replaced = "Remote play was started a second time. Try again.";
        public const string UnknownVersion = "The relay does not know this version of the mod yet. Update the mod (F8 shows updates). If it is already the newest, try again later or pick another way under Players & Settings.";
        public const string UpdateMod = "This version of the mod is too old to play over the internet. Install the newest one.";
        /// <summary>How the mod talks to the relay. The relay lists the numbers it still understands (VERSIONS in relay/src/relay.js).</summary>
        public const int Protocol = 1;
        private const int StillThereMs = 12000, DeadMs = 30000, MaxFrame = 1024 * 1024, MaxGuests = 12;
        private static readonly Regex KeyName = new Regex(@"^[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant);
        private static int s_starts;
        private readonly int _start = Interlocked.Increment(ref s_starts); // the relay keeps the newest start
        private readonly string _url, _secret, _page;
        private readonly Func<string> _keyId;
        private readonly int _port;
        private readonly Action<string> _log;
        private volatile Line _line;
        private volatile string _fatal, _last = "";
        private readonly TypedCodeDesk _codes;

        /// <param name="secret">From <see cref="NewSecret"/>, one per game launch: an old link then leads nowhere.</param>
        /// <param name="keyId">The public name of the current link key. The relay turns away links with another one.</param>
        public RelayLink(string url, string secret, int localPort, string pageId, Func<string> keyId, Action<string> log)
        {
            _url = url; _secret = secret; _port = localPort; _page = pageId; _keyId = keyId; _log = log ?? (s => { });
            _codes = new TypedCodeDesk(RoomOf(secret), () => { var k = LinkKeyText; return k == null ? null : k(); },
                text => { var l = _line; if (l != null && l.Open) l.Send(text); }, _log);
        }

        /// <summary>The current link key as written after "#k=". Needed for typed codes (docs/typed-code.md); null = no typed codes.</summary>
        public Func<string> LinkKeyText { get; set; }

        /// <summary>Typed codes: the host asks for one with Codes.Ask(); the panel shows Codes.Code.</summary>
        public TypedCodeDesk Codes { get { return _codes; } }

        public bool Linked { get { var l = _line; return l != null && l.Open; } }
        /// <summary>Set when trying again cannot help.</summary>
        public string Fatal { get { return _fatal; } }
        public string LastProblem { get { return _last; } }
        public string Host { get { return new Uri(_url).Authority; } }
        public string Origin { get { return new Uri(_url).GetLeftPart(UriPartial.Authority); } }
        public string BaseUrl { get { return Origin + "/g/" + RoomOf(_secret) + "/"; } }

        /// <summary>"https://name/" or, for testing at home, "http://home-address:port/". Null = not usable.</summary>
        public static string CleanUrl(string text)
        {
            Uri u;
            IPAddress ip;
            if (string.IsNullOrEmpty(text) || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out u)) return null;
            if (u.UserInfo != "" || u.AbsolutePath != "/" || u.Query != "" || u.Fragment != "") return null;
            bool home = u.Scheme == "http" && (u.IsLoopback || IPAddress.TryParse(u.Host, out ip) && AddressClassifier.Classify(ip) == AddressClass.PrivateRange);
            return u.Scheme == "https" || home ? u.GetLeftPart(UriPartial.Authority) + "/" : null;
        }

        /// <summary>Tells the relay which controller page belongs to this mod. Same rule as relay/build.py.</summary>
        public static string PageId(byte[] page)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(page), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>The room's name: a fingerprint of the secret. Same rule as roomOf in relay/src/relay.js.</summary>
        public static string RoomOf(string secret)
        {
            byte[] hash;
            using (var sha = SHA256.Create()) hash = sha.ComputeHash(Encoding.UTF8.GetBytes("dd2-relay-room:" + secret));
            var sb = new StringBuilder();
            for (int bit = 0; sb.Length < 16; bit += 5)
            {
                int two = hash[bit / 8] << 8 | hash[bit / 8 + 1];
                sb.Append("abcdefghijklmnopqrstuvwxyz234567"[two >> (11 - bit % 8) & 31]);
            }
            return sb.ToString();
        }

        public static string NewSecret()
        {
            var b = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Keeps the line open until told to stop. Run on its own thread.</summary>
        public void Run(CancellationToken ct)
        {
            int wait = 1000;
            while (!ct.IsCancellationRequested && _fatal == null)
            {
                var line = new Line(this);
                _line = line;
                try
                {
                    using (ct.Register(line.Abort))
                    {
                        line.Connect();
                        line.Pump();
                    }
                }
                catch (Exception e)
                {
                    if (!line.Ended) _last = Plain(e);
                }
                if (line.Open) wait = 1000;
                line.Close();
                _codes.LineLost();
                if (ct.IsCancellationRequested) break;
                _log("no line to the relay: " + _last);
                if (_fatal != null || ct.WaitHandle.WaitOne(wait)) break;
                wait = Math.Min(wait * 2, 15000);
            }
            _line = null;
        }

        private static string Plain(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            return e.GetType().Name + " " + e.Message;
        }

        private struct Parcel { public byte[] Body; public bool Picture; }

        /// <summary>One connection to the relay and everything that hangs on it.</summary>
        private sealed class Line
        {
            private readonly RelayLink _o;
            private readonly ClientWebSocket _ws = new ClientWebSocket();
            private readonly CancellationTokenSource _end = new CancellationTokenSource();
            private readonly ConcurrentDictionary<string, RelayGuest> _guests = new ConcurrentDictionary<string, RelayGuest>();
            private readonly BlockingCollection<Parcel> _out = new BlockingCollection<Parcel>(512);
            private readonly SemaphoreSlim _pictures = new SemaphoreSlim(6);
            private volatile int _heard = Environment.TickCount;
            private string _told;
            public volatile bool Open, Ended;

            public Line(RelayLink o) { _o = o; }

            public void Connect()
            {
                _ws.Options.SetRequestHeader("Authorization", "Bearer " + _o._secret);
                var u = new Uri(_o._url);
                var to = new Uri((u.Scheme == "https" ? "wss://" : "ws://") + u.Authority + "/host?page=" + _o._page + "&v=" + Protocol + "&n=" + _o._start + "&kid=" + (_told = _o._keyId()));
                if (!_ws.ConnectAsync(to, _end.Token).Wait(10000)) throw new TimeoutException("the relay did not answer");
                _heard = Environment.TickCount;
                Send("p"); // the answer proves that the relay took us in
                new Thread(Writer) { IsBackground = true, Name = "dd2ss-relay-out" }.Start();
            }

            /// <summary>Reads until the line ends.</summary>
            public void Pump()
            {
                var buf = new byte[16 * 1024];
                var whole = new MemoryStream();
                while (true)
                {
                    WebSocketReceiveResult r = _ws.ReceiveAsync(new ArraySegment<byte>(buf), _end.Token).Result;
                    _heard = Environment.TickCount;
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        int code = r.CloseStatus.HasValue ? (int)r.CloseStatus.Value : 0;
                        _o._last = "the relay closed it (" + code + ")";
                        if (code == 4000) _o._fatal = Replaced;
                        if (code == 4426) _o._fatal = UnknownVersion;
                        if (code == 4427) _o._fatal = UpdateMod;
                        return;
                    }
                    whole.Write(buf, 0, r.Count);
                    if (whole.Length > MaxFrame) throw new InvalidDataException("message too big");
                    if (!r.EndOfMessage) continue;
                    if (!Open) { Open = true; _o._log("connected to the relay"); }
                    if (r.MessageType == WebSocketMessageType.Text) Take(Encoding.UTF8.GetString(whole.GetBuffer(), 0, (int)whole.Length));
                    whole.SetLength(0);
                }
            }

            private void Take(string s)
            {
                int colon = s.IndexOf(':');
                if (colon < 2) return; // "q": the relay is still there
                string id = s.Substring(1, colon - 1), rest = s.Substring(colon + 1);
                uint number;
                if (!uint.TryParse(id, out number)) return;
                RelayGuest g;
                switch (s[0])
                {
                    case 'o':
                        if (rest.Length < 12 || rest[11] != ' ' || !KeyName.IsMatch(rest.Substring(0, 11)) || _guests.Count >= MaxGuests || _guests.ContainsKey(id)) { Send("c" + id + ":1013"); return; }
                        g = new RelayGuest(_o._port, _o.Host, rest.Substring(0, 11), rest.Substring(12),
                            text => Send("m" + id + ":" + text),
                            code => { RelayGuest gone; if (_guests.TryRemove(id, out gone)) Send("c" + id + ":" + code); });
                        _guests[id] = g;
                        g.Start();
                        break;
                    case 'n': // a guest with a typed code: the desk runs the key exchange itself
                        if (rest.Length < 5 || rest[4] != ' ' || _guests.ContainsKey(id)) { Send("c" + id + ":1013"); return; }
                        _o._codes.Arrive(id, rest.Substring(0, 4));
                        break;
                    case 't': _o._codes.OnTag(rest); break;
                    case 'm':
                        if (_guests.TryGetValue(id, out g)) g.Send(rest);
                        else _o._codes.Message(id, rest);
                        break;
                    case 'c':
                        if (_guests.TryRemove(id, out g)) g.Close();
                        else _o._codes.Left(id);
                        break;
                    case 'g': ThreadPool.QueueUserWorkItem(_ => Picture(number, rest)); break;
                }
            }

            private void Picture(uint id, string path)
            {
                byte[] png = null;
                try
                {
                    _pictures.Wait(_end.Token);
                    try { png = RelayGuest.Picture(_o._port, path); }
                    finally { _pictures.Release(); }
                }
                catch (Exception) { }
                int n = png == null || png.Length > MaxFrame - 4 ? 0 : png.Length;
                var b = new byte[4 + n];
                b[0] = (byte)(id >> 24); b[1] = (byte)(id >> 16); b[2] = (byte)(id >> 8); b[3] = (byte)id;
                if (n > 0) Buffer.BlockCopy(png, 0, b, 4, n);
                Queue(b, true);
            }

            public void Send(string text) { Queue(Encoding.UTF8.GetBytes(text), false); }

            private void Queue(byte[] body, bool picture)
            {
                if (Ended || _out.TryAdd(new Parcel { Body = body, Picture = picture })) return;
                _o._last = "the internet connection is too slow";
                Abort();
            }

            private void Writer()
            {
                int asked = Environment.TickCount;
                try
                {
                    while (true)
                    {
                        Parcel p;
                        if (!_out.TryTake(out p, 1000, _end.Token)) p.Body = null;
                        string key = _o._keyId();
                        if (key != _told) { _told = key; Say(new Parcel { Body = Encoding.ASCII.GetBytes("k0:" + key) }); } // the host made a new link
                        if (unchecked(Environment.TickCount - asked) > StillThereMs) { asked = Environment.TickCount; Say(new Parcel { Body = new[] { (byte)'p' } }); } // "still there?"
                        if (unchecked(Environment.TickCount - _heard) > DeadMs) { _o._last = "the relay went silent"; break; }
                        if (Open) _o._codes.Tick();
                        if (p.Body != null) Say(p);
                    }
                }
                catch (Exception e) { if (!Ended) _o._last = Plain(e); }
                Abort();
            }

            private void Say(Parcel p)
            {
                var type = p.Picture ? WebSocketMessageType.Binary : WebSocketMessageType.Text;
                if (!_ws.SendAsync(new ArraySegment<byte>(p.Body), type, true, _end.Token).Wait(15000)) throw new TimeoutException("sending took too long");
            }

            public void Abort()
            {
                Open = false;
                Ended = true;
                try { _end.Cancel(); } catch (Exception) { }
                try { _ws.Abort(); } catch (Exception) { }
            }

            public void Close()
            {
                Abort();
                foreach (var g in _guests.Values) g.Close();
                _guests.Clear();
                try { _ws.Dispose(); } catch (Exception) { }
            }
        }
    }
}
