using System.Linq;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Dibs on loot: every phone sees who called which bag item; it clears when the item leaves the bag.</summary>
    public class DibsHubTests
    {
        private static Rig WithBag() { var r = new Rig(party: new FakeParty()); r.Step(1000); return r; }

        [Fact]
        public void Every_phone_sees_who_called_dibs()
        {
            var r = WithBag();
            r.Say(Rig.GuestConn, new { type = "dibs", item = Road.StoneKey, on = true });
            r.Step();
            Assert.True(r.Net.Last(Rig.GuestConn, "addonnote").GetProperty("ok").GetBoolean());
            var items = r.Net.Last(Rig.HostConn, "dibs").GetProperty("items").EnumerateArray().ToList();
            var stone = Assert.Single(items);
            Assert.Equal(Road.StoneKey, stone.GetProperty("key").GetString());
            Assert.Equal("Sharpening Stone", stone.GetProperty("name").GetString());
            Assert.Equal(new[] { 2 }, stone.GetProperty("seats").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(new[] { "Quinn" }, stone.GetProperty("names").EnumerateArray().Select(x => x.GetString()));
            Assert.False(stone.GetProperty("yours").GetBoolean());
            Assert.True(r.Net.Last(Rig.GuestConn, "dibs").GetProperty("items")[0].GetProperty("yours").GetBoolean());
            Assert.Empty(r.Party.Calls);                                    // nothing reserved or moved in the game

            int sent = r.Net.For(Rig.HostConn, "dibs").Count;
            r.Step(); r.Step();
            Assert.Equal(sent, r.Net.For(Rig.HostConn, "dibs").Count);      // unchanged state is not resent
        }

        [Fact]
        public void Dibs_clear_when_the_item_leaves_the_bag()
        {
            var r = WithBag();
            r.Say(Rig.GuestConn, new { type = "dibs", item = Road.StoneKey, on = true });
            r.Step();
            var snap = Road.Party();
            snap.Bag.Items.RemoveAll(i => i.Key == Road.StoneKey);
            r.Party.Snap = snap;
            r.Step(1000);
            Assert.Equal(0, r.Net.Last(Rig.HostConn, "dibs").GetProperty("items").GetArrayLength());
        }

        [Fact]
        public void Dibs_on_an_item_not_in_the_bag_is_refused()
        {
            var r = WithBag();
            r.Say(Rig.GuestConn, new { type = "dibs", item = "9:ghost", on = true });
            r.Step();
            var note = r.Net.Last(Rig.GuestConn, "addonnote");
            Assert.False(note.GetProperty("ok").GetBoolean());
            Assert.Equal("That item is no longer in the bag.", note.GetProperty("text").GetString());
        }

        [Fact]
        public void A_removed_player_loses_their_dibs()
        {
            var r = new Rig(party: new FakeParty(), sealedLinks: true);
            r.Step(1000);
            r.Say(Rig.GuestConn, new { type = "dibs", item = Road.StoneKey, on = true });
            r.Step();
            r.Say(Rig.HostConn, new { type = "remove", seat = 2 });
            r.Step();
            Assert.Equal(0, r.Net.Last(Rig.HostConn, "dibs").GetProperty("items").GetArrayLength());
        }
    }
}
