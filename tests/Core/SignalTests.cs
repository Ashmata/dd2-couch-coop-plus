using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class SignalTests
    {
        private static ActionResult Send(Table t, int seat, SignalKind kind, int to = 0, uint hero = 0, string skill = null, uint? target = null, string react = null)
        {
            Signal sent;
            return t.S.SendSignal(new SignalRequest { Seat = seat, ToSeat = to, Kind = kind, HeroId = hero, SkillId = skill, TargetId = target, Reaction = react }, out sent);
        }

        [Fact]
        public void A_suggestion_is_stored_for_delivery_and_changes_no_version()
        {
            var t = new Table();
            ulong v = t.S.Version;
            Signal sent;
            var r = t.S.SendSignal(new SignalRequest { Seat = 2, ToSeat = 1, Kind = SignalKind.Skill, HeroId = 10, SkillId = "smite", TargetId = 101 }, out sent);
            Assert.True(r.Ok);
            Assert.Equal(v, t.S.Version);
            Assert.Equal(1, sent.Id);
            var list = t.S.SignalsAfter(0);
            Assert.Single(list);
            Assert.Equal(2, list[0].FromSeat);
            Assert.Equal(1, list[0].ToSeat);
            Assert.Equal("smite", list[0].SkillId);
            Assert.Equal(101u, list[0].TargetId);
            Assert.Empty(t.S.SignalsAfter(1));
        }

        [Fact]
        public void Bad_signals_are_refused()
        {
            var t = new Table();
            Assert.Equal(ResultCode.InvalidOption, Send(t, 2, SignalKind.Target).Code);                          // no target
            Assert.Equal(ResultCode.InvalidOption, Send(t, 2, SignalKind.Skill, hero: 10).Code);                // no skill
            Assert.Equal(ResultCode.InvalidOption, Send(t, 2, SignalKind.React, react: "rude").Code);           // not in the set
            Assert.Equal(ResultCode.InvalidOption, Send(t, 2, SignalKind.React, to: 2, react: "nice").Code);    // to yourself
            Assert.Equal(ResultCode.InvalidOption, Send(t, 2, SignalKind.React, to: 3, react: "nice").Code);    // nobody there
            Assert.Equal(ResultCode.NotYours, Send(t, 3, SignalKind.React, react: "nice").Code);                // not seated
            Assert.Empty(t.S.SignalsAfter(0));
            foreach (string r in Session.Reactions) { t.Clock.NowMs += Session.SignalWindowMs; Assert.True(Send(t, 2, SignalKind.React, react: r).Ok); }
        }

        [Fact]
        public void Each_seat_is_rate_limited_on_its_own()
        {
            var t = new Table();
            for (int i = 0; i < Session.SignalBurst; i++) Assert.True(Send(t, 2, SignalKind.React, react: "go").Ok);
            Assert.Equal(ResultCode.Busy, Send(t, 2, SignalKind.React, react: "go").Code);
            Assert.True(Send(t, 1, SignalKind.Target, target: 101).Ok);           // the other seat is not held up
            t.Clock.NowMs += Session.SignalWindowMs - 1;
            Assert.Equal(ResultCode.Busy, Send(t, 2, SignalKind.React, react: "go").Code);
            t.Clock.NowMs += 1;
            Assert.True(Send(t, 2, SignalKind.React, react: "go").Ok);
            Assert.Equal(Session.SignalBurst + 2, t.S.SignalsAfter(0).Count);
        }

        [Fact]
        public void A_reaction_keeps_only_its_reaction()
        {
            var t = new Table();
            Signal sent;
            t.S.SendSignal(new SignalRequest { Seat = 1, Kind = SignalKind.React, Reaction = "nice", HeroId = 10, SkillId = "x", TargetId = 5 }, out sent);
            Assert.Equal(0u, sent.HeroId);
            Assert.Null(sent.SkillId);
            Assert.Null(sent.TargetId);
            Assert.Equal("nice", sent.Reaction);
        }

        [Fact]
        public void Only_the_newest_signals_are_kept()
        {
            var t = new Table();
            for (int i = 0; i < Session.MaxSignals + 4; i++) { t.Clock.NowMs += Session.SignalWindowMs; Send(t, 2, SignalKind.React, react: "go"); }
            var list = t.S.SignalsAfter(0);
            Assert.Equal(Session.MaxSignals, list.Count);
            Assert.Equal(t.S.LastSignalId, list[list.Count - 1].Id);
        }

        [Fact]
        public void Freeing_a_seat_forgets_its_signals_and_its_rate_limit()
        {
            var t = new Table();
            Send(t, 1, SignalKind.Target, to: 2, target: 101);
            Send(t, 1, SignalKind.React, react: "go");
            for (int i = 0; i < Session.SignalBurst; i++) Send(t, 2, SignalKind.React, react: "go");
            t.S.FreeSeat(1, 2);
            var left = t.S.SignalsAfter(0);
            Assert.Single(left);                   // only the host's signal to everyone
            Assert.Equal(0, left[0].ToSeat);
            t.Join("Riley");                       // a new device gets seat 2 with a clean slate
            Assert.True(Send(t, 2, SignalKind.React, react: "nice").Ok);
        }
    }
}
