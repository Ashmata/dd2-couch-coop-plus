using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class DibsTests
    {
        private static string Id(string key) { return key.Substring(key.IndexOf(':') + 1); }

        [Fact]
        public void Dibs_are_shown_with_who_called_first_and_never_block()
        {
            var t = new Table();
            t.S.NoteBag(new[] { "3:stone", "4:salve" });
            ulong v = t.S.Version;
            int rev = t.S.ExtrasRevision;
            Assert.True(t.S.CallDibs(2, "3:stone", true).Ok);
            var second = t.S.CallDibs(1, "3:stone", true);
            Assert.True(second.Ok);                                   // never refused because someone else called it
            Assert.Contains("Quinn called it first", second.Message);
            var d = t.S.Dibs().Single();
            Assert.Equal("3:stone", d.ItemKey);
            Assert.Equal(new[] { 2, 1 }, d.Seats);
            Assert.Equal(v, t.S.Version);                             // no view resend for dibs
            Assert.True(t.S.ExtrasRevision > rev);
            Assert.True(t.S.CallDibs(2, "3:stone", false).Ok);
            Assert.Equal(new[] { 1 }, t.S.Dibs().Single().Seats);
            t.S.CallDibs(1, "3:stone", false);
            Assert.Empty(t.S.Dibs());
        }

        [Fact]
        public void Calling_twice_or_withdrawing_nothing_changes_nothing()
        {
            var t = new Table();
            t.S.CallDibs(2, "3:stone", true);
            int rev = t.S.ExtrasRevision;
            Assert.True(t.S.CallDibs(2, "3:stone", true).Ok);
            Assert.True(t.S.CallDibs(2, "9:none", false).Ok);
            Assert.Equal(rev, t.S.ExtrasRevision);
            Assert.Single(t.S.Dibs().Single().Seats);
        }

        [Fact]
        public void Items_not_in_the_bag_and_bad_requests_are_refused()
        {
            var t = new Table();
            Assert.True(t.S.CallDibs(2, "3:stone", true).Ok);      // bag not seen yet: taken on trust
            t.S.NoteBag(new[] { "3:stone" });
            Assert.Equal(ResultCode.InvalidOption, t.S.CallDibs(2, "8:ghost", true).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.CallDibs(2, "", true).Code);
            Assert.Equal(ResultCode.NotYours, t.S.CallDibs(3, "3:stone", true).Code);
        }

        [Fact]
        public void Dibs_clear_when_the_item_leaves_the_bag()
        {
            var t = new Table();
            t.S.NoteBag(new[] { "3:stone", "4:salve" });
            t.S.CallDibs(2, "3:stone", true);
            t.S.CallDibs(1, "4:salve", true);
            Assert.False(t.S.NoteBag(new[] { "3:stone", "4:salve" }));
            Assert.True(t.S.NoteBag(new[] { "4:salve" }));
            Assert.Equal("4:salve", t.S.Dibs().Single().ItemKey);
        }

        [Fact]
        public void A_dibs_follows_its_item_to_a_new_slot()
        {
            var t = new Table();
            t.S.NoteBag(new[] { "3:stone", "4:salve" });
            t.S.CallDibs(2, "4:salve", true);
            Assert.True(t.S.NoteBag(new[] { "3:salve" }, Id));     // the stone went, the salve moved up a slot
            Assert.Equal("3:salve", t.S.Dibs().Single().ItemKey);
            // two new copies of the same item: no way to tell which, so the dibs goes
            t.S.NoteBag(new[] { "1:x", "3:salve" }, Id);
            t.S.NoteBag(new[] { "5:salve", "6:salve" }, Id);
            Assert.Empty(t.S.Dibs());
        }

        [Fact]
        public void Freeing_a_seat_drops_its_dibs_only()
        {
            var t = new Table();
            t.S.CallDibs(2, "3:stone", true);
            t.S.CallDibs(1, "3:stone", true);
            t.S.CallDibs(2, "4:salve", true);
            t.S.FreeSeat(1, 2);
            var d = t.S.Dibs().Single();
            Assert.Equal("3:stone", d.ItemKey);
            Assert.Equal(new[] { 1 }, d.Seats);
        }

        [Fact]
        public void One_seat_cannot_call_dibs_on_everything_forever()
        {
            var t = new Table();
            for (int i = 0; i < Session.MaxDibsPerSeat; i++) Assert.True(t.S.CallDibs(2, i + ":x", true).Ok);
            Assert.Equal(ResultCode.Busy, t.S.CallDibs(2, "99:x", true).Code);
            Assert.True(t.S.CallDibs(1, "99:x", true).Ok);
        }
    }
}
