using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Coop.Testing;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class MapFeedTests
    {
        private static ForkInfo Fork(string second = "dungeon")
        {
            var f = new ForkInfo { Id = "f1", Open = true };
            f.Options.Add(new ForkOption { Id = "0", NodeIndexInRow = 0, NodeRevealed = true, NodeType = "store" });
            f.Options.Add(new ForkOption { Id = "2", NodeIndexInRow = 1, NodeRevealed = true, NodeType = second });
            return f;
        }

        [Fact]
        public void Map_is_read_and_sent_once_until_something_changes()
        {
            var game = new ScriptedMap();
            var feed = new MapFeed(game);
            for (long t = 0; t <= 10000; t += 50) feed.Update(t, false, 1, null, null);
            Assert.Equal(1, game.MapReads);
            Assert.Equal(1, feed.MapRev);
            Assert.Equal(1, feed.PosRev);
            game.Signature = 2;
            feed.Update(10050, false, 2, Fork(), null);
            Assert.Equal(2, game.MapReads);
            Assert.Equal(2, feed.MapRev);
        }

        [Fact]
        public void Coach_moves_without_resending_the_map_and_rests_in_a_fight()
        {
            var game = new ScriptedMap();
            var feed = new MapFeed(game);
            feed.Update(0, false, 1, null, null);
            game.Coach.Y += 5;
            feed.Update(100, false, 1, null, null);
            Assert.Equal(1, feed.PosRev);      // not before its turn
            feed.Update(1000, true, 2, null, null);
            Assert.Equal(1, feed.PosRev);      // a fight
            feed.Update(1100, false, 2, null, null);
            Assert.Equal(2, feed.PosRev);
            Assert.Equal(1, feed.MapRev);
        }

        [Fact]
        public void Hidden_stops_and_roads_stay_hidden()
        {
            var feed = new MapFeed(new ScriptedMap());
            feed.Update(0, false, 1, null, null);
            JsonElement m = JsonDocument.Parse(feed.MapJson).RootElement;
            Assert.Equal(16, m.GetProperty("nodes").GetArrayLength());
            Assert.Equal(23, m.GetProperty("roads").GetArrayLength());
            Assert.Equal(2, m.GetProperty("nodes").EnumerateArray().Count(n => n.GetProperty("kind").GetString() == "unknown" && n.GetProperty("name").GetString() == ""));
        }

        [Fact]
        public void The_last_map_stays_when_the_game_has_none()
        {
            var game = new ScriptedMap();
            var feed = new MapFeed(game);
            feed.Update(0, false, 1, null, null);
            game.Available = false;
            feed.Update(5000, false, 2, null, null);
            Assert.NotNull(feed.MapJson);
            Assert.Equal(1, feed.MapRev);
        }

        [Fact]
        public void Fork_roads_are_marked_all_or_nothing()
        {
            MapSnapshot map = ScriptedMap.City();
            var marked = MapFeed.ForkNodes(map, Fork(), 1);
            Assert.Equal("0", marked["b1r2n0"]);
            Assert.Equal("2", marked["b1r2n1"]);
            Assert.Empty(MapFeed.ForkNodes(map, Fork("oasis"), 1));
        }
    }
}
