using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// Tiny dependency-free web server: HTTP/1.1 GET for one page plus a WebSocket endpoint,
    /// on one plain-http port. No UnityEngine references.
    ///
    /// IMPORTANT: <see cref="OnClientConnected"/>, <see cref="OnText"/> and
    /// <see cref="OnClientClosed"/> are raised on NETWORK threads. Handlers must only enqueue
    /// work for the game's main thread; they must not touch game objects.
    /// <see cref="Send"/>, <see cref="Broadcast"/> and <see cref="Close"/> never block on the
    /// network and may be called from any thread.
    /// </summary>
    /// <summary>A body for one extra GET route (see <see cref="MiniServer.ExtraGet"/>).</summary>
    public sealed class HttpAsset
    {
        public byte[] Body;
        public string ContentType;
        /// <summary>Cache-Control value; null means "no-store" like every other response.</summary>
        public string CacheControl;
    }

    /// <summary>What the server knows about one controller connection at the moment it opened. Plain data, never changed afterwards.</summary>
    public sealed class ClientInfo
    {
        public int Id;
        /// <summary>Came in as /ws?kid=...: every message is a sealed frame. False = version 1 token connection.</summary>
        public bool Sealed;
        /// <summary>Address of the socket's other end (for a relay guest: 127.0.0.1, the mod's own line to the relay on this PC).</summary>
        public string PeerAddress;
        /// <summary>
        /// True when the socket came from this PC AND either carried a forwarded-address header or used a
        /// remote allow-list host name: the relay line or a proxy on this PC is passing somebody else's traffic.
        /// </summary>
        public bool ViaProxy;
        /// <summary>
        /// The address to show the host: the proxy-reported one when <see cref="ViaProxy"/> (may be "" if the
        /// proxy did not say), else <see cref="PeerAddress"/>. For display and limits only; it is not proof.
        /// </summary>
        public string DisplayRemote;
        /// <summary>The Host header the connection used.</summary>
        public string Host;
        /// <summary>
        /// Came in as /ws?kid=&lt;share key id&gt; from this PC with a local Host: the host's screen share page
        /// (docs/screen-share.md). Sealed with the share key, not the link key.
        /// </summary>
        public bool ShareTool;
    }

    /// <summary>
    /// Typed codes on the game's own web server (docs/typed-code.md, "Home network"): one short connection per guest who
    /// comes with a code, at <c>/ws?code=&lt;first four&gt;</c>. These connections never reach the hub.
    /// </summary>
    public interface ICodeDoor
    {
        /// <summary>A guest arrived. <paramref name="send"/> and <paramref name="close"/> talk to its connection only.</summary>
        void Arrive(string guest, string firstHalf, Action<string> send, Action<int> close);
        void Message(string guest, string text);
        /// <summary>The connection ended, whoever closed it. Called once per <see cref="Arrive"/>.</summary>
        void Left(string guest);
    }

    public sealed class MiniServer
    {
        /// <summary>The only path prefix <see cref="ExtraGet"/> is ever asked about.</summary>
        public const string ExtraPrefix = "/icon/";

        public const int MaxWebSockets = 16;
        /// <summary>All sockets, including short page requests and browser pre-connects.</summary>
        public const int MaxSockets = 64;
        /// <summary>Connections from other devices that are not (yet) a live controller line: in total, and from one address.</summary>
        public const int MaxVisitors = 40, MaxVisitorsPerAddress = 12;
        /// <summary>Typed-code connections at once (the desk allows 3 runs; one more may be on its way out), and their message size.</summary>
        public const int MaxCodeSockets = 4, CodeMessageBytes = 1024;
        public const int MaxHeaderBytes = 8 * 1024;
        public const int HeaderTimeoutMs = 5000;
        private const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        /// <summary>
        /// The page's Content-Security-Policy. The page is one file with inline script and style, loads icons from
        /// this server (and data: pictures) and talks to this server's WebSocket only.
        /// </summary>
        public const string PageCsp =
            "default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; " +
            "connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

        /// <summary>The screen share page's policy: inline script and style, its own WebSocket only, nothing else loaded.</summary>
        public const string SharePageCsp =
            "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; " +
            "connect-src 'self' ws:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

        /// <summary>Largest message the screen share page may send (an offer listing many codecs can pass 8 KB).</summary>
        public const int ShareMessageBytes = 72 * 1024;

        /// <summary>
        /// The host's screen share page (docs/screen-share.md), served at /share only to this PC itself
        /// (loopback socket and a localhost / 127.0.0.1 Host). Null = 404.
        /// </summary>
        public byte[] SharePage;

        /// <summary>
        /// Decides whether /ws?kid=&lt;id&gt; names the screen share key. Asked only for connections from this PC
        /// with a local Host; anywhere else such an id is just unknown (403). NETWORK threads, must be thread-safe.
        /// </summary>
        public Func<string, bool> ShareKeyId;

        /// <summary>Raised first for every new connection, with its details. Network thread.</summary>
        public event Action<ClientInfo> OnClientOpened;
        /// <summary>Raised right after <see cref="OnClientOpened"/>, id only (older callers). Subscribe to one of the two, not both.</summary>
        public event Action<int> OnClientConnected;
        public event Action<int, string> OnText;
        public event Action<int> OnClientClosed;

        /// <summary>
        /// Optional source for extra GET bodies. Called on NETWORK threads, so it must be thread-safe
        /// and must not touch game objects. It is only asked about paths of the exact shape
        /// /icon/&lt;name&gt;/&lt;name&gt;.png with each name matching ^[a-z0-9_]{1,64}$, and only after
        /// the same Host and method checks as every other request. Return null for "not found".
        /// No session token is needed (the page loads these with plain img tags).
        /// </summary>
        public Func<string, HttpAsset> ExtraGet;

        /// <summary>
        /// Decides whether /ws?kid=&lt;id&gt; names the current link key (docs/sealed-channel.md). Called on NETWORK
        /// threads with an id that already has the right shape (11 base64url characters). Null = no sealed
        /// connections are accepted. An unknown id is answered 403 before the upgrade.
        /// </summary>
        public Func<string, bool> KnownKeyId;

        /// <summary>
        /// Version 1 connections (/ws?t=&lt;session token&gt;) are accepted only while this is true AND
        /// <see cref="LegacyTokenAllowed"/> (when set) agrees. Otherwise they get 403.
        /// </summary>
        public bool AllowLegacyToken { get { return _allowLegacy; } set { _allowLegacy = value; } }

        /// <summary>Optional second switch for version 1 connections, asked on NETWORK threads (the hub's own setting).</summary>
        public Func<bool> LegacyTokenAllowed;

        /// <summary>
        /// Same Wi-Fi joining. False = a request that names this PC's home-network address is refused; this PC itself
        /// (127.0.0.1, localhost) and the internet routes in the remote allow-list still work. Safe from any thread.
        /// </summary>
        public bool AllowHomeNetwork { get { return _home; } set { _home = value; } }
        private volatile bool _home = true;

        private sealed class AllowList
        {
            public readonly HashSet<string> Hosts = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Origins = new HashSet<string>(StringComparer.Ordinal);
        }

        private static readonly AllowList NoAllowList = new AllowList();
        private volatile AllowList _allow = NoAllowList;
        private volatile bool _allowLegacy = true;

        private readonly byte[] _page;
        private readonly string _token;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private readonly Dictionary<int, WebSocketConnection> _conns = new Dictionary<int, WebSocketConnection>();
        private readonly HashSet<Socket> _sockets = new HashSet<Socket>();
        private readonly Dictionary<Socket, string> _visitors = new Dictionary<Socket, string>();
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private int _nextId, _codeConns;

        /// <summary>Where <c>/ws?code=</c> connections go; null = typed codes are not taken here (404).</summary>
        public ICodeDoor CodeDoor;

        /// <summary>Port actually bound (differs from the requested one only when 0 was requested).</summary>
        public int Port { get; private set; }

        public int ConnectionCount
        {
            get { lock (_gate) return _conns.Count; }
        }

        /// <summary>Version 3 only: no session token exists, so /ws?t=... can never be accepted. Set <see cref="KnownKeyId"/>.</summary>
        /// <param name="page">Bytes of index.html (UTF-8).</param>
        /// <param name="log">Line logger; called from network threads. Must be thread-safe.</param>
        public MiniServer(byte[] page, Action<string> log)
        {
            _page = page ?? new byte[0];
            _token = "";
            _log = log ?? (s => { });
        }

        /// <param name="page">Bytes of index.html (UTF-8).</param>
        /// <param name="token">Session token required as ?t= on the WebSocket URL (version 1 connections).</param>
        /// <param name="log">Line logger; called from network threads. Must be thread-safe.</param>
        [Obsolete("Version 1 token links. Use MiniServer(page, log) with KnownKeyId; see docs/remote-wiring.md.")]
        public MiniServer(byte[] page, string token, Action<string> log) : this(page, log)
        {
            _token = token ?? "";
        }

        // ------------------------------------------------------------ remote allow-list

        /// <summary>
        /// Replaces the extra Host and Origin values accepted while remote play is on (RemoteStatus.AllowedHosts /
        /// AllowedOrigins). Exact matches, ignoring case. A host given without a port (the relay's name) also matches
        /// with ":443" or ":80"; an origin matches with or without its scheme's default port. Null or empty lists
        /// are fine. Safe from any thread; takes effect for the next request.
        /// </summary>
        public void SetRemoteAllowList(IEnumerable<string> hosts, IEnumerable<string> origins)
        {
            var a = new AllowList();
            if (hosts != null)
                foreach (string raw in hosts)
                {
                    string h = CleanEntry(raw);
                    if (h == null || h.IndexOf('/') >= 0) continue;
                    a.Hosts.Add(h);
                    string bare;
                    int port = SplitPort(h, out bare);
                    if (port < 0) { a.Hosts.Add(h + ":443"); a.Hosts.Add(h + ":80"); }
                    else if (port == 443 || port == 80) a.Hosts.Add(bare);
                }
            if (origins != null)
                foreach (string raw in origins)
                {
                    string o = NormalizeOrigin(raw);
                    if (o != null) a.Origins.Add(o);
                }
            _allow = a.Hosts.Count == 0 && a.Origins.Count == 0 ? NoAllowList : a;
        }

        /// <summary>Back to local addresses only. Call when remote play stops.</summary>
        public void ClearRemoteAllowList() { _allow = NoAllowList; }

        private static string CleanEntry(string raw)
        {
            if (raw == null) return null;
            string v = raw.Trim().ToLowerInvariant();
            if (v.Length == 0 || v.Length > 300) return null;
            foreach (char c in v) if (c <= 0x20 || c > 0x7e) return null;
            return v;
        }

        /// <summary>Port of "name:port" / "[v6]:port", or -1 when there is none. <paramref name="bare"/> = the part before it.</summary>
        private static int SplitPort(string host, out string bare)
        {
            bare = host;
            int colon = host.LastIndexOf(':');
            if (colon <= 0 || colon < host.LastIndexOf(']') || colon == host.Length - 1) return -1;
            if (host.IndexOf(':') != colon && host[0] != '[') return -1; // a bare IPv6 address, not name:port
            int port = 0;
            for (int i = colon + 1; i < host.Length; i++)
            {
                if (host[i] < '0' || host[i] > '9' || port > 65535) return -1;
                port = port * 10 + (host[i] - '0');
            }
            if (port > 65535) return -1;
            bare = host.Substring(0, colon);
            return port;
        }

        /// <summary>Lower case, no trailing slash, the scheme's default port removed. Null = not an http(s) origin.</summary>
        private static string NormalizeOrigin(string raw)
        {
            string o = CleanEntry(raw);
            if (o == null) return null;
            while (o.EndsWith("/", StringComparison.Ordinal)) o = o.Substring(0, o.Length - 1);
            bool https = o.StartsWith("https://", StringComparison.Ordinal);
            if (!https && !o.StartsWith("http://", StringComparison.Ordinal)) return null;
            int at = https ? 8 : 7;
            string host = o.Substring(at);
            if (host.Length == 0 || host.IndexOf('/') >= 0) return null;
            string bare;
            int port = SplitPort(host, out bare);
            if (port == (https ? 443 : 80)) host = bare;
            return o.Substring(0, at) + host;
        }

        /// <summary>Throws SocketException if the port cannot be bound.</summary>
        public void Start(int port)
        {
            if (_running) return;
            var l = new TcpListener(IPAddress.Any, port);
            l.Start(16);
            _listener = l;
            Port = ((IPEndPoint)l.LocalEndpoint).Port;
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "dd2ss-accept" };
            _acceptThread.Start();
            _log("listening on port " + Port + " (all IPv4 interfaces)");
        }

        /// <summary>Stops listening and closes every socket. Safe to call repeatedly.</summary>
        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _listener.Stop(); } catch { }
            List<WebSocketConnection> conns;
            List<Socket> socks;
            lock (_gate)
            {
                conns = new List<WebSocketConnection>(_conns.Values);
                socks = new List<Socket>(_sockets);
            }
            foreach (var c in conns) c.Abort();
            foreach (var s in socks) { try { s.Close(); } catch { } }
            _log("stopped (" + conns.Count + " live connection(s) closed)");
        }

        public bool Send(int connId, string text)
        {
            WebSocketConnection c;
            lock (_gate) _conns.TryGetValue(connId, out c);
            return c != null && c.SendText(text);
        }

        public void Broadcast(string text)
        {
            List<WebSocketConnection> conns;
            lock (_gate) conns = new List<WebSocketConnection>(_conns.Values);
            foreach (var c in conns) c.SendText(text);
        }

        public void Close(int connId, int code = 1000, string reason = "")
        {
            WebSocketConnection c;
            lock (_gate) _conns.TryGetValue(connId, out c);
            if (c != null) c.Close(code, reason);
        }

        /// <summary>
        /// Cuts every live controller connection without a goodbye, as if the network dropped.
        /// The server keeps running. For reconnect testing.
        /// </summary>
        public int DropAll()
        {
            List<WebSocketConnection> conns;
            lock (_gate) conns = new List<WebSocketConnection>(_conns.Values);
            foreach (var c in conns) c.Abort();
            if (conns.Count > 0) _log("dropped " + conns.Count + " connection(s) on purpose (reconnect test)");
            return conns.Count;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                Socket s;
                try { s = _listener.AcceptSocket(); }
                catch (Exception e)
                {
                    if (!_running) return;
                    _log("accept error: " + e.GetType().Name + " " + e.Message);
                    Thread.Sleep(200);
                    continue;
                }
                bool full;
                IPAddress peer = PeerOf(s);
                string from = peer == null ? "" : peer.ToString();
                bool outside = peer == null || !IPAddress.IsLoopback(peer);
                lock (_gate)
                {
                    int same = 0;
                    if (outside) foreach (string v in _visitors.Values) if (v == from) same++;
                    full = _sockets.Count >= MaxSockets || outside && (_visitors.Count >= MaxVisitors || same >= MaxVisitorsPerAddress);
                    if (!full) _sockets.Add(s);
                    if (!full && outside) _visitors[s] = from;
                }
                if (full)
                {
                    _log("too many sockets; refusing " + SafeRemote(s));
                    try { s.Close(); } catch { }
                    continue;
                }
                try
                {
                    var t = new Thread(HandleSocket) { IsBackground = true, Name = "dd2ss-conn" };
                    t.Start(s);
                }
                catch (Exception e)
                {
                    _log("thread start failed: " + e.Message);
                    Forget(s);
                }
            }
        }

        private void Forget(Socket s)
        {
            lock (_gate) { _sockets.Remove(s); _visitors.Remove(s); }
            try { s.Close(); } catch { }
        }

        private void HandleSocket(object state)
        {
            var s = (Socket)state;
            try
            {
                s.NoDelay = true;
                s.SendTimeout = 5000;
                string head = ReadHead(s);
                if (head == null) return; // silent client, timeout, or oversize (already answered)
                HandleRequest(s, head);
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (System.IO.IOException) { }
            catch (Exception e)
            {
                _log("request error: " + e.GetType().Name + " " + e.Message);
            }
            finally
            {
                Forget(s);
            }
        }

        /// <summary>Reads up to the blank line. Null = give up on this socket.</summary>
        private string ReadHead(Socket s)
        {
            var buf = new byte[MaxHeaderBytes];
            int n = 0;
            var until = DateTime.UtcNow.AddMilliseconds(HeaderTimeoutMs);
            while (true)
            {
                int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) return null;
                if (n == buf.Length)
                {
                    Respond(s, 431, "Request Header Fields Too Large", "text/plain; charset=utf-8", Ascii("headers too large"));
                    return null;
                }
                s.ReceiveTimeout = left;
                int got = s.Receive(buf, n, buf.Length - n, SocketFlags.None);
                if (got <= 0) return null;
                int from = Math.Max(0, n - 3);
                n += got;
                for (int i = from; i + 3 < n; i++)
                {
                    if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                    {
                        if (i + 4 != n)
                        {
                            // Bytes after the headers: a body or pipelining. Not supported.
                            Respond(s, 400, "Bad Request", "text/plain; charset=utf-8", Ascii("bad request"));
                            return null;
                        }
                        return Encoding.ASCII.GetString(buf, 0, i);
                    }
                }
            }
        }

        private void HandleRequest(Socket s, string head)
        {
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var parts = lines[0].Split(' ');
            if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            {
                Respond(s, 400, "Bad Request", "text/plain; charset=utf-8", Ascii("bad request"));
                return;
            }
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c <= 0) continue;
                string name = lines[i].Substring(0, c).Trim();
                // A repeated Host or Origin header is an attack shape, not a browser shape.
                if (headers.ContainsKey(name) &&
                    (name.Equals("Host", StringComparison.OrdinalIgnoreCase) || name.Equals("Origin", StringComparison.OrdinalIgnoreCase)))
                {
                    Respond(s, 400, "Bad Request", "text/plain; charset=utf-8", Ascii("bad request"));
                    return;
                }
                headers[name] = lines[i].Substring(c + 1).Trim();
            }

            string host;
            headers.TryGetValue("Host", out host);
            int hostKind = HostKind(s, host);
            if (hostKind == HostNone)
            {
                _log("403 bad Host header from " + SafeRemote(s));
                Respond(s, 403, "Forbidden", "text/plain; charset=utf-8", Ascii("forbidden"));
                return;
            }
            if (parts[0] != "GET")
            {
                Respond(s, 405, "Method Not Allowed", "text/plain; charset=utf-8", Ascii("GET only"));
                return;
            }

            string target = parts[1];
            int q = target.IndexOf('?');
            string path = q < 0 ? target : target.Substring(0, q);
            string query = q < 0 ? "" : target.Substring(q + 1);

            if (path == "/")
                Respond(s, 200, "OK", "text/html; charset=utf-8", _page, "Content-Security-Policy: " + PageCsp + "\r\n");
            else if (path == "/share")
            {
                byte[] share = SharePage;
                if (share != null && hostKind == HostLocal && IsThisPc(s, host))
                    Respond(s, 200, "OK", "text/html; charset=utf-8", share, "Content-Security-Policy: " + SharePageCsp + "\r\n", "no-store");
                else
                    Respond(s, 404, "Not Found", "text/plain; charset=utf-8", Ascii("not found"));
            }
            else if (path == "/health")
                Respond(s, 200, "OK", "text/plain; charset=utf-8", Ascii("ok"));
            else if (path == "/ws")
                Upgrade(s, headers, host, hostKind == HostRemote, query, hostKind == HostLocal && IsThisPc(s, host));
            else if (path.StartsWith(ExtraPrefix, StringComparison.Ordinal))
                ServeExtra(s, path);
            else
                Respond(s, 404, "Not Found", "text/plain; charset=utf-8", Ascii("not found"));
        }

        private void ServeExtra(Socket s, string path)
        {
            HttpAsset asset = null;
            var source = ExtraGet;
            if (source != null && IsExtraPath(path))
            {
                try { asset = source(path); }
                catch (Exception e) { _log("extra route error: " + e.GetType().Name + " " + e.Message); }
            }
            if (asset == null || asset.Body == null || !IsHeaderValue(asset.ContentType) ||
                (asset.CacheControl != null && !IsHeaderValue(asset.CacheControl)))
            {
                Respond(s, 404, "Not Found", "text/plain; charset=utf-8", Ascii("not found"));
                return;
            }
            Respond(s, 200, "OK", asset.ContentType, asset.Body, "", asset.CacheControl);
        }

        /// <summary>Exactly /icon/&lt;name&gt;/&lt;name&gt;.png, each name ^[a-z0-9_]{1,64}$.</summary>
        public static bool IsExtraPath(string path)
        {
            if (path == null || !path.StartsWith(ExtraPrefix, StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal)) return false;
            string rest = path.Substring(ExtraPrefix.Length, path.Length - ExtraPrefix.Length - 4);
            int slash = rest.IndexOf('/');
            return slash > 0 && IsExtraName(rest.Substring(0, slash)) && IsExtraName(rest.Substring(slash + 1));
        }

        private static bool IsExtraName(string n)
        {
            if (n.Length == 0 || n.Length > 64) return false;
            foreach (char c in n)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
            return true;
        }

        /// <summary>Printable ASCII only, so a handler can never smuggle a line break into the response head.</summary>
        private static bool IsHeaderValue(string v)
        {
            if (string.IsNullOrEmpty(v) || v.Length > 100) return false;
            foreach (char c in v) if (c < 0x20 || c > 0x7e) return false;
            return true;
        }

        private const int HostNone = 0, HostLocal = 1, HostRemote = 2;

        /// <summary>
        /// Local: Host is exactly "address:port" where address is the IPv4 this very connection arrived on (so by
        /// construction an address of this machine, 127.0.0.1 included), or "localhost:port" when it arrived on
        /// loopback. Remote: Host is an entry of the remote allow-list (only filled while remote play is on).
        /// Any other name is refused, which blocks DNS-rebinding pages from reaching the server.
        /// </summary>
        private int HostKind(Socket s, string host)
        {
            if (string.IsNullOrEmpty(host) || host.Length > 300) return HostNone;
            var local = s.LocalEndPoint as IPEndPoint;
            if (local == null) return HostNone;
            var addr = local.Address;
            if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
            string suffix = ":" + Port;
            if (host.EndsWith(suffix, StringComparison.Ordinal))
            {
                string name = host.Substring(0, host.Length - suffix.Length);
                if (name == addr.ToString() && (_home || IPAddress.IsLoopback(addr))) return HostLocal;
                if (IPAddress.IsLoopback(addr) && name.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return HostLocal;
            }
            AllowList allow = _allow;
            return allow.Hosts.Count > 0 && allow.Hosts.Contains(host.ToLowerInvariant()) ? HostRemote : HostNone;
        }

        /// <summary>Origin must be "http://" + the (already accepted) Host of this request, or an entry of the remote origin allow-list.</summary>
        private bool OriginAllowed(string origin, string host)
        {
            if (origin.Equals("http://" + host, StringComparison.OrdinalIgnoreCase)) return true;
            AllowList allow = _allow;
            if (allow.Origins.Count == 0) return false;
            string o = NormalizeOrigin(origin);
            return o != null && allow.Origins.Contains(o);
        }

        private static IPAddress PeerOf(Socket s)
        {
            try
            {
                var a = ((IPEndPoint)s.RemoteEndPoint).Address;
                return a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
            }
            catch { return null; }
        }

        /// <summary>
        /// The address a proxy on this PC says the request came from: CF-Connecting-IP, else the first hop of
        /// X-Forwarded-For. Anybody can write these headers, so the caller only asks when the socket came from
        /// loopback, and the answer is for display and limits, never for trust. Null = none, or not an address.
        /// </summary>
        private static string ForwardedFor(Dictionary<string, string> h)
        {
            string v;
            if (!h.TryGetValue("CF-Connecting-IP", out v) || string.IsNullOrEmpty(v))
            {
                if (!h.TryGetValue("X-Forwarded-For", out v) || string.IsNullOrEmpty(v)) return null;
                int comma = v.IndexOf(',');
                if (comma >= 0) v = v.Substring(0, comma);
            }
            v = v.Trim();
            IPAddress ip;
            if (v.Length < 2 || v.Length > 45 || !IPAddress.TryParse(v, out ip)) return null;
            if (v.IndexOf('.') < 0 && v.IndexOf(':') < 0) return null; // "12345" parses as an address; a browser's never looks like that
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            return ip.ToString();
        }

        private static bool IsKeyIdShape(string kid)
        {
            if (kid == null || kid.Length != 11) return false;
            foreach (char c in kid)
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            return true;
        }

        /// <summary>
        /// The socket came from this PC and named it as localhost or 127.0.0.1. A relay guest also arrives on
        /// loopback, but with the relay's Host. Only the PC's own browser passes.
        /// </summary>
        private bool IsThisPc(Socket s, string host)
        {
            IPAddress peer = PeerOf(s);
            if (peer == null || !IPAddress.IsLoopback(peer) || host == null) return false;
            string suffix = ":" + Port;
            if (!host.EndsWith(suffix, StringComparison.Ordinal)) return false;
            string name = host.Substring(0, host.Length - suffix.Length);
            return name == "127.0.0.1" || name.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        }

        private void Upgrade(Socket s, Dictionary<string, string> h, string host, bool remoteHost, string query, bool thisPc)
        {
            string upgrade, connection, key, version, origin;
            h.TryGetValue("Upgrade", out upgrade);
            h.TryGetValue("Connection", out connection);
            h.TryGetValue("Sec-WebSocket-Key", out key);
            h.TryGetValue("Sec-WebSocket-Version", out version);
            if (upgrade == null || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase) ||
                connection == null || connection.IndexOf("upgrade", StringComparison.OrdinalIgnoreCase) < 0 ||
                string.IsNullOrEmpty(key) || key.Length > 64)
            {
                Respond(s, 400, "Bad Request", "text/plain; charset=utf-8", Ascii("websocket upgrade expected"));
                return;
            }
            if (version != "13")
            {
                Respond(s, 426, "Upgrade Required", "text/plain; charset=utf-8", Ascii("websocket version 13 only"), "Sec-WebSocket-Version: 13\r\n");
                return;
            }
            if (h.TryGetValue("Origin", out origin) && !OriginAllowed(origin, host))
            {
                _log("403 websocket from foreign origin, " + SafeRemote(s));
                Respond(s, 403, "Forbidden", "text/plain; charset=utf-8", Ascii("forbidden"));
                return;
            }
            string kid = QueryValue(query, "kid");
            string codeHalf = QueryValue(query, "code");
            if (codeHalf.Length > 0)
            {
                CodeConnection(s, key, codeHalf, kid.Length > 0 || QueryValue(query, "t").Length > 0);
                return;
            }
            bool sealedConn = kid.Length > 0;
            bool shareTool = false;
            if (sealedConn && thisPc && IsKeyIdShape(kid))
            {
                var share = ShareKeyId;
                if (share != null)
                {
                    try { shareTool = share(kid); }
                    catch (Exception e) { _log("share key id check error: " + e.GetType().Name + " " + e.Message); }
                }
            }
            if (sealedConn && !shareTool)
            {
                // The id only pre-filters strangers and stale links; holding the key is proved by the first sealed frame.
                bool known = false;
                var check = KnownKeyId;
                if (check != null && IsKeyIdShape(kid))
                {
                    try { known = check(kid); }
                    catch (Exception e) { _log("key id check error: " + e.GetType().Name + " " + e.Message); }
                }
                if (!known)
                {
                    _log("403 websocket with an unknown link key id, " + SafeRemote(s));
                    Respond(s, 403, "Forbidden", "text/plain; charset=utf-8", Ascii("forbidden"));
                    return;
                }
            }
            else if (!sealedConn)
            {
                bool legacy = _allowLegacy;
                var also = LegacyTokenAllowed;
                if (legacy && also != null)
                {
                    try { legacy = also(); } catch { legacy = false; }
                }
                if (!legacy || !ConstantTimeEquals(QueryValue(query, "t"), _token))
                {
                    _log("403 websocket with " + (legacy ? "missing or wrong token, " : "a version 1 token link (switched off), ") + SafeRemote(s));
                    Respond(s, 403, "Forbidden", "text/plain; charset=utf-8", Ascii("forbidden"));
                    return;
                }
            }

            IPAddress peer = PeerOf(s);
            bool peerLoopback = peer != null && IPAddress.IsLoopback(peer);
            string forwarded = peerLoopback ? ForwardedFor(h) : null;
            var info = new ClientInfo
            {
                Sealed = sealedConn,
                ShareTool = shareTool,
                PeerAddress = peer == null ? "" : peer.ToString(),
                ViaProxy = peerLoopback && (forwarded != null || remoteHost),
                Host = host
            };
            info.DisplayRemote = info.ViaProxy ? (forwarded ?? "") : info.PeerAddress;

            WebSocketConnection conn;
            lock (_gate)
            {
                if (_conns.Count >= MaxWebSockets || !_running) conn = null;
                else
                {
                    conn = new WebSocketConnection(++_nextId, s, _log,
                        shareTool ? ShareMessageBytes : sealedConn ? WebSocketConnection.MaxSealedMessageBytes : WebSocketConnection.MaxMessageBytes);
                    _conns[conn.Id] = conn;
                    _visitors.Remove(s);
                }
            }
            if (conn == null)
            {
                _log("503 controller limit reached, " + SafeRemote(s));
                Respond(s, 503, "Service Unavailable", "text/plain; charset=utf-8", Ascii("too many controllers"));
                return;
            }

            string remote = SafeRemote(s);
            bool announced = false;
            try
            {
                string accept;
                using (var sha = SHA1.Create())
                    accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + WsGuid)));
                SendAll(s, Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"));
                conn.StartWriter();
                info.Id = conn.Id;
                _log("conn " + conn.Id + " open from " + remote + (info.ViaProxy ? " (proxy on this PC for " + (forwarded ?? "an unnamed address") + ")" : "") +
                     (shareTool ? ", screen share page" : sealedConn ? ", sealed" : ", version 1 token") + " (" + ConnectionCount + " live)");
                announced = true;
                Raise(() => { var e = OnClientOpened; if (e != null) e(info); });
                Raise(() => { var e = OnClientConnected; if (e != null) e(conn.Id); });
                conn.ReadLoop(text => Raise(() => { var e = OnText; if (e != null) e(conn.Id, text); }));
            }
            finally
            {
                conn.Abort();
                lock (_gate) _conns.Remove(conn.Id);
                if (announced)
                {
                    _log("conn " + conn.Id + " closed, code " + conn.CloseCode + " (" + ConnectionCount + " live)");
                    Raise(() => { var e = OnClientClosed; if (e != null) e(conn.Id); });
                }
            }
        }

        private static bool IsCodeHalf(string half)
        {
            if (half == null || half.Length != 4) return false;
            foreach (char c in half) if ("23456789ABCDEFGHJKLMNPQRSTUVWXYZ".IndexOf(c) < 0) return false;
            return true;
        }

        /// <summary>A guest with a typed code: the WebSocket is handed to <see cref="CodeDoor"/>, never to the hub.</summary>
        private void CodeConnection(Socket s, string key, string half, bool mixed)
        {
            ICodeDoor door = CodeDoor;
            if (door == null || mixed || !IsCodeHalf(half))
            {
                _log((door == null ? "404 typed code (none taken here), " : "400 bad typed-code request, ") + SafeRemote(s));
                if (door == null) Respond(s, 404, "Not Found", "text/plain; charset=utf-8", Ascii("not found"));
                else Respond(s, 400, "Bad Request", "text/plain; charset=utf-8", Ascii("bad request"));
                return;
            }
            WebSocketConnection conn = null;
            lock (_gate)
            {
                if (_codeConns < MaxCodeSockets && _running)
                {
                    _codeConns++;
                    conn = new WebSocketConnection(++_nextId, s, _log, CodeMessageBytes);
                }
            }
            if (conn == null)
            {
                _log("503 typed-code limit reached, " + SafeRemote(s));
                Respond(s, 503, "Service Unavailable", "text/plain; charset=utf-8", Ascii("busy"));
                return;
            }
            string guest = "h" + conn.Id;
            bool arrived = false;
            try
            {
                string accept;
                using (var sha = SHA1.Create())
                    accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + WsGuid)));
                SendAll(s, Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"));
                conn.StartWriter();
                _log("conn " + conn.Id + " open from " + SafeRemote(s) + ", typed code");
                arrived = true;
                Raise(() => door.Arrive(guest, half, text => conn.SendText(text), code => conn.Close(code, "")));
                conn.ReadLoop(text => Raise(() => door.Message(guest, text)));
            }
            finally
            {
                conn.Abort();
                lock (_gate) _codeConns--;
                if (arrived)
                {
                    Raise(() => door.Left(guest));
                    _log("conn " + conn.Id + " (typed code) closed, code " + conn.CloseCode);
                }
            }
        }

        /// <summary>A faulty handler must not kill the connection thread.</summary>
        private void Raise(Action a)
        {
            try { a(); }
            catch (Exception e) { _log("handler error: " + e.GetType().Name + " " + e.Message); }
        }

        private static string QueryValue(string query, string name)
        {
            foreach (var pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0 && pair.Substring(0, eq) == name) return pair.Substring(eq + 1);
            }
            return "";
        }

        public static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i % Math.Max(1, b.Length)];
            return diff == 0 && b.Length > 0;
        }

        private void Respond(Socket s, int code, string reason, string contentType, byte[] body, string extraHeaders = "", string cacheControl = null)
        {
            string head =
                "HTTP/1.1 " + code + " " + reason + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Cache-Control: " + (cacheControl ?? "no-store") + "\r\n" +
                "Referrer-Policy: no-referrer\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                extraHeaders +
                "Connection: close\r\n\r\n";
            try
            {
                SendAll(s, Encoding.ASCII.GetBytes(head));
                SendAll(s, body);
                s.Shutdown(SocketShutdown.Send);
                // Wait briefly for the client to finish, so closing does not reset the
                // connection and lose the response (matters when input was left unread).
                var junk = new byte[1024];
                var until = DateTime.UtcNow.AddMilliseconds(1000);
                while (true)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) break;
                    s.ReceiveTimeout = left;
                    if (s.Receive(junk, 0, junk.Length, SocketFlags.None) <= 0) break;
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private static void SendAll(Socket s, byte[] data)
        {
            int sent = 0;
            while (sent < data.Length) sent += s.Send(data, sent, data.Length - sent, SocketFlags.None);
        }

        private static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

        private static string SafeRemote(Socket s)
        {
            try { return ((IPEndPoint)s.RemoteEndPoint).Address.ToString(); }
            catch { return "?"; }
        }
    }
}
