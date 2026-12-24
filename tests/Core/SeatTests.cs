using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class SeatTests
    {
        [Fact]
        public void Join_needs_right_session_token_then_host_approval()
        {
            var t = new Table(withGuest: false);
            Assert.Equal(JoinCode.Rejected, t.S.RequestJoin("nope", "Quinn").Code);
            Assert.Equal(JoinCode.Rejected, t.S.RequestJoin(null, "Quinn").Code);

            var j = t.S.RequestJoin(t.S.SessionToken, "Quinn");
            Assert.Equal(JoinCode.Pending, j.Code);
            Assert.Equal(JoinCode.Pending, t.S.Reconnect(j.Token).Code);
            Assert.False(t.S.SeatExists(2));
            Assert.Equal(JoinCode.Rejected, t.S.ApproveSeat(2, j.PendingId).Code); // not host

            var a = t.S.ApproveSeat(1, j.PendingId);
            Assert.Equal(JoinCode.Seated, a.Code);
            Assert.Equal(2, a.Seat);
            Assert.Equal(32, a.Token.Length);
            Assert.NotEqual(t.S.SessionToken, a.Token);
            Assert.Empty(t.S.PendingJoins());
        }

        [Fact]
        public void Seats_fill_two_to_four_then_full()
        {
            var t = new Table(withGuest: false);
            t.Join("B"); t.Join("C"); t.Join("D");
            Assert.Equal(JoinCode.Full, t.S.RequestJoin(t.S.SessionToken, "E").Code);
            Assert.Equal(new[] { 1, 2, 3, 4 }, t.S.GetViewFor(1).Seats.Select(s => s.Seat).ToArray());
        }

        [Fact]
        public void Reconnect_by_seat_token_keeps_seat_and_ownership()
        {
            var t = new Table();
            t.Clock.NowMs = 20000;
            t.S.Tick();
            Assert.Equal(SeatState.Away, t.S.StateOf(2));

            var r = t.S.Reconnect(t.GuestToken);
            Assert.Equal(JoinCode.Seated, r.Code);
            Assert.Equal(2, r.Seat);
            Assert.Equal(SeatState.Connected, t.S.StateOf(2));
            Assert.Equal(2, t.S.OwnerOf(20));
            Assert.True(t.S.CanAct(2, 21));
            Assert.Equal(JoinCode.Rejected, t.S.Reconnect("0000").Code);
            Assert.Equal(JoinCode.Rejected, t.S.Reconnect(t.S.SessionToken).Code);
        }

        [Fact]
        public void Away_after_15_seconds_without_ping_and_seat_is_never_freed()
        {
            var t = new Table();
            t.Clock.NowMs = 14999;
            Assert.False(t.S.Tick());
            Assert.Equal(SeatState.Connected, t.S.StateOf(2));

            t.Clock.NowMs = 15000;
            ulong before = t.S.Version;
            Assert.True(t.S.Tick());
            Assert.Equal(SeatState.Away, t.S.StateOf(2));
            Assert.True(t.S.Version > before);
            Assert.Equal(SeatState.Connected, t.S.StateOf(1)); // host sits at the Shared Screen

            t.Clock.NowMs = 9999999;
            t.S.Tick();
            Assert.True(t.S.SeatExists(2));

            t.S.Touch(2);
            Assert.Equal(SeatState.Connected, t.S.StateOf(2));
        }

        [Fact]
        public void Ping_keeps_seat_connected()
        {
            var t = new Table();
            t.Clock.NowMs = 10000; t.S.Touch(2);
            t.Clock.NowMs = 20000; t.S.Tick();
            Assert.Equal(SeatState.Connected, t.S.StateOf(2));
        }

        [Fact]
        public void Names_are_trimmed_and_capped_at_24()
        {
            var t = new Table(withGuest: false);
            t.S.Rename(1, "   Ash  ");
            Assert.Equal("Ash", t.S.NameOf(1));
            t.S.Rename(1, "  " + new string('x', 40) + "  ");
            Assert.Equal(24, t.S.NameOf(1).Length);
            t.S.Rename(1, "   ");
            Assert.Equal("Seat 1", t.S.NameOf(1));
            t.Join("  Quinn\n ");
            Assert.Equal("Quinn", t.S.NameOf(2));
            // Marks that turn the writing direction round are dropped; the joiner inside an emoji stays.
            t.S.Rename(1, "\u202Eevil\u2066 \u200Fone\u061C");
            Assert.Equal("evil one", t.S.NameOf(1));
            t.S.Rename(1, "A\uD83D\uDC69\u200D\uD83D\uDE80 <3");
            Assert.Equal("A\uD83D\uDC69\u200D\uD83D\uDE80 <3", t.S.NameOf(1));
        }

        [Fact]
        public void Version_only_goes_up_and_notices_are_capped()
        {
            var t = new Table();
            ulong v = t.S.Version;
            for (int i = 0; i < 50; i++) t.S.AddNotice("n" + i);
            Assert.True(t.S.Version >= v + 50);
            var notices = t.S.GetViewFor(2).Notices;
            Assert.Equal(Session.MaxNotices, notices.Count);
            Assert.Equal("n49", notices.Last().Text);
        }
    }
}
