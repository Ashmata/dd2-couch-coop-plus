using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The bridge between controllers, the rules core and the game. No Unity, no game types.
    ///
    /// Threading: <see cref="NetConnected"/>, <see cref="NetText"/>, <see cref="NetClosed"/> and
    /// <see cref="RequestPoll"/> may be called from any thread (they only queue). Everything else
    /// belongs to ONE thread: the Unity main thread in game.
    ///
    /// Transport: a connection is either sealed (protocol version 3: every message travels inside a
    /// <see cref="SealedChannel"/> frame, see docs/sealed-channel.md) or plain (version 1 token link, only while
    /// <see cref="AllowLegacyToken"/>). Sealing happens in exactly two places, <see cref="Send"/> and the top
    /// of <see cref="OnText"/>; every handler below them sees and writes plain JSON and does not know which kind
    /// of connection it is serving.
    /// </summary>
    public sealed partial class CoopHub
    {
        public const int CombatPollMs = 200;
        public const int IdlePollMs = 1000;
        public const int TickMs = 1000;
        /// <summary>How often the character sheets and the bag are read: outside a fight / during one.</summary>
        public const int PartyIdlePollMs = 1000;
        public const int PartyCombatPollMs = 3000;
        /// <summary>A view larger than this (UTF-8 bytes) loses descriptions: spare skills first, then bag items.</summary>
        public const int MaxViewBytes = 60000;
        public const string FightStarted = "A fight started";
        public const string ItemGone = "That item is no longer in the bag";
        public const string GameRefused = "The game refused: ";
        private const int IconFeedRotateMs = 6000;
        private const int MaxEventsPerPump = 200;
        private const int MaxRemembered = 256;

        /// <summary>A sealed connection must send a valid hello this soon after the server's hi.</summary>
        public const int HelloTimeoutMs = 5000;
        /// <summary>Devices that may wait for the host at once (the core refuses more; the hub says so in plain words).</summary>
        public const int MaxPendingJoins = 8;
        /// <summary>Devices waiting to be let in at the same time, players and watchers together, and from one address (a household shares one). A phone that went to sleep while waiting still counts. Keeps places free for those already in.</summary>
        public const int MaxWaiting = 8, MaxWaitingPerPlace = 6;
        /// <summary>A refused device is told why, and this long after that its connection is closed, so it does not hold a place.</summary>
        public const int RefusedCloseMs = 2000;
        public const string PendingFull = "Too many devices are already waiting for the host. Ask the host to accept or refuse them, then try again.";
        public const string Kicked = "The host removed this device.";
        private const int SealLogEveryMs = 5000;

        private sealed class Conn
        {
            public int Id;
            public string Token;
            public int Seat;       // 0 = not seated
            public int PendingId;  // 0 = not waiting
            public ulong SentStamp;
            public bool HasView;
            public int MapRev, PosRev; // last map and coach position sent
            public string Look;        // skill the player is looking at, not answered yet
            public uint LookHero;      // whose skill it is (0 = the hero whose turn it is)
            public int CampRev, InnRev, AtRev, LootRev;
            public bool PcFront = true;
            public int PcTold = -1; // what the phone was last told about the PC's mouse
            public uint LookTarget;    // and the target tapped for it (0 = none yet)
            public uint? LookActor;    // character tapped in the turn order, not answered yet
            public uint ReadActor;
            public uint ReadMoves;     // whose moves the icon key asks about, not answered yet
            // Transport. Channel is null for a plain (version 1) connection.
            public SealedChannel Channel;
            public readonly object SendLock = new object();
            public long OpenedMs;
            public long RefusedMs = -1; // told "rejected" at this time; -1 = not refused
            public bool HelloOk;   // sealed only: a hello naming our connection id has arrived
            public bool Closed;    // we closed it; nothing more is read from or written to it
            public bool MayReturn; // its line dropped, or the same device opened a new one: a video it watches is kept a moment (Hub/ScreenShare.cs)
            public string How, From;
            public string Place;   // the whole address, only for counting who waits (NoRoomToWait): never shown, logged or sent
            public int SignalSeen = -1; // hello "signalSeen": the newest signal the page showed; -1 = not said
        }

        /// <summary>The link key. Never changed after it is made, so network threads may read it.</summary>
        private sealed class KeyBox
        {
            public readonly byte[] Key;
            public readonly string Text, Id;
            public KeyBox(byte[] key) { Key = key; Text = SealedChannel.KeyToText(key); Id = SealedChannel.KeyId(key); }
        }

        private struct Where { public string How, From, Place; }

        private struct Outcome { public int Seat; public string Id; public string Code; public string Message; }

        private readonly Session _session;
        private readonly IClock _clock;
        private readonly IGameCombat _game;
        private readonly ICoopTransport _net;
        private readonly Action<string> _log;
        private readonly Action<bool, string> _guardSink;
        private readonly TurnTracker _tracker;
        private readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();
        private readonly Dictionary<int, Conn> _conns = new Dictionary<int, Conn>();
        private readonly HashSet<string> _refused = new HashSet<string>();
        private readonly Queue<string> _refusedOrder = new Queue<string>();
        // Management: character sheets, the bag, and the changes players ask for.
        private readonly IGameParty _party;
        private PartySnapshot _partySnap;          // latest good read; null until the first one
        private bool _partyOk;                     // the latest read succeeded
        private string _partySig = "";
        private ulong _partyRev;
        private long _lastPartyPollMs = long.MinValue / 2;
        private bool _partyPollRequested = true;
        private bool _wasInCombat;
        private string _partyErrorLogged, _itemsLogged;
        private bool _manageKnown, _manageOpen;
        private string _manageWhy;
        // Accepted requests whose result has not been sent yet: seat|actionId.
        private readonly HashSet<string> _pendingManage = new HashSet<string>();
        private readonly List<Outcome> _outbox = new List<Outcome>();
        private int _trimLevel;
        private bool _trimLogged;
        private CombatSnapshot _iconFeed;
        private string _iconFeedKey;
        private long _iconFeedAt = -1;
        private volatile bool _pollRequested = true;
        private long _lastPollMs = long.MinValue / 2;
        private long _lastTickMs;
        private bool _guardEnabled = true;
        private ulong _derivedStamp = ulong.MaxValue;
        private bool _derivedGuardEnabled;
        private int _derivedClicker, _derivedCorner = -1;
        private string _guestAt;
        private PanelModel _panel = new PanelModel();
        private string _snapshotErrorLogged;
        // Version 3: link key, limits, where devices connect from.
        private volatile KeyBox _key = new KeyBox(SealedChannel.NewKey());
        private volatile bool _allowLegacy = true;
        private readonly HashSet<string> _forgotten = new HashSet<string>();
        private readonly Queue<string> _forgottenOrder = new Queue<string>();
        private readonly Dictionary<int, Where> _pendingWhere = new Dictionary<int, Where>();
        private readonly Dictionary<int, Where> _seatWhere = new Dictionary<int, Where>();
        private readonly Dictionary<int, string> _seatTokens = new Dictionary<int, string>();
        private long _sealLogAt = long.MinValue / 2;
        private int _sealLogSkipped;

        /// <param name="session">Already has its host seat.</param>
        /// <param name="guardSink">Called every pump with (blocked, reason); in game: NativeInputGuard.SetBlocked.</param>
        public CoopHub(Session session, IClock clock, IGameCombat game, ICoopTransport transport, Action<string> log,
                       Action<bool, string> guardSink = null, IGameParty party = null, IGameJourney journey = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _net = transport ?? throw new ArgumentNullException(nameof(transport));
            _log = log ?? (s => { });
            _guardSink = guardSink;
            _party = party;
            _tracker = new TurnTracker(session, _log);
            _tracker.CountsAsParty = () => !_partyOk;
            _session.HeroNames = NameOfHero;
            _lastTickMs = clock.NowMs;
            if (journey != null) _director = new DecisionDirector(session, clock, journey, _log, () => _tracker.Snapshot.InCombat) { Clicker = () => Clicker, ClearInn = (out string problem) => { problem = null; return Inn == null || Inn.Clear(out problem); } };
        }

        private readonly DecisionDirector _director;

        /// <summary>Group decisions (votes and ready checks); null when the hub was made without journey access.</summary>
        public DecisionDirector Decisions { get { return _director; } }

        /// <summary>
        /// For the input guard: the host clicked one of the game's own decision controls. True = swallow the click.
        /// Always false without journey access. Main thread.
        /// </summary>
        public bool OnNativeDecision(string kind, string optionId, string dialogType = null)
        {
            if (_director == null) return false;
            bool swallowed = _director.OnNativeClick(kind, optionId, dialogType);
            return swallowed;
        }

        /// <summary>For a host panel button: the host is ready for the open ready check ("Move on?" has no control in the game). False if none is open.</summary>
        public bool ReadyAsHost() { return _director != null && _director.ReadyAsHost(); }

        /// <summary>The open ready check as the host panel shows it; null when there is none.</summary>
        public Decisions.HostReadyCheck HostReadyCheck() { return _director == null ? null : _director.HostCheck(); }
        /// <summary>True while that same ready check is still open, so a late press never answers the next one.</summary>
        public bool IsReadyCheck(int id) { var c = HostReadyCheck(); return c != null && c.Id == id; }
        /// <summary>For a host panel button: the host says "no, keep going" to a ready check that can be declined (retreat). False otherwise.</summary>
        public bool DeclineAsHost() { return _director != null && _director.DeclineAsHost(); }

        /// <summary>For the guard's on-screen label after a swallowed click: "Which road? You: Left road. Waiting for Quinn." Null when nothing is being decided.</summary>
        /// <summary>The dice to draw on the Shared Screen; null when none are rolling.</summary>
        public Decisions.HostDice RollingDice() { return _director != null && _director.Dice != null ? _director.Dice : Inn == null ? null : Inn.Dice; }
        /// <summary>Roll was pressed: by a player on a phone (with the decision it was shown for), or on the Shared Screen (null).</summary>
        public void RollDice(int seat, string decision)
        {
            if (_director != null && _director.Dice != null) _director.Roll(seat, decision);
            else if (Inn != null && string.IsNullOrEmpty(decision)) Inn.RollNow(_clock.NowMs);
        }
        /// <summary>Who picked which region while that vote is open or just decided: option index, seat. For the marks on the region cards.</summary>
        public List<KeyValuePair<int, int>> RegionPicks()
        {
            var list = new List<KeyValuePair<int, int>>();
            if (_director == null) return list;
            if (!_director.ChoosingRegion) return _director.RegionWishes();
            PartyView p = _session.GetViewFor(Session.HostSeat).Party;
            if (p == null) return list;
            foreach (SeatPick x in p.Picks)
            {
                int index;
                if (int.TryParse(x.OptionId, out index)) list.Add(new KeyValuePair<int, int>(index, x.Seat));
            }
            return list;
        }

        public string DecisionNotice() { return _director == null ? null : _director.BannerLine(); }

        public Session Session { get { return _session; } }
        public TurnTracker Tracker { get { return _tracker; } }
        public int ConnectionCount { get { return _conns.Count; } }
        /// <summary>Latest character sheets and bag read from the game; null before the first good read or without party access.</summary>
        public PartySnapshot PartySnapshot { get { return _partySnap; } }

        /// <summary>Changes whenever any seat's view changed. Also the top-level "v" of every view.</summary>
        public ulong Stamp
        {
            get
            {
                IIconIndex icons = Icons;
                return _session.Version + _tracker.Revision + _partyRev + (icons == null ? 0UL : (ulong)(uint)icons.Revision) +
                       (_director == null ? 0UL : _director.Revision) + _detailRev;
            }
        }

        /// <summary>
        /// Optional: which icons exist. When set, views carry "icon" addresses and a newly stored
        /// icon makes a fresh view go out. Set once, before the first pump.
        /// </summary>
        public IIconIndex Icons { get; set; }
        /// <summary>Tokens, skill previews and the Shared Screen skill highlight; null = none of them.</summary>
        public IGameDetail Detail { get; set; }
        /// <summary>Hero selection and the Altar of Hope; null = neither.</summary>
        public CampFeed Camp { get; set; }
        public bool InFight { get { return _tracker.Snapshot.InCombat; } }
        /// <summary>The PC's mouse and keyboard for the host's phone; null = not possible.</summary>
        public PcRemote Pc { get; set; }

        /// <summary>The seat whose click on the PC the game is seeing now: the host's, or the guest's who uses the PC's mouse from a phone.</summary>
        public int Clicker { get { return Pc == null ? Session.HostSeat : Pc.Clicker(_clock.NowMs); } }

        private void TellPc(Conn c)
        {
            if (Pc == null || c.Seat == 0 || c.Closed || !c.HasView || c.Channel == null) return;
            bool may = Pc.May(c.Seat), panel = c.Seat != Session.HostSeat && Pc.PanelOpen;
            int told = (may ? 1 : 0) | (c.PcFront ? 2 : 0) | (panel ? 4 : 0);
            if (told == c.PcTold) return;
            c.PcTold = told;
            Send(c, new JsonOut().Obj().Str("type", "pcnote").Bool("may", may).Bool("front", c.PcFront).Bool("panel", panel).EndObj().ToString());
        }
        /// <summary>What each player is pointing at.</summary>
        public readonly Pointers Pointers = new Pointers();
        /// <summary>What the host's mouse rests on; null = not known.</summary>
        public Func<string> HostPointer { get; set; }
        private long _nextPointer;
        private string _hostAt;
        private bool _hostMarked;
        private string _mouseMark; // what the PC mouse last marked for seat 1; a tap on Player 1's phone replaces it
        /// <summary>
        /// True when seat 1's mark came from the PC mouse (the host sees their own cursor, so the Shared Screen leaves it
        /// out). A mark from Player 1's phone is false and is drawn like everyone else's.
        /// </summary>
        public bool HostMarkIsMouse { get { return _hostMarked && _mouseMark != null && Pointers.At(Session.HostSeat) == _mouseMark; } }
        private string _pickFor;
        private int _unpicked;
        /// <summary>The loot window; null = none.</summary>
        public LootFeed Loot { get; set; }
        /// <summary>The game itself reports every attack and what it did, so the order alone is not worth a line.</summary>
        public bool HitsLogged { get; set; }
        /// <summary>The Inn's shops and shares; null = none.</summary>
        public InnFeed Inn { get; set; }
        /// <summary>Opens or closes the host panel for a player's button; null = not possible.</summary>
        public Action TogglePanel { get; set; }
        /// <summary>The region map for the controllers; null = no map.</summary>
        public Decisions.MapFeed Map { get; set; }

        /// <summary>Host's panel toggle "Block my mouse on guest turns". Default on.</summary>
        public bool GuardEnabled
        {
            get { return _guardEnabled; }
            set { _guardEnabled = value; }
        }

        public bool GuardBlocked { get { Derive(); return _panel.GuardBlocked; } }
        public string GuardReason { get { Derive(); return _panel.GuardReason; } }

        /// <summary>Read model for the host panel; the same object until something changes. Do not modify.</summary>
        public PanelModel Panel { get { Derive(); return _panel; } }

        // ------------------------------------------------------------ link key (any thread)

        /// <summary>What goes after "#k=" in the join link: base64url of this launch's 32-byte key. A secret: show it only as the link or QR.</summary>
        public string KeyText { get { return _key.Text; } }

        /// <summary>Public name of the key (11 characters); the page sends it as /ws?kid=. Safe to log.</summary>
        public string KeyId { get { return _key.Id; } }

        /// <summary>For <c>MiniServer.KnownKeyId</c>. Safe on network threads.</summary>
        public bool IsKnownKeyId(string kid) { return TextEquals(kid, _key.Id); }

        /// <summary>
        /// The link (and QR text) for one address: "http://192.168.1.20:26953" or "https://play.example.dev/g/room/"
        /// becomes ".../#k=&lt;key&gt;". A trailing slash, query or fragment on the input is dropped. Null for an empty input.
        /// </summary>
        public string BuildJoinUrl(string baseUrl)
        {
            if (baseUrl == null) return null;
            string b = baseUrl.Trim();
            int cut = b.IndexOf('#');
            if (cut >= 0) b = b.Substring(0, cut);
            cut = b.IndexOf('?');
            if (cut >= 0) b = b.Substring(0, cut);
            b = b.TrimEnd('/');
            return b.Length == 0 ? null : b + "/#k=" + _key.Text;
        }

        /// <summary>
        /// Version 1 links (/ws?t=...). True for now so the build before the wiring task keeps working; the wiring
        /// task sets it to false. When false the server answers such a link 403 (see <see cref="HubServerLink"/>),
        /// and a plain connection that reaches the hub anyway is closed.
        /// </summary>
        public bool AllowLegacyToken { get { return _allowLegacy; } set { _allowLegacy = value; } }

        // ------------------------------------------------------------ any thread

        /// <summary>A connection opened, with what the server knows about it. Use this OR <see cref="NetConnected"/>, not both.</summary>
        public void NetOpened(ClientInfo info) { if (info != null) _queue.Enqueue(() => OnOpened(info)); }

        /// <summary>A plain (version 1) connection opened and nothing is known about where from.</summary>
        public void NetConnected(int connId) { _queue.Enqueue(() => OnOpened(new ClientInfo { Id = connId })); }
        public void NetText(int connId, string text) { _queue.Enqueue(() => OnText(connId, text)); }
        public void NetClosed(int connId) { _queue.Enqueue(() => OnClosed(connId)); }

        /// <summary>A game event arrived: read the game again on the next pump instead of waiting for the timer.</summary>
        public void RequestPoll() { _pollRequested = true; }
    }

    /// <summary>One device waiting for the host's Accept, with how it reached this PC.</summary>
    public sealed class PendingDetail
    {
        /// <summary>Wants to watch the screen share, not to play (docs/screen-share.md).</summary>
        public bool Watch;
        public int Id;
        public string Name;
        /// <summary>"this PC", "home network", "internet (relay)", "internet (router)", "internet (own port forward)", "internet (direct)", "internet (proxy)" or "unknown".</summary>
        public string How;
        /// <summary>Address to show: whole for the home network, first half only for the internet ("203.0.x.x"). May be "".</summary>
        public string From;
        /// <summary>It scanned the HOST CONTROLLER QR (Hub/HostClaim.cs): the panel asks "Yes, that's me" instead of "Let them in".</summary>
        public bool HostClaim;
        /// <summary>What the phone's page says it is ("Pixel 7", "iPhone"); a hint, not proof. May be "" or null.</summary>
        public string Device;
    }

    /// <summary>One seat with how its device last connected.</summary>
    public sealed class SeatDetail
    {
        public int Seat;
        public string Name;
        public bool IsHost;
        public bool Connected;
        public string How;
        public string From;
        /// <summary>False for the host seat.</summary>
        public bool CanKick;
    }

    /// <summary>
    /// Joins a hub and the web server for protocol version 3. Call once, after both exist and before
    /// <c>server.Start</c>, INSTEAD of subscribing the hub to the server's events by hand.
    /// </summary>
    public static class HubServerLink
    {
        public static void Wire(CoopHub hub, MiniServer server)
        {
            if (hub == null) throw new ArgumentNullException(nameof(hub));
            if (server == null) throw new ArgumentNullException(nameof(server));
            server.OnClientOpened += hub.NetOpened;
            server.OnText += hub.NetText;
            server.OnClientClosed += hub.NetClosed;
            server.KnownKeyId = hub.IsKnownKeyId;
            server.ShareKeyId = hub.IsShareKeyId;                // the host's screen share page (docs/screen-share.md)
            server.LegacyTokenAllowed = () => hub.AllowLegacyToken;
        }
    }
}
