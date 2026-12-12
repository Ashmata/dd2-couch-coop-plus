using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public enum RemoteMode { Auto, DirectOnly, TunnelOnly, Manual, Relay }
    public enum RemotePhase { Off, Working, On, Failed }
    public enum RemoteMethod { None, DirectUpnp, DirectNatPmp, Tunnel, Manual, Relay }
    public enum Reachability { NotTested, Inconclusive, LooksReachable }

    /// <summary>Immutable snapshot for the host panel and the web server. Poll RemoteAccess.Status each frame if you like: it is a field read.</summary>
    public sealed class RemoteStatus
    {
        public RemotePhase Phase;
        /// <summary>Plain-language description of the current step (Working), the result (On) or the reason (Failed).</summary>
        public string Step = "";
        public RemoteMethod Method;
        /// <summary>Exact values the web server must accept in the Host header (in addition to its local ones). Empty unless On.</summary>
        public string[] AllowedHosts = new string[0];
        /// <summary>Exact values the web server must accept in the Origin header. Empty unless On.</summary>
        public string[] AllowedOrigins = new string[0];
        /// <summary>Link base without any secret, e.g. "http://93.184.216.34:26953/" or "https://name.trycloudflare.com/". The caller appends "#k=...". Null unless On.</summary>
        public string BaseUrl;
        public string[] Warnings = new string[0];
        public Reachability Reachability;
        /// <summary>Port-forwarding steps: always present in Manual mode and when Failed ("other ways to connect").</summary>
        public InstructionSet Instructions;
        public bool HelperMissing;
        public bool HelperTampered;
        public string LanAddress;      // this PC's home-network IPv4, if known
        public int Port;               // local TCP port
        public string PublicAddress;   // detected public IPv4, if any
        public int PublicPort;         // external port when On via direct/manual
        public string Detail;          // technical, for the log
    }

    public sealed class RemoteAccessOptions
    {
        public int Port = 26953;
        public RemoteMode Mode = RemoteMode.Auto;
        /// <summary>Manual mode: public address or hostname typed by the host. Null = use the detected public address.</summary>
        public string ManualHost;
        /// <summary>Manual mode: forwarded external port. 0 = same as Port.</summary>
        public int ManualPort;
        /// <summary>Relay mode: makes the line to the relay. Null = no relay address set.</summary>
        public Func<RelayLink> Relay;
        /// <summary>Try connecting to our own public address from inside. A failure only ever yields "inconclusive".</summary>
        public bool HairpinTest = true;
        public int HairpinTimeoutMs = 2000;
        /// <summary>Router way: an outside port it must not take, because the host's own port forward uses it (0 = none).</summary>
        public Func<int> AvoidExternalPort;
    }

    /// <summary>
    /// The one object the plugin talks to. Start() and Stop() return quickly and never throw; all network
    /// work happens on a background thread; read Status from the Unity main thread.
    /// </summary>
    public sealed class RemoteAccess : IRouteRunner
    {
        public const string WarnHomeAddressVisible = "Your home internet address is visible to people you invite.";
        public const string WarnPlainHttp = "The direct link is not encrypted by the browser (no padlock). Controller messages are still sealed with the key in the link.";
        public const string WarnUnconfirmed = "Could not confirm that the port is reachable; ask your friend to try the link.";
        public const string WarnAddressUnchecked = "Could not double-check your public internet address.";
        public const string WarnTunnelThirdParty = "The link goes through Cloudflare's free tunnel service and changes every time you switch remote play on.";
        /// <summary>Polls (half a second each) the relay line must be away before the warning shows.</summary>
        private const int RelayAwayPolls = 6;
        public const string WarnRelayAway = "The relay is not answering right now. Trying again by itself; the link stays the same.";
        public const string RelayShut = "The relay did not answer. Guests on your Wi-Fi can still join; try again later for friends elsewhere.";
        public const string WarnTunnelUnchecked = "Could not test the link from here. If it does not open for your friend, wait a minute and try again.";
        public const string NoRelayAddress = "No relay address is set. Put one in \"Relay address\" in the settings file, or switch Auto Relay off.";
        /// <summary>{0} = the own port forward's port, {1} = the port the router way opened instead.</summary>
        public const string WarnSkippedOwnPort = "Port {0} is your own port forward, so the router opened port {1} for this way instead. Both links work.";
        public const string WarnTunnelNotContained = "If the game crashes, the tunnel helper may keep running until you close it in Task Manager.";

        private static readonly Regex HostNameRx = new Regex(@"^(?=.{1,253}\z)[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)*\z", RegexOptions.CultureInvariant);

        private readonly RemoteAccessOptions _o;
        private readonly PortMapper _mapper;
        private readonly PublicAddress _pub;
        private readonly TunnelHelper _tunnel;
        private readonly INetworkInfo _net;
        private readonly Action<string> _log;
        private readonly Func<string, int, int, bool> _tcpProbe;
        private readonly Func<string, CancellationToken, bool> _linkWorks;
        private readonly object _gate = new object();
        private volatile RemoteStatus _status;
        private CancellationTokenSource _cts;
        private Thread _worker;
        private int _epoch;
        private EventHandler _exitHook;

        public RemoteAccess(RemoteAccessOptions options, PortMapper mapper, PublicAddress publicAddress, TunnelHelper tunnel,
            INetworkInfo net, Action<string> log, Func<string, int, int, bool> tcpProbe = null, Func<string, CancellationToken, bool> linkWorks = null)
        {
            _o = options ?? new RemoteAccessOptions();
            _mapper = mapper; _pub = publicAddress; _tunnel = tunnel; _net = net;
            _log = log ?? (s => { });
            _tcpProbe = tcpProbe ?? DefaultTcpProbe;
            _linkWorks = linkWorks ?? ((h, c) => true);
            _status = new RemoteStatus { Phase = RemotePhase.Off, Port = _o.Port, Step = "Remote play is off." };
        }

        /// <summary>Wires up the real network implementations.</summary>
        /// <param name="pluginFolder">Folder containing the plugin DLL (the bundled helper lives in its "helper" subfolder).</param>
        /// <param name="pinnedHelperSha256">Hash of the bundled helper set by the packaging step; null/empty = not configured.</param>
        public static RemoteAccess CreateDefault(RemoteAccessOptions options, string pluginFolder, string explicitHelperPath,
            string pinnedHelperSha256, Action<string> log)
        {
            options = options ?? new RemoteAccessOptions();
            var mapper = PortMapper.CreateDefault(new PortMapperOptions { Port = options.Port, AvoidExternalPort = options.AvoidExternalPort }, log);
            var pub = new PublicAddress(new PublicAddressOptions(), log);
            var tunnel = TunnelHelper.CreateDefault(new TunnelOptions
            {
                LocalPort = options.Port, PluginFolder = pluginFolder, ExplicitHelperPath = explicitHelperPath, PinnedSha256 = pinnedHelperSha256
            }, log);
            return new RemoteAccess(options, mapper, pub, tunnel, new SystemNetworkInfo(), log, null, new LinkCheck(log).Wait);
        }

        public RemoteAccessOptions Options { get { return _o; } }
        public RemoteStatus Status { get { return _status; } }
        public TunnelHelper Tunnel { get { return _tunnel; } }
        public PortMapper Mapper { get { return _mapper; } }

        /// <summary>Switches remote play on using Options.Mode. Returns immediately; no-op if already started.</summary>
        public void Start()
        {
            try
            {
                CancellationTokenSource cts;
                int epoch;
                if (_status.Phase == RemotePhase.Failed) Stop(); // a retry after a failure starts clean
                lock (_gate)
                {
                    if (_cts != null) return;
                    cts = _cts = new CancellationTokenSource();
                    epoch = ++_epoch;
                    if (_exitHook == null)
                    {
                        // Belt and braces; the plugin must still call Stop() from OnApplicationQuit/OnDestroy.
                        _exitHook = (s, e) => Stop();
                        try { AppDomain.CurrentDomain.ProcessExit += _exitHook; } catch { }
                    }
                }
                Set(epoch, new RemoteStatus { Phase = RemotePhase.Working, Step = "Getting ready…", Port = _o.Port });
                var t = new Thread(() => Run(cts.Token, epoch)) { IsBackground = true, Name = "dd2ss-remote" };
                lock (_gate) { _worker = t; }
                t.Start();
            }
            catch (Exception e)
            {
                _status = new RemoteStatus { Phase = RemotePhase.Failed, Port = _o.Port, Step = "Remote play could not be started.", Detail = e.GetType().Name };
            }
        }

        /// <summary>Undoes everything: closes the router port, stops the helper, clears the allow-list. Idempotent; returns within about 3 seconds.</summary>
        public void Stop()
        {
            try
            {
                CancellationTokenSource cts;
                Thread worker;
                lock (_gate)
                {
                    _epoch++;
                    cts = _cts; _cts = null;
                    worker = _worker; _worker = null;
                }
                _status = new RemoteStatus { Phase = RemotePhase.Off, Port = _o.Port, Step = "Remote play is off." };
                if (cts != null) { try { cts.Cancel(); } catch { } }
                try { _pub.Cancel(); } catch { }
                var a = Task.Run(() => { try { _mapper.RemoveAll(); } catch { } });
                var b = Task.Run(() => { try { _tunnel.Stop(); } catch { } });
                try { Task.WaitAll(new Task[] { a, b }, 3200); } catch { }
                // Give the worker a moment to notice; it is a background thread and cannot keep the game alive.
                try { if (worker != null && worker != Thread.CurrentThread) worker.Join(300); } catch { }
            }
            catch { }
        }

        /// <summary>Manual mode: the host typed a public address/hostname and (optionally) a port. Restarts in Manual mode. False if the input is not acceptable.</summary>
        public bool UseManualAddress(string host, int port)
        {
            try
            {
                string h = NormalizeHost(host);
                if (h == null || port < 0 || port > 65535) return false;
                Stop();
                _o.Mode = RemoteMode.Manual;
                _o.ManualHost = h;
                _o.ManualPort = port;
                Start();
                return true;
            }
            catch { return false; }
        }

        /// <summary>Lower-cased IPv4 literal or DNS name, or null if it is anything else (no scheme, port, path, spaces...).</summary>
        public static string NormalizeHost(string host)
        {
            if (host == null) return null;
            string h = host.Trim().ToLowerInvariant();
            IPAddress ip;
            if (AddressClassifier.TryParseIPv4Strict(h, out ip)) return h;
            if (!HostNameRx.IsMatch(h)) return null;
            // All-numeric labels would be a malformed IPv4 address, not a name.
            string last = h.Substring(h.LastIndexOf('.') + 1);
            foreach (char c in last) if (c < '0' || c > '9') return h;
            return null;
        }

        private static bool DefaultTcpProbe(string host, int port, int timeoutMs)
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                {
                    var ar = s.BeginConnect(IPAddress.Parse(host), port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    s.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        private void Set(int epoch, RemoteStatus s)
        {
            lock (_gate) { if (epoch == _epoch) _status = s; }
        }

        private void Log(string s) { try { _log(s); } catch { } }

        private LocalInterface Lan()
        {
            try
            {
                var l = _net.GetInterfaces();
                return l != null && l.Count > 0 ? l[0] : null;
            }
            catch { return null; }
        }

        private RemoteStatus Base(RemotePhase phase, string step, LocalInterface lan, PublicAddressResult pub)
        {
            return new RemoteStatus
            {
                Phase = phase, Step = step, Port = _o.Port,
                LanAddress = lan == null ? null : lan.Address.ToString(),
                PublicAddress = pub == null || pub.Best == null ? null : pub.Best.ToString()
            };
        }

        private InstructionSet Instructions(LocalInterface lan, PublicAddressResult pub)
        {
            return PortForwardInstructions.Build(
                lan == null ? null : lan.Address.ToString(), _o.Port,
                lan == null || lan.Gateway == null ? null : lan.Gateway.ToString(),
                pub == null || pub.Best == null ? null : pub.Best.ToString());
        }

        private static void FillDirect(RemoteStatus s, string host, int port)
        {
            string hp = host + ":" + port;
            // A browser leaves ":80" out of Host and Origin.
            s.AllowedHosts = port == 80 ? new[] { hp, host } : new[] { hp };
            s.AllowedOrigins = port == 80 ? new[] { "http://" + hp, "http://" + host } : new[] { "http://" + hp };
            s.BaseUrl = "http://" + (port == 80 ? host : hp) + "/";
            s.PublicPort = port;
        }

        private Reachability Hairpin(string host, int port, CancellationToken ct)
        {
            if (!_o.HairpinTest) return Reachability.NotTested;
            IPAddress ip;
            if (!AddressClassifier.TryParseIPv4Strict(host, out ip) || ct.IsCancellationRequested) return Reachability.Inconclusive;
            bool ok = false;
            try { ok = _tcpProbe(host, port, _o.HairpinTimeoutMs); } catch { }
            // Many routers cannot loop a connection back inside, so "no" proves nothing.
            return ok ? Reachability.LooksReachable : Reachability.Inconclusive;
        }

        private void Run(CancellationToken ct, int epoch)
        {
            try
            {
                var lan = Lan();
                PublicAddressResult pub = null;
                string directReason = null;

                if (_o.Mode == RemoteMode.Manual) { RunManual(ct, epoch, lan); return; }
                if (_o.Mode == RemoteMode.Relay) { RunRelay(ct, epoch, lan); return; }

                if (_o.Mode == RemoteMode.Auto || _o.Mode == RemoteMode.DirectOnly)
                {
                    Set(epoch, Base(RemotePhase.Working, "Asking your router to open a port…", lan, null));
                    var pubTask = Task.Run(() => _pub.DiscoverBlocking(ct));
                    var map = _mapper.MapBlocking(ct);
                    if (ct.IsCancellationRequested) return;
                    Set(epoch, Base(RemotePhase.Working, "Checking your internet address…", lan, null));
                    try { pubTask.Wait(ct); pub = pubTask.Result; } catch { }
                    if (ct.IsCancellationRequested) { _mapper.RemoveAll(); return; }

                    if (map.State == PortMapState.Mapped)
                    {
                        var agree = pub == null ? AddressAgreement.Unknown : pub.CompareWithRouter(map.ExternalIp);
                        if (map.AddressClass == AddressClass.Public && agree != AddressAgreement.Mismatch)
                        {
                            string host = map.ExternalIp.ToString();
                            var s = Base(RemotePhase.On, "Remote play is on (direct connection through your router).", lan, pub);
                            s.Method = map.Method == PortMapMethod.NatPmp ? RemoteMethod.DirectNatPmp : RemoteMethod.DirectUpnp;
                            s.PublicAddress = host;
                            FillDirect(s, host, map.ExternalPort);
                            var w = new List<string> { WarnHomeAddressVisible, WarnPlainHttp };
                            if (agree == AddressAgreement.Unknown) w.Add(WarnAddressUnchecked);
                            if (map.SkippedPort > 0) w.Add(string.Format(WarnSkippedOwnPort, map.SkippedPort, map.ExternalPort));
                            Set(epoch, Base(RemotePhase.Working, "Checking that the port can be reached…", lan, pub));
                            s.Reachability = Hairpin(host, map.ExternalPort, ct);
                            if (s.Reachability != Reachability.LooksReachable) w.Add(WarnUnconfirmed);
                            s.Warnings = w.ToArray();
                            if (ct.IsCancellationRequested) { _mapper.RemoveAll(); return; }
                            Set(epoch, s);
                            Monitor(ct, epoch, s, lan, pub);
                            return;
                        }
                        directReason = map.AddressClass == AddressClass.Public
                            ? "Your router opened a port, but it is not the device facing the internet (its address does not match your public address)."
                            : map.Explanation;
                        Log("direct connection not usable: " + map.AddressClass + ", agreement " + agree + "; removing the mapping");
                        _mapper.RemoveAll();
                    }
                    else directReason = map.Explanation;

                    if (_o.Mode == RemoteMode.DirectOnly)
                    {
                        var f = Base(RemotePhase.Failed, directReason ?? "Your router would not open a port automatically.", lan, pub);
                        f.Instructions = Instructions(lan, pub);
                        f.Detail = map.Detail;
                        Set(epoch, f);
                        return;
                    }
                }

                // Tunnel (Auto fallback or TunnelOnly)
                if (ct.IsCancellationRequested) return;
                Set(epoch, Base(RemotePhase.Working, "Starting the tunnel helper…", lan, pub));
                var tr = _tunnel.RunBlocking(ct);
                if (ct.IsCancellationRequested) { _tunnel.Stop(); return; }
                if (tr.State == TunnelState.Running && TunnelHelper.IsValidHostname(tr.Hostname))
                {
                    // The helper says "connected" a few seconds before the address exists. A phone that asks too early gets a
                    // dead page, and its network remembers that for a while: the link is shown only once it answers.
                    Set(epoch, Base(RemotePhase.Working, "Testing the link…", lan, pub));
                    bool works = _linkWorks(tr.Hostname, ct);
                    if (ct.IsCancellationRequested) { _tunnel.Stop(); return; }
                    var s = Base(RemotePhase.On, "Remote play is on (through the tunnel helper).", lan, pub);
                    s.Method = RemoteMethod.Tunnel;
                    s.AllowedHosts = new[] { tr.Hostname };
                    s.AllowedOrigins = new[] { "https://" + tr.Hostname };
                    s.BaseUrl = "https://" + tr.Hostname + "/";
                    var w = new List<string> { WarnTunnelThirdParty };
                    if (!works) w.Add(WarnTunnelUnchecked);
                    if (tr.Containment != "job") w.Add(WarnTunnelNotContained);
                    s.Warnings = w.ToArray();
                    Set(epoch, s);
                    Monitor(ct, epoch, s, lan, pub);
                    return;
                }
                var fail = Base(RemotePhase.Failed, tr.Explanation ?? "The tunnel could not be started.", lan, pub);
                if (directReason != null) fail.Step = directReason + " " + fail.Step;
                fail.HelperMissing = tr.HelperMissing;
                fail.HelperTampered = tr.HelperTampered;
                fail.Detail = tr.Detail;
                fail.Instructions = Instructions(lan, pub);
                Set(epoch, fail);
            }
            catch (Exception e)
            {
                Log("remote access error: " + e.GetType().Name + " " + e.Message);
                try { _mapper.RemoveAll(); } catch { }
                try { _tunnel.Stop(); } catch { }
                Set(epoch, new RemoteStatus { Phase = RemotePhase.Failed, Port = _o.Port, Step = "Remote play ran into a problem and was switched off.", Detail = e.GetType().Name });
            }
        }

        /// <summary>The mod calls the relay and stays on the line. Nothing on the router changes and no helper runs.</summary>
        private void RunRelay(CancellationToken ct, int epoch, LocalInterface lan)
        {
            Set(epoch, Base(RemotePhase.Working, "Connecting to the relay…", lan, null));
            RelayLink relay = _o.Relay == null ? null : _o.Relay();
            if (relay == null)
            {
                Set(epoch, Base(RemotePhase.Failed, NoRelayAddress, lan, null));
                return;
            }
            using (var own = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                new Thread(() => relay.Run(own.Token)) { IsBackground = true, Name = "dd2ss-relay" }.Start();
                for (int i = 0; i < 150 && !relay.Linked && relay.Fatal == null; i++)
                    if (ct.WaitHandle.WaitOne(100)) return;
                bool? shown = null;
                int away = 0;
                while (relay.Fatal == null) // also when the first call did not get through: it keeps trying by itself
                {
                    bool linked = relay.Linked;
                    // A short gap is routine (the relay closes a room nobody joined for an hour, or one a day old, and the
                    // mod is back on the line a second later): the warning waits until the line has been away for 3 s.
                    away = linked ? 0 : away + 1;
                    if (!linked && shown == true && away < RelayAwayPolls) linked = true;
                    if (shown != linked)
                    {
                        shown = linked;
                        var s = Base(RemotePhase.On, "Remote play is on (through the relay).", lan, null);
                        s.Method = RemoteMethod.Relay;
                        s.AllowedHosts = new[] { relay.Host };
                        s.AllowedOrigins = new[] { relay.Origin };
                        s.BaseUrl = relay.BaseUrl;
                        if (!linked) s.Warnings = new[] { WarnRelayAway };
                        Set(epoch, s);
                    }
                    if (ct.WaitHandle.WaitOne(500)) return;
                }
                own.Cancel();
                var f = Base(RemotePhase.Failed, relay.Fatal ?? RelayShut, lan, null);
                f.Detail = relay.LastProblem;
                f.Instructions = Instructions(lan, null);
                Set(epoch, f);
            }
        }

        private void RunManual(CancellationToken ct, int epoch, LocalInterface lan)
        {
            // Manual changes nothing on the network: it only looks up addresses to fill in the instructions.
            Set(epoch, Base(RemotePhase.Working, "Checking your internet address…", lan, null));
            PublicAddressResult pub = null;
            try { pub = _pub.DiscoverBlocking(ct); } catch { }
            if (ct.IsCancellationRequested) return;
            int port = _o.ManualPort > 0 ? _o.ManualPort : _o.Port;
            string host = null;
            bool typed = !string.IsNullOrEmpty(_o.ManualHost);
            if (typed) host = NormalizeHost(_o.ManualHost);
            else if (pub != null && pub.Best != null) host = pub.Best.ToString();

            if (host == null)
            {
                var f = Base(RemotePhase.Failed, typed
                    ? "That address does not look right. Type only the address or name, for example 93.184.216.34."
                    : "Could not find your public internet address. Type it in under Players & Settings, \"Remote Play: How It Connects\".", lan, pub);
                f.Method = RemoteMethod.Manual;
                f.Instructions = Instructions(lan, pub);
                Set(epoch, f);
                return;
            }
            var s = Base(RemotePhase.On, "Remote play is on (using the port you forwarded yourself).", lan, pub);
            s.Method = RemoteMethod.Manual;
            FillDirect(s, host, port);
            s.Instructions = Instructions(lan, pub);
            var w = new List<string> { WarnHomeAddressVisible, WarnPlainHttp };
            s.Reachability = Hairpin(host, port, ct);
            if (s.Reachability != Reachability.LooksReachable) w.Add(WarnUnconfirmed);
            s.Warnings = w.ToArray();
            if (ct.IsCancellationRequested) return;
            Set(epoch, s);
        }

        /// <summary>While On: keep the router lease renewed and notice a lost mapping or a dead helper.</summary>
        private void Monitor(CancellationToken ct, int epoch, RemoteStatus on, LocalInterface lan, PublicAddressResult pub)
        {
            while (!ct.WaitHandle.WaitOne(1000))
            {
                string lost = null, detail = null;
                if (on.Method == RemoteMethod.Tunnel)
                {
                    var t = _tunnel.Result;
                    if (t.State != TunnelState.Running) { lost = t.Explanation ?? "The tunnel helper stopped unexpectedly."; detail = t.Detail; }
                }
                else
                {
                    _mapper.Tick();
                    var m = _mapper.Result;
                    if (m.State != PortMapState.Mapped) { lost = m.Explanation ?? "Your router stopped keeping the port open."; detail = m.Detail; }
                }
                if (lost == null) continue;
                if (ct.IsCancellationRequested) return;
                var f = Base(RemotePhase.Failed, lost + " Switch remote play on again to retry.", lan, pub);
                f.Detail = detail;
                f.Instructions = Instructions(lan, pub);
                Set(epoch, f);
                return;
            }
        }
    }
}
