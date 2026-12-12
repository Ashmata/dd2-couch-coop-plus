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
    /// Remote play: routes, saved settings, the PIN, the typed code and the remote part of the host panel.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        // ---------------------------------------------------------------- remote play

        private static readonly string[] RouteKeys = { "Use Auto Relay", "Use the router (UPnP or NAT-PMP)", "Use my own port forward", "Use the Cloudflare tunnel" };
        private static readonly string[] RouteHelp =
        {
            "On = friends far away can join through the relay (recommended; nothing to set up). Needs a \"Relay address\".",
            "On = the mod asks your router to open a port (UPnP or NAT-PMP). Shows your home internet address to the people you invite.",
            "On = use a port you forwarded in your router yourself (see \"My public address\"). Changes nothing on your network.",
            "On = Cloudflare's free quick tunnel. You install Cloudflare's program (cloudflared) yourself; the mod does not include it. See \"Tunnel program\"."
        };

        private void SetupRemote(int port)
        {
            try
            {
                BindSettings();
                string folder = null;
                try { folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location); } catch { }
                string relayUrl = _relayUrl, tunnelPath = _tunnelPath;
                // One RemoteAccess per route: each has its own router mapping and tunnel helper, so none can undo another.
                var routes = new RemoteRoutes(r => RemoteAccess.CreateDefault(new RemoteAccessOptions
                {
                    Port = port, Mode = RemoteRoutes.ModeOf(r),
                    // The router way keeps off the own port forward's outside port (docs/remote-wiring.md, "Router and own port forward").
                    AvoidExternalPort = r != RemoteRoute.Router ? null : (Func<int>)(() => { var rt = _routes; return rt == null ? 0 : rt.AvoidFor(RemoteRoute.Router); }),
                    Relay = r != RemoteRoute.Relay || relayUrl == null ? null : (Func<RelayLink>)(() =>
                    {
                        var link = new RelayLink(relayUrl, _relaySecret, port, _pageId, () => _hub.KeyId, RemoteLogLine);
                        link.LinkKeyText = () => { var h = _hub; return h == null ? null : h.KeyText; }; // typed codes (dd2-62)
                        return _relayLink = link;
                    })
                }, folder, r == RemoteRoute.Tunnel ? tunnelPath : null, HelperSha256, RouteLog(r)));
                routes.Log = RemoteLogLine;
                routes.BeforeStart = PrepareRoute;
                routes.OwnPortExternal = () =>
                {
                    string host;
                    int typed;
                    return RemotePanelPresenter.TryParseAddress(_manualAddress, out host, out typed) && typed > 0 ? typed : port;
                };
                foreach (RemoteRoute r in RemoteRoutes.All) routes.Preset(r, _switches[(int)r]);
                _routes = routes;
                var server = _server;
                if (server != null) server.AllowHomeNetwork = _home;
                _autoPending = _cfgAuto != null && _cfgAuto.Value;
                LogRaw(RemotePrefix + (_autoPending ? "ready, starting by itself" : "ready and off") + "; ways switched on: " + SwitchedOnWords()
                    + "; same Wi-Fi " + (_home ? "on" : "off") + "; link shown: " + RemotePanelPresenter.RouteLabel(_shown));
            }
            catch (Exception e)
            {
                _routes = null;
                LogRaw(RemotePrefix + "not available (" + e.GetType().Name + " " + e.Message + "); local play is not affected");
            }
        }

        private Action<string> RouteLog(RemoteRoute r)
        {
            string tag = r.ToString().ToLowerInvariant() + ": ";
            return line => RemoteLogLine(tag + line);
        }

        private string SwitchedOnWords()
        {
            var on = new List<string>();
            foreach (RemoteRoute r in RemoteRoutes.All) if (_switches[(int)r]) on.Add(RemotePanelPresenter.RouteLabel(r));
            return on.Count == 0 ? "none" : string.Join(", ", on.ToArray());
        }

        /// <summary>On the worker, just before a route starts: the own-port route takes the typed address.</summary>
        private void PrepareRoute(RemoteRoute r)
        {
            var routes = _routes;
            if (r != RemoteRoute.OwnPort || routes == null) return;
            var remote = routes.Runner(r) as RemoteAccess;
            if (remote == null) return;
            string host;
            int port;
            if (!RemotePanelPresenter.TryParseAddress(_manualAddress, out host, out port)) { host = null; port = 0; }
            remote.Options.ManualHost = host;
            remote.Options.ManualPort = port;
        }

        /// <summary>
        /// The connection switches live in the plugin's BepInEx settings file. The plugin's own object may already
        /// be destroyed by the game (its settings object is plain .NET and still works), hence no Unity null test.
        /// Without a settings file the defaults are used for this session only.
        /// </summary>
        private void BindSettings()
        {
            try
            {
                PluginInfo info;
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(Plugin.Guid, out info) || info == null) return;
                BaseUnityPlugin owner = info.Instance;
                if (ReferenceEquals(owner, null)) return;
                ConfigFile file = owner.Config;
                if (file == null) return;
                _cfgHome = file.Bind("Remote play", "Same Wi-Fi", true, "On = phones on the same Wi-Fi (home network) as this PC can join with the same-Wi-Fi link. Off = only this PC and the internet ways switched on below. A change here needs a game restart.");
                for (int i = 0; i < RouteKeys.Length; i++)
                    _cfgRoutes[i] = file.Bind("Remote play", RouteKeys[i], i == (int)RemoteRoute.Relay, RouteHelp[i]);
                _cfgShown = file.Bind("Remote play", "Link shown", RemoteRoute.Relay, "Which way's link and code the panel shows: Relay, Router, OwnPort or Tunnel. The arrows on the panel change it.");
                _cfgMode = file.Bind("Remote play", "How to connect", RemoteMode.Relay,
                    "Old setting from before the switches above; leave it at Relay. Any other value is turned into the matching switches once, then set back to Relay.");
                _relayUrl = RelayLink.CleanUrl(file.Bind("Remote play", "Relay address", DefaultRelay, "Where friends far away find your game. Empty = no relay (Auto Relay then says so on the panel).").Value);
                _tunnelPath = (file.Bind("Remote play", "Tunnel program", "", "Full path to cloudflared.exe if it is somewhere the mod does not look. Empty = look in Program Files\\cloudflared, the WinGet links folder and your PATH.").Value ?? "").Trim();
                if (_tunnelPath.Length == 0) _tunnelPath = null;
                _cfgAuto = file.Bind("Remote play", "Start with the game", false, "On = friends can join over the internet (private link and PIN) as soon as the game runs. Off until you press Turn On Remote Play on the F8 panel; after that it follows your last choice there (Stop switches it off again).");
                _cfgSpend = file.Bind("Altar of Hope", "Guests can spend candles", true, "On = guests can buy upgrades at the Altar of Hope from their phones.");
                if (_hub != null && _hub.Camp != null) _hub.Camp.GuestsMaySpend = _cfgSpend.Value;
                _cfgDrive = file.Bind("Guests", "Guests can drive and use the mouse", false, "On = guests can drive the coach and use this PC's mouse from their phones, inside the game window only.");
                if (_hub != null && _hub.Pc != null) _hub.Pc.GuestsMay = _cfgDrive.Value;
                _cfgWatchGate = file.Bind("Screen share", "Watchers need", WatchGate.PinAndAccept,
                    "What a device that opens the watch link must pass: PinAndAccept (the PIN when one is set, then your Accept, like a new player), AcceptOnly, or PinOnly.");
                if (_hub != null) _hub.WatchGate = _cfgWatchGate.Value;
                _cfgManual = file.Bind("Remote play", "My public address", "",
                    "Only for \"Use my own port forward\": your public address or name, optionally with :port. Empty = find it automatically.");

                RemoteMode old = _cfgMode.Value;
                if (old != RemoteMode.Relay && Enum.IsDefined(typeof(RemoteMode), old))
                {
                    bool relay, router, own, tunnel;
                    RemoteRoutes.FromLegacy(old, out relay, out router, out own, out tunnel);
                    _cfgRoutes[(int)RemoteRoute.Relay].Value = relay;
                    _cfgRoutes[(int)RemoteRoute.Router].Value = router;
                    _cfgRoutes[(int)RemoteRoute.OwnPort].Value = own;
                    _cfgRoutes[(int)RemoteRoute.Tunnel].Value = tunnel;
                    _cfgShown.Value = own ? RemoteRoute.OwnPort : router ? RemoteRoute.Router : tunnel ? RemoteRoute.Tunnel : RemoteRoute.Relay;
                    _cfgMode.Value = RemoteMode.Relay;
                    LogRaw(RemotePrefix + "old \"How to connect\" = " + old + " turned into the connection switches");
                }
                _home = _cfgHome.Value;
                for (int i = 0; i < _switches.Length; i++) _switches[i] = _cfgRoutes[i].Value;
                RemoteRoute shown = _cfgShown.Value;
                _shown = Enum.IsDefined(typeof(RemoteRoute), shown) ? shown : RemoteRoute.Relay;
                _manualAddress = (_cfgManual.Value ?? "").Trim();
            }
            catch (Exception e)
            {
                _cfgShown = null;
                _cfgManual = null;
                for (int i = 0; i < _cfgRoutes.Length; i++) _cfgRoutes[i] = null;
                LogRaw(RemotePrefix + "settings file not usable (" + e.GetType().Name + "); the connection switches are kept for this session only");
            }
        }

        private void RememberSettings()
        {
            try
            {
                for (int i = 0; i < _cfgRoutes.Length; i++)
                    if (_cfgRoutes[i] != null && _cfgRoutes[i].Value != _switches[i]) _cfgRoutes[i].Value = _switches[i];
                if (_cfgShown != null && _cfgShown.Value != _shown) _cfgShown.Value = _shown;
                if (_cfgManual != null && _cfgManual.Value != _manualAddress) _cfgManual.Value = _manualAddress;
            }
            catch (Exception e) { LogRaw(RemotePrefix + "could not save the settings (" + e.GetType().Name + ")"); }
        }

        /// <summary>The remote library logs from its own threads: lines wait here and are written from Update.</summary>
        private void RemoteLogLine(string line)
        {
            if (line == null) return;
            if (Interlocked.Increment(ref _remoteLogCount) > RemoteLogCap) { Interlocked.Decrement(ref _remoteLogCount); return; } // a flood is dropped, never blocks
            _remoteLog.Enqueue(line);
        }

        private void DrainRemoteLog(int max)
        {
            string line;
            while (max-- > 0 && _remoteLog.TryDequeue(out line))
            {
                Interlocked.Decrement(ref _remoteLogCount);
                LogRaw(RemotePrefix + line);
            }
        }

        private bool RemoteWanted { get { var r = _routes; return r != null && r.Wanted; } }

        /// <summary>"Start remote play" and "Try again": starts every switched-on way that is not already starting or on. The only place that lets the library touch the router or start the tunnel.</summary>
        private void StartRemote()
        {
            var routes = _routes;
            var hub = _hub;
            if (routes == null || hub == null || _closing) return;
            if (!routes.Wanted || !hub.PinRequired) hub.SetPin(CoopHub.GeneratePin()); // the PIN is on before any remote link exists
            LogRaw(RemotePrefix + "host switched remote play on (" + SwitchedOnWords() + ")");
            routes.Start();
            ApplyRemote(hub);
        }

        /// <summary>"Stop remote play", "Cancel" and "Turn off": every link stops working at once; the router and helper are tidied up in the background.</summary>
        private void StopRemote()
        {
            var routes = _routes;
            if (routes == null) return;
            bool was = routes.Wanted;
            routes.Stop();
            var homeCodes = _homeCodes;
            if (homeCodes != null) homeCodes.Forget(); // a code that is not shown must not work
            ApplyRemote(_hub); // allow-list, PIN and link go now, not a frame later
            if (was) LogRaw(RemotePrefix + "host switched remote play off");
        }

        private void RememberAuto(bool on)
        {
            try { if (_cfgAuto != null) _cfgAuto.Value = on; } catch { }
        }

        /// <summary>The arrows: which way is in view, and so whose link and code are shown. Changes nothing on the network.</summary>
        private void StepRemoteMode(int step)
        {
            _shown = RemotePanelPresenter.StepRoute(_shown, step);
            RememberSettings();
            ApplyRemote(_hub);
        }

        /// <summary>The switch of the way in view. While remote play is on, starts or stops that way only.</summary>
        private void ToggleRoute()
        {
            var routes = _routes;
            RemoteRoute r = _shown;
            bool on = !_switches[(int)r];
            _switches[(int)r] = on;
            RememberSettings();
            if (routes != null) routes.SetOn(r, on);
            LogRaw(RemotePrefix + RemotePanelPresenter.RouteLabel(r) + " switched " + (on ? "on" : "off") + " by the host");
            ApplyRemote(_hub);
        }

        /// <summary>Keeps the typed (or pasted) address of the host's own forwarded port. False = not an address (a message is shown).</summary>
        private bool SetManualAddress(string text)
        {
            string host;
            int port;
            if (!RemotePanelPresenter.TryParseAddress(text, out host, out port))
            {
                Flash(RemotePanelPresenter.BadAddress);
                return false;
            }
            _manualAddress = (text ?? "").Trim();
            RememberSettings();
            return true;
        }

        /// <summary>Start / Try Again with the own-port way in view: the address in the field counts. Never switches a way on by itself.</summary>
        private void UseManualAddress(string text)
        {
            if (!SetManualAddress(text)) return;
            var routes = _routes;
            if (routes != null && routes.Wanted && routes.IsOn(RemoteRoute.OwnPort)) routes.Restart(RemoteRoute.OwnPort);
            StartRemote();
        }

        /// <summary>
        /// Apply beside the address field: keeps the address and, when the own-port way is already on, starts that way
        /// again so the new address is the one in the link. Never switches anything on.
        /// </summary>
        private void ApplyManualAddress(string text)
        {
            if (!SetManualAddress(text)) return;
            var routes = _routes;
            if (routes == null || !routes.Wanted || !routes.IsOn(RemoteRoute.OwnPort)) return;
            routes.Restart(RemoteRoute.OwnPort);
            LogRaw(RemotePrefix + "own port forward started again with the address the host applied");
            ApplyRemote(_hub);
        }

        private void NewPin()
        {
            var hub = _hub;
            if (hub == null || !RemoteWanted) return;
            hub.SetPin(CoopHub.GeneratePin());
            LogRaw(RemotePrefix + "host asked for a new PIN"); // the PIN itself is never logged
        }

        /// <summary>
        /// Once per frame: when a way's snapshot, a switch or the host's choice changed, hand the web server the exact
        /// outside addresses of every way that is on, keep the PIN rule, and rebuild the link of the way in view.
        /// Cheap on an ordinary frame: a few reference comparisons.
        /// </summary>
        private void ApplyRemote(CoopHub hub)
        {
            var server = _server;
            var routes = _routes;
            if (routes == null || hub == null || server == null) return;
            bool changed = _sum == null || routes.Revision != _seenRev || _shown != _seenShown;
            foreach (RemoteRoute r in RemoteRoutes.All)
            {
                RemoteStatus st = routes.Runner(r).Status;
                if (!ReferenceEquals(st, _seenRun[(int)r])) { _seenRun[(int)r] = st; changed = true; }
            }
            if (!changed) return;
            _seenRev = routes.Revision;
            _seenShown = _shown;
            var now = new RemoteStatus[RemoteRoutes.All.Length];
            foreach (RemoteRoute r in RemoteRoutes.All) now[(int)r] = routes.StatusOf(r);
            RoutesSummary sum = routes.Summary(RemotePanelPresenter.RouteLabel);
            _routeNow = now;
            _sum = sum;
            _remoteGen++;

            bool wanted = routes.Wanted;
            // Words only: the Host a guest used tells the hub which way it came in.
            hub.SetRouteHosts(RemotePanelPresenter.RouteHosts(now));
            if (sum.Phase == RemotePhase.On) server.SetRemoteAllowList(sum.AllowedHosts, sum.AllowedOrigins);
            else server.ClearRemoteAllowList();

            // PIN: required from the press of Start until remote play is off or every way has failed.
            bool pin = wanted && sum.Phase != RemotePhase.Failed;
            if (pin && !hub.PinRequired) hub.SetPin(CoopHub.GeneratePin());
            if (!pin && hub.PinRequired) hub.SetPin(null);

            // The link is the one of the way in view, or none: never another way's in its place.
            RemoteStatus shown = now[(int)_shown];
            string url = wanted && shown.Phase == RemotePhase.On && shown.BaseUrl != null ? hub.BuildJoinUrl(shown.BaseUrl) : null;
            if (url != _remoteUrl)
            {
                _remoteUrl = url;
                if (_qrPick == QrLink.Home) _qrPick = QrLink.Watch; // a fresh internet link: its code is the one shown
            }
            foreach (RemoteRoute r in RemoteRoutes.All)
            {
                RemoteStatus s = now[(int)r];
                string said = s.Phase + ": " + s.Step;
                if (said == _routeSaid[(int)r]) continue;
                _routeSaid[(int)r] = said;
                if (!wanted) continue; // "switched off" is logged once by StopRemote
                // BaseUrl carries no secret (the key is added only for the panel), so it may be logged.
                LogRaw(RemotePrefix + r.ToString().ToLowerInvariant() + " " + said
                    + (s.Phase == RemotePhase.On ? "  [" + s.Method + ", " + s.BaseUrl + "]" : "")
                    + (s.Phase == RemotePhase.Failed && !string.IsNullOrEmpty(s.Detail) ? "  [" + s.Detail + "]" : ""));
            }
        }

        /// <summary>The "Remote play" section for this frame; the same object until something it shows changed.</summary>
        private static string RelayHostName(string url)
        {
            try { return string.IsNullOrEmpty(url) ? null : new Uri(url).Host; } catch { return null; }
        }

        /// <summary>
        /// The desk whose code is shown and taken at this PC's own address: a code made here while it lives, else the
        /// relay's (a relay code works here too), else the home desk with no code. Network threads call it.
        /// </summary>
        private TypedCodeDesk CodeDeskNow()
        {
            TypedCodeDesk home = _homeCodes;
            if (home != null && home.Code != null) return home;
            RelayLink relay = _relayLink;
            return relay != null && relay.Linked ? relay.Codes : home;
        }

        /// <summary>"Code to Type" / "New Code": from the relay when its line is up (works both ways), else made here.</summary>
        private void NewTypedCode()
        {
            RelayLink relay = _relayLink;
            TypedCodeDesk home = _homeCodes;
            if (relay != null && relay.Linked)
            {
                if (home != null) home.Forget();
                relay.Codes.Ask();
            }
            else if (home != null)
            {
                if (relay != null) relay.Codes.Forget();
                home.AskHere();
            }
        }

        private RemotePanelModel RemoteModelFor(CoopHub hub)
        {
            var routes = _routes;
            RoutesSummary sum = _sum;
            if (routes == null || hub == null || sum == null)
            {
                if (_remoteModel == null || _rmGen != -1) { _rmGen = -1; _remoteModel = RemotePanelPresenter.Build(null); }
                return _remoteModel;
            }
            bool on = routes.Wanted && sum.Phase == RemotePhase.On;
            string pin = hub.Pin;
            int paused = on ? hub.JoinsPausedSeconds : 0;
            List<SeatDetail> seats = on ? hub.GetSeatDetails() : null;
            TypedCodeDesk desk = on ? CodeDeskNow() : null; // typed codes (dd2-62), also without the relay
            string typed = desk == null ? null : desk.Code ?? "", problem = desk == null ? null : desk.Problem;
            int typedSeconds = desk == null ? 0 : desk.SecondsLeft;
            bool typedWaiting = desk != null && desk.Waiting, typedHome = desk != null && desk.HomeOnly;
            string typedSaid = typed + "|" + (typedSeconds + 59) / 60 + "|" + problem + "|" + typedWaiting + "|" + typedHome;
            if (_remoteModel != null && _rmGen == _remoteGen && pin == _rmPin && paused == _rmPaused && _remoteUrl == _rmUrl && ReferenceEquals(seats, _rmSeats) && typedSaid == _rmTyped) return _remoteModel;
            _rmGen = _remoteGen; _rmPin = pin; _rmPaused = paused; _rmUrl = _remoteUrl; _rmSeats = seats; _rmTyped = typedSaid;
            RemoteStatus shown = _routeNow[(int)_shown];
            _remoteModel = RemotePanelPresenter.Build(new RemotePanelInput
            {
                Status = shown, Overall = sum, Wanted = routes.Wanted, Route = _shown, Switches = (bool[])_switches.Clone(), Routes = _routeNow,
                RelayHost = RelayHostName(_relayUrl), Pin = pin, JoinsPausedSeconds = paused, Link = _remoteUrl,
                TypedCode = typed, TypedCodeSeconds = typedSeconds, TypedCodeWaiting = typedWaiting, TypedCodeProblem = problem, TypedCodeHomeOnly = typedHome,
                Seats = seats, LanAddress = _lanAddress, Port = shown.Port
            });
            return _remoteModel;
        }

        private void EnsureSubscribed()
        {
            if (_listeners.Subscribed || Time.unscaledTime < _nextSubscribeTry) return;
            _nextSubscribeTry = Time.unscaledTime + SubscribeRetrySeconds;
            if (!GameCombatApi.EventBusReady()) return; // too early: the game's event bus does not exist yet
            string error;
            if (_listeners.TrySubscribe(out error)) Log("listening to game events");
            else if (!_subscribeFailureLogged)
            {
                _subscribeFailureLogged = true;
                Log("could not subscribe to game events; relying on the 0.2 s poll: " + error);
            }
        }
    }
}
