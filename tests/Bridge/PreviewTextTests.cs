using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class PreviewTextTests
    {
        [Theory]
        [InlineData("icon_story_relic_loot_Preview", -12, true, "Relics -12")]
        [InlineData("icon_story_torch_Preview", 30, true, "Torch +30")]
        [InlineData("icon_story_food_loot_Preview", 0, false, "Food (loot)")]
        [InlineData("icon_story_coach_upgrade_loot_Preview", 0, false, "Coach upgrade (loot)")]
        [InlineData("icon_story_avoid_Preview", 0, false, "Avoid")]
        [InlineData("icon_story_token_blind", 0, false, "Blind token")]
        [InlineData("icon_story_team_token_crit_Preview", 0, false, "Whole party: Crit token")]
        [InlineData("icon_story_courtier_Preview", 0, false, "Courtier")]
        [InlineData("something_new", 0, false, "Something new")]
        public void IdsBecomePlainWords(string id, double value, bool number, string expected)
        {
            PreviewLine line = PreviewText.Make(id, value, number, null);
            Assert.Equal(expected, line.Text);
            Assert.Equal(id, line.RawId);
        }

        [Fact]
        public void TheGamesOwnTextWins()
        {
            Assert.Equal("The Flame +30", PreviewText.Make("icon_story_torch_Preview", 30, true, "The Flame").Text);
        }
    }
}
