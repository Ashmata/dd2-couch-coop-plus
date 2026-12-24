using System.Collections.Generic;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Qr;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>A device watching (or waiting to watch) without a seat, for the F8 panel.</summary>
    public sealed class ViewerDetail
    {
        public int Id;
        public string Name, How, From;
        /// <summary>Lost: its connection dropped a moment ago; the picture still runs and it may come back.</summary>
        public bool Approved, Watching, Lost;
    }

    /// <summary>
    /// Watchers: a device that opened the watch link (the controller page with <c>&amp;w=1</c>) says hello with
    /// <c>role:"watch"</c>. It never gets a seat, a view or any game message; once the host has accepted it (always: no setting skips that)
    /// it may only watch the screen share and ask for the normal join link's QR code, so it can join as a player on
    /// a phone (Accept applies there as usual). Waiting watchers sit in the same Accept list as players,
    /// labelled "wants to watch"; their ids start at <see cref="ViewerIdBase"/> so the two never mix up.
    /// </summary>
    public sealed partial class CoopHub
    {
        public const int ViewerIdBase = 1000000;
        public const int MaxPendingViewers = 4; // half of MaxWaiting: watchers never take the last places from players
        public const string ViewerRemoved = "The host stopped your watch link.";

        private sealed class Viewer
        {
            public int Id;
            public Conn Conn;
            public string Name, Token, How, From;
            public bool Approved;
        }

        private readonly Dictionary<int, Viewer> _viewers = new Dictionary<int, Viewer>();      // by viewer id, live connections only
        private readonly Dictionary<string, string> _viewerTokens = new Dictionary<string, string>(); // admitted devices: token -> name
        private readonly HashSet<string> _viewerRefused = new HashSet<string>();
        private readonly Queue<string> _viewerRefusedOrder = new Queue<string>();
        private int _nextViewer = ViewerIdBase;
        private int _viewerRev;

        private static bool IsViewerId(int id) { return id > ViewerIdBase; }

        private Viewer ViewerOf(Conn c)
        {
            foreach (var v in _viewers.Values) if (v.Conn == c) return v;
            return null;
        }

        /// <summary>The connection is an admitted watcher.</summary>
        private bool ViewerOk(Conn c)
        {
            Viewer v = ViewerOf(c);
            return v != null && v.Approved && !c.Closed;
        }

        /// <summary>A hello with role "watch" (the peer check has passed already).</summary>
        private void ViewerHello(Conn c, Dictionary<string, string> m)
        {
            string token, name;
            m.TryGetValue("token", out token);
            m.TryGetValue("name", out name);
            name = string.IsNullOrEmpty(name) ? "Watcher" : TextClean.Plain(name, "Watcher");
            name = TextClean.Capped(name, 24);
            Viewer v = ViewerOf(c);
            if (v != null && string.IsNullOrEmpty(token)) token = v.Token;
            if (v == null && !string.IsNullOrEmpty(token))
                foreach (var x in _viewers.Values)
                    if (!x.Approved && TextEquals(token, x.Token))
                    {
                        // The same waiting device on a new connection keeps its one place.
                        Conn old = x.Conn;
                        x.Conn = c; x.How = c.How; x.From = c.From;
                        Retire(old, "This watch link was opened again on this device.", "waiting moved");
                        v = x;
                        break;
                    }
            if (v == null) v = new Viewer { Conn = c, How = c.How, From = c.From };
            v.Name = name;

            string known;
            if (!string.IsNullOrEmpty(token) && _viewerTokens.TryGetValue(token, out known))
            {
                v.Token = token;
                Admit(v, "came back");
                return;
            }
            if (!string.IsNullOrEmpty(token) && _viewerRefused.Contains(token))
            {
                SendWelcome(c, "rejected", token, 0, "", "The host did not accept this device.");
                return;
            }
            // A new watcher always waits for the host's Accept; the link alone shows nothing.
            if (string.IsNullOrEmpty(v.Token)) v.Token = SealedChannel.KeyToText(SealedChannel.NewKey());
            if (v.Id == 0)
            {
                int waiting = 0;
                foreach (var x in _viewers.Values) if (!x.Approved && !x.Conn.Closed) waiting++;
                if (waiting >= MaxPendingViewers || NoRoomToWait(c)) { SendWelcome(c, "rejected", "", 0, "", PendingFull); return; }
                v.Id = ++_nextViewer;
                _viewers[v.Id] = v;
            }
            v.Approved = false;
            _viewerRev++;
            _log("conn " + c.Id + " wants to watch (" + v.Name + ", " + c.How + ")");
            SendWelcome(c, "pending", v.Token, 0, v.Name, "Waiting for the host to let you watch.");
        }

        private void Admit(Viewer v, string why)
        {
            // One connection per admitted device: an older one of the same device steps aside.
            foreach (var old in new List<Viewer>(_viewers.Values))
            {
                if (old == v || old.Token != v.Token) continue;
                _viewers.Remove(old.Id);
                Send(old.Conn, new JsonOut().Obj().Str("type", "bye").Str("message", "This watch link was opened again on this device.").EndObj().ToString());
                old.Conn.MayReturn = true;
                CloseConn(old.Conn, 1000, "watch moved");
            }
            if (v.Id == 0) { v.Id = ++_nextViewer; _viewers[v.Id] = v; }
            v.Approved = true;
            _viewerTokens[v.Token] = v.Name;
            _viewerRev++;
            _shareTold.Remove(v.Conn.Id);                        // tell it what the share is doing right away
            _log("conn " + v.Conn.Id + " watches (" + v.Name + ", " + v.How + ", " + why + ")");
            SendWelcome(v.Conn, "watch", v.Token, 0, v.Name, "");
        }

        /// <summary>Accept a waiting watcher (from the F8 Accept list). False if it is gone.</summary>
        public bool ApproveViewer(int id)
        {
            Viewer v;
            if (!_viewers.TryGetValue(id, out v) || v.Approved || v.Conn.Closed) return false;
            Admit(v, "accepted by the host");
            return true;
        }

        /// <summary>Refuse a waiting watcher: that device is not asked about again this session.</summary>
        public bool RejectViewer(int id)
        {
            Viewer v;
            if (!_viewers.TryGetValue(id, out v) || v.Approved) return false;
            _viewers.Remove(id);
            _viewerRev++;
            Remember(_viewerRefused, _viewerRefusedOrder, v.Token);
            SendWelcome(v.Conn, "rejected", v.Token, 0, "", "The host did not accept this device.");
            return true;
        }

        /// <summary>Stop an admitted watcher: their video ends, the device is closed and must be accepted again.</summary>
        public bool RemoveViewer(int id)
        {
            Viewer v;
            if (!_viewers.TryGetValue(id, out v))
            {
                // Its line dropped a moment ago: the picture stops now, and the device has to ask again.
                foreach (var w in _watches.Values)
                    if (id != 0 && w.ViewerId == id && !HasLine(w, _conns))
                    {
                        string gone = w.Token;
                        if (gone != null) _viewerTokens.Remove(gone);
                        EndKeptWatches(x => x.Token == gone);
                        _viewerRev++;
                        _log("host removed watcher " + w.Name);
                        return true;
                    }
                return false;
            }
            _viewers.Remove(id);
            _viewerRev++;
            if (v.Token != null) _viewerTokens.Remove(v.Token);
            Send(v.Conn, new JsonOut().Obj().Str("type", "bye").Str("message", ViewerRemoved).EndObj().ToString());
            CloseConn(v.Conn, 1000, "watch removed");
            EndKeptWatches(w => w.Token == v.Token);
            _log("host removed watcher " + v.Name);
            return true;
        }

        /// <summary>Everyone watching or waiting to watch, for the F8 panel. A new list every call.</summary>
        public List<ViewerDetail> GetViewers()
        {
            var list = new List<ViewerDetail>();
            foreach (var v in _viewers.Values)
            {
                bool watching = false;
                foreach (var w in _watches.Values) if (w.Conn == v.Conn && w.State == "connected") watching = true;
                list.Add(new ViewerDetail { Id = v.Id, Name = v.Name, How = v.How, From = v.From, Approved = v.Approved, Watching = watching });
            }
            foreach (var w in _watches.Values)                   // lines that dropped a moment ago: still here to be removed
                if (w.ViewerId != 0 && !HasLine(w, _conns) && !_viewers.ContainsKey(w.ViewerId))
                    list.Add(new ViewerDetail { Id = w.ViewerId, Name = w.Name, How = w.Conn.How, From = w.Conn.From, Approved = true, Watching = true, Lost = true });
            return list;
        }

        /// <summary>Changes whenever the watcher list does (for caches of the panel).</summary>
        public int ViewerRevision { get { return _viewerRev; } }

        private void ViewerClosed(Conn c)
        {
            Viewer v = ViewerOf(c);
            if (v == null) return;
            _viewers.Remove(v.Id);                               // an admitted device keeps its token and comes back without asking
            _viewerRev++;
        }

        /// <summary>
        /// <c>{type:"qr", base}</c> from an admitted watcher: the normal join link for this page's address
        /// (<c>base + "#k=" + link key</c>, the key the watcher already holds) as a QR code, so a phone can join as a player.
        /// </summary>
        private void ViewerQr(Conn c, Dictionary<string, string> m)
        {
            if (!ViewerOk(c)) return;
            string at;
            m.TryGetValue("base", out at);
            if (!JoinBaseOk(at)) return;
            string link = at + "#k=" + _key.Text;
            bool[,] q;
            if (!QrMatrix.TryEncode(link, out q)) return;
            int n = q.GetLength(0);
            var j = new JsonOut().Obj().Str("type", "joinqr").Str("link", link).Num("size", n).Key("rows").Arr();
            var row = new StringBuilder(n);
            for (int y = 0; y < n; y++)
            {
                row.Length = 0;
                for (int x = 0; x < n; x++) row.Append(q[y, x] ? '1' : '0');
                j.Val(row.ToString());
            }
            Send(c, j.EndArr().EndObj().ToString());
        }

        /// <summary>"http(s)://host[:port]/path/" with nothing after the path: no fragment, query, spaces or control characters.</summary>
        public static bool JoinBaseOk(string at)
        {
            if (string.IsNullOrEmpty(at) || at.Length > 200 || !at.EndsWith("/")) return false;
            if (!at.StartsWith("http://") && !at.StartsWith("https://")) return false;
            foreach (char ch in at)
                if (ch <= ' ' || ch > '~' || ch == '#' || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '\\') return false;
            return at.IndexOf('/', at.IndexOf("//") + 2) > 0;
        }
    }
}
