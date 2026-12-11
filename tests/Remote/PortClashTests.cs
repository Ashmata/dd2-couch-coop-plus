using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    /// <summary>
    /// The router way and the own port forward on the same outside port: removing the router's mapping could take the
    /// hand-made forward with it. The second one to start says why and leaves the first alone.
    /// </summary>
    public class PortClashTests
    {
        private const int Port = 26953;

        private sealed class Way : IRouteRunner
        {
            public int PublicPort, Starts, Stops;
            public RemoteStatus Status { get; private set; } = new RemoteStatus { Phase = RemotePhase.Off };
            public void Start() { Starts++; Status = new RemoteStatus { Phase = RemotePhase.On, PublicPort = PublicPort, AllowedHosts = new[] { "203.0.113.9:" + PublicPort } }; }
            public void Stop() { Stops++; Status = new RemoteStatus { Phase = RemotePhase.Off }; }
        }

        private sealed class Rig
        {
            public readonly Dictionary<RemoteRoute, Way> Ways = new Dictionary<RemoteRoute, Way>();
            public readonly RemoteRoutes Routes;
            public int Own = Port;
            public Rig(int routerPort)
            {
                Routes = new RemoteRoutes(r => Ways[r] = new Way { PublicPort = r == RemoteRoute.Router ? routerPort : Port }, a => a());
                Routes.OwnPortExternal = () => Own;
            }
            public Way this[RemoteRoute r] { get { return Ways[r]; } }
        }

        [Fact]
        public void Own_forward_switched_on_while_the_router_way_holds_its_port_says_why_and_leaves_the_router_alone()
        {
            var g = new Rig(Port);
            g.Routes.Preset(RemoteRoute.Router, true);
            g.Routes.Start();
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Router).Phase);
            int stops = g[RemoteRoute.Router].Stops;

            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            RemoteStatus own = g.Routes.StatusOf(RemoteRoute.OwnPort);
            Assert.Equal(RemotePhase.Failed, own.Phase);
            Assert.Equal(string.Format(RemoteRoutes.OwnPortClash, Port), own.Step);
            Assert.Equal(0, g[RemoteRoute.OwnPort].Starts);
            Assert.Equal(stops, g[RemoteRoute.Router].Stops);                       // not torn down
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.Router).Phase);
            Assert.Equal(RemotePhase.On, g.Routes.Summary().Phase);                 // the router way still carries the game

            g.Routes.SetOn(RemoteRoute.Router, false);                               // the host does what it says
            g.Routes.Start();                                                         // Try again
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.OwnPort).Phase);
            Assert.Equal(1, g[RemoteRoute.OwnPort].Starts);
        }

        [Fact]
        public void Own_forward_on_another_port_starts_beside_the_router_way()
        {
            var g = new Rig(Port + 1);
            g.Routes.Preset(RemoteRoute.Router, true);
            g.Routes.Start();
            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.OwnPort).Phase);
            g.Own = 40000;
            g.Routes.SetOn(RemoteRoute.OwnPort, false);
            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            Assert.Equal(RemotePhase.On, g.Routes.StatusOf(RemoteRoute.OwnPort).Phase);
        }

        [Fact]
        public void Switching_the_own_forward_off_clears_its_reason()
        {
            var g = new Rig(Port);
            g.Routes.Preset(RemoteRoute.Router, true);
            g.Routes.Start();
            g.Routes.SetOn(RemoteRoute.OwnPort, true);
            Assert.Equal(RemotePhase.Failed, g.Routes.StatusOf(RemoteRoute.OwnPort).Phase);
            g.Routes.SetOn(RemoteRoute.OwnPort, false);
            Assert.Equal(RemotePhase.Off, g.Routes.StatusOf(RemoteRoute.OwnPort).Phase);
            Assert.DoesNotContain("own forward", g.Routes.Summary().Step);
        }

        [Fact]
        public void The_router_way_is_told_to_keep_off_the_own_forward_port_only_while_that_is_switched_on()
        {
            var g = new Rig(Port);
            Assert.Equal(0, g.Routes.AvoidFor(RemoteRoute.Router));
            g.Routes.Preset(RemoteRoute.OwnPort, true);
            Assert.Equal(Port, g.Routes.AvoidFor(RemoteRoute.Router));
            Assert.Equal(0, g.Routes.AvoidFor(RemoteRoute.OwnPort));
            g.Own = 40000;
            Assert.Equal(40000, g.Routes.AvoidFor(RemoteRoute.Router));
            g.Routes.OwnPortExternal = null;
            Assert.Equal(0, g.Routes.AvoidFor(RemoteRoute.Router));
        }

        // ---------------------------------------------------------------- the router's side

        private static PortMapper Mapper(FakeIgd igd, FakePmp pmp, int avoid, bool upnp = true)
        {
            var ssdp = new FakeSsdp();
            if (upnp) ssdp.Replies.Add(igd.Reply());
            var http = new FakeHttp();
            http.Handlers.Add(igd.Handle);
            return new PortMapper(new PortMapperOptions { Port = Port, AvoidExternalPort = () => avoid }, new FakeNet(), ssdp, http, pmp, () => 0, null);
        }

        [Fact]
        public void Upnp_never_asks_for_the_own_forward_port_and_says_which_one_it_took()
        {
            var igd = new FakeIgd();
            PortMapResult r = Mapper(igd, new FakePmp(), Port).MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(Port + 1, r.ExternalPort);
            Assert.Equal(Port, r.InternalPort);
            Assert.Equal(Port, r.SkippedPort);
            Assert.Equal(new[] { Port + 1 }, igd.AddCalls.Select(c => c.Key).ToArray());   // 26953 was never touched
        }

        [Fact]
        public void Upnp_with_an_own_forward_elsewhere_maps_as_before()
        {
            var igd = new FakeIgd();
            PortMapResult r = Mapper(igd, new FakePmp(), 40000).MapBlocking(CancellationToken.None);
            Assert.Equal(Port, r.ExternalPort);
            Assert.Equal(0, r.SkippedPort);
        }

        [Fact]
        public void Nat_pmp_suggests_another_port_and_gives_back_the_own_forward_port_if_the_router_insists()
        {
            var pmp = new FakePmp { Present = true };
            PortMapResult r = Mapper(new FakeIgd(), pmp, Port, upnp: false).MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Mapped, r.State);
            Assert.Equal(Port + 1, r.ExternalPort);
            Assert.Equal(Port, r.SkippedPort);
            Assert.Equal(NatPmp.EncodeMapRequest(true, Port, Port + 1, 3600), pmp.Requests[1]);

            var stubborn = new FakePmp { Present = true, ForceExternalPort = Port };
            PortMapResult s = Mapper(new FakeIgd(), stubborn, Port, upnp: false).MapBlocking(CancellationToken.None);
            Assert.Equal(PortMapState.Failed, s.State);
            Assert.Equal(NatPmp.EncodeMapRequest(true, Port, 0, 0), stubborn.Requests.Last());   // our lease handed back at once
            Assert.Empty(stubborn.Mappings);
        }

        [Fact]
        public void The_router_way_warns_that_it_used_another_port_because_of_the_own_forward()
        {
            using (var g = new RemoteAccessTests.Rig(RemoteMode.DirectOnly, avoidPort: Port))
            {
                RemoteStatus s = g.Run();
                Assert.Equal(RemotePhase.On, s.Phase);
                Assert.Equal(Port + 1, s.PublicPort);
                Assert.Contains(string.Format(RemoteAccess.WarnSkippedOwnPort, Port, Port + 1), s.Warnings);
            }
        }
    }
}
