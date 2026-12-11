using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    /// <summary>The connection ways side by side: each switch works on its own, none replaces or tears down another.</summary>
    public class RemoteRoutesTests
    {
        /// <summary>A way that does what it is told: On with its own address, or Failed with a reason.</summary>
        private sealed class FakeWay : IRouteRunner
        {
            public RemoteRoute Route;
            public string FailWith;
            public int Starts, Stops;
            public RemoteStatus Status { get; private set; } = new RemoteStatus { Phase = RemotePhase.Off };

            public void Start()
            {
                Starts++;
                if (FailWith != null) { Status = new RemoteStatus { Phase = RemotePhase.Failed, Step = FailWith }; return; }
                string host = Route.ToString().ToLowerInvariant() + ".example";
                Status = new RemoteStatus
                {
                    Phase = RemotePhase.On, Method = (RemoteMethod)((int)Route + 1), BaseUrl = "https://" + host + "/",
                    AllowedHosts = new[] { host }, AllowedOrigins = new[] { "https://" + host }
                };
            }

            public void Stop() { Stops++; Status = new RemoteStatus { Phase = RemotePhase.Off }; }
        }

        private sealed class Rig
        {
            public readonly Dictionary<RemoteRoute, FakeWay> Ways = new Dictionary<RemoteRoute, FakeWay>();
            public readonly RemoteRoutes Routes;
            public Rig(params RemoteRoute[] on)
            {
                Routes = new RemoteRoutes(r => Ways[r] = new FakeWay { Route = r }, a => a()); // work runs at once
                foreach (RemoteRoute r in on) Routes.Preset(r, true);
            }
            public FakeWay this[RemoteRoute r] { get { return Ways[r]; } }
        }

        [Fact]
        public void Nothing_runs_before_the_host_presses_start()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g.Routes.SetOn(RemoteRoute.Tunnel, true);
            Assert.All(g.Ways.Values, w => Assert.Equal(0, w.Starts));
            Assert.Equal(RemotePhase.Off, g.Routes.Summary().Phase);
            Assert.Empty(g.Routes.Summary().AllowedHosts);
        }

        [Fact]
        public void Start_runs_only_the_switched_on_ways()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Tunnel);
            g.Routes.Start();
            Assert.Equal(1, g[RemoteRoute.Relay].Starts);
            Assert.Equal(1, g[RemoteRoute.Tunnel].Starts);
            Assert.Equal(0, g[RemoteRoute.Router].Starts);
            Assert.Equal(0, g[RemoteRoute.OwnPort].Starts);
            Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(RemoteRoute.Router).Phase);
            Assert.Equal(RemoteRoutes.SwitchedOff, g.Routes.StatusOf(RemoteRoute.Router).Step);
        }

        [Fact]
        public void The_web_server_accepts_every_way_that_is_on_and_no_other()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router, RemoteRoute.Tunnel);
            g[RemoteRoute.Router].FailWith = "Your router would not open a port automatically.";
            g.Routes.Start();
            var sum = g.Routes.Summary();
            Assert.Equal(RemotePhase.On, sum.Phase);
            Assert.Equal(new[] { "relay.example", "tunnel.example" }, sum.AllowedHosts);
            Assert.Equal(new[] { "https://relay.example", "https://tunnel.example" }, sum.AllowedOrigins);
            Assert.True(sum.RelayOn);
            Assert.True(sum.TunnelOn);
        }

        [Fact]
        public void Turning_one_way_off_leaves_the_others_running()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Tunnel);
            g.Routes.Start();
            g.Routes.SetOn(RemoteRoute.Tunnel, false);
            Assert.Equal(2, g[RemoteRoute.Tunnel].Stops);      // the clean-start Stop, then the switch's Stop
            Assert.Equal(1, g[RemoteRoute.Relay].Stops);      // only the clean-start Stop before its own Start
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Relay).Phase);
            Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(RemoteRoute.Tunnel).Phase);
            Assert.Equal(new[] { "relay.example" }, g.Routes.Summary().AllowedHosts);
        }

        [Fact]
        public void Turning_a_way_on_while_playing_starts_just_that_way()
        {
            var g = new Rig(RemoteRoute.Relay);
            g.Routes.Start();
            int relayStarts = g[RemoteRoute.Relay].Starts;
            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            Assert.Equal(1, g[RemoteRoute.OwnPort].Starts);
            Assert.Equal(relayStarts, g[RemoteRoute.Relay].Starts);
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Relay).Phase);
        }

        [Fact]
        public void Try_again_restarts_the_failed_way_and_leaves_a_working_one_alone()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g[RemoteRoute.Router].FailWith = "no";
            g.Routes.Start();
            g[RemoteRoute.Router].FailWith = null;
            g.Routes.Start();
            Assert.Equal(1, g[RemoteRoute.Relay].Starts);
            Assert.Equal(2, g[RemoteRoute.Router].Starts);
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Router).Phase);
        }

        [Fact]
        public void A_way_that_cannot_work_says_why_and_the_others_keep_running()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g[RemoteRoute.Relay].FailWith = RemoteAccess.NoRelayAddress;
            g.Routes.Start();
            Assert.Equal(RemotePhase.Failed, g.Routes.StatusOf(RemoteRoute.Relay).Phase);
            Assert.Equal(RemoteAccess.NoRelayAddress, g.Routes.StatusOf(RemoteRoute.Relay).Step);
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Router).Phase);
            Assert.Equal(RemotePhase.On, g.Routes.Summary().Phase);
            Assert.Equal(new[] { "router.example" }, g.Routes.Summary().AllowedHosts);
            Assert.Equal(0, g[RemoteRoute.Tunnel].Starts); // nothing was switched to in its place
        }

        [Fact]
        public void When_every_way_fails_each_reason_is_given()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Tunnel);
            g[RemoteRoute.Relay].FailWith = RemoteAccess.NoRelayAddress;
            g[RemoteRoute.Tunnel].FailWith = TunnelHelper.MissingText;
            g.Routes.Start();
            var sum = g.Routes.Summary(r => r == RemoteRoute.Relay ? "Auto Relay" : "Tunnel");
            Assert.Equal(RemotePhase.Failed, sum.Phase);
            Assert.Equal("Auto Relay: " + RemoteAccess.NoRelayAddress + " Tunnel: " + TunnelHelper.MissingText, sum.Step);
            Assert.Empty(sum.AllowedHosts);
            Assert.Equal(0, g[RemoteRoute.Router].Starts);
        }

        [Fact]
        public void No_way_switched_on_is_a_plain_failure_not_a_quiet_fallback()
        {
            var g = new Rig();
            g.Routes.Start();
            var sum = g.Routes.Summary();
            Assert.Equal(RemotePhase.Failed, sum.Phase);
            Assert.Equal(RemoteRoutes.NoneOn, sum.Step);
            Assert.All(g.Ways.Values, w => Assert.Equal(0, w.Starts));
        }

        [Fact]
        public void Stop_turns_every_way_off_and_keeps_the_switches()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g.Routes.Start();
            g.Routes.Stop();
            Assert.Equal(RemotePhase.Off, g.Routes.Summary().Phase);
            Assert.All(RemoteRoutes.All, r => Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(r).Phase));
            Assert.True(g.Routes.IsOn(RemoteRoute.Router));
            Assert.Equal(RemotePhase.Off, g[RemoteRoute.Relay].Status.Phase);
        }

        [Fact]
        public void Between_the_press_and_the_work_a_way_reads_getting_ready()
        {
            var queued = new List<System.Action>();
            var ways = new Dictionary<RemoteRoute, FakeWay>();
            var routes = new RemoteRoutes(r => ways[r] = new FakeWay { Route = r }, queued.Add);
            routes.Preset(RemoteRoute.Relay, true);
            int rev = routes.Revision;
            routes.Start();
            Assert.NotEqual(rev, routes.Revision);
            Assert.Equal(RemotePhase.Working, routes.StatusOf(RemoteRoute.Relay).Phase);
            Assert.Equal(RemoteRoutes.GettingReady, routes.StatusOf(RemoteRoute.Relay).Step);
            Assert.Equal(RemotePhase.Working, routes.Summary().Phase);
            foreach (var a in queued.ToArray()) a();
            Assert.Equal(RemotePhase.On, routes.StatusOf(RemoteRoute.Relay).Phase);
        }

        [Fact]
        public void A_way_switched_off_before_its_work_ran_never_starts()
        {
            var queued = new List<System.Action>();
            var ways = new Dictionary<RemoteRoute, FakeWay>();
            var routes = new RemoteRoutes(r => ways[r] = new FakeWay { Route = r }, queued.Add);
            routes.Preset(RemoteRoute.Tunnel, true);
            routes.Start();
            routes.SetOn(RemoteRoute.Tunnel, false);
            foreach (var a in queued.ToArray()) a();
            Assert.Equal(0, ways[RemoteRoute.Tunnel].Starts);
            Assert.Equal(RemotePhase.Off, routes.StatusOf(RemoteRoute.Tunnel).Phase);
        }

        [Fact]
        public void Stop_then_start_before_the_tidying_ran_still_ends_on()
        {
            var queued = new List<System.Action>();
            var ways = new Dictionary<RemoteRoute, FakeWay>();
            var routes = new RemoteRoutes(r => ways[r] = new FakeWay { Route = r }, queued.Add);
            routes.Preset(RemoteRoute.Relay, true);
            routes.Start();
            foreach (var a in queued.ToArray()) a();
            queued.Clear();
            routes.Stop();   // the Stop is queued, the way still says On
            routes.Start();  // must not be skipped because of that
            foreach (var a in queued.ToArray()) a();
            Assert.Equal(2, ways[RemoteRoute.Relay].Starts);
            Assert.Equal(RemotePhase.On, routes.StatusOf(RemoteRoute.Relay).Phase);
        }

        [Fact]
        public void Each_way_has_its_own_runner_in_its_own_mode()
        {
            var g = new Rig();
            Assert.Equal(4, g.Ways.Values.Distinct().Count());
            Assert.Equal(RemoteMode.Relay, RemoteRoutes.ModeOf(RemoteRoute.Relay));
            Assert.Equal(RemoteMode.DirectOnly, RemoteRoutes.ModeOf(RemoteRoute.Router)); // never falls back to the tunnel
            Assert.Equal(RemoteMode.Manual, RemoteRoutes.ModeOf(RemoteRoute.OwnPort));
            Assert.Equal(RemoteMode.TunnelOnly, RemoteRoutes.ModeOf(RemoteRoute.Tunnel));
        }

        [Theory]
        [InlineData(RemoteMode.Relay, true, false, false, false)]
        [InlineData(RemoteMode.Auto, false, true, false, true)]
        [InlineData(RemoteMode.DirectOnly, false, true, false, false)]
        [InlineData(RemoteMode.TunnelOnly, false, false, false, true)]
        [InlineData(RemoteMode.Manual, false, false, true, false)]
        public void The_old_how_to_connect_choice_becomes_switches(RemoteMode old, bool relay, bool router, bool own, bool tunnel)
        {
            RemoteRoutes.FromLegacy(old, out bool a, out bool b, out bool c, out bool d);
            Assert.Equal(new[] { relay, router, own, tunnel }, new[] { a, b, c, d });
        }

        [Fact]
        public void A_real_relay_way_without_an_address_fails_with_its_reason_and_does_not_become_a_tunnel()
        {
            var opts = new RemoteAccessOptions { Mode = RemoteMode.Relay, Relay = null };
            var tun = new TunnelRig(helperPresent: true);
            try
            {
                var relay = new RemoteAccess(opts, null, null, tun.Tunnel, new FakeNet(), null);
                var router = new FakeWay { Route = RemoteRoute.Router };
                var routes = new RemoteRoutes(r => r == RemoteRoute.Relay ? (IRouteRunner)relay : r == RemoteRoute.Router ? router : new FakeWay { Route = r }, a => a());
                routes.Preset(RemoteRoute.Relay, true);
                routes.Preset(RemoteRoute.Router, true);
                routes.Start();
                Assert.True(T.WaitUntil(() => relay.Status.Phase == RemotePhase.Failed), relay.Status.Step);
                Assert.Equal(RemoteAccess.NoRelayAddress, routes.StatusOf(RemoteRoute.Relay).Step);
                Assert.Equal(RemoteMode.Relay, relay.Options.Mode);
                Assert.Equal(0, tun.Runner.Count); // the tunnel helper was never started in its place
                Assert.Equal(RemotePhase.On, routes.StatusOf(RemoteRoute.Router).Phase);
                routes.StopForGood();
            }
            finally { tun.Dispose(); }
        }
    }
}
