using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The ping line on the Shared Screen: shows the hub's newest ping, then fades out when the hub lets it go.</summary>
    public class PingFadeTests
    {
        [Fact]
        public void A_ping_fades_in_stays_while_the_hub_keeps_it_then_fades_out()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Dismas));
            r.Say(Rig.GuestConn, new { type = "signal", kind = "skill", to = 1, hero = Fight.Dismas, skill = "slice", target = Fight.EnemyB });
            r.Hub.Pump();

            var f = new PingFade();
            float t = 10f;
            f.Take(r.Hub.SignalLine, t);
            Assert.Equal("Quinn suggests Dismas uses Wicked Slice on Cultist", f.Text);
            Assert.Equal(0f, f.Opacity(t, false));                       // fading in
            Assert.Equal(1f, f.Opacity(t + PingFade.InSeconds, false));

            r.Step(CoopHub.SignalLineMs);                                 // the hub's three seconds are up
            t += 3f;
            f.Take(r.Hub.SignalLine, t);
            Assert.NotNull(f.Text);                                       // still there, fading out
            float mid = f.Opacity(t + PingFade.OutSeconds / 2f, false);
            Assert.InRange(mid, 0.01f, 0.99f);
            Assert.Equal(0f, f.Opacity(t + PingFade.OutSeconds, false));
            Assert.Null(f.Text);                                          // and then gone
        }

        [Fact]
        public void A_new_ping_replaces_the_old_one_and_reduced_motion_never_fades()
        {
            var f = new PingFade();
            f.Take("Quinn: Careful!", 0f);
            Assert.Equal(1f, f.Opacity(0f, true));
            f.Take("Dana: Heal me", 1f);
            Assert.Equal("Dana: Heal me", f.Text);
            Assert.Equal(0f, f.Opacity(1f, false));                       // the new line fades in from nothing
            f.Take(null, 2f);
            Assert.Equal(0f, f.Opacity(2f, true));                        // reduced motion: off at once
            Assert.Null(f.Text);
            Assert.Equal(0f, f.Opacity(2f, false));
        }
    }
}
