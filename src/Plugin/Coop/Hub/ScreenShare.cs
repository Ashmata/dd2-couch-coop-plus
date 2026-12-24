using System.Collections.Generic;
using System.Text.RegularExpressions;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>What the F8 panel shows about the screen share. Plain data.</summary>
    public sealed class ShareStatus
    {
        /// <summary>The share page is open on this PC and has said hello.</summary>
        public bool PageOpen;
        public bool On, Audio, AppAudio;
        /// <summary>Guests whose video is flowing / guests asking or connecting.</summary>
        public int Watching, Joining;
        /// <summary>The share page's quality (light … uhd60, auto); null until it said.</summary>
        public string Quality;
        /// <summary>What the share page measures: "Going out now: 3.1 Mbit/s for 2 guests", and its shortage warning.</summary>
        public string Upload, Warn;
        /// <summary>Why nothing is shared although the host asked (the window could not pick the game by itself, or not the game); null = fine.</summary>
        public string Problem;
        /// <summary>One line per watch: who, and what reaches them (resolution, frame rate, rate, codec, delay).</summary>
        public readonly List<ShareWatchLine> Lines = new List<ShareWatchLine>();
    }

    public sealed class ShareWatchLine
    {
        public string Name, State, Stat;
        public bool Remote;
    }

    /// <summary>
    /// Built-in screen share (docs/screen-share.md). The host's share page (a browser tab on this PC, served at
    /// /share and sealed with its own key) captures the game window; every seated guest who taps Watch gets their
    /// own WebRTC connection from it. The hub only passes the set-up messages (offer, answer, network candidates)
    /// between the share page and each guest, inside the sealed channels, and decides who may watch: seated
    /// connections only, at most <see cref="MaxWatchers"/>, and a watch ends as soon as it loses its seat, the host
    /// removes it, or the host stops sharing. A line that dropped by itself gets <see cref="WatchKeepMs"/> to come back. No picture or sound passes through the mod.
    /// </summary>
    public sealed partial class CoopHub
    {
        /// <summary>Default limit: one copy per watcher costs the host upload (about 2.5 Mbit/s each at Normal quality).</summary>
        public const int MaxWatchers = 6;
        /// <summary>How many may watch at once; lower it to spare the host's upload.</summary>
        public int WatchLimit { get; set; } = MaxWatchers;
        /// <summary>Largest message (JSON) the share page may send: an offer with many codecs passes 8 KB.</summary>
        public const int ShareJsonBytes = 48 * 1024;
        public const int MaxSdpChars = 40000, MaxCandidateChars = 1000;
        public const string ShareNotOn = "The host is not sharing right now.";
        /// <summary>The usual limit is reached (the number is <see cref="MaxWatchers"/>, never a word that can go stale).</summary>
        public static readonly string ShareFull = WatchFull(MaxWatchers);

        /// <summary>Told to the device that could not get a watch: how many is the limit, and what to do.</summary>
        public static string WatchFull(int limit)
        {
            return "The host's screen share is full: " + limit + " " + (limit == 1 ? "device is" : "devices are") + " watching already. Try again when someone stops watching, or ask the host to remove a watcher.";
        }
        public const string NotTheGame = "That is not the game window. Only Darkest Dungeon II can be shared; nothing was sent.";
        /// <summary>Two tries, each with a fresh unique game-window title, and the browser still captured another window.</summary>
        public const string PickedOther = "Screen share picked another window. Close other windows whose title contains 'Darkest Dungeon II' and press Share My Screen again.";
        public const string ShareStopped = "The host stopped sharing.";
        public const string ShareConnecting = "Connecting to the host's screen…";
        /// <summary>
        /// The share window could not pick the game window by itself (docs/screen-share.md, "Only the game"): the Chromium
        /// switch that does it is a test switch a browser update may drop. Then the window is closed: never a picker.
        /// </summary>
        public const string AutoPickFailed = "The share window could not pick the game window by itself (a browser update may have changed this). Nothing was shared. Press Share My Screen again; if it keeps happening, use Discord or a call for now.";
        /// <summary>The qualities the share page knows, in the F8 panel's order (share.html QUALITY).</summary>
        public static readonly string[] ShareQualities = { "auto", "light", "normal", "sharp", "sharp60", "uhd", "uhd60" };

        /// <summary>"Auto", "1080p 60": the words for a quality.</summary>
        public static string QualityWords(string q)
        {
            switch (q)
            {
                case "light": return "Light (540p)";
                case "normal": return "Normal (720p)";
                case "sharp": return "Sharp (1080p)";
                case "sharp60": return "1080p 60";
                case "uhd": return "4K";
                case "uhd60": return "4K 60";
                case "auto": return "Auto (up to 4K)";
                default: return "not known yet";
            }
        }
        /// <summary>STUN only (docs/screen-share.md, "Networks"); the same servers the mod uses to learn its public address.</summary>
        public static readonly string[] StunUrls = { "stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302" };

        private sealed class Watch
        {
            public int W;
            public Conn Conn;
            public int Seat;           // 0 for a watcher without a seat
            public string Token;       // the device it belongs to: only the same device may take it up again. Never logged.
            public long LostAtMs = -1; // its line dropped at this time; -1 = it has one
            public string Name;
            public int ViewerId;       // the watcher in the F8 list; 0 for a player
            public bool Ran;           // it had a picture: a short break in it is waited out while its line is down
            public bool Home;          // same home network (or this PC): gets the .local copy with the PC's address
            public string State = "asked";
            public string Stat;        // the share page's measured line for this watcher
            public long LogAtMs, ChangeAtMs;   // last periodic / quality-limit-change log line (the game log), for the rate cap
            public int LogCount;               // periodic lines written for this watch
        }

        private static readonly Regex HiddenName = new Regex(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\.local\b", RegexOptions.CultureInvariant);

        private readonly KeyBox _shareKey = new KeyBox(SealedChannel.NewKey());
        private Conn _shareConn;
        private bool _shareOn, _shareAudio, _shareApp;
        private string _refusedSrc;                              // the last capture refused as "not the game", logged once
        private string _shareQuality, _shareUpload, _shareWarn, _shareProblem;

        /// <summary>
        /// The game's own window as the browser names a captured window: "window:&lt;window handle&gt;:0". When set, the share
        /// page's capture must be exactly this window or it is refused. Null = unknown (then any window is taken).
        /// </summary>
        public string GameWindowId { get; set; }

        /// <summary>Let the share page's test picture through (tests and the harness; never in the game).</summary>
        public bool AllowTestPicture { get; set; }
        private readonly Dictionary<int, Watch> _watches = new Dictionary<int, Watch>();
        private int _nextWatch;
        private int _shareRev;                                   // 0 = the share page never came: phones are told nothing
        private readonly Dictionary<int, int> _shareTold = new Dictionary<int, int>();

        /// <summary>The share key as text, for the address the F8 panel opens. Never logged.</summary>
        public string ShareKeyText { get { return _shareKey.Text; } }
        public string ShareKeyId { get { return _shareKey.Id; } }

        /// <summary>For <c>MiniServer.ShareKeyId</c>. Safe on network threads.</summary>
        public bool IsShareKeyId(string kid) { return TextEquals(kid, _shareKey.Id); }

        /// <summary>The share page on this PC: http://127.0.0.1:port/share#s=key (the key part never reaches a server).</summary>
        public string BuildShareUrl(int port) { return "http://127.0.0.1:" + port + "/share#s=" + _shareKey.Text; }

        /// <summary>This PC's home-network address: a copy of the share page's hidden ".local" candidates is sent with it to home guests.</summary>
        public string LanAddress { get; set; }

        public ShareStatus ShareState
        {
            get
            {
                var s = new ShareStatus { PageOpen = _shareConn != null && _shareConn.HelloOk && !_shareConn.Closed, On = _shareOn, Audio = _shareAudio, AppAudio = _shareApp,
                                          Quality = _shareQuality, Upload = _shareOn ? _shareUpload : null, Warn = _shareOn ? _shareWarn : null, Problem = _shareProblem };
                foreach (var w in _watches.Values)
                {
                    if (w.State == "connected") s.Watching++; else s.Joining++;
                    s.Lines.Add(new ShareWatchLine { Name = w.Name, State = w.State, Stat = w.Stat, Remote = !w.Home });
                }
                return s;
            }
        }

        /// <summary>One line for the F8 panel.</summary>
        /// <summary>Shown on the F8 panel while the game runs in exclusive full screen and a share is starting or on.</summary>
        public const string ExclusiveFullScreenHint = "Switch to borderless or windowed for screen share. In exclusive full screen the share can show only black.";

        /// <summary>The hint, or null: only in exclusive full screen, and only once the share page is open (or its window is).</summary>
        public static string ShareHint(ShareStatus s, bool shareWindowOpen, bool exclusiveFullScreen)
        {
            if (!exclusiveFullScreen) return null;
            return shareWindowOpen || s != null && (s.PageOpen || s.On) ? ExclusiveFullScreenHint : null;
        }

        public static string ShareLine(ShareStatus s)
        {
            if (s == null || !s.PageOpen) return "Screen share: not open";
            if (!s.On) return "Screen share: page open, not sharing";
            string sound = !s.Audio ? "no sound" : s.AppAudio ? "game sound" : "sound (whole PC?)";
            string who = s.Watching == 1 ? "1 guest watching" : s.Watching + " guests watching";
            return "Screen share: SHARING, " + sound + ", " + who + (s.Joining > 0 ? " (" + s.Joining + " connecting)" : "");
        }

        // ------------------------------------------------------------ the share page's connection

        /// <summary>A connection that used the share key. A newer share page replaces an older one.</summary>
        private void OpenShare(Conn c)
        {
            if (_shareConn != null && !_shareConn.Closed)
            {
                Send(_shareConn, new JsonOut().Obj().Str("type", "bye").Str("message", "The screen share was opened in another tab.").EndObj().ToString());
                CloseConn(_shareConn, 1000, "replaced");
                ShareGone();
            }
            c.How = "this PC (screen share)";
            c.Channel = new SealedChannel(_shareKey.Key, false, 0, ShareJsonBytes);
            _shareConn = c;
            Send(c, new JsonOut().Obj().Str("type", "hi").Num("protocol", CoopView.SealedProtocolVersion)
                .Str("sid", c.Channel.LocalId).Bool("share", true).EndObj().ToString());
        }

        private void ShareText(Conn c, string type, Dictionary<string, string> m)
        {
            if (!c.HelloOk)
            {
                if (type != "hello") return;
                string peer, role;
                m.TryGetValue("peer", out peer);
                m.TryGetValue("role", out role);
                if (role != "share" || !TextEquals(peer, c.Channel.LocalId))
                {
                    SealLog("conn " + c.Id + " (screen share) hello does not name this connection; closed");
                    CloseConn(c, 1008, "bad hello");
                    return;
                }
                c.HelloOk = true;
                _log("screen share page connected (conn " + c.Id + ")");
                var j = new JsonOut().Obj().Str("type", "sharewelcome").Str("echo", c.Channel.PeerId ?? "").Num("max", WatchLimit);
                IceList(j);
                Send(c, j.EndObj().ToString());
                ShareChanged();
                return;
            }
            switch (type)
            {
                case "state": ShareStateMessage(m); break;
                case "rtc": RtcFromShare(m); break;
                case "peer": PeerState(m); break;
                case "stats": ShareStats(m); break;
                case "wstat": WatchStat(m); break;
                case "slog": ShareLog(m); break;
                case "notgame":
                    // The share page saw it first and stopped at once: another window, a screen, a changed source, or the whole PC's sound.
                    _log("screen share refused on the share page: " + Short(m, "why", 120));
                    _shareProblem = NotTheGame;
                    ShareChanged();
                    break;
                case "autofail":
                    // Never a picker instead: the bridge closes the share window, and F8 says why.
                    if (_shareProblem != AutoPickFailed) _log("screen share: the share window could not pick the game window by itself (" + Short(m, "why", 120) + ")");
                    _shareProblem = AutoPickFailed;
                    ShareChanged();
                    break;
                case "ping":
                    string n;
                    m.TryGetValue("n", out n);
                    long num;
                    long.TryParse(n, out num);
                    Send(c, new JsonOut().Obj().Str("type", "pong").Num("n", num).EndObj().ToString());
                    break;
            }
        }

        private void ShareStateMessage(Dictionary<string, string> m)
        {
            bool on = Flag(m, "on"), audio = on && Flag(m, "audio"), app = audio && Flag(m, "app");
            string src, surface, q;
            m.TryGetValue("src", out src);
            m.TryGetValue("surface", out surface);
            if (m.TryGetValue("q", out q) && System.Array.IndexOf(ShareQualities, q) >= 0 && q != _shareQuality) { _shareQuality = q; ShareChanged(); }
            if (on && !IsTheGame(src, surface))
            {
                // Only the game, ever: anything else is stopped by the share page and nobody is sent a picture of it.
                Send(_shareConn, new JsonOut().Obj().Str("type", "refused").Str("text", NotTheGame).EndObj().ToString());
                if (src != _refusedSrc) _log("screen share refused: the capture is not the game window (" + (surface ?? "?") + ", " + ShortId(src) + ")");
                _refusedSrc = src;
                _shareProblem = NotTheGame;
                on = audio = app = false;
            }
            else if (on) _shareProblem = null;
            if (on == _shareOn && audio == _shareAudio && app == _shareApp) return;
            bool was = _shareOn;
            _shareOn = on; _shareAudio = audio; _shareApp = app;
            _log("screen share " + (on ? "on" + (audio ? app ? ", game sound (application audio)" : ", sound (system audio)" : ", no sound") : "off"));
            if (was && !on) EndAllWatches(ShareStopped);
            ShareChanged();
        }

        /// <summary>
        /// The host's Stop in the F8 panel: the share page stops its capture (whichever browser it runs in) and every
        /// watch ends now, without waiting for the page. Returns true when something was being shared.
        /// </summary>
        public bool StopShare()
        {
            bool was = _shareOn;
            if (_shareConn != null && !_shareConn.Closed)
                Send(_shareConn, new JsonOut().Obj().Str("type", "stop").Str("text", "Stopped from the game's F8 panel.").EndObj().ToString());
            if (was)
            {
                _shareOn = _shareAudio = _shareApp = false;
                _log("screen share off (stopped from the F8 panel)");
                EndAllWatches(ShareStopped);
                ShareChanged();
            }
            return was;
        }

        /// <summary>
        /// F8's quality choice: the share page takes it at once (and keeps it for next time). False = not a quality, or no
        /// share page to tell.
        /// </summary>
        public bool SetShareQuality(string q)
        {
            if (System.Array.IndexOf(ShareQualities, q) < 0 || _shareConn == null || _shareConn.Closed || !_shareConn.HelloOk) return false;
            Send(_shareConn, new JsonOut().Obj().Str("type", "quality").Str("q", q).EndObj().ToString());
            _shareQuality = q;
            _log("screen share quality: " + q + " (from the F8 panel)");
            ShareChanged();
            return true;
        }

        /// <summary>Why nothing is shared although the host asked; null = fine. Cheap: for the bridge every frame.</summary>
        public string ShareProblem { get { return _shareProblem; } }

        /// <summary>A new start from F8: an old problem no longer applies.</summary>
        public void ClearShareProblem()
        {
            _refusedSrc = null;
            if (_shareProblem == null) return;
            _shareProblem = null;
            ShareChanged();
        }

        /// <summary>The bridge's own reason (the retry gave up, or the game window could not be marked); null clears it.</summary>
        public void SetShareProblem(string text)
        {
            if (_shareProblem == text) return;
            _shareProblem = text;
            ShareChanged();
        }

        /// <summary>The last capture refused as not the game ("window:&lt;handle&gt;:0"), or null. For the log.</summary>
        public string RefusedSource { get { return _refusedSrc; } }

        /// <summary>A capture id for the log: only "window:&lt;digits&gt;:0"-style text, at most 40 characters.</summary>
        private static string ShortId(string src)
        {
            if (string.IsNullOrEmpty(src)) return "no id";
            var b = new System.Text.StringBuilder();
            foreach (char c in src) { if (b.Length >= 40) break; if (char.IsLetterOrDigit(c) || c == ':' || c == '-') b.Append(c); }
            return b.ToString();
        }

        /// <summary><c>{type:"stats", q, up, warn}</c> every 2 s from the share page: plain words for the F8 panel.</summary>
        private void ShareStats(Dictionary<string, string> m)
        {
            string q, up = Short(m, "up", 200), warn = Short(m, "warn", MaxShareWarnChars);
            if (m.TryGetValue("q", out q) && System.Array.IndexOf(ShareQualities, q) >= 0) _shareQuality = q;
            _shareUpload = up.Length > 0 ? up : null;
            _shareWarn = warn.Length > 0 ? warn : null;
        }

        /// <summary><c>{type:"wstat", w, line}</c>: what reaches one watcher, measured by the share page.</summary>
        private void WatchStat(Dictionary<string, string> m)
        {
            Watch w = WatchOf(m);
            if (w == null) return;
            string line = Short(m, "line", 200);
            w.Stat = line.Length > 0 ? line : null;
        }

        /// <summary>Longest shortage/software warning F8 takes from the share page (up to three sentences).</summary>
        internal const int MaxShareWarnChars = 420;

        // ---- the share diagnostics in the game log (docs/screen-share.md, "What the game log says") ----
        /// <summary>Longest diagnostics line taken from the share page, in characters.</summary>
        internal const int MaxShareLogChars = 700;
        /// <summary>Least time between two lines of a kind: periodic per watch (first 60 lines, then rarer), snapshot after a change, start lines.</summary>
        internal const int ShareLogWatchMs = 9000, ShareLogLaterMs = 55000, ShareLogChangeMs = 4000, ShareLogStartMs = 3000;
        /// <summary>Periodic lines per watch before they thin out to one a minute (about 10 minutes at 10 s).</summary>
        internal const int ShareLogFirstLines = 60;
        /// <summary>All diagnostics lines in one game run; then one note and silence.</summary>
        internal const int ShareLogBudget = 3000;
        private int _shareLogLeft = ShareLogBudget;
        /// <summary>Lines left in this run's budget (the tests lower it).</summary>
        internal int ShareLogLeft { get { return _shareLogLeft; } set { _shareLogLeft = value; } }
        private long _shareLogEnvAt, _shareLogCapAt;
        private static readonly Regex LogIpv4 = new Regex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.CultureInvariant);
        private static readonly Regex LogIpv6 = new Regex(@"(?:[0-9A-Fa-f]{1,4}:){3,}[0-9A-Fa-f:]*", RegexOptions.CultureInvariant);
        private static readonly Regex LogToken = new Regex(@"[A-Za-z0-9_\-]{32,}", RegexOptions.CultureInvariant);

        /// <summary>
        /// <c>{type:"slog", k, w, line}</c>: one diagnostics line from the share page for the game log (BepInEx LogOutput.log).
        /// <c>k</c>: "env" (once at share start), "cap" (capture rate measured at start), "watch" (every ~10 s per watcher),
        /// "change" (full snapshot when the quality limit changes). Never trusted: cut to <see cref="MaxShareLogChars"/>,
        /// printable ASCII only, addresses and key-like tokens masked, rate-capped per kind and per watcher, and a budget
        /// for the whole run. A watcher is named in the log by seat number (or "watcher w3"), never by name.
        /// </summary>
        private void ShareLog(Dictionary<string, string> m)
        {
            string k;
            m.TryGetValue("k", out k);
            string line = CleanLogLine(Short(m, "line", MaxShareLogChars));
            if (line.Length == 0 || _shareLogLeft <= 0) return;
            long now = _clock.NowMs;
            string who = null;
            switch (k)
            {
                case "env":
                    if (_shareLogEnvAt != 0 && now - _shareLogEnvAt < ShareLogStartMs) return;
                    _shareLogEnvAt = now;
                    break;
                case "cap":
                    if (_shareLogCapAt != 0 && now - _shareLogCapAt < ShareLogStartMs) return;
                    _shareLogCapAt = now;
                    break;
                case "watch":
                case "change":
                    Watch w = WatchOf(m);
                    if (w == null) return;
                    if (k == "watch")
                    {
                        long gap = w.LogCount < ShareLogFirstLines ? ShareLogWatchMs : ShareLogLaterMs;
                        if (w.LogAtMs != 0 && now - w.LogAtMs < gap) return;
                        w.LogAtMs = now;
                        w.LogCount++;
                    }
                    else
                    {
                        if (w.ChangeAtMs != 0 && now - w.ChangeAtMs < ShareLogChangeMs) return;
                        w.ChangeAtMs = now;
                    }
                    who = (w.Seat > 0 ? "seat " + w.Seat : "watcher w" + w.W);
                    break;
                default:
                    return;
            }
            if (--_shareLogLeft == 0) _log("screen share log: " + ShareLogBudget + " diagnostics lines written this run; no more.");
            else _log("screen share " + (k == "change" ? "snapshot " : k == "watch" ? "stats " : "") + (who != null ? who + ": " : k == "env" ? "env: " : "capture: ") + line);
        }

        /// <summary>Printable ASCII only; addresses and long key-like tokens masked (the page never sends them, this is the second lock).</summary>
        internal static string CleanLogLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var b = new System.Text.StringBuilder(s.Length);
            foreach (char c in s) b.Append(c >= ' ' && c <= '~' ? c : '?');
            string t = LogIpv4.Replace(b.ToString(), "x.x.x.x");
            t = LogIpv6.Replace(t, "x:x");
            t = LogToken.Replace(t, "...");
            return t.Trim();
        }

        /// <summary>A text from the share page for the F8 panel: at most <paramref name="max"/> characters, no control characters.</summary>
        private static string Short(Dictionary<string, string> m, string key, int max)
        {
            string s;
            if (!m.TryGetValue(key, out s) || s == null) return "";
            var b = new System.Text.StringBuilder(System.Math.Min(s.Length, max));
            foreach (char c in s)
            {
                if (b.Length >= max) break;
                b.Append(c < ' ' ? ' ' : c);
            }
            return b.ToString().Trim();
        }

        /// <summary>The capture the share page reports is the game window (or the test picture where allowed).</summary>
        private bool IsTheGame(string src, string surface)
        {
            if (surface == "test") return AllowTestPicture;
            if (surface != "window") return false;
            string game = GameWindowId;
            // Unknown game window: only the harness and tests run without one; the game always sets it before the share
            // window may open (CoopBridge refuses to open it otherwise).
            return game == null ? AllowTestPicture : TextEquals(src, game);
        }

        private void RtcFromShare(Dictionary<string, string> m)
        {
            Watch w = WatchOf(m);
            if (w == null || w.Conn.Closed) return;
            string kind;
            m.TryGetValue("kind", out kind);
            switch (kind)
            {
                case "offer":
                    string sdp;
                    if (!m.TryGetValue("sdp", out sdp) || string.IsNullOrEmpty(sdp) || sdp.Length > MaxSdpChars) return;
                    var j = new JsonOut().Obj().Str("type", "rtc").Num("w", w.W).Str("kind", "offer").Str("sdp", sdp);
                    IceList(j);
                    Send(w.Conn, j.EndObj().ToString());
                    if (w.State == "asked") w.State = "connecting";
                    break;
                case "cand":
                    string cand, mid, ml;
                    if (!Candidate(m, out cand, out mid, out ml)) return;
                    Send(w.Conn, CandidateJson(w.W, cand, mid, ml));
                    string ip = LanAddress;
                    // Browsers hide the PC's own address behind a random ".local" name that some phones cannot look up.
                    if (w.Home && !string.IsNullOrEmpty(ip) && HiddenName.IsMatch(cand))
                        Send(w.Conn, CandidateJson(w.W, HiddenName.Replace(cand, ip), mid, ml));
                    break;
                case "end":
                    EndWatch(w, "The host closed this connection.", true, false);
                    break;
            }
        }

        private void PeerState(Dictionary<string, string> m)
        {
            Watch w = WatchOf(m);
            string state;
            m.TryGetValue("state", out state);
            if (w == null || (state != "connecting" && state != "connected" && state != "failed")) return;
            if (w.State == state) return;
            w.State = state;
            if (state == "connected") w.Ran = true;
            ShareChanged();
        }

        /// <summary>The share page closed or was replaced: nobody can watch any more.</summary>
        private void ShareGone()
        {
            bool was = _shareOn;
            _shareConn = null;
            _shareOn = _shareAudio = _shareApp = false;
            EndAllWatches(ShareStopped, false);
            if (was) _log("screen share off (the share page closed)");
            ShareChanged();
        }

        // ------------------------------------------------------------ guests

        /// <summary>
        /// How long a watch lives without its connection. The picture goes straight from this PC to the watcher, so when
        /// only the line through the relay drops it can simply go on (play test 2026-12-23: a short drop ended the
        /// picture and its full screen). Only for a line that dropped by itself or was replaced by the same device; a
        /// watcher the host removed, a new link and the end of the share stop the picture at once.
        /// </summary>
        public const int WatchKeepMs = 15000;

        private static bool HasLine(Watch w, Dictionary<int, Conn> conns)
        {
            Conn now;
            return conns.TryGetValue(w.Conn.Id, out now) && now == w.Conn && !w.Conn.Closed;
        }

        /// <summary>Its picture runs, or did a moment ago: when Wi-Fi drops, the picture breaks off together with the line and often comes back by itself.</summary>
        private static bool Worth(Watch w) { return w.State == "connected" || w.Ran && w.State == "connecting"; }

        /// <summary>The watch's device is still let in: its seat, or its place as a watcher, has not been given up.</summary>
        private bool StillKnown(Watch w)
        {
            if (string.IsNullOrEmpty(w.Token)) return false;
            string token;
            return w.Seat == 0 ? _viewerTokens.ContainsKey(w.Token) : _session.SeatExists(w.Seat) && _seatTokens.TryGetValue(w.Seat, out token) && token == w.Token;
        }

        /// <summary>Ends watches that are only being kept for a dropped line. For the host's Remove and New Link.</summary>
        private void EndKeptWatches(System.Predicate<Watch> which)
        {
            foreach (var w in new List<Watch>(_watches.Values)) if (!HasLine(w, _conns) && which(w)) EndWatch(w, "left", false);
        }

        /// <summary><c>{type:"watch", on, keep}</c> from a phone. <c>keep</c>: the watch whose picture still runs there after a dropped line.</summary>
        private void WatchMessage(Conn c, Dictionary<string, string> m)
        {
            bool viewer = c.Seat == 0 && ViewerOk(c);
            if (c.Seat == 0 && !viewer) return;
            Watch mine = null;
            string me = viewer ? ViewerOf(c).Token : c.Token;
            foreach (var w in _watches.Values) if (w.Conn == c) { mine = w; break; }
            if (mine == null) // the same device's watch from before its line dropped
                foreach (var w in _watches.Values) if (w.Seat == c.Seat && !HasLine(w, _conns) && !string.IsNullOrEmpty(me) && w.Token == me) { mine = w; break; }
            string keep; int kept;
            if (mine != null && mine.Conn != c && Flag(m, "on") && _shareOn && m.TryGetValue("keep", out keep) && int.TryParse(keep, out kept) && kept == mine.W && Worth(mine) && mine.Conn.MayReturn)
            {
                mine.Conn = c;
                mine.LostAtMs = -1;
                if (viewer) mine.ViewerId = ViewerOf(c).Id;
                _log((mine.Seat > 0 ? "seat " + mine.Seat : "watcher w" + mine.W) + " is back on conn " + c.Id + ": its screen share went on");
                ShareNote(c, true, "");
                return;
            }
            if (!Flag(m, "on"))
            {
                if (mine != null) EndWatch(mine, "stopped", false);
                return;
            }
            if (!_shareOn || _shareConn == null || !_shareConn.HelloOk || _shareConn.Closed) { ShareNote(c, false, ShareNotOn); return; }
            if (mine != null) EndWatch(mine, "watching again", false);
            if (_watches.Count >= WatchLimit) { ShareNote(c, false, WatchFull(WatchLimit)); return; }
            var nw = new Watch { W = ++_nextWatch, Conn = c, Seat = c.Seat, Token = me, ViewerId = viewer ? ViewerOf(c).Id : 0, Home = c.How == "home network" || c.How == "this PC",
                                 Name = viewer ? ViewerOf(c).Name : _session.NameOf(c.Seat) };
            _watches[nw.W] = nw;
            Send(_shareConn, new JsonOut().Obj().Str("type", "want").Num("w", nw.W).Num("seat", nw.Seat).Str("name", nw.Name)
                .Bool("remote", !nw.Home).Bool("viewer", viewer).EndObj().ToString());
            ShareNote(c, true, ShareConnecting);
            _log((viewer ? "watcher " : "seat " + c.Seat + " (") + nw.Name + (viewer ? "" : ")") + " asked to watch the screen share (" + c.How + ")");
            ShareChanged();
        }

        /// <summary><c>{type:"rtc", w, kind:"answer"|"cand", ...}</c> from a phone: passed on only for that phone's own watch.</summary>
        private void RtcFromGuest(Conn c, Dictionary<string, string> m)
        {
            Watch w = WatchOf(m);
            if (w == null || w.Conn != c || (c.Seat == 0 && !ViewerOk(c)) || _shareConn == null || _shareConn.Closed) return;
            string kind;
            m.TryGetValue("kind", out kind);
            if (kind == "answer")
            {
                string sdp;
                if (!m.TryGetValue("sdp", out sdp) || string.IsNullOrEmpty(sdp) || sdp.Length > MaxSdpChars) return;
                Send(_shareConn, new JsonOut().Obj().Str("type", "rtc").Num("w", w.W).Str("kind", "answer").Str("sdp", sdp).EndObj().ToString());
            }
            else if (kind == "cand")
            {
                string cand, mid, ml;
                if (Candidate(m, out cand, out mid, out ml)) Send(_shareConn, CandidateJson(w.W, cand, mid, ml));
            }
            else if (kind == "view")
            {
                // The size the watcher really shows the picture at (device pixels), so the share page never sends more.
                int vw, vh;
                if (!ViewSide(m, "vw", out vw) || !ViewSide(m, "vh", out vh)) return;
                var j = new JsonOut().Obj().Str("type", "rtc").Num("w", w.W).Str("kind", "view").Num("vw", vw).Num("vh", vh);
                // ms: the delay the watcher's side adds (jitter buffer + decoding), for the host's readout. Optional.
                string msText; int ms;
                if (m.TryGetValue("ms", out msText) && int.TryParse(msText, out ms) && ms >= 0 && ms <= MaxViewMs) j.Num("ms", ms);
                // show: 0 while the picture cannot be seen (tab in the background), so the share page pauses its video.
                string showText;
                if (m.TryGetValue("show", out showText) && (showText == "0" || showText == "1")) j.Num("show", showText == "1" ? 1 : 0);
                // What this watcher's browser reports about its own decoding, for the host's game log only (every field optional):
                // fps decoded, frames dropped in the last interval, codec, hardware decoder (0/1), decoder name, browser family, phone or not.
                string sv; int iv;
                if (m.TryGetValue("fps", out sv) && int.TryParse(sv, out iv) && iv >= 0 && iv <= MaxViewFps) j.Num("fps", iv);
                if (m.TryGetValue("drop", out sv) && int.TryParse(sv, out iv) && iv >= 0 && iv <= MaxViewDrop) j.Num("drop", iv);
                if (m.TryGetValue("dec", out sv) && System.Array.IndexOf(ViewCodecs, sv) >= 0) j.Str("dec", sv);
                if (m.TryGetValue("dhw", out sv) && (sv == "0" || sv == "1")) j.Num("dhw", sv == "1" ? 1 : 0);
                if (m.TryGetValue("dimpl", out sv) && sv != null && sv.Length > 0 && sv.Length <= 32 && Regex.IsMatch(sv, @"^[A-Za-z0-9._ \-]+$")) j.Str("dimpl", sv);
                if (m.TryGetValue("ua", out sv) && System.Array.IndexOf(ViewBrowsers, sv) >= 0) j.Str("ua", sv);
                if (m.TryGetValue("mob", out sv) && (sv == "0" || sv == "1")) j.Num("mob", sv == "1" ? 1 : 0);
                Send(_shareConn, j.EndObj().ToString());
            }
        }

        /// <summary>Largest picture side a watcher may report (device pixels; an 8K screen is 7680).</summary>
        internal const int MaxViewSide = 8192;

        /// <summary>Largest receive-side delay a watcher may report, in milliseconds.</summary>
        internal const int MaxViewMs = 60000;

        /// <summary>Limits for the watcher's own decoding report in <c>view</c>: frames a second, frames dropped in one interval.</summary>
        internal const int MaxViewFps = 1000, MaxViewDrop = 1000000;
        internal static readonly string[] ViewCodecs = { "h264", "vp8", "vp9", "av1", "h265" };
        internal static readonly string[] ViewBrowsers = { "chrome", "firefox", "safari", "edge", "other" };

        private static bool ViewSide(Dictionary<string, string> m, string key, out int v)
        {
            string s;
            v = 0;
            if (!m.TryGetValue(key, out s) || !int.TryParse(s, out v)) return false;
            return v >= 1 && v <= MaxViewSide;
        }

        // ------------------------------------------------------------ every frame

        /// <summary>Ends watches whose phone left or lost its seat, and tells every seated phone what the share is doing.</summary>
        private void PumpShare()
        {
            if (_shareConn != null && _shareConn.Closed) ShareGone();
            if (_watches.Count > 0)
            {
                List<Watch> ended = null;
                foreach (var w in _watches.Values)
                {
                    bool alive = HasLine(w, _conns);
                    if (!alive && w.Conn.MayReturn && Worth(w) && StillKnown(w))
                    {
                        if (w.LostAtMs < 0) { w.LostAtMs = _clock.NowMs; _log((w.Seat > 0 ? "seat " + w.Seat : "watcher w" + w.W) + " lost its line; its screen share is kept for " + WatchKeepMs / 1000 + " s"); }
                        if (_clock.NowMs - w.LostAtMs < WatchKeepMs) continue;
                    }
                    bool allowed = w.Seat == 0 ? ViewerOk(w.Conn) : w.Conn.Seat == w.Seat && _session.SeatExists(w.Seat);
                    if (!alive || !allowed)
                        (ended ?? (ended = new List<Watch>())).Add(w);
                }
                if (ended != null) foreach (var w in ended) EndWatch(w, "left", !w.Conn.Closed && (w.Seat == 0 ? ViewerOk(w.Conn) : w.Conn.Seat == w.Seat));
            }
            if (_shareRev == 0) return;
            string json = null;
            foreach (var c in _conns.Values)
            {
                if (c.Closed || c == _shareConn || !(c.Seat != 0 && c.HasView || c.Seat == 0 && ViewerOk(c))) continue;
                int told;
                if (_shareTold.TryGetValue(c.Id, out told) && told == _shareRev) continue;
                _shareTold[c.Id] = _shareRev;
                if (json == null)
                {
                    ShareStatus s = ShareState;
                    json = new JsonOut().Obj().Str("type", "share").Bool("on", s.On).Bool("audio", s.Audio).Bool("app", s.AppAudio)
                        .Num("watching", s.Watching).Num("max", WatchLimit).EndObj().ToString();
                }
                Send(c, json);
            }
        }

        /// <summary>Called from OnClosed for every connection that goes away.</summary>
        private void ShareConnClosed(Conn c)
        {
            _shareTold.Remove(c.Id);
            ViewerClosed(c);                                     // watchers: Hub/Viewers.cs
            if (c == _shareConn) ShareGone();
            // A guest's watch is ended by the next PumpShare.
        }

        // ------------------------------------------------------------ helpers

        private void ShareChanged()
        {
            _shareRev++;
            if (_shareConn == null || _shareConn.Closed || !_shareConn.HelloOk) return;
            var j = new JsonOut().Obj().Str("type", "watchers").Key("list").Arr();
            foreach (var w in _watches.Values)
                j.Obj().Num("w", w.W).Num("seat", w.Seat).Str("name", w.Name).Str("state", w.State).EndObj();
            Send(_shareConn, j.EndArr().EndObj().ToString());
        }

        /// <summary>Removes a watch: the share page closes that connection, and the phone (if asked) is told why.</summary>
        private void EndWatch(Watch w, string why, bool tellGuest, bool tellPage = true)
        {
            if (!_watches.Remove(w.W)) return;
            if (tellPage && _shareConn != null && !_shareConn.Closed && _shareConn.HelloOk)
                Send(_shareConn, new JsonOut().Obj().Str("type", "gone").Num("w", w.W).Str("why", why).EndObj().ToString());
            if (tellGuest && !w.Conn.Closed)
                Send(w.Conn, new JsonOut().Obj().Str("type", "rtc").Num("w", w.W).Str("kind", "end").Str("why", why).EndObj().ToString());
            ShareChanged();
        }

        private void EndAllWatches(string why, bool tellPage = true)
        {
            if (_watches.Count == 0) return;
            foreach (var w in new List<Watch>(_watches.Values)) EndWatch(w, why, true, tellPage);
        }

        private Watch WatchOf(Dictionary<string, string> m)
        {
            string s;
            int id;
            Watch w;
            return m.TryGetValue("w", out s) && int.TryParse(s, out id) && _watches.TryGetValue(id, out w) ? w : null;
        }

        private static bool Candidate(Dictionary<string, string> m, out string cand, out string mid, out string ml)
        {
            m.TryGetValue("c", out cand);
            m.TryGetValue("mid", out mid);
            m.TryGetValue("ml", out ml);
            int line;
            if (cand == null || cand.Length > MaxCandidateChars) return false;
            if (mid != null && mid.Length > 32) return false;
            if (ml != null && ml != "null" && (!int.TryParse(ml, out line) || line < 0 || line > 16)) return false;
            if (ml == "null") ml = null;
            if (mid == "null") mid = null;
            return true;
        }

        private static string CandidateJson(int w, string cand, string mid, string ml)
        {
            var j = new JsonOut().Obj().Str("type", "rtc").Num("w", w).Str("kind", "cand").Str("c", cand);
            if (mid != null) j.Str("mid", mid);
            if (ml != null) j.Num("ml", long.Parse(ml));
            return j.EndObj().ToString();
        }

        private static void IceList(JsonOut j)
        {
            j.Key("ice").Arr();
            foreach (string u in StunUrls) j.Obj().Str("urls", u).EndObj();
            j.EndArr();
        }

        private static bool Flag(Dictionary<string, string> m, string key)
        {
            string v;
            return m.TryGetValue(key, out v) && v == "true";
        }

        private void ShareNote(Conn c, bool ok, string text)
        {
            Send(c, new JsonOut().Obj().Str("type", "sharenote").Bool("ok", ok).Str("text", text).EndObj().ToString());
        }
    }
}
