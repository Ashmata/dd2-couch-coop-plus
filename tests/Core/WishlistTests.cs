using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class WishlistTests
    {
        [Fact]
        public void Each_seat_keeps_its_own_list_in_order()
        {
            var t = new Table();
            ulong v = t.S.Version;
            Assert.True(t.S.SetWish(2, "trinket_stone", true, "Sharpening Stone").Ok);
            Assert.True(t.S.SetWish(2, "trinket_bell", true).Ok);
            Assert.True(t.S.SetWish(1, "trinket_stone", true).Ok);
            Assert.Equal(v, t.S.Version);
            var lists = t.S.Wishlists();
            Assert.Equal(new[] { 1, 2 }, lists.Select(l => l.Seat));
            Assert.Equal(new[] { "trinket_stone", "trinket_bell" }, lists[1].Items);
            Assert.Equal(new[] { "Sharpening Stone", null }, lists[1].Labels);
            Assert.Equal(new[] { 1, 2 }, t.S.WhoWishes("trinket_stone"));
            Assert.Equal(new[] { 2 }, t.S.WhoWishes("trinket_bell"));
        }

        [Fact]
        public void Adding_twice_only_updates_the_label_and_removing_works()
        {
            var t = new Table();
            t.S.SetWish(2, "trinket_stone", true);
            int rev = t.S.ExtrasRevision;
            t.S.SetWish(2, "trinket_stone", true);
            Assert.Equal(rev, t.S.ExtrasRevision);
            t.S.SetWish(2, "trinket_stone", true, "Stone");
            Assert.Equal("Stone", t.S.Wishlists().Single().Labels.Single());
            Assert.True(t.S.SetWish(2, "trinket_stone", false).Ok);
            Assert.Empty(t.S.Wishlists());
        }

        [Fact]
        public void Bad_wishes_are_refused_and_the_list_has_a_limit()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NotYours, t.S.SetWish(3, "x", true).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.SetWish(2, "", true).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.SetWish(2, "x", true, new string('a', 65)).Code);
            for (int i = 0; i < Session.MaxWishes; i++) Assert.True(t.S.SetWish(2, "t" + i, true).Ok);
            Assert.Equal(ResultCode.Busy, t.S.SetWish(2, "one_more", true).Code);
        }

        [Fact]
        public void A_new_run_empties_every_list()
        {
            var t = new Table();
            t.S.SetWish(1, "a", true);
            t.S.SetWish(2, "b", true);
            t.S.ClearWishlists();
            Assert.Empty(t.S.Wishlists());
        }

        [Fact]
        public void Freeing_a_seat_drops_its_list_and_a_new_player_starts_empty()
        {
            var t = new Table();
            t.S.SetWish(1, "a", true);
            t.S.SetWish(2, "b", true);
            int rev = t.S.ExtrasRevision;
            t.S.FreeSeat(1, 2);
            Assert.True(t.S.ExtrasRevision > rev);
            Assert.Equal(new[] { 1 }, t.S.Wishlists().Select(l => l.Seat));
            t.Join("Riley");
            Assert.Empty(t.S.WhoWishes("b"));
        }
    }
}
