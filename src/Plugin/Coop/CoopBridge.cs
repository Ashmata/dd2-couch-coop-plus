using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using Dd2CouchCoopPlus.Plugin.Qr;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The only Unity-facing class of the co-op bridge: owns the session, the web server and the hub,
    /// pumps the hub once per frame and shows the host panel (F8) and the shared-screen banner.
    /// The themed panel is drawn by <see cref="HostPanel"/> (Coop/Panel); this class gathers what it shows, carries out
    /// its buttons, and keeps the old plain panel as the fallback (Shift+F8, or automatically if theming fails).
    /// It also owns remote play (<see cref="RemoteAccess"/>): nothing on the network changes until the host presses
    /// "Start remote play", and everything is undone on Stop, on quitting and when this component is destroyed.
    /// </summary>
    public partial class CoopBridge : MonoBehaviour
    {
        public const int DefaultPort = 26953;
        private const int ExtraPorts = 4;
        private const string Prefix = "[Dd2CouchCoopPlus][coop] ";
        private const float SubscribeRetrySeconds = 2f;
        private const long ToggleDebounceMs = 250;
        /// <summary>A red message at the bottom of F8 stays this long; a long one stays longer (see FlashMs).</summary>
        private const long MessageMs = 8000;
        /// <summary>While F8 is open the home-network addresses are read again this often (and once when it opens).</summary>
        private const float HomeScanSeconds = 5f;
        private const string PanelPrefix = "[Dd2CouchCoopPlus][panel] ";
        private const string RemotePrefix = "[Dd2CouchCoopPlus][remote] ";
        private const int RemoteLogCap = 500;
        private const int RemoteLogPerFrame = 40;
        private const float PanelWidth = 440f;
        private const float QrSize = 220f;

        private sealed class ServerTransport : ICoopTransport
        {
            private readonly MiniServer _server;
            public ServerTransport(MiniServer server) { _server = server; }
            public bool Send(int connId, string text) { return _server.Send(connId, text); }
            public void Close(int connId, int code, string reason) { _server.Close(connId, code, reason); }
        }

        private Session _session;
        private CryptoRandom _random;
        private StopwatchClock _clock;
        private Adapter.GameHits _hits;
        private MiniServer _server;
        private CoopHub _hub;
        /// <summary>The running hub, for tools used while developing the mod. Null until started.</summary>
        internal static CoopHub LiveHub;
        // Real game icons for the controller page: made in memory from the running game's art, never written to disk.
        private IconStore _icons;
        private IconHarvester _harvester;
        private ulong _iconsFedAt = ulong.MaxValue;
        private CombatSnapshot _iconsFedSnap;
        private bool _iconKeyDead;
        private long _lastReportMs = -ToggleDebounceMs;
        private readonly GameCombatApi.Listeners _listeners = new GameCombatApi.Listeners();
        private float _nextSubscribeTry;
        private bool _subscribeFailureLogged;

        // The home-network (LAN) addresses a phone can reach; never 127.0.0.1. _urls holds the join link of each.
        private readonly HomeAddresses _homeList = new HomeAddresses();
        private readonly List<string> _urls = new List<string>();
        private int _homePort;
        private float _nextHomeScan;
        private int _homeScanBusy;                                   // 1 while a scan runs on a worker thread
        private volatile List<NetInfo.Candidate> _homeScanned;       // a finished scan, taken by Update
        private string _status = HostFlow.GettingReady;

        // UI state. Button presses are queued here and carried out in Update, never in the middle of drawing.
        private readonly List<Action> _uiActions = new List<Action>();
        private bool _showPanel;
        private bool _greeted; // the panel (with the code to scan) has opened by itself on the main menu, or the host already used F8
        private bool _guiDead;
        private bool _newInputDead;
        private long _lastToggleMs = -ToggleDebounceMs;
        private string _message;
        private long _messageUntilMs;
        private Texture2D _bgTex;
        private Texture2D _qrTex;
        private string _qrFor;
        private GUIStyle _panelStyle, _label, _small, _title, _button, _toggle, _banner, _tag;
        private readonly PingLine _ping = new PingLine(); // the newest ping under the banner

        // Themed panel (Coop/Panel). _frame is what one frame shows: gathered on the layout pass and used unchanged for
        // every other pass of that frame, so the set of controls can never differ between them.
        private HostPanel _panel;
        private HostPanelActions _actions;
        private ConfigEntry<bool> _cfgSpend, _cfgDrive, _cfgWait, _cfgOwn, _cfgShield;
        private ShareBrowser _shareBrowser;
        private ShareTitleLock _shareTitle;                     // the game window's unique title while a share starts
        private bool _shareRetried;                             // the one automatic retry after "not the game" was used
        private readonly HostPanelModel _frame = new HostPanelModel();
        private bool _frameReady, _framePlain, _frameSkip, _nextFontAsked;
        private string _copied;
        private float _plainHeight = 1056f;
        private bool _shieldInstalled, _shieldErrorLogged;
        private string _plainBannerFor, _plainBannerText;
        private int _asideFor = -1;
        private long _copiedUntilMs;

        // Remote play. _routes is made once the server has its port: one RemoteAccess per way in (relay, router, own
        // port), each switched on or off by the host. The library works on its own threads and this class only
        // reads the snapshots each frame. Start/Stop run on one background chain inside RemoteRoutes, in order,
        // because Stop may wait up to about three seconds for the router.
        private RemoteRoutes _routes;
        private volatile bool _closing;
        // The host's switches (settings file "Remote play"), by (int)RemoteRoute, and the way whose link is shown.
        private readonly bool[] _switches = { true, false, false };
        private bool _home = true;
        private RemoteRoute _shown = RemoteRoute.Relay;
        private readonly ConfigEntry<bool>[] _cfgRoutes = new ConfigEntry<bool>[3];
        private ConfigEntry<bool> _cfgHome;
        private ConfigEntry<string> _cfgShown;
        // What ApplyRemote last saw and worked out; RemoteModelFor reads it.
        private int _seenRev = -1;
        private RemoteRoute _seenShown;
        private readonly RemoteStatus[] _seenRun = new RemoteStatus[3];
        private readonly string[] _routeSaid = new string[3];
        private RemoteStatus[] _routeNow = new RemoteStatus[3];
        private RoutesSummary _sum;
        private int _remoteGen;
        private string _manualAddress = "";
        private readonly string _relaySecret = RelayLink.NewSecret();
        private string _relayUrl, _pageId; // the relay (relay/README.md): null until an address is set
        private volatile RelayLink _relayLink; // typed codes: the newest relay line, for its code desk
        private volatile TypedCodeDesk _homeCodes; // typed codes made without the relay: home network, router way, own port
        private float _homeCodesTickAt;
        private ConfigEntry<string> _cfgMode;
        private ConfigEntry<string> _cfgManual;
        /// <summary>The relay run by Ashmatonia Studios (relay/README.md). The mod only calls it after the host has pressed Start Remote Play.</summary>
        public const string DefaultRelay = "https://play.ashmatonia.dev/";
        private ConfigEntry<bool> _cfgAuto;   // remote play starts with the game; follows the host's last choice
        private bool _autoPending;
        private string _remoteUrl;   // full link with its key; null unless remote play is on
        private QrLink _qrPick;      // which link the one code is made from (Coop/Panel/HostFlow.cs)
        private bool _qrTooLong;
        private string _lanAddress;
        private readonly ConcurrentQueue<string> _remoteLog = new ConcurrentQueue<string>();
        private int _remoteLogCount;
        // The section's model is rebuilt only when one of these changes.
        private RemotePanelModel _remoteModel;
        private int _rmGen = -1;
        private string _rmUrl, _rmTyped;
        private List<SeatDetail> _rmSeats;

        private static void Log(string line)
        {
            // BepInEx log sources are thread-safe; network threads call this too.
            try
            {
                var l = Plugin.Log;
                if (l != null) l.LogInfo(Prefix + DateTime.Now.ToString("HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture) + line); // the time lets "it stuttered at ten to two" be found
            }
            catch { }
        }

        private static void LogRaw(string line)
        {
            try
            {
                var l = Plugin.Log;
                if (l != null) l.LogInfo(line);
            }
            catch { }
        }

        // ---------------------------------------------------------------- lifecycle

        private void Start()
        {
            _clock = new StopwatchClock(); // first: F8 needs it even when the start fails below
            StartUpdates(); // one background check, before anything else can fail (Bridge/Updates.cs)
            try
            {
                var page = PageFiles.LoadPage(typeof(CoopBridge).Assembly);
                if (page == null)
                {
                    _status = HostFlow.PageMissing;
                    Log("ERROR controller page missing from the plugin file");
                    return;
                }

                _pageId = RelayLink.PageId(page);
                _random = new CryptoRandom();
                _session = new Session(_random, _clock);
                _session.CreateHostSeat("Host");

                var server = new MiniServer(page, s => Log("web: " + s)); // no token: a version 1 link (/ws?t=...) can never be accepted
                var hub = new CoopHub(_session, _clock, new GameCombatAdapter(), new ServerTransport(server), Log, NativeInputGuard.SetBlocked, new GamePartyAdapter(),
                                      new GameJourneyAdapter()); // group decisions: forks, encounters, the Inn (docs/group-decisions.md)
                HubServerLink.Wire(hub, server); // events, the link key check and the version 1 switch
                // Typed codes through this PC's own address (docs/typed-code.md, "Home network").
                _homeCodes = new TypedCodeDesk(TypedCodeDesk.HomeRoom, () => hub.KeyText, _ => { }, RemoteLogLine);
                server.CodeDoor = new CodeDoor(CodeDeskNow);
                server.SharePage = PageFiles.LoadResource(typeof(CoopBridge).Assembly, "Web.page.share.html"); // docs/screen-share.md
                hub.AllowLegacyToken = false;
                LoadDice();
                hub.Detail = new GameDetailAdapter();
                hub.Map = new MapFeed(new GameMapAdapter());
                hub.Camp = new CampFeed(new Adapter.Camp.GameCampApi(), _session, Log) { GuestsMaySpend = _cfgSpend == null || _cfgSpend.Value };
                hub.Inn = new InnFeed(new Adapter.Camp.GameInnApi(), _session, () => _random.Roll(20)) { Log = Log };
                ShopGate.ToCart = id => { var h = _hub; return h != null && h.Inn != null && h.Inn.ShelfClick(id); };
                ShopGate.MayLeave = () => { var h = _hub; return h == null || h.Inn == null || h.Inn.HostLeaves(); };
                Icons.GameIconSources.Loader = this;
                hub.Pc = new PcRemote(new Adapter.PcInput()) { GuestsMay = _cfgDrive != null && _cfgDrive.Value };
                hub.Camp.Clicker = () => hub.Clicker;
                hub.Loot = new LootFeed(new Adapter.GameLootApi(), _session);
                hub.Screens = new ScreenFeed(new Adapter.Screens.GameScreensApi(), _session, Log);
                hub.Dropping = new DropFeed(new Adapter.Dropping.GameDropApi(), _session, Log); // "Drop from bag" (Hub/Dropping.cs)
                hub.Selling = new SellFeed(new Adapter.Selling.GameSellApi(), _session, Log); // selling from the shared bag (Hub/Selling.cs)
                if (_hits != null) _hits.Stop();
                _hits = new Adapter.GameHits(new HitLog(_session.AddNotice), () => _clock.NowMs);
                hub.HitsLogged = true;
                PartyGate.MayEmbark = () => { var h = _hub; return h == null || h.Camp == null || h.Camp.EmbarkPressed(); };
                if (hub.Inn != null) hub.Inn.Clicker = ms => hub.Pc.Clicker(_clock.NowMs, ms);
                hub.HostPointer = Adapter.GameMarks.UnderMouse;
                hub.TogglePanel = () => _uiActions.Add(() => PanelKey(false, false, false));

                var icons = new IconStore();
                hub.Icons = icons;
                var dice = new DiceAssets(typeof(CoopBridge).Assembly);
                // Runs on network threads: the store is thread-safe and holds plain bytes only.
                server.ExtraGet = path =>
                {
                    HttpAsset die = dice.Get(path);
                    if (die != null) return die;
                    byte[] png;
                    return icons.TryGet(IconStore.KeyFromPath(path), out png)
                        ? new HttpAsset { Body = png, ContentType = "image/png", CacheControl = "public, max-age=86400" }
                        : null;
                };
                _icons = icons;
                _harvester = new IconHarvester(icons, LogRaw); // the harvester brings its own "[Dd2CouchCoopPlus][icons]" prefix
                for (int i = 0; ; i++)
                {
                    try { server.Start(DefaultPort + i); break; }
                    catch (System.Net.Sockets.SocketException e)
                    {
                        Log("port " + (DefaultPort + i) + " unavailable (" + e.SocketErrorCode + ")");
                        if (i >= ExtraPorts) throw;
                    }
                }
                _server = server;
                _hub = hub;
                LiveHub = hub;

                Action poll = hub.RequestPoll;
                _listeners.StateChangedCb = (from, to, actor, team) => poll();
                _listeners.BeginCb = (index, isLoad) => poll();
                _listeners.ResultCb = text => poll();
                _listeners.RoundCb = round => poll();
                _listeners.FinalizedCb = (performer, skill, targets) => poll();
                _listeners.InputCb = state => poll();

                var notes = new List<string>();
                var candidates = NetInfo.FindLanAddresses(notes);
                foreach (var n in notes) Log("network note: " + n);
                _homePort = server.Port;
                // 127.0.0.1 (this PC only) is never in the list: a phone cannot open it, so no QR code is made from it.
                // The server still answers on it, for the mod's own share window and a browser on this PC.
                ApplyHomeScan(hub, candidates, true);
                _status = HostFlow.GettingReady;
                Log("ready on port " + server.Port + ", link key id " + hub.KeyId + ". F8 shows the F8 panel with the QR code to scan");

                // The host's own mouse may only change the host's heroes on the game's screens (or a taken-over player's).
                NativeInputGuard.HostMayManageHero = HostMayManage;
                NativeInputGuard.OwnerNameForHero = OwnerName;
                // The host's clicks on the game's own decision controls become the host's vote or "ready" while guests are connected.
                NativeInputGuard.NativeDecisionHandler = (kind, optionId) =>
                {
                    var h = _hub;
                    return h != null && h.OnNativeDecision(kind.ToString(), optionId, NativeInputGuard.DecisionDialogType);
                };
                NativeInputGuard.LastDecisionNotice = () => { var h = _hub; return h == null ? null : h.DecisionNotice(); };
                hub.VoteGaps = () => NativeInputGuard.VoteGapsLine; // F8's bottom line names the votes a game update switched off
                SetupRemote(server.Port);
            }
            catch (Exception e)
            {
                _status = HostFlow.StartFailed(HostFlow.StartProblem(e is System.Net.Sockets.SocketException, e.Message));
                Log("ERROR failed to start: " + e.GetType().Name + " " + e.Message);
                StopAll();
            }
        }

        private void RunUiActions()
        {
            if (_uiActions.Count == 0) return;
            var todo = _uiActions.ToArray();
            _uiActions.Clear();
            foreach (var a in todo)
            {
                try { a(); }
                catch (Exception e) { Log("panel action error: " + e.GetType().Name + " " + e.Message); }
            }
        }

        private bool _noHubLogged;

        /// <summary>
        /// The mod could not start. F8 still opens the panel, which then says why and what to do, and it opens by itself
        /// once on the main menu.
        /// </summary>
        private void PanelWithoutHub()
        {
            try
            {
                PanelKeysViaInputSystem();
                RunUiActions();
                if (!_greeted && Adapter.Journey.GameJourneyApi.AtMainMenu && !TitleScreen.Opening) { _greeted = true; _showPanel = true; Log("panel shown (the mod did not start)"); }
                var panel = _panel;
                if (panel != null) panel.Tick(Time.unscaledTime);
            }
            catch (Exception e)
            {
                if (!_noHubLogged) Log("panel error without a hub: " + e.GetType().Name + " " + e.Message);
                _noHubLogged = true;
            }
        }

        private void Update()
        {
            DiceSound.Tick();
            if (_autoPending && _hub != null && _routes != null) { _autoPending = false; StartRemote(); }
            UpdateShield();
            var hub = _hub;
            if (hub == null) { PanelWithoutHub(); return; }
            try
            {
                EnsureSubscribed();
                PanelKeysViaInputSystem();
                PumpHomeScan(hub);
                if (!_greeted && Adapter.Journey.GameJourneyApi.AtMainMenu && !TitleScreen.Opening && Connected()) { _greeted = true; _showPanel = true; Log("panel shown (main menu)"); }
                var panel = _panel;
                if (panel != null) panel.Tick(Time.unscaledTime);

                RunUiActions();
                DrainRemoteLog(RemoteLogPerFrame);
                ApplyRemote(hub);
                var homeCodes = _homeCodes;
                if (homeCodes != null && Time.unscaledTime >= _homeCodesTickAt) { _homeCodesTickAt = Time.unscaledTime + 1f; homeCodes.Tick(); }
                hub.Pump();
                var share = _shareBrowser;
                if (share != null)
                {
                    share.Keep();                                    // off screen, and the focus stays with the game
                    PumpShareTitle(hub, share);                      // the unique title goes back; one retry if another window was picked
                    // It could not pick the game window by itself (or picked something else): close it, never a picker.
                    if (hub.ShareProblem != null && share.Running) { share.Close(); Log("screen share window closed: " + hub.ShareProblem); }
                }
                PumpIcons(hub);
            }
            catch (Exception e)
            {
                // Once, then every half minute with the count: never a line per frame.
                string line = "update error: " + e.GetType().Name + " " + e.Message;
                _updateErrors++;
                if (line != _updateError || Time.unscaledTime >= _updateErrorAt)
                {
                    Log(line + (_updateErrors > 1 ? " (" + _updateErrors + " times so far)" : ""));
                    _updateError = line;
                    _updateErrorAt = Time.unscaledTime + 30f;
                }
            }
        }
        private string _updateError;
        private float _updateErrorAt;
        private int _updateErrors;

        /// <summary>
        /// The home-network addresses are read again when F8 opens and every few seconds while it stays open, so a PC
        /// that got Wi-Fi after the game started (or changed network) shows a link that works. The scan runs on a
        /// worker thread; this only starts it and takes the answer, so a frame costs two comparisons.
        /// </summary>
        private void PumpHomeScan(CoopHub hub)
        {
            var done = _homeScanned;
            if (done != null)
            {
                _homeScanned = null;
                ApplyHomeScan(hub, done, false);
            }
            if (!_showPanel) { _nextHomeScan = 0f; return; }   // the next opening scans at once
            if (Time.unscaledTime < _nextHomeScan || Interlocked.CompareExchange(ref _homeScanBusy, 1, 0) != 0) return;
            _nextHomeScan = Time.unscaledTime + HomeScanSeconds;
            Task.Run(() =>
            {
                try { _homeScanned = NetInfo.FindLanAddresses(new List<string>()); }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref _homeScanBusy, 0); }
            });
        }

        /// <summary>Takes a scan. When the addresses changed, the links are made again (the QR code follows the link by itself).</summary>
        private void ApplyHomeScan(CoopHub hub, List<NetInfo.Candidate> found, bool first)
        {
            var addresses = new List<string>();
            var names = new List<string>();
            foreach (var c in found) { addresses.Add(c.Address); names.Add(c.Name); }
            if (!_homeList.Update(addresses, names) && !first) return;
            _urls.Clear();
            // The link is the secret (its #k= part), so it is never logged: the panel's QR code and Copy link carry it.
            for (int i = 0; i < _homeList.Count; i++)
            {
                _urls.Add(hub.BuildJoinUrl("http://" + _homeList.Address(i) + ":" + _homePort));
                Log("address http://" + _homeList.Address(i) + ":" + _homePort + "/  (" + _homeList.Name(i) + ")");
            }
            _lanAddress = _homeList.Best;
            hub.LanAddress = _lanAddress;
            _asideFor = -1;
            _remoteGen++;                                       // the router steps name this PC's address
            if (_homeList.Count == 0) Log("no home-network address found" + (first ? "" : " any more") + "; phones in the room can join through remote play only");
            else if (!first) Log("the home-network addresses changed; the links and the QR code were made again");
        }

        /// <summary>After the hub read the fight: tell the icon harvester what is on the table and let it do a little work.</summary>
        private void PumpIcons(CoopHub hub)
        {
            var harvester = _harvester;
            if (harvester == null) return;
            IconHarvester.OrderBusy = hub.Tracker.InFlight;
            ulong rev = hub.Tracker.Revision;
            // In a fight this is the fight; outside one, a party hero's sheet skills dressed as a turn (see CoopHub.IconFeed).
            // Item pictures are asked for by the party adapter itself on every read (IconHarvester.RequestItems).
            CombatSnapshot feed = hub.IconFeed();
            if (_hits != null) _hits.Update();
            if (rev != _iconsFedAt || !ReferenceEquals(feed, _iconsFedSnap))
            {
                _iconsFedAt = rev;
                _iconsFedSnap = feed;
                harvester.Feed(feed);
            }
            if (F6ViaInputSystem()) ReportIcons();
            harvester.Tick(Time.unscaledTime);
        }

        private void ReportIcons()
        {
            long now = _clock == null ? 0 : _clock.NowMs;
            if (now - _lastReportMs < ToggleDebounceMs) return;
            _lastReportMs = now;
            var harvester = _harvester;
            if (harvester != null) harvester.Report(Time.unscaledTime);
        }

        private bool F6ViaInputSystem()
        {
            if (_iconKeyDead) return false;
            try { return NewInputF6(); }
            catch (Exception)
            {
                _iconKeyDead = true;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewInputF6()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb.f6Key.wasPressedThisFrame;
        }

        // ---------------------------------------------------------------- hero ownership for the native-screen guard

        /// <summary>Asked by the input guard on the main thread. On any doubt the host is let through: a stuck host is worse.</summary>
        private bool HostMayManage(uint heroId)
        {
            var hub = _hub;
            if (hub == null) return true;
            try { return hub.Session.CanManage(hub.Clicker, heroId); } // the owner, or the host with takeover of the owner's seat
            catch { return true; }
        }

        private string OwnerName(uint heroId)
        {
            var hub = _hub;
            if (hub == null) return null;
            try { return hub.Session.NameOf(hub.Session.OwnerOf(heroId)); }
            catch { return null; }
        }
    }
}
