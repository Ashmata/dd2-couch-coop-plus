using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The meltdown line (GameHits hears the game's overstress event and hands it to HitLog.Meltdown).</summary>
    public class MeltdownLineTests
    {
        [Fact]
        public void A_meltdown_outside_an_attack_is_said_at_once_as_its_own_line()
        {
            var said = new List<string>();
            var log = new HitLog(said.Add);
            log.Meltdown("Vann", 0);
            Assert.Equal(new[] { "Vann has a Meltdown!" }, said);
        }

        [Fact]
        public void A_meltdown_during_an_attack_comes_right_after_that_attack_line()
        {
            var said = new List<string>();
            var log = new HitLog(said.Add);
            log.Skill("Cultist", "Rend", 0);
            log.Part("Vann", "+3 stress", false, 0);
            log.Meltdown("Vann", 100);
            log.Part("Vann", "4 damage", false, 200);
            Assert.Empty(said);                                  // the attack line is still being gathered
            log.Update(200 + HitLog.QuietMs);
            Assert.Equal(new[] { "Cultist used Rend: Vann +3 stress, 4 damage", "Vann has a Meltdown!" }, said);
            log.Skill("Odile", "Noxious Blast", 5000);          // nothing left over for the next line
            log.Update(5000 + HitLog.QuietMs);
            Assert.Equal(3, said.Count);
            Assert.Equal("Odile used Noxious Blast", said[2]);
        }

        [Fact]
        public void No_name_no_line()
        {
            var said = new List<string>();
            new HitLog(said.Add).Meltdown(null, 0);
            Assert.Empty(said);
        }
    }
}
