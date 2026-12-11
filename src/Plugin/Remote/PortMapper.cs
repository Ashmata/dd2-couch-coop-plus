using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public enum PortMapMethod { None, Upnp, NatPmp }
    public enum PortMapState { Idle, Working, Mapped, Failed, Removed }

    /// <summary>Immutable snapshot; a new object replaces the old one on every change.</summary>
    public sealed class PortMapResult
    {
        public PortMapState State;
        public PortMapMethod Method;
        public IPAddress ExternalIp;      // as reported by the router; may be null
        public int ExternalPort;
        public int InternalPort;
        public IPAddress InternalClient;
        public int LeaseSeconds;          // 0 = permanent
        public bool Permanent;            // router only accepts permanent mappings: removal is mandatory
        public bool Verified;             // router confirmed the entry points at this PC
        public bool RouterAnswered;       // some router replied, even if it refused
        public bool RemovalConfirmed;     // meaningful when State == Removed
        public int RenewCount;
        public AddressClass AddressClass;
        public string Explanation;        // plain language, for the player
        public string Detail;             // technical, for the log
        /// <summary>The outside port that was passed over because the host's own port forward uses it; 0 = none.</summary>
        public int SkippedPort;

        internal PortMapResult Clone() { return (PortMapResult)MemberwiseClone(); }
    }

    public sealed class PortMapperOptions
    {
        public int Port = 26953;
        public int LeaseSeconds = 3600;
        public int AlternativePorts = 4;
        public int SsdpWaitMs = 3000;
        public int HttpTimeoutMs = 3000;
        public int MaxDescriptionBytes = 262144;
        public string Description = "DD2 Couch Co-op+";
        public bool TryNatPmp = true;
        public int NatPmpTimeoutMs = 1750;
        public int RenewRetryMs = 30000;
        /// <summary>
        /// An outside port this mapper must not take (the host's own port forward uses it); 0 = none. Read at every
        /// attempt. A router that maps over a port forwarded by hand may delete that forward when the mapping is removed.
        /// </summary>
        public Func<int> AvoidExternalPort;
    }

    /// <summary>
    /// Asks the home router to forward one TCP port to this PC: UPnP IGD first, NAT-PMP second.
    /// Start() returns at once; poll Result. Nothing here throws to the caller.
    /// </summary>
    public sealed class PortMapper
    {
        private sealed class Active
        {
            public PortMapMethod Method;
            public IgdService Service;
            public LocalInterface Iface;
            public int ExternalPort;
            public int LeaseSeconds;
            public bool Permanent;
            public long ExpiresAtMs;
            public long NextRenewAtMs;
        }

        private readonly PortMapperOptions _o;
        private readonly INetworkInfo _net;
        private readonly ISsdpTransport _ssdp;
        private readonly IHttpTransport _http;
        private readonly INatPmpTransport _pmp;
        private readonly Func<long> _now;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private Active _active;
        private int _epoch;
        private volatile PortMapResult _result = new PortMapResult { State = PortMapState.Idle };
        private CancellationTokenSource _cts;

        public PortMapper(PortMapperOptions options, INetworkInfo net, ISsdpTransport ssdp, IHttpTransport http,
            INatPmpTransport natPmp, Func<long> nowMs, Action<string> log)
        {
            _o = options ?? new PortMapperOptions();
            _net = net; _ssdp = ssdp; _http = http; _pmp = natPmp;
            if (nowMs == null) { var sw = Stopwatch.StartNew(); nowMs = () => sw.ElapsedMilliseconds; }
            _now = nowMs;
            _log = log ?? (s => { });
        }

        public static PortMapper CreateDefault(PortMapperOptions options, Action<string> log)
        {
            return new PortMapper(options, new SystemNetworkInfo(), new UdpSsdpTransport(), new SocketHttpTransport(),
                new UdpNatPmpTransport(), null, log);
        }

        public PortMapperOptions Options { get { return _o; } }
        public PortMapResult Result { get { return _result; } }

        /// <summary>When the next lease renewal is due on the injected clock, or -1 if none is scheduled.</summary>
        public long NextRenewAtMs
        {
            get { lock (_gate) { return _active == null || _active.Permanent ? -1 : _active.NextRenewAtMs; } }
        }

        /// <summary>Begins mapping on a background thread, then keeps the lease renewed until RemoveAll().</summary>
        public void Start()
        {
            try
            {
                CancellationTokenSource cts;
                lock (_gate)
                {
                    if (_cts != null) return;
                    cts = _cts = new CancellationTokenSource();
                }
                _result = new PortMapResult { State = PortMapState.Working, InternalPort = _o.Port };
                var t = new Thread(() =>
                {
                    try
                    {
                        MapBlocking(cts.Token);
                        while (!cts.IsCancellationRequested && _result.State == PortMapState.Mapped)
                        {
                            if (cts.Token.WaitHandle.WaitOne(1000)) break;
                            Tick();
                        }
                    }
                    catch (Exception e) { Log("port mapper thread stopped: " + e.GetType().Name); }
                });
                t.IsBackground = true;
                t.Name = "dd2ss-portmap";
                t.Start();
            }
            catch (Exception e) { Fail(false, "Your router would not open a port automatically.", "start failed: " + e.GetType().Name); }
        }

        /// <summary>Does the whole attempt on the calling thread (never the Unity main thread). Never throws.</summary>
        public PortMapResult MapBlocking(CancellationToken ct)
        {
            int epoch;
            try
            {
                RemoveActive(); // a previous mapping from this object, if any
                lock (_gate) { epoch = _epoch; }
                _skipped = 0;
                _result = new PortMapResult { State = PortMapState.Working, InternalPort = _o.Port };

                var ifaces = _net.GetInterfaces() ?? new List<LocalInterface>();
                if (ifaces.Count == 0)
                    return Fail(false, "This PC does not seem to be connected to a network.", "no IPv4 interface");

                bool routerAnswered = false;
                string refusal = null;
                PortMapResult ok = null;
                Active made = TryUpnp(ifaces, ct, ref routerAnswered, ref refusal, ref ok);
                if (made == null && _o.TryNatPmp && !ct.IsCancellationRequested)
                    made = TryNatPmp(ifaces, ct, ref routerAnswered, ref refusal, ref ok);

                if (made == null)
                {
                    if (ct.IsCancellationRequested) return _result = new PortMapResult { State = PortMapState.Removed, RemovalConfirmed = true, InternalPort = _o.Port, Explanation = "Stopped." };
                    return Fail(routerAnswered,
                        routerAnswered ? "Your router refused to open a port automatically." : "Your router would not open a port automatically.",
                        refusal ?? "no UPnP or NAT-PMP gateway answered");
                }

                bool cancelled;
                lock (_gate)
                {
                    cancelled = ct.IsCancellationRequested || epoch != _epoch;
                    if (!cancelled) _active = made;
                }
                if (cancelled)
                {
                    bool removed = RemoveMapping(made);
                    return _result = new PortMapResult { State = PortMapState.Removed, RemovalConfirmed = removed, InternalPort = _o.Port, Explanation = "Stopped." };
                }
                Log("port " + made.ExternalPort + " opened via " + made.Method + (made.Permanent ? " (permanent lease)" : " (lease " + made.LeaseSeconds + " s)"));
                return _result = ok;
            }
            catch (Exception e)
            {
                return Fail(false, "Your router would not open a port automatically.", "unexpected: " + e.GetType().Name + " " + e.Message);
            }
        }

        private PortMapResult Fail(bool routerAnswered, string explanation, string detail)
        {
            Log("port mapping failed: " + detail);
            return _result = new PortMapResult
            {
                State = PortMapState.Failed, InternalPort = _o.Port, RouterAnswered = routerAnswered,
                Explanation = explanation, Detail = detail
            };
        }

        private void Log(string s) { try { _log(s); } catch { } }

        // ---------------------------------------------------------------- UPnP

        private Active TryUpnp(List<LocalInterface> ifaces, CancellationToken ct, ref bool routerAnswered, ref string refusal, ref PortMapResult ok)
        {
            var tasks = new Task<List<SsdpReply>>[ifaces.Count];
            for (int i = 0; i < ifaces.Count; i++)
            {
                var iface = ifaces[i];
                tasks[i] = Task.Run(() =>
                {
                    try { return _ssdp.Search(iface.Address, Ssdp.GatewayTargets, _o.SsdpWaitMs, ct) ?? new List<SsdpReply>(); }
                    catch { return new List<SsdpReply>(); }
                });
            }
            try { Task.WaitAll(tasks, _o.SsdpWaitMs + 2000); } catch { }

            for (int i = 0; i < ifaces.Count; i++)
            {
                if (ct.IsCancellationRequested) return null;
                if (tasks[i].Status != TaskStatus.RanToCompletion) continue;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var reply in tasks[i].Result)
                {
                    if (ct.IsCancellationRequested) return null;
                    if (reply == null || reply.Location == null || !seen.Add(reply.Location) || seen.Count > 8) continue;
                    Uri u;
                    string why;
                    if (!Uri.TryCreate(reply.Location, UriKind.Absolute, out u) || !UpnpIgd.IsAllowedRouterUrl(u, ifaces[i], out why))
                    {
                        Log("ignored a router description address that is not on this home network");
                        continue;
                    }
                    var d = _http.Send(new HttpCall { Url = u, TimeoutMs = _o.HttpTimeoutMs, MaxBytes = _o.MaxDescriptionBytes });
                    if (d == null || !d.Completed || d.Status != 200)
                    {
                        Log("router description not usable: " + (d == null ? "no reply" : d.TooLarge ? "too large" : d.Error ?? ("http " + d.Status)));
                        continue;
                    }
                    var svc = UpnpIgd.ParseDescription(d.Text, u, ifaces[i], out why);
                    if (svc == null) { Log("router description not usable: " + why); continue; }
                    routerAnswered = true;
                    var a = MapViaUpnp(svc, ifaces[i], ct, ref refusal, ref ok);
                    if (a != null) return a;
                }
            }
            return null;
        }

        private SoapResult AddUpnp(IgdService svc, LocalInterface iface, int externalPort, int lease, int timeoutMs)
        {
            return UpnpIgd.Invoke(_http, svc, "AddPortMapping", timeoutMs,
                "NewRemoteHost", "",
                "NewExternalPort", externalPort.ToString(),
                "NewProtocol", "TCP",
                "NewInternalPort", _o.Port.ToString(),
                "NewInternalClient", iface.Address.ToString(),
                "NewEnabled", "1",
                "NewPortMappingDescription", _o.Description,
                "NewLeaseDuration", lease.ToString());
        }

        private Active MapViaUpnp(IgdService svc, LocalInterface iface, CancellationToken ct, ref string refusal, ref PortMapResult ok)
        {
            IPAddress ext = null;
            var ex = UpnpIgd.Invoke(_http, svc, "GetExternalIPAddress", _o.HttpTimeoutMs);
            if (ex.Ok) AddressClassifier.TryParseIPv4Strict(ex.Get("NewExternalIPAddress"), out ext);

            int lease = _o.LeaseSeconds;
            bool permanent = lease == 0;
            for (int k = 0; k <= _o.AlternativePorts; k++)
            {
                if (ct.IsCancellationRequested) return null;
                int port = _o.Port + k;
                if (port > 65535) break;
                if (port == Avoid()) { _skipped = port; Log("port " + port + " skipped: the host's own port forward uses it"); continue; }
                var add = AddUpnp(svc, iface, port, lease, _o.HttpTimeoutMs);
                if (!add.Ok && add.ErrorCode == UpnpIgd.ErrOnlyPermanentLeases && lease != 0)
                {
                    lease = 0;
                    permanent = true;
                    add = AddUpnp(svc, iface, port, 0, _o.HttpTimeoutMs);
                }
                if (add.Ok)
                {
                    bool verified = false;
                    var check = UpnpIgd.Invoke(_http, svc, "GetSpecificPortMappingEntry", _o.HttpTimeoutMs,
                        "NewRemoteHost", "", "NewExternalPort", port.ToString(), "NewProtocol", "TCP");
                    if (check.Ok)
                    {
                        string client = check.Get("NewInternalClient");
                        string iport = check.Get("NewInternalPort");
                        if (client != iface.Address.ToString() || iport != _o.Port.ToString())
                        {
                            // The router says this port leads somewhere else: treat it as taken.
                            refusal = "port " + port + " is mapped to another device";
                            continue;
                        }
                        verified = true;
                    }
                    else if (check.ErrorCode == UpnpIgd.ErrNoSuchEntry)
                    {
                        refusal = "router accepted the mapping but does not list it";
                        continue;
                    }
                    long now = _now();
                    var a = new Active
                    {
                        Method = PortMapMethod.Upnp, Service = svc, Iface = iface, ExternalPort = port,
                        LeaseSeconds = lease, Permanent = permanent,
                        ExpiresAtMs = now + lease * 1000L, NextRenewAtMs = now + lease * 500L
                    };
                    ok = Success(a, ext, verified);
                    return a;
                }
                if (add.ErrorCode == UpnpIgd.ErrConflict || add.ErrorCode == UpnpIgd.ErrConflictWithOtherMechanisms)
                {
                    refusal = "port " + port + " is already in use on the router";
                    continue;
                }
                refusal = "AddPortMapping: " + add.Failure;
                break;
            }
            return null;
        }

        private int _skipped;

        private int Avoid()
        {
            var f = _o.AvoidExternalPort;
            if (f == null) return 0;
            try { int p = f(); return p > 0 && p <= 65535 ? p : 0; } catch { return 0; }
        }

        private PortMapResult Success(Active a, IPAddress ext, bool verified)
        {
            var cls = AddressClassifier.Classify(ext);
            string text;
            switch (cls)
            {
                case AddressClass.Public:
                    text = "Your router opened port " + a.ExternalPort + " for this PC.";
                    break;
                case AddressClass.PrivateRange:
                    text = "Your router opened a port, but it is connected to another router (double NAT), so the internet cannot reach it this way.";
                    break;
                case AddressClass.CarrierGradeNat:
                    text = "Your router opened a port, but your internet provider shares one public address between many customers, so the internet cannot reach it this way.";
                    break;
                default:
                    text = "Your router opened a port, but it did not say what its internet address is.";
                    break;
            }
            if (a.Permanent) text += " This router keeps the port open until it is removed; it will be removed when remote play stops.";
            return new PortMapResult
            {
                State = PortMapState.Mapped, Method = a.Method, ExternalIp = ext, ExternalPort = a.ExternalPort,
                InternalPort = _o.Port, InternalClient = a.Iface.Address, LeaseSeconds = a.LeaseSeconds,
                Permanent = a.Permanent, Verified = verified, RouterAnswered = true, AddressClass = cls, Explanation = text,
                SkippedPort = _skipped != a.ExternalPort ? _skipped : 0
            };
        }

        // ------------------------------------------------------------- NAT-PMP

        private Active TryNatPmp(List<LocalInterface> ifaces, CancellationToken ct, ref bool routerAnswered, ref string refusal, ref PortMapResult ok)
        {
            var tried = new HashSet<string>();
            foreach (var iface in ifaces)
            {
                if (ct.IsCancellationRequested) return null;
                if (iface.Gateway == null || !tried.Add(iface.Gateway.ToString())) continue;
                NatPmpAddressReply ar;
                byte[] r1 = _pmp.Exchange(iface.Gateway, iface.Address, NatPmp.EncodeExternalAddressRequest(), _o.NatPmpTimeoutMs, ct);
                if (!NatPmp.TryDecodeExternalAddress(r1, out ar)) continue;
                routerAnswered = true;
                if (ar.ResultCode != 0) { refusal = "NAT-PMP: " + NatPmp.DescribeResult(ar.ResultCode); continue; }
                NatPmpMapReply mr;
                uint life = (uint)(_o.LeaseSeconds > 0 ? _o.LeaseSeconds : 3600); // NAT-PMP has no permanent leases; 0 would mean "remove"
                int avoid = Avoid(), wish = _o.Port == avoid ? _o.Port + 1 : _o.Port; // only a suggestion: the router picks
                if (wish != _o.Port) _skipped = avoid;
                byte[] r2 = _pmp.Exchange(iface.Gateway, iface.Address, NatPmp.EncodeMapRequest(true, _o.Port, wish, life), _o.NatPmpTimeoutMs, ct);
                if (!NatPmp.TryDecodeMap(r2, true, out mr)) { refusal = "NAT-PMP: no reply to the map request"; continue; }
                if (mr.ResultCode != 0) { refusal = "NAT-PMP: " + NatPmp.DescribeResult(mr.ResultCode); continue; }
                if (mr.ExternalPort == 0 || mr.LifetimeSeconds == 0 || mr.InternalPort != _o.Port) { refusal = "NAT-PMP: unusable mapping reply"; continue; }
                if (avoid != 0 && mr.ExternalPort == avoid)
                {
                    // The router gave us the port forwarded by hand: hand back our lease (NAT-PMP removes only its own mapping).
                    _pmp.Exchange(iface.Gateway, iface.Address, NatPmp.EncodeMapRequest(true, _o.Port, 0, 0), _o.NatPmpTimeoutMs, CancellationToken.None);
                    _skipped = avoid;
                    refusal = "NAT-PMP: the router offered port " + avoid + ", which the host's own port forward uses";
                    continue;
                }
                long now = _now();
                int granted = (int)Math.Min(mr.LifetimeSeconds, 86400u);
                var a = new Active
                {
                    Method = PortMapMethod.NatPmp, Iface = iface, ExternalPort = mr.ExternalPort, LeaseSeconds = granted,
                    ExpiresAtMs = now + granted * 1000L, NextRenewAtMs = now + granted * 500L
                };
                ok = Success(a, ar.ExternalAddress, true);
                return a;
            }
            return null;
        }

        // ------------------------------------------------------- renew / remove

        /// <summary>
        /// Renews the lease when half of it has passed. Blocking network call: call from a worker thread
        /// (Start() and RemoteAccess do this for you). Cheap no-op when nothing is due.
        /// </summary>
        public void Tick()
        {
            try
            {
                Active a;
                long now = _now();
                lock (_gate)
                {
                    a = _active;
                    if (a == null || a.Permanent || now < a.NextRenewAtMs) return;
                }
                bool ok = false;
                int lease = a.LeaseSeconds;
                if (a.Method == PortMapMethod.Upnp)
                {
                    ok = AddUpnp(a.Service, a.Iface, a.ExternalPort, a.LeaseSeconds, _o.HttpTimeoutMs).Ok;
                }
                else if (a.Method == PortMapMethod.NatPmp)
                {
                    NatPmpMapReply mr;
                    byte[] r = _pmp.Exchange(a.Iface.Gateway, a.Iface.Address,
                        NatPmp.EncodeMapRequest(true, _o.Port, a.ExternalPort, (uint)a.LeaseSeconds), _o.NatPmpTimeoutMs, CancellationToken.None);
                    ok = NatPmp.TryDecodeMap(r, true, out mr) && mr.ResultCode == 0 && mr.ExternalPort == a.ExternalPort && mr.LifetimeSeconds > 0;
                    if (ok) lease = (int)Math.Min(mr.LifetimeSeconds, 86400u);
                }
                now = _now();
                lock (_gate)
                {
                    if (_active != a) return; // removed meanwhile
                    if (ok)
                    {
                        a.LeaseSeconds = lease;
                        a.ExpiresAtMs = now + lease * 1000L;
                        a.NextRenewAtMs = now + lease * 500L;
                        var r2 = _result.Clone();
                        r2.RenewCount++;
                        r2.LeaseSeconds = lease;
                        _result = r2;
                        return;
                    }
                    if (now < a.ExpiresAtMs)
                    {
                        a.NextRenewAtMs = Math.Min(now + _o.RenewRetryMs, a.ExpiresAtMs);
                        Log("port lease renewal failed; will retry");
                        return;
                    }
                    _active = null;
                }
                var f = _result.Clone();
                f.State = PortMapState.Failed;
                f.Explanation = "Your router stopped keeping the port open.";
                f.Detail = "lease renewal failed and the lease ran out";
                _result = f;
                Log("port mapping lost: " + f.Detail);
            }
            catch (Exception e) { Log("renewal error: " + e.GetType().Name); }
        }

        private bool RemoveMapping(Active a)
        {
            try
            {
                if (a.Method == PortMapMethod.Upnp)
                {
                    var r = UpnpIgd.Invoke(_http, a.Service, "DeletePortMapping", 2500,
                        "NewRemoteHost", "", "NewExternalPort", a.ExternalPort.ToString(), "NewProtocol", "TCP");
                    return r.Ok || r.ErrorCode == UpnpIgd.ErrNoSuchEntry;
                }
                if (a.Method == PortMapMethod.NatPmp)
                {
                    NatPmpMapReply mr;
                    byte[] r = _pmp.Exchange(a.Iface.Gateway, a.Iface.Address,
                        NatPmp.EncodeMapRequest(true, _o.Port, 0, 0), 1500, CancellationToken.None);
                    return NatPmp.TryDecodeMap(r, true, out mr) && mr.ResultCode == 0;
                }
            }
            catch { }
            return false;
        }

        private bool RemoveActive()
        {
            Active a;
            lock (_gate) { a = _active; _active = null; }
            if (a == null) return true;
            bool ok = false;
            try
            {
                var t = Task.Run(() => RemoveMapping(a));
                ok = t.Wait(3000) && t.Result;
            }
            catch { }
            if (ok) Log("port " + a.ExternalPort + " closed on the router");
            else Log("could not confirm that port " + a.ExternalPort + " was closed on the router" + (a.Permanent ? " (permanent mapping: remove it in the router's settings)" : " (it expires by itself)"));
            var r = _result.Clone();
            r.State = PortMapState.Removed;
            r.RemovalConfirmed = ok;
            r.Explanation = ok ? "The port on your router was closed again."
                : a.Permanent ? "Could not close port " + a.ExternalPort + " on your router. Please remove it in the router's settings."
                : "Could not confirm the port was closed; the router will close it by itself within the hour.";
            _result = r;
            return ok;
        }

        /// <summary>
        /// Cancels any attempt in progress and removes the mapping. Idempotent, never throws, returns within
        /// about 3 seconds. Safe to call at exit. Returns false only if a mapping existed and removal was not confirmed.
        /// </summary>
        public bool RemoveAll()
        {
            try
            {
                CancellationTokenSource cts;
                lock (_gate) { _epoch++; cts = _cts; _cts = null; }
                if (cts != null) { try { cts.Cancel(); } catch { } }
                return RemoveActive();
            }
            catch { return false; }
        }
    }
}
