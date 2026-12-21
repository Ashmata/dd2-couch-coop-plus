using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>One way in from the internet. Each has its own on/off switch and its own <see cref="RemoteAccess"/>.</summary>
    public enum RemoteRoute { Relay, Router, OwnPort }

    /// <summary>What <see cref="RemoteRoutes"/> needs from one route: <see cref="RemoteAccess"/> in the game, a fake in tests.</summary>
    public interface IRouteRunner
    {
        RemoteStatus Status { get; }
        void Start();
        void Stop();
    }

    /// <summary>All routes together: what the web server and the panel need from them.</summary>
    public sealed class RoutesSummary
    {
        /// <summary>Off (host has not pressed Start), Working, On (at least one route is on) or Failed (every switched-on route failed, or none is switched on).</summary>
        public RemotePhase Phase;
        /// <summary>Failed: the reasons, one per route ("Auto Relay: No relay address is set."). Working: the first route's step.</summary>
        public string Step = "";
        /// <summary>Union of the allow-lists of every route that is on.</summary>
        public string[] AllowedHosts = new string[0];
        public string[] AllowedOrigins = new string[0];
        public bool RelayOn;
    }

    /// <summary>
    /// Runs the routes side by side, each in its own <see cref="RemoteAccess"/> (own router mapping, own relay
    /// line), so switching one on or off never starts, stops or replaces another. A route that cannot work
    /// shows its own reason and leaves the others running. Nothing is chosen quietly: which link is shown is the
    /// host's choice, made in the bridge.
    /// Start, Stop and the switches return at once; the slow work runs on one background chain, in order.
    /// </summary>
    public sealed class RemoteRoutes
    {
        public static readonly RemoteRoute[] All = { RemoteRoute.Relay, RemoteRoute.Router, RemoteRoute.OwnPort };
        /// <summary>The two ways that open a port on the host's router: kept under "Advanced" on the panel, off unless the host turns them on.</summary>
        public static readonly RemoteRoute[] Direct = { RemoteRoute.Router, RemoteRoute.OwnPort };
        public const string NoneOn = "No way to connect over the internet is switched on. Turn one on under Players & Settings, \"Remote Play: How It Connects\".";
        public const string SwitchedOff = "Switched off.";
        public const string GettingReady = "Getting ready…";
        /// <summary>{0} = the port. Own port forward switched on while the router way already holds the same outside port.</summary>
        public const string OwnPortClash = "The router way already opened port {0} for this PC, the port of your own forward. Switch the router way off and press Try again, or forward another port yourself. The router way was left as it is.";

        private readonly IRouteRunner[] _run = new IRouteRunner[All.Length];
        private readonly bool[] _on = new bool[All.Length];
        private readonly bool[] _live = new bool[All.Length]; // started and not stopped since
        private readonly int[] _asked = new int[All.Length];
        private readonly int[] _done = new int[All.Length];
        private readonly string[] _blocked = new string[All.Length]; // why a route was not started (a clash), else null
        private readonly Action<Action> _work;
        private readonly object _gate = new object();
        private Task _chain;
        private volatile bool _wanted, _closing;
        private int _revision;

        /// <summary>Goes up whenever a switch, Start/Stop or a piece of work changes what <see cref="StatusOf"/> may say. The runners' own Status changes are not counted: compare those by reference.</summary>
        public int Revision { get { return Volatile.Read(ref _revision); } }
        private void Bump() { Interlocked.Increment(ref _revision); }

        /// <summary>Called on the worker just before a route starts (the bridge fills in the typed address there).</summary>
        public Action<RemoteRoute> BeforeStart;
        public Action<string> Log;

        /// <summary>
        /// The outside port of the host's own port forward (the typed one, else the game's port); null = unknown. The router
        /// way and the own port forward must not share it: removing the router's mapping can take the hand-made forward
        /// with it on some routers. Read on the worker.
        /// </summary>
        public Func<int> OwnPortExternal;

        /// <summary>The outside port <paramref name="r"/> must not take: the own forward's, for the router way while that is switched on; else 0.</summary>
        public int AvoidFor(RemoteRoute r)
        {
            if (r != RemoteRoute.Router || !_on[(int)RemoteRoute.OwnPort] || OwnPortExternal == null) return 0;
            try { return OwnPortExternal(); } catch { return 0; }
        }

        /// <summary>Why <paramref name="r"/> may not start now without breaking another route; null = it may.</summary>
        private string Clash(RemoteRoute r)
        {
            if (r != RemoteRoute.OwnPort || OwnPortExternal == null || !_on[(int)RemoteRoute.Router]) return null;
            RemoteStatus router = _run[(int)RemoteRoute.Router] == null ? null : _run[(int)RemoteRoute.Router].Status;
            int mine;
            try { mine = OwnPortExternal(); } catch { return null; }
            return router != null && router.Phase == RemotePhase.On && router.PublicPort > 0 && router.PublicPort == mine
                ? string.Format(OwnPortClash, mine) : null;
        }

        /// <param name="make">Makes the runner for one route; called once per route, here.</param>
        /// <param name="work">Runs a piece of slow work. Null = the built-in background chain. Tests pass <c>a => a()</c>.</param>
        public RemoteRoutes(Func<RemoteRoute, IRouteRunner> make, Action<Action> work = null)
        {
            foreach (RemoteRoute r in All) _run[(int)r] = make(r);
            _work = work ?? Chain;
        }

        public static RemoteMode ModeOf(RemoteRoute r)
        {
            switch (r)
            {
                case RemoteRoute.Router: return RemoteMode.DirectOnly;
                case RemoteRoute.OwnPort: return RemoteMode.Manual;
                default: return RemoteMode.Relay;
            }
        }

        /// <summary>The host has pressed Start (and not Stop).</summary>
        public bool Wanted { get { return _wanted; } }
        public IRouteRunner Runner(RemoteRoute r) { return _run[(int)r]; }
        public bool IsOn(RemoteRoute r) { return _on[(int)r]; }

        /// <summary>Sets a switch without starting or stopping anything: for loading the settings.</summary>
        public void Preset(RemoteRoute r, bool on) { _on[(int)r] = on; }

        /// <summary>The host's switch for one route. While remote play is on, starts or stops that route only.</summary>
        public void SetOn(RemoteRoute r, bool on)
        {
            int i = (int)r;
            if (_on[i] == on) return;
            _on[i] = on;
            Bump();
            if (!_wanted) return;
            if (on) Begin(r);
            else End(r);
        }

        /// <summary>"Start remote play" and "Try again": starts every switched-on route that is not already starting or on.</summary>
        public void Start()
        {
            if (_closing) return;
            _wanted = true;
            Bump();
            foreach (RemoteRoute r in All)
            {
                int i = (int)r;
                if (!_on[i]) continue;
                bool pending;
                lock (_gate) { pending = _done[i] != _asked[i]; }
                RemoteStatus s = _run[i] == null ? null : _run[i].Status;
                if (_live[i] && (pending || s != null && (s.Phase == RemotePhase.Working || s.Phase == RemotePhase.On))) continue;
                Begin(r);
            }
        }

        /// <summary>"Try again" for one route; the others are left alone.</summary>
        public void Restart(RemoteRoute r)
        {
            if (_closing || !_wanted || !_on[(int)r]) return;
            Begin(r);
        }

        /// <summary>"Stop remote play": every route goes off.</summary>
        public void Stop()
        {
            _wanted = false;
            Bump();
            foreach (RemoteRoute r in All) End(r);
        }

        /// <summary>Quitting: waits (a few seconds at most) for work under way, then stops everything here and now.</summary>
        public void StopForGood()
        {
            _closing = true;
            _wanted = false;
            try
            {
                Task chain;
                lock (_gate) { chain = _chain; _chain = null; }
                if (chain != null) chain.Wait(4000);
            }
            catch { }
            foreach (IRouteRunner run in _run) { try { run.Stop(); } catch { } }
        }

        private void Begin(RemoteRoute r)
        {
            int i = (int)r;
            int seq;
            lock (_gate) { seq = ++_asked[i]; _live[i] = true; }
            Bump();
            IRouteRunner run = _run[i];
            _work(() =>
            {
                run.Stop(); // a clean start, also after a failure
                _blocked[i] = null;
                if (_closing || !_wanted || !_on[i]) { Done(i, seq); return; }
                try { if (BeforeStart != null) BeforeStart(r); } catch { }
                string clash = Clash(r);
                if (clash != null)
                {
                    _blocked[i] = clash;
                    try { if (Log != null) Log(r + " not started: it would share port " + OwnPortExternal() + " with the router way"); } catch { }
                    Done(i, seq);
                    return;
                }
                run.Start();
                Done(i, seq);
            });
        }

        private void End(RemoteRoute r)
        {
            int i = (int)r;
            lock (_gate) { ++_asked[i]; _done[i] = _asked[i]; _live[i] = false; } // shows Off at once; the tidying happens behind
            _blocked[i] = null;
            Bump();
            _work(_run[i].Stop);
        }

        private void Done(int i, int seq)
        {
            lock (_gate) { if (_done[i] < seq) _done[i] = seq; }
            Bump();
        }

        private void Chain(Action a)
        {
            Action safe = () =>
            {
                try { a(); }
                catch (Exception e) { try { if (Log != null) Log("error: " + e.GetType().Name + " " + e.Message); } catch { } }
            };
            lock (_gate)
            {
                Task before = _chain;
                _chain = before == null ? Task.Run(safe) : before.ContinueWith(_ => safe(), TaskScheduler.Default);
            }
        }

        /// <summary>
        /// One route as the host should see it: Off unless remote play is wanted and the route is switched on;
        /// "Getting ready" between the press and its runner taking it up.
        /// </summary>
        public RemoteStatus StatusOf(RemoteRoute r)
        {
            int i = (int)r;
            IRouteRunner run = _run[i];
            RemoteStatus s = run == null ? null : run.Status;
            int port = s == null ? 0 : s.Port;
            if (!_wanted || !_on[i]) return new RemoteStatus { Phase = RemotePhase.Off, Port = port, Step = _on[i] ? "Off." : SwitchedOff };
            bool pending;
            lock (_gate) { pending = _done[i] != _asked[i]; }
            string blocked = _blocked[i];
            if (!pending && blocked != null)
                return new RemoteStatus { Phase = RemotePhase.Failed, Port = port, Step = blocked, Method = RemoteMethod.Manual, LanAddress = s == null ? null : s.LanAddress };
            if (pending || s == null || s.Phase == RemotePhase.Off)
                return new RemoteStatus { Phase = RemotePhase.Working, Port = port, Step = GettingReady, LanAddress = s == null ? null : s.LanAddress };
            return s;
        }

        /// <summary>All routes together. Cheap enough for every frame.</summary>
        public RoutesSummary Summary(Func<RemoteRoute, string> label = null)
        {
            var sum = new RoutesSummary();
            if (!_wanted) { sum.Phase = RemotePhase.Off; sum.Step = "Remote play is off."; return sum; }
            var hosts = new List<string>();
            var origins = new List<string>();
            var reasons = new List<string>();
            bool any = false, on = false, working = false;
            string firstStep = null;
            foreach (RemoteRoute r in All)
            {
                if (!_on[(int)r]) continue;
                any = true;
                RemoteStatus s = StatusOf(r);
                if (s.Phase == RemotePhase.On)
                {
                    on = true;
                    if (s.AllowedHosts != null) foreach (string h in s.AllowedHosts) if (!hosts.Contains(h)) hosts.Add(h);
                    if (s.AllowedOrigins != null) foreach (string o in s.AllowedOrigins) if (!origins.Contains(o)) origins.Add(o);
                    if (r == RemoteRoute.Relay) sum.RelayOn = true;
                }
                else if (s.Phase == RemotePhase.Working) { working = true; if (firstStep == null) firstStep = s.Step; }
                else if (s.Phase == RemotePhase.Failed)
                    reasons.Add((label == null ? r.ToString() : label(r)) + ": " + (string.IsNullOrEmpty(s.Step) ? "could not be started." : s.Step));
            }
            sum.AllowedHosts = hosts.ToArray();
            sum.AllowedOrigins = origins.ToArray();
            if (!any) { sum.Phase = RemotePhase.Failed; sum.Step = NoneOn; }
            else if (on) sum.Phase = RemotePhase.On;
            else if (working) { sum.Phase = RemotePhase.Working; sum.Step = firstStep ?? GettingReady; }
            else { sum.Phase = RemotePhase.Failed; sum.Step = string.Join(" ", reasons.ToArray()); }
            return sum;
        }

        /// <summary>
        /// Old single "How to connect" choice to the switches, for a settings file written by an earlier version.
        /// False = nothing to turn (empty, "Relay", or a word this version does not know): the switches stay as saved.
        /// "DirectOnly" and "Manual" were the host's own pick of one direct way and stay that way. "Auto" (router, then
        /// the Cloudflare tunnel) and "TunnelOnly" become the relay: the tunnel is gone since 1.0.2, and a direct way
        /// is never switched on for the host.
        /// </summary>
        public static bool FromLegacy(string saved, out bool relay, out bool router, out bool ownPort)
        {
            relay = router = ownPort = false;
            switch ((saved ?? "").Trim().ToLowerInvariant())
            {
                case "directonly": router = true; return true;
                case "manual": ownPort = true; return true;
                case "auto":
                case "tunnelonly": relay = true; return true;
                default: return false;
            }
        }

        /// <summary>
        /// The saved "Link shown" word to a way. "Tunnel" (saved by 1.0.1 and earlier) and anything else unknown is the
        /// relay: the default, and never a direct way picked for the host.
        /// </summary>
        public static RemoteRoute ShownFromSaved(string saved)
        {
            string s = (saved ?? "").Trim();
            foreach (RemoteRoute r in All)
                if (string.Equals(s, r.ToString(), StringComparison.OrdinalIgnoreCase)) return r;
            return RemoteRoute.Relay;
        }

        /// <summary>
        /// What a saved settings file becomes, also one written by an earlier version. <paramref name="switches"/> holds
        /// the three saved switches by (int)RemoteRoute and is changed in place only for an old "How to connect" choice
        /// (<see cref="FromLegacy"/>), which then also decides the link shown. The Cloudflare tunnel's old switch is not
        /// among them and nothing takes its place: a file that had only the tunnel on ends with every way off, and the
        /// host is told (<see cref="NoneOn"/>). True = an old "How to connect" choice was turned into switches.
        /// </summary>
        public static bool FromSaved(string oldMode, bool[] switches, string savedShown, out RemoteRoute shown)
        {
            bool relay, router, ownPort;
            if (!FromLegacy(oldMode, out relay, out router, out ownPort))
            {
                shown = ShownFromSaved(savedShown);
                return false;
            }
            switches[(int)RemoteRoute.Relay] = relay;
            switches[(int)RemoteRoute.Router] = router;
            switches[(int)RemoteRoute.OwnPort] = ownPort;
            shown = ownPort ? RemoteRoute.OwnPort : router ? RemoteRoute.Router : RemoteRoute.Relay;
            return true;
        }
    }
}
