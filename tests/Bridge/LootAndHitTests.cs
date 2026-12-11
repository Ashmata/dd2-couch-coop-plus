using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Testing;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class LootAndHitTests
    {
        private readonly ScriptedLoot _game = new ScriptedLoot();
        private readonly Session _session = new Session(new FakeRandom(), new FakeClock());
        private readonly LootFeed _feed;

        public LootAndHitTests()
        {
            _session.CreateHostSeat("Ash");
            _session.ApproveSeat(1, _session.RequestJoin(_session.SessionToken, "Max").PendingId);
            _feed = new LootFeed(_game, _session);
            _feed.Update(1, null);
        }

        private string Ask(int seat, string verb, string key = "") { return _feed.Handle(seat, new Dictionary<string, string> { ["verb"] = verb, ["key"] = key }); }

        [Fact]
        public void Anyone_takes_things_and_one_player_is_enough_to_leave_the_rest()
        {
            Ask(2, "take", "1:ring");
            Assert.Equal(2, _game.Items.Count);
            Assert.Contains("no room", Ask(2, "take", "2:milk"));
            Assert.Contains("changed", Ask(2, "leave", "3:0:relic")); // pressed for what was there before
            Assert.Equal(0, _game.Left);
            Ask(2, "leave", "2:0:relic");
            Assert.Equal(1, _game.Left);
        }

        [Fact]
        public void An_empty_window_is_closed_by_anyone()
        {
            _game.Items.Clear();
            Ask(2, "leave");
            Assert.Equal(1, _game.Left);
        }

        [Fact]
        public void The_travelogue_is_a_page_with_only_Continue_and_a_second_press_does_nothing()
        {
            _game.Items.Clear();
            _game.Title = "Travelogue";
            _game.Text = "The story so far";
            _feed.Update(1000, null);
            Assert.Contains("\"title\":\"Travelogue\",\"text\":\"The story so far\"", _feed.Json);
            Ask(2, "leave");
            Ask(1, "leave");
            Assert.Equal(1, _game.Left);
        }

        [Fact]
        public void One_attack_is_one_line_and_bleeding_is_its_own()
        {
            var said = new List<string>();
            var log = new HitLog(said.Add);
            log.Part("Cultist", "resisted Bleed", false, 0);    // the game checks resists before it announces the skill
            log.Skill("Dismas", "Wicked Slice", 0);
            log.Part("Cultist", "7 damage (crit)", false, 0);
            log.Update(1000);
            Assert.Empty(said);
            log.Update(1200);
            Assert.Equal(new[] { "Dismas used Wicked Slice: Cultist resisted Bleed, 7 damage (crit)" }, said);
            log.Part("Dismas", "2 damage over time", true, 2000);
            log.Skill("Cultist", null, 2100);
            log.Part("Dismas", "dodged", false, 2100);
            log.Update(9000);
            Assert.Equal("Dismas 2 damage over time", said[1]);
            Assert.Equal("Cultist acted: Dismas dodged", said[2]);
        }
    }
}
