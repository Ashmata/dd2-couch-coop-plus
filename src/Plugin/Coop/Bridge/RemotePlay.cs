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
    /// Remote play: routes, saved settings, the new link, the typed code and the remote part of the host panel.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        // ---------------------------------------------------------------- remote play

        private static readonly string[] RouteKeys = { "Use Auto Relay", "Use the router (UPnP or NAT-PMP)", "Use my own port forward" };
        private static readonly string[] RouteHelp =
        {
            "On = friends far away can join through the relay (recommended; nothing to set up). Needs a \"Relay address\".",
            "Advanced, less tested than Auto Relay; leave it off if Auto Relay works. On = the mod asks your router to open a port (UPnP or NAT-PMP port mapping), so this PC can be reached from the internet. The phone page then arrives over plain http (not encrypted), so someone on the network path could change it; game messages stay encrypted. Shows your home internet address to the people you invite.",
            "Advanced, less tested than Auto Relay; leave it off if Auto Relay works. On = use a port you forwarded in your router yourself (manual TCP port forwarding; see \"My public address\"), so this PC can be reached from the internet. The phone page then arrives over plain http (not encrypted), so someone on the network path could change it; game messages stay encrypted. Shows your home internet address to the people you invite. The mod changes nothing on your network."
        };

        private void SetupRemote(int port)
        {
            try
            {
                BindSettings();
                string relayUrl = _relayUrl;
                // One RemoteAccess per route: each has its own router mapping and relay line, so none can undo another.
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
                }, RouteLog(r)));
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
                // Both are kept as plain words, so a word an earlier version saved ("Tunnel", "Auto", "TunnelOnly") is read
                // and turned into the relay here (RemoteRoutes.ShownFromSaved, FromLegacy) instead of failing to load.
                _cfgShown = file.Bind("Remote play", "Link shown", RemoteRoute.Relay.ToString(), "Which way's link and code the panel and the invite show: Relay, Router or OwnPort. \"Invite link from\" on the panel (Players & Settings, \"Remote Play: How It Connects\") changes it. Anything else counts as Relay.");
                _cfgMode = file.Bind("Remote play", "How to connect", RemoteMode.Relay.ToString(),
                    "Old setting from before the switches above; leave it at Relay. DirectOnly or Manual is turned into the matching switch once; Auto or TunnelOnly (the Cloudflare tunnel, removed in 1.0.2) becomes Auto Relay. Then it is set back to Relay.");
                _relayUrl = RelayLink.CleanUrl(file.Bind("Remote play", "Relay address", DefaultRelay, "Where friends far away find your game. Empty = no relay (Auto Relay then says so on the panel).").Value);
                _cfgAuto = file.Bind("Remote play", "Start with the game", false, "On = friends can join over the internet (private link) as soon as the game runs. Off until you press Turn On Remote Play on the F8 panel; after that it follows your last choice there (Stop switches it off again).");
                _cfgSpend = file.Bind("Altar of Hope", "Guests can spend candles", true, "On = guests can buy upgrades at the Altar of Hope from their phones.");
                if (_hub != null && _hub.Camp != null) _hub.Camp.GuestsMaySpend = _cfgSpend.Value;
                _cfgDrive = file.Bind("Guests", "Guests can drive and use the mouse", false, "On = guests can drive the coach and use this PC's mouse from their phones, inside the game window only.");
                if (_hub != null && _hub.Pc != null) _hub.Pc.GuestsMay = _cfgDrive.Value;
                // The three switches under "My Mouse and Keys" on the panel.
                // No apostrophe, quote, bracket or = in a name: BepInEx refuses it, and everything after it is then not remembered.
                _cfgWait = file.Bind("Host", "Wait on guest turns", true, "On = in a fight, only the player whose turn it is can act; your own mouse waits.");
                if (_hub != null) _hub.GuardEnabled = _cfgWait.Value;
                _cfgOwn = file.Bind("Host", "Only change my own heroes", true, "On = your mouse leaves the other players' heroes to them.");
                NativeInputGuard.ManagementGuardEnabled = _cfgOwn.Value;
                _cfgShield = file.Bind("Host", "Keep clicks on the panel", true, "Off = a click on the F8 panel also hits the game behind it.");
                NativeInputGuard.ShieldEnabled = _cfgShield.Value;
                _cfgManual = file.Bind("Remote play", "My public address", "",
                    "Only for \"Use my own port forward\": your public address or name, optionally with :port. Empty = find it automatically.");

                // A settings file from 1.0.1 or earlier may still hold "Use the Cloudflare tunnel" and "Tunnel program".
                // Nothing reads them any more, and nothing is switched on in their place: with every way left off, the
                // panel says so (RemoteRoutes.NoneOn) and the host chooses.
                string old = _cfgMode.Value, savedShown = _cfgShown.Value;
                for (int i = 0; i < _switches.Length; i++) _switches[i] = _cfgRoutes[i].Value;
                if (RemoteRoutes.FromSaved(old, _switches, savedShown, out _shown))
                    LogRaw(RemotePrefix + "old \"How to connect\" = " + (old ?? "").Trim() + " turned into the connection switches");
                else if (!string.Equals((savedShown ?? "").Trim(), _shown.ToString(), StringComparison.OrdinalIgnoreCase))
                    LogRaw(RemotePrefix + "saved \"Link shown\" is not a way this version has; the Auto Relay link is shown");
                if (_cfgMode.Value != RemoteMode.Relay.ToString()) _cfgMode.Value = RemoteMode.Relay.ToString();
                _home = _cfgHome.Value;
                _manualAddress = (_cfgManual.Value ?? "").Trim();
                RememberSettings(); // the file now says what was read
            }
            catch (Exception e)
            {
                _cfgShown = null;
                _cfgManual = null;
                for (int i = 0; i < _cfgRoutes.Length; i++) _cfgRoutes[i] = null;
                LogRaw(RemotePrefix + "settings file not usable (" + e.GetType().Name + ": " + e.Message + "); the connection switches are kept for this session only");
            }
        }

        private void RememberSettings()
        {
            try
            {
                for (int i = 0; i < _cfgRoutes.Length; i++)
                    if (_cfgRoutes[i] != null && _cfgRoutes[i].Value != _switches[i]) _cfgRoutes[i].Value = _switches[i];
                if (_cfgShown != null && _cfgShown.Value != _shown.ToString()) _cfgShown.Value = _shown.ToString();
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

        /// <summary>"Start remote play" and "Try again": starts every switched-on way that is not already starting or on. The only place that lets the library call the relay or touch the router.</summary>
        private void StartRemote()
        {
            var routes = _routes;
            var hub = _hub;
            if (routes == null || hub == null || _closing) return;
            LogRaw(RemotePrefix + "host switched remote play on (" + SwitchedOnWords() + ")");
            routes.Start();
            ApplyRemote(hub);
        }

        /// <summary>"Stop remote play", "Cancel" and "Turn off": every link stops working at once; the router mapping and the relay line are tidied up in the background.</summary>
        private void StopRemote()
        {
            var routes = _routes;
            if (routes == null) return;
            bool was = routes.Wanted;
            routes.Stop();
            var homeCodes = _homeCodes;
            if (homeCodes != null) homeCodes.Forget(); // a code that is not shown must not work
            ApplyRemote(_hub); // allow-list and link go now, not a frame later
            if (was) LogRaw(RemotePrefix + "host switched remote play off");
        }

        private void RememberAuto(bool on)
        {
            try { if (_cfgAuto != null) _cfgAuto.Value = on; } catch { }
        }

        /// <summary>The arrows of "Invite link from": whose link and code are shown. The host's own choice; changes nothing on the network.</summary>
        private void StepShownRoute(int step)
        {
            _shown = RemotePanelPresenter.StepRoute(_shown, step);
            RememberSettings();
            ApplyRemote(_hub);
        }

        /// <summary>The switch of one way. While remote play is on, starts or stops that way only; the link shown stays the host's choice.</summary>
        private void ToggleRoute(RemoteRoute r)
        {
            var routes = _routes;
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

        /// <summary>Start / Try Again while the own-port way is switched on: the address in the field counts. Never switches a way on by itself.</summary>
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

        /// <summary>
        /// "New Link": a new link key (CoopHub.RotateKey). Every old link, QR code and typed code stops at once and every
        /// phone is disconnected. The game keeps its seats and device tokens, and the phone page keeps its token for a new
        /// key at the same address (page-parts/script/start.js, adoptKey), so a player who opens the new link is back in
        /// the same seat with no new Accept, and so is a watcher who was let in. The addresses do not change: the home
        /// address is the same, and the relay room comes from the relay secret, which is made once per game launch. The
        /// links the panel shows (same Wi-Fi, remote, watch) are made again here, and the QR codes and Copy Invite follow
        /// them, so nothing needs a restart. The relay hears the new key's id within a second (Remote/RelayLink.cs).
        /// </summary>
        private void NewLink()
        {
            var hub = _hub;
            if (hub == null || _closing) return;
            hub.RotateKey();
            var homeCodes = _homeCodes;
            if (homeCodes != null) homeCodes.Forget();          // a typed code handed out with the old link stops too
            var relay = _relayLink;
            if (relay != null) relay.Codes.Forget();
            for (int i = 0; i < _urls.Count && i < _homeList.Count; i++) _urls[i] = hub.BuildJoinUrl("http://" + _homeList.Address(i) + ":" + _homePort);
            QrLink pick = _qrPick;
            _sum = null;                                        // makes ApplyRemote build the remote link again
            ApplyRemote(hub);
            _qrPick = pick;                                     // the same code stays in view, now made from the new link
            LogRaw(RemotePrefix + "host asked for a new link"); // the link itself is never logged
        }

        /// <summary>
        /// Once per frame: when a way's snapshot, a switch or the host's choice changed, hand the web server the exact
        /// outside addresses of every way that is on, and rebuild the link of the way whose link is shown.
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

            // The link is the one of the way whose link is shown, or none: never another way's in its place.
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
            List<SeatDetail> seats = on ? hub.GetSeatDetails() : null;
            TypedCodeDesk desk = on ? CodeDeskNow() : null; // typed codes (dd2-62), also without the relay
            string typed = desk == null ? null : desk.Code ?? "", problem = desk == null ? null : desk.Problem;
            int typedSeconds = desk == null ? 0 : desk.SecondsLeft;
            bool typedWaiting = desk != null && desk.Waiting, typedHome = desk != null && desk.HomeOnly;
            string typedSaid = typed + "|" + (typedSeconds + 59) / 60 + "|" + problem + "|" + typedWaiting + "|" + typedHome;
            if (_remoteModel != null && _rmGen == _remoteGen && _remoteUrl == _rmUrl && ReferenceEquals(seats, _rmSeats) && typedSaid == _rmTyped) return _remoteModel;
            _rmGen = _remoteGen; _rmUrl = _remoteUrl; _rmSeats = seats; _rmTyped = typedSaid;
            RemoteStatus shown = _routeNow[(int)_shown];
            _remoteModel = RemotePanelPresenter.Build(new RemotePanelInput
            {
                Status = shown, Overall = sum, Wanted = routes.Wanted, Route = _shown, Switches = (bool[])_switches.Clone(), Routes = _routeNow,
                RelayHost = RelayHostName(_relayUrl), Link = _remoteUrl,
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
