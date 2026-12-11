using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// Experiment S4 logic without any UnityEngine reference, so the test harness runs the
    /// exact same code as the game: owns the server, the main-thread queue and the demo protocol.
    ///
    /// Threading: network threads only enqueue. Everything else (<see cref="Pump"/>,
    /// <see cref="Bump"/>, all state) belongs to ONE thread: the Unity main thread in game,
    /// the pump thread in the harness.
    /// </summary>
    public sealed class ExperimentSession
    {
        private const int MaxSeats = 64;
        private const int MaxTapIdsPerSeat = 500;
        private const int MaxFieldLength = 64;
        private const int MaxEventsPerPump = 200;

        private sealed class Seat
        {
            public readonly Dictionary<string, int> Results = new Dictionary<string, int>();
            public readonly Queue<string> Order = new Queue<string>();
            public int TapCount;
        }

        private readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();
        private readonly Dictionary<string, Seat> _seats = new Dictionary<string, Seat>();
        private readonly Queue<string> _seatOrder = new Queue<string>();
        private readonly Dictionary<int, string> _connSeat = new Dictionary<int, string>();
        private readonly Action<string> _log;
        private readonly byte[] _page;
        private MiniServer _server;

        public string Token { get; private set; }
        public int Port { get { return _server == null ? 0 : _server.Port; } }
        public bool Running { get { return _server != null; } }
        public int ConnectionCount { get { return _server == null ? 0 : _server.ConnectionCount; } }
        public int Counter { get; private set; }
        public string HostMessage { get; private set; }
        public string LastMessage { get; private set; }

        /// <param name="log">Thread-safe line logger (no prefix needed; caller adds it).</param>
        public ExperimentSession(byte[] page, Action<string> log)
        {
            _page = page;
            _log = log ?? (s => { });
            HostMessage = "";
            LastMessage = "(none yet)";
        }

        /// <summary>Reads the embedded controller page from an assembly; null if missing.</summary>
        public static byte[] LoadPage(Assembly asm) { return LoadResource(asm, "Web.page.index.html"); }

        /// <summary>An embedded file whose resource name ends with <paramref name="suffix"/>, or null.</summary>
        public static byte[] LoadResource(Assembly asm, string suffix)
        {
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                using (var st = asm.GetManifestResourceStream(name))
                using (var ms = new MemoryStream())
                {
                    if (st == null) return null;
                    var buf = new byte[8192];
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                    return ms.ToArray();
                }
            }
            return null;
        }

        public static string NewToken()
        {
            var b = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            var sb = new StringBuilder(32);
            foreach (var x in b) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>For logs after the first URL line: never the whole token.</summary>
        public static string Tail(string token)
        {
            return string.IsNullOrEmpty(token) || token.Length < 8 ? "…" : "…" + token.Substring(token.Length - 4);
        }

        /// <summary>Tries the port, then the next few if it is taken. Throws if none can be bound.</summary>
        public void Start(int port, int extraPortsToTry = 0)
        {
            if (_server != null) return;
            Token = NewToken();
#pragma warning disable CS0618 // the connection experiment still speaks version 1 (token links)
            var server = new MiniServer(_page, Token, _log);
#pragma warning restore CS0618
            server.OnClientConnected += id => _mainQueue.Enqueue(() => Connected(id));
            server.OnText += (id, text) => _mainQueue.Enqueue(() => Text(id, text));
            server.OnClientClosed += id => _mainQueue.Enqueue(() => Closed(id));
            for (int i = 0; ; i++)
            {
                try { server.Start(port == 0 ? 0 : port + i); break; }
                catch (System.Net.Sockets.SocketException e)
                {
                    _log("port " + (port + i) + " unavailable (" + e.SocketErrorCode + ")");
                    if (port == 0 || i >= extraPortsToTry) throw;
                }
            }
            _server = server;
        }

        public void Stop()
        {
            var s = _server;
            _server = null;
            if (s != null) s.Stop();
        }

        /// <summary>Call once per frame on the main thread: runs queued network events.</summary>
        public void Pump()
        {
            Action a;
            int n = 0;
            while (n++ < MaxEventsPerPump && _mainQueue.TryDequeue(out a))
            {
                try { a(); }
                catch (Exception e) { _log("event error: " + e.GetType().Name + " " + e.Message); }
            }
        }

        /// <summary>Main thread: raise the counter and push the new state to every controller.</summary>
        public void Bump(string hostMessage)
        {
            Counter++;
            HostMessage = hostMessage ?? "";
            if (_server != null) _server.Broadcast(StateJson());
        }

        /// <summary>Cut every controller connection without a goodbye (reconnect test). Seats are kept.</summary>
        public int DropAllConnections()
        {
            return _server == null ? 0 : _server.DropAll();
        }

        private string StateJson()
        {
            return "{\"type\":\"state\",\"counter\":" + Counter.ToString(CultureInfo.InvariantCulture) +
                   ",\"hostMessage\":" + MiniJson.Quote(HostMessage) + "}";
        }

        private void Connected(int id)
        {
            LastMessage = "conn " + id + " connected";
        }

        private void Closed(int id)
        {
            _connSeat.Remove(id);
            LastMessage = "conn " + id + " closed";
        }

        private void Text(int id, string text)
        {
            var s = _server;
            if (s == null) return;
            var m = MiniJson.ParseFlat(text);
            string type;
            if (m == null || !m.TryGetValue("type", out type))
            {
                LastMessage = "conn " + id + ": unreadable message";
                s.Send(id, "{\"type\":\"error\",\"message\":\"bad message\"}");
                return;
            }
            LastMessage = "conn " + id + ": " + type;

            if (type == "hello")
            {
                string seat;
                m.TryGetValue("seatToken", out seat);
                bool resumed = !string.IsNullOrEmpty(seat) && _seats.ContainsKey(seat);
                if (!resumed)
                {
                    // Seat tokens are always issued by the server, never chosen by the client.
                    seat = NewToken();
                    _seats[seat] = new Seat();
                    _seatOrder.Enqueue(seat);
                    if (_seatOrder.Count > MaxSeats) _seats.Remove(_seatOrder.Dequeue());
                }
                _connSeat[id] = seat;
                _log("conn " + id + (resumed ? " resumed seat " : " new seat ") + Tail(seat));
                s.Send(id, "{\"type\":\"welcome\",\"seatToken\":" + MiniJson.Quote(seat) +
                           ",\"resumed\":" + (resumed ? "true" : "false") +
                           ",\"serverTime\":" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) + "}");
                s.Send(id, StateJson());
            }
            else if (type == "ping")
            {
                string n;
                long num;
                if (!m.TryGetValue("n", out n) || !long.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out num)) num = 0;
                s.Send(id, "{\"type\":\"pong\",\"n\":" + num.ToString(CultureInfo.InvariantCulture) + "}");
            }
            else if (type == "tap")
            {
                string seatToken;
                Seat seat;
                if (!_connSeat.TryGetValue(id, out seatToken) || !_seats.TryGetValue(seatToken, out seat))
                {
                    s.Send(id, "{\"type\":\"error\",\"message\":\"say hello first\"}");
                    return;
                }
                string tapId, label;
                m.TryGetValue("id", out tapId);
                m.TryGetValue("label", out label);
                if (string.IsNullOrEmpty(tapId) || tapId.Length > MaxFieldLength)
                {
                    s.Send(id, "{\"type\":\"error\",\"message\":\"bad tap id\"}");
                    return;
                }
                if (label != null && label.Length > MaxFieldLength) label = label.Substring(0, MaxFieldLength);
                int count;
                bool repeat = seat.Results.TryGetValue(tapId, out count);
                if (!repeat)
                {
                    count = ++seat.TapCount;
                    seat.Results[tapId] = count;
                    seat.Order.Enqueue(tapId);
                    if (seat.Order.Count > MaxTapIdsPerSeat) seat.Results.Remove(seat.Order.Dequeue());
                }
                LastMessage = "conn " + id + ": tap \"" + (label ?? "") + "\" -> count " + count + (repeat ? " (repeat, not counted again)" : "");
                s.Send(id, "{\"type\":\"tapResult\",\"id\":" + MiniJson.Quote(tapId) +
                           ",\"count\":" + count.ToString(CultureInfo.InvariantCulture) +
                           ",\"repeat\":" + (repeat ? "true" : "false") + "}");
            }
            else
            {
                s.Send(id, "{\"type\":\"error\",\"message\":\"unknown type\"}");
            }
        }
    }
}
