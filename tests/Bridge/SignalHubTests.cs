using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Pings, suggestions and reactions: checked by the core, delivered once to the other phones.</summary>
    public class SignalHubTests
    {
        [Fact]
        public void A_suggestion_reaches_the_partner_with_names_and_nothing_acts()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Dismas));
            ulong v = r.S.Version;
            r.Say(Rig.GuestConn, new { type = "signal", kind = "skill", to = 1, hero = Fight.Dismas, skill = "slice", target = Fight.EnemyB });
            r.Hub.Pump();
            var note = r.Net.Last(Rig.GuestConn, "addonnote");
            Assert.True(note.GetProperty("ok").GetBoolean());
            Assert.Equal("signal", note.GetProperty("about").GetString());
            var sig = r.Net.Last(Rig.HostConn, "signal");
            Assert.Equal(2, sig.GetProperty("from").GetInt32());
            Assert.Equal(1, sig.GetProperty("to").GetInt32());
            Assert.Equal("skill", sig.GetProperty("kind").GetString());
            Assert.Equal(Fight.EnemyB, sig.GetProperty("target").GetUInt32());
            Assert.Equal("Quinn suggests Dismas uses Wicked Slice on Cultist", sig.GetProperty("text").GetString());
            Assert.Empty(r.Net.For(Rig.GuestConn, "signal"));     // not echoed to the sender
            Assert.Empty(r.Game.Calls);                            // a suggestion never acts
            Assert.Equal(v, r.S.Version);                          // and sends no new views
            Assert.Equal("Quinn suggests Dismas uses Wicked Slice on Cultist", r.Hub.SignalLine);
            r.Step(CoopHub.SignalLineMs);
            Assert.Null(r.Hub.SignalLine);
            r.Step();
            Assert.Single(r.Net.For(Rig.HostConn, "signal"));      // delivered exactly once
        }

        [Fact]
        public void A_ping_becomes_a_speech_bubble_over_the_senders_own_hero()
        {
            var r = new Rig();                                     // Quinn (seat 2) plays Vann, Ash the other three
            r.Show(Fight.Select(276));
            r.Say(Rig.GuestConn, new { type = "signal", kind = "skill", to = 1, hero = Fight.Dismas, skill = "slice", target = Fight.EnemyB });
            r.Say(Rig.HostConn, new { type = "signal", kind = "react", react = "careful" });
            r.Hub.Pump();
            var said = r.Hub.Speeches();
            Assert.Equal(2, said.Count);
            Assert.Equal(276u, said[0].Hero);                      // Ash: the hero whose turn it is, not the frontmost one
            Assert.Equal("Careful!", said[0].Words);
            Assert.Equal(Fight.Vann, said[1].Hero);
            Assert.Equal("Dismas, use Wicked Slice on Cultist!", said[1].Words);
            r.Step(CoopHub.SignalLineMs);
            Assert.Empty(r.Hub.Speeches());
        }

        [Fact]
        public void Without_a_living_hero_the_ping_has_no_speaker()
        {
            var r = new Rig();
            var fight = Fight.Select(Fight.Dismas);
            fight.FindActor(Fight.Vann).Alive = false;
            r.Show(fight);
            r.Say(Rig.GuestConn, new { type = "signal", kind = "react", react = "help" });
            r.Hub.Pump();
            Assert.Equal(0u, Assert.Single(r.Hub.Speeches()).Hero); // the corner shows "Quinn: Help!" instead
            Assert.Equal("Quinn: Help!", r.Hub.SignalLine);
        }

        [Fact]
        public void Reactions_and_targets_read_as_short_lines()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.Say(Rig.HostConn, new { type = "signal", kind = "react", react = "careful" });
            r.Say(Rig.HostConn, new { type = "signal", kind = "target", target = Fight.EnemyA, hero = Fight.Vann });
            r.Hub.Pump();
            var lines = r.Net.For(Rig.GuestConn, "signal").Select(s => s.GetProperty("text").GetString()).ToList();
            Assert.Equal(new[] { "Ash: Careful!", "Ash: Vann, hit Lost Soul" }, lines);
        }

        [Fact]
        public void Too_many_signals_are_refused_with_a_sentence()
        {
            var r = new Rig();
            for (int i = 0; i < Session.SignalBurst + 1; i++) r.Say(Rig.GuestConn, new { type = "signal", kind = "react", react = "go" });
            r.Say(Rig.GuestConn, new { type = "signal", kind = "react", react = "rude" });
            r.Say(Rig.GuestConn, new { type = "signal", kind = "dance" });
            r.Hub.Pump();
            var notes = r.Net.For(Rig.GuestConn, "addonnote").Select(n => n.GetProperty("ok").GetBoolean()).ToList();
            Assert.Equal(new[] { true, true, true, false, false, false }, notes);
            Assert.Equal(Session.SignalBurst, r.Net.For(Rig.HostConn, "signal").Count);
        }
    }
}
