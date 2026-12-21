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
            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            Assert.All(g.Ways.Values, w => Assert.Equal(0, w.Starts));
            Assert.Equal(RemotePhase.Off, g.Routes.Summary().Phase);
            Assert.Empty(g.Routes.Summary().AllowedHosts);
        }

        [Fact]
        public void Start_runs_only_the_switched_on_ways()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.OwnPort);
            g.Routes.Start();
            Assert.Equal(1, g[RemoteRoute.Relay].Starts);
            Assert.Equal(1, g[RemoteRoute.OwnPort].Starts);
            Assert.Equal(0, g[RemoteRoute.Router].Starts);
            Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(RemoteRoute.Router).Phase);
            Assert.Equal(RemoteRoutes.SwitchedOff, g.Routes.StatusOf(RemoteRoute.Router).Step);
        }

        [Fact]
        public void The_web_server_accepts_every_way_that_is_on_and_no_other()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router, RemoteRoute.OwnPort);
            g[RemoteRoute.Router].FailWith = "Your router would not open a port automatically.";
            g.Routes.Start();
            var sum = g.Routes.Summary();
            Assert.Equal(RemotePhase.On, sum.Phase);
            Assert.Equal(new[] { "relay.example", "ownport.example" }, sum.AllowedHosts);
            Assert.Equal(new[] { "https://relay.example", "https://ownport.example" }, sum.AllowedOrigins);
            Assert.True(sum.RelayOn);
        }

        [Fact]
        public void Turning_one_way_off_leaves_the_others_running()
        {
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g.Routes.Start();
            g.Routes.SetOn(RemoteRoute.Router, false);
            Assert.Equal(2, g[RemoteRoute.Router].Stops);     // the clean-start Stop, then the switch's Stop
            Assert.Equal(1, g[RemoteRoute.Relay].Stops);      // only the clean-start Stop before its own Start
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Relay).Phase);
            Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(RemoteRoute.Router).Phase);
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
            Assert.Equal(0, g[RemoteRoute.OwnPort].Starts); // nothing was switched to in its place
        }

        [Fact]
        public void When_every_way_fails_each_reason_is_given()
        {
            const string noPort = "Your router would not open a port automatically.";
            var g = new Rig(RemoteRoute.Relay, RemoteRoute.Router);
            g[RemoteRoute.Relay].FailWith = RemoteAccess.NoRelayAddress;
            g[RemoteRoute.Router].FailWith = noPort;
            g.Routes.Start();
            var sum = g.Routes.Summary(r => r == RemoteRoute.Relay ? "Auto Relay" : "Router");
            Assert.Equal(RemotePhase.Failed, sum.Phase);
            Assert.Equal("Auto Relay: " + RemoteAccess.NoRelayAddress + " Router: " + noPort, sum.Step);
            Assert.Empty(sum.AllowedHosts);
            Assert.Equal(0, g[RemoteRoute.OwnPort].Starts);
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
            routes.Preset(RemoteRoute.Router, true);
            routes.Start();
            routes.SetOn(RemoteRoute.Router, false);
            foreach (var a in queued.ToArray()) a();
            Assert.Equal(0, ways[RemoteRoute.Router].Starts);
            Assert.Equal(RemotePhase.Off, routes.StatusOf(RemoteRoute.Router).Phase);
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
            Assert.Equal(3, g.Ways.Values.Distinct().Count());
            Assert.Equal(new[] { RemoteRoute.Relay, RemoteRoute.Router, RemoteRoute.OwnPort }, RemoteRoutes.All);
            Assert.Equal(new[] { RemoteRoute.Router, RemoteRoute.OwnPort }, RemoteRoutes.Direct);
            Assert.Equal(RemoteMode.Relay, RemoteRoutes.ModeOf(RemoteRoute.Relay));
            Assert.Equal(RemoteMode.DirectOnly, RemoteRoutes.ModeOf(RemoteRoute.Router));
            Assert.Equal(RemoteMode.Manual, RemoteRoutes.ModeOf(RemoteRoute.OwnPort));
        }

        // ---- a settings file written by an earlier version (1.0.1 still had the Cloudflare tunnel) ----

        [Theory]
        [InlineData("DirectOnly", true, false, true, false)]   // the host's own pick of one direct way stays
        [InlineData("Manual", true, false, false, true)]
        [InlineData("Auto", true, true, false, false)]         // was router, then tunnel: now the relay, no direct way by itself
        [InlineData("TunnelOnly", true, true, false, false)]   // the tunnel is gone: the relay
        [InlineData(" auto ", true, true, false, false)]
        [InlineData("Relay", false, false, false, false)]      // nothing to turn: the saved switches stay
        [InlineData("", false, false, false, false)]
        [InlineData(null, false, false, false, false)]
        [InlineData("Banana", false, false, false, false)]
        public void The_old_how_to_connect_choice_becomes_switches(string old, bool turned, bool relay, bool router, bool own)
        {
            Assert.Equal(turned, RemoteRoutes.FromLegacy(old, out bool a, out bool b, out bool c));
            Assert.Equal(new[] { relay, router, own }, new[] { a, b, c });
        }

        [Theory]
        [InlineData("Relay", RemoteRoute.Relay)]
        [InlineData("Router", RemoteRoute.Router)]
        [InlineData("OwnPort", RemoteRoute.OwnPort)]
        [InlineData(" ownport ", RemoteRoute.OwnPort)]
        [InlineData("Tunnel", RemoteRoute.Relay)]   // saved by 1.0.1: falls back to the relay
        [InlineData("3", RemoteRoute.Relay)]
        [InlineData("", RemoteRoute.Relay)]
        [InlineData(null, RemoteRoute.Relay)]
        public void A_saved_link_shown_that_is_no_longer_a_way_falls_back_to_the_relay(string saved, RemoteRoute shown)
        {
            Assert.Equal(shown, RemoteRoutes.ShownFromSaved(saved));
        }

        [Fact]
        public void A_file_that_had_only_the_tunnel_on_ends_with_no_way_on_and_says_so()
        {
            // 1.0.1: relay off, router off, own port off, tunnel on (its switch is no longer read), link shown = Tunnel.
            var saved = new[] { false, false, false };
            Assert.False(RemoteRoutes.FromSaved("Relay", saved, "Tunnel", out RemoteRoute shown));
            Assert.Equal(new[] { false, false, false }, saved); // nothing was switched on for the host
            Assert.Equal(RemoteRoute.Relay, shown);

            var g = new Rig();
            foreach (RemoteRoute r in RemoteRoutes.All) g.Routes.Preset(r, saved[(int)r]);
            g.Routes.Start();
            Assert.Equal(RemotePhase.Failed, g.Routes.Summary().Phase);
            Assert.Equal(RemoteRoutes.NoneOn, g.Routes.Summary().Step);
            Assert.All(g.Ways.Values, w => Assert.Equal(0, w.Starts));
        }

        [Fact]
        public void A_file_with_the_tunnel_and_the_relay_on_keeps_the_relay_and_nothing_else()
        {
            var saved = new[] { true, false, false };
            Assert.False(RemoteRoutes.FromSaved("Relay", saved, "Tunnel", out RemoteRoute shown));
            Assert.Equal(new[] { true, false, false }, saved);
            Assert.Equal(RemoteRoute.Relay, shown);
        }

        [Fact]
        public void A_saved_direct_way_and_its_link_stay_as_the_host_left_them()
        {
            var saved = new[] { true, true, false };
            Assert.False(RemoteRoutes.FromSaved("Relay", saved, "Router", out RemoteRoute shown));
            Assert.Equal(new[] { true, true, false }, saved);
            Assert.Equal(RemoteRoute.Router, shown);
        }

        [Theory]
        [InlineData("Auto")]
        [InlineData("TunnelOnly")]
        public void An_old_auto_or_tunnel_only_choice_becomes_the_relay_alone(string old)
        {
            // Whatever the switches said, and whatever link was shown: the relay, and no direct way by itself.
            var saved = new[] { false, true, true };
            Assert.True(RemoteRoutes.FromSaved(old, saved, "Tunnel", out RemoteRoute shown));
            Assert.Equal(new[] { true, false, false }, saved);
            Assert.Equal(RemoteRoute.Relay, shown);
        }

        [Fact]
        public void An_old_direct_only_or_manual_choice_keeps_that_way_and_shows_its_link()
        {
            var saved = new[] { true, false, false };
            Assert.True(RemoteRoutes.FromSaved("DirectOnly", saved, "Relay", out RemoteRoute shown));
            Assert.Equal(new[] { false, true, false }, saved);
            Assert.Equal(RemoteRoute.Router, shown);
            Assert.True(RemoteRoutes.FromSaved("Manual", saved, "Relay", out shown));
            Assert.Equal(new[] { false, false, true }, saved);
            Assert.Equal(RemoteRoute.OwnPort, shown);
        }

        [Fact]
        public void A_real_relay_way_without_an_address_fails_with_its_reason_and_does_not_become_another_way()
        {
            var opts = new RemoteAccessOptions { Mode = RemoteMode.Relay, Relay = null };
            var relay = new RemoteAccess(opts, null, null, new FakeNet(), null);
            var router = new FakeWay { Route = RemoteRoute.Router };
            var own = new FakeWay { Route = RemoteRoute.OwnPort };
            var routes = new RemoteRoutes(r => r == RemoteRoute.Relay ? (IRouteRunner)relay : r == RemoteRoute.Router ? router : own, a => a());
            routes.Preset(RemoteRoute.Relay, true);
            routes.Preset(RemoteRoute.Router, true);
            routes.Start();
            Assert.True(T.WaitUntil(() => relay.Status.Phase == RemotePhase.Failed), relay.Status.Step);
            Assert.Equal(RemoteAccess.NoRelayAddress, routes.StatusOf(RemoteRoute.Relay).Step);
            Assert.Equal(RemoteMode.Relay, relay.Options.Mode);
            Assert.Equal(0, own.Starts); // nothing was started in its place
            Assert.Equal(RemotePhase.On, routes.StatusOf(RemoteRoute.Router).Phase);
            routes.StopForGood();
        }
    }
}
