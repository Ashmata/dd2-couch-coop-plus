using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The log lines that explain "I pressed Pass turn and nothing happened" (play test 2026-12-24).</summary>
    public class TurnLogTests
    {
        [Fact]
        public void A_turn_opened_again_without_an_order_and_a_turn_without_pass_are_logged()
        {
            var log = new List<string>();
            var t = new TurnTracker(new Session(new FakeRandom(), new FakeClock()), log.Add);
            string[] Turns() { return log.Where(l => l.StartsWith("turn of ")).ToArray(); }

            t.Apply(Fight.Select(Fight.Vann), 0);
            t.Apply(Fight.Select(Fight.Vann), 10);
            Assert.Empty(Turns());

            var fewer = Fight.Select(Fight.Vann);
            fewer.Skills[0].TargetIds.Remove(Fight.EnemyB);
            t.Apply(fewer, 20);
            Assert.Equal("turn of 271 opened again without a phone order (1), pass possible", Turns().Single());

            t.Apply(Fight.Busy(Fight.EnemyA), 30);
            t.Apply(Fight.Select(Fight.Vann, turn: 2, withPass: false), 40);
            Assert.Equal("turn of 271 opened, pass not possible", Turns().Last());

            t.NoteExecuted(50);                              // an order went out: a second choice after a free action is normal
            t.Apply(Fight.Select(Fight.Vann, turn: 2), 60);
            Assert.Equal(2, Turns().Length);
        }
    }
}
