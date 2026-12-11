using System.Linq;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Testing;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Wishlist: the partner's phone sees which trinkets you want; it lasts the run.</summary>
    public class WishlistHubTests
    {
        [Fact]
        public void The_partner_sees_your_wishlist()
        {
            var r = new Rig();
            r.Say(Rig.GuestConn, new { type = "wish", item = "trinket_sharpening_stone", name = "<b>Sharpening</b> Stone", on = true });
            r.Step();
            Assert.True(r.Net.Last(Rig.GuestConn, "addonnote").GetProperty("ok").GetBoolean());
            var list = r.Net.Last(Rig.HostConn, "wishlist").GetProperty("lists").EnumerateArray().Single();
            Assert.Equal(2, list.GetProperty("seat").GetInt32());
            Assert.Equal("Quinn", list.GetProperty("name").GetString());
            Assert.False(list.GetProperty("yours").GetBoolean());
            var item = list.GetProperty("items").EnumerateArray().Single();
            Assert.Equal("trinket_sharpening_stone", item.GetProperty("id").GetString());
            Assert.Equal("Sharpening Stone", item.GetProperty("name").GetString());   // tags stripped

            r.Say(Rig.GuestConn, new { type = "wish", item = "trinket_sharpening_stone", on = false });
            r.Step();
            Assert.Equal(0, r.Net.Last(Rig.HostConn, "wishlist").GetProperty("lists").GetArrayLength());
        }

        [Fact]
        public void A_new_run_empties_the_wishlists()
        {
            var r = new Rig();
            var camp = new ScriptedCamp { Now = "map" };
            r.Hub.Camp = new CampFeed(camp, r.S, null);
            r.Say(Rig.GuestConn, new { type = "wish", item = "trinket_bell", on = true });
            r.Step(2000);
            Assert.Equal(1, r.Net.Last(Rig.HostConn, "wishlist").GetProperty("lists").GetArrayLength());
            camp.Now = "heroSelect";
            r.Step(2000);
            r.Step(2000);
            Assert.Empty(r.S.Wishlists());
            Assert.Equal(0, r.Net.Last(Rig.HostConn, "wishlist").GetProperty("lists").GetArrayLength());
            // still on hero selection: a wish made now is kept for the new run
            r.Say(Rig.GuestConn, new { type = "wish", item = "trinket_bell", on = true });
            r.Step(2000);
            Assert.Single(r.S.Wishlists());
        }
    }
}
