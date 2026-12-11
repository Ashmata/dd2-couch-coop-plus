using System.Linq;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class PointersTests
    {
        [Fact]
        public void Two_players_on_one_thing_share_it_and_marks_end_with_the_moment()
        {
            var p = new Pointers();
            p.Update(0, "turn 1");
            p.Point(1, "unit:7", 0);
            p.Point(2, "unit:7", 0);
            Assert.Equal(new[] { 1, 2 }, p.All().Single().Value);
            p.Point(2, "unit:8", 5000);
            Assert.Equal(2, p.All().Count);
            p.Update(Pointers.KeepMs, "turn 1");
            Assert.Equal("unit:8", p.All().Single().Key);
            p.Update(Pointers.KeepMs, "turn 2");
            Assert.Empty(p.All());
        }
    }
}
