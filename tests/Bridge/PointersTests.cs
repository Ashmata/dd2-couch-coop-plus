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

        // Play test: "P1 highlight box is not working like P2". Seat 1 is both the PC mouse and Player 1's phone; the
        // resting mouse took over Player 1's taps every pass, and the Shared Screen left lone seat-1 marks out.
        [Fact]
        public void Player_one_phone_tap_is_not_taken_over_by_a_resting_pc_mouse()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            string mouse = "unit:279";
            r.Hub.HostPointer = () => mouse;
            r.Step(); r.Step();
            Assert.Equal("unit:279", r.Hub.Pointers.At(1));
            Assert.True(r.Hub.HostMarkIsMouse); // the host sees their own cursor: not drawn twice

            r.SayRaw(Rig.HostConn, "{\"type\":\"at\",\"name\":\"unit:280\"}");
            for (int i = 0; i < 5; i++) r.Step();
            Assert.Equal("unit:280", r.Hub.Pointers.At(1)); // the phone's tap stays while the mouse lies still
            Assert.False(r.Hub.HostMarkIsMouse);           // and is drawn on the Shared Screen like Player 2's
            var at = r.Net.Last(Rig.GuestConn, "at").GetProperty("marks").EnumerateArray().Single(m => m.GetProperty("seat").GetInt32() == 1);
            Assert.Equal("unit:280", at.GetProperty("name").GetString());

            mouse = null; r.Step();
            Assert.Equal("unit:280", r.Hub.Pointers.At(1)); // the mouse leaving does not take the phone's mark away

            mouse = "unit:281"; r.Step(); r.Step();
            Assert.Equal("unit:281", r.Hub.Pointers.At(1)); // moving the mouse to something new still marks it
        }

        [Fact]
        public void Player_two_tap_behaves_the_same()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.SayRaw(Rig.GuestConn, "{\"type\":\"at\",\"name\":\"unit:280\"}");
            for (int i = 0; i < 5; i++) r.Step();
            Assert.Equal("unit:280", r.Hub.Pointers.At(2));
        }
    }
}
