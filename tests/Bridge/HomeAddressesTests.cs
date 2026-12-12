using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The home-network addresses the F8 panel makes QR codes from: never this PC's own 127.0.0.1, and re-scans keep the view.</summary>
    public class HomeAddressesTests
    {
        [Fact]
        public void A_pc_with_no_network_has_no_address_so_no_code_is_made()
        {
            var h = new HomeAddresses();
            Assert.True(h.Update(new[] { "127.0.0.1" }, new[] { "this PC only" }) == false);   // loopback is left out: nothing changed
            Assert.Equal(0, h.Count);
            Assert.Null(h.Current);
            Assert.Null(h.Best);
            h.Next();                                                                          // "Try Another Address" has nothing to cycle to
            Assert.Null(h.Current);
        }

        [Fact]
        public void Loopback_is_never_in_the_cycle()
        {
            var h = new HomeAddresses();
            Assert.True(h.Update(new[] { "192.168.1.20", "127.0.0.1", "10.0.0.5", "localhost", "::1", "", null, "192.168.1.20" }, new[] { "Wi-Fi", "lo", "Ethernet" }));
            Assert.Equal(2, h.Count);
            Assert.Equal("192.168.1.20", h.Current);
            Assert.Equal("Wi-Fi", h.CurrentName);
            h.Next();
            Assert.Equal("10.0.0.5", h.Current);
            Assert.Equal("Ethernet", h.CurrentName);
            h.Next();
            Assert.Equal("192.168.1.20", h.Current);
        }

        [Fact]
        public void A_new_scan_reports_a_change_only_when_there_is_one_and_keeps_the_address_in_view()
        {
            var h = new HomeAddresses();
            Assert.False(h.Update(new string[0], new string[0]));                              // still nothing
            Assert.True(h.Update(new[] { "192.168.1.20", "10.0.0.5" }, new[] { "Wi-Fi", "Ethernet" }));   // the PC got a network after the game started
            Assert.False(h.Update(new[] { "192.168.1.20", "10.0.0.5" }, new[] { "Wi-Fi", "Ethernet" }));
            h.Next();
            Assert.Equal("10.0.0.5", h.Current);
            Assert.True(h.Update(new[] { "192.168.7.7", "192.168.1.20", "10.0.0.5" }, new[] { "Hotspot", "Wi-Fi", "Ethernet" }));
            Assert.Equal("10.0.0.5", h.Current);                                               // the one the host picked stays in view
            Assert.Equal(2, h.Index);
            Assert.Equal("192.168.7.7", h.Best);
            Assert.True(h.Update(new[] { "192.168.7.7" }, new[] { "Hotspot" }));              // the picked one is gone: the best is shown
            Assert.Equal("192.168.7.7", h.Current);
            Assert.True(h.Update(null, null));                                                 // the network went away
            Assert.Null(h.Current);
        }
    }
}
