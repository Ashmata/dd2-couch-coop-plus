using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    /// <summary>Passing heroes on and asking for them. Ash (1) has 10 and 11, Quinn (2) has 20 and 21, Mira (3) has none.</summary>
    public class HeroMoveTests
    {
        private static Table Three()
        {
            var t = new Table();
            t.Join("Mira");
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.HeroNames = h => "Hero" + h;
            return t;
        }

        private static string LastNotice(Table t) { return t.S.GetViewFor(1).Notices.Last().Text; }

        [Fact]
        public void A_player_passes_their_own_hero_but_nobody_elses()
        {
            var t = Three();
            Assert.True(t.S.MoveHero(2, 20, 3).Ok);
            Assert.Equal(3, t.S.OwnerOf(20));
            Assert.Equal("Quinn gave Hero20 to Mira", LastNotice(t));
            Assert.Equal(ResultCode.NotYours, t.S.MoveHero(2, 10, 2).Code);
            Assert.Equal(ResultCode.NotYours, t.S.MoveHero(2, 20, 2).Code);   // it is Mira's now
            Assert.Equal(ResultCode.InvalidOption, t.S.MoveHero(2, 21, 4).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.MoveHero(2, 99, 3).Code);
            Assert.Equal(1, t.S.OwnerOf(10));
        }

        [Fact]
        public void A_guest_cannot_pass_a_hero_to_someone_away_but_the_host_can()
        {
            var t = Three();
            t.S.MarkAway(3);
            Assert.Equal(ResultCode.InvalidOption, t.S.MoveHero(2, 20, 3).Code);
            Assert.True(t.S.MoveHero(1, 20, 3).Ok);
            Assert.Equal(3, t.S.OwnerOf(20));
        }

        [Fact]
        public void The_host_forces_any_exchange_at_once()
        {
            var t = Three();
            Assert.True(t.S.MoveHero(1, 20, 3).Ok);
            Assert.True(t.S.MoveHero(1, 10, 2).Ok);
            Assert.Equal(3, t.S.OwnerOf(20));
            Assert.Equal(2, t.S.OwnerOf(10));
            Assert.Equal("Ash gave Hero10 to Quinn", LastNotice(t));
        }

        [Fact]
        public void Asking_waits_for_the_heros_player()
        {
            var t = Three();
            Assert.True(t.S.AskForHero(3, 20).Ok);
            Assert.True(t.S.AskForHero(3, 20).Ok);                            // a second tap asks nothing new
            var ask = Assert.Single(t.S.GetViewFor(2).HeroAsks);
            Assert.True(ask.YouAnswer);
            Assert.False(t.S.GetViewFor(1).HeroAsks[0].YouAnswer);
            Assert.Equal(ResultCode.NotYours, t.S.AnswerAsk(1, ask.Id, true).Code);
            Assert.Equal(ResultCode.NotYours, t.S.AnswerAsk(3, ask.Id, true).Code);
            Assert.True(t.S.AnswerAsk(2, ask.Id, true).Ok);
            Assert.Equal(3, t.S.OwnerOf(20));
            Assert.Empty(t.S.GetViewFor(2).HeroAsks);
        }

        [Fact]
        public void No_keeps_the_hero_and_the_same_question_rests_for_a_while()
        {
            var t = Three();
            t.S.AskForHero(3, 20);
            Assert.True(t.S.AnswerAsk(2, t.S.GetViewFor(2).HeroAsks[0].Id, false).Ok);
            Assert.Equal(2, t.S.OwnerOf(20));
            Assert.Equal(ResultCode.Busy, t.S.AskForHero(3, 20).Code);
            Assert.True(t.S.AskForHero(3, 21).Ok);
            t.Clock.NowMs += Session.AskAgainMs;
            Assert.True(t.S.AskForHero(3, 20).Ok);
        }

        [Fact]
        public void The_host_answers_while_the_player_is_away_or_played_for()
        {
            var t = Three();
            t.S.AskForHero(3, 20);
            t.S.MarkAway(2);
            var ask = Assert.Single(t.S.GetViewFor(1).HeroAsks);
            Assert.True(ask.YouAnswer);
            Assert.True(t.S.AnswerAsk(1, ask.Id, true).Ok);
            Assert.Equal(3, t.S.OwnerOf(20));

            // Back again: Quinn sees that it was theirs and asks for it.
            t.S.Touch(2);
            Assert.Equal(2, Assert.Single(t.S.GetViewFor(2).HeroesBefore).Seat);
            t.S.AskForHero(2, 20);
            Assert.True(t.S.AnswerAsk(3, t.S.GetViewFor(3).HeroAsks[0].Id, true).Ok);
            Assert.Equal(2, t.S.OwnerOf(20));
        }

        [Fact]
        public void A_question_can_be_taken_back_and_falls_away_when_the_hero_moves_or_dies()
        {
            var t = Three();
            t.S.AskForHero(3, 20);
            t.S.WithdrawAsk(2, t.S.GetViewFor(3).HeroAsks[0].Id);             // not Quinn's to take back
            Assert.Single(t.S.GetViewFor(3).HeroAsks);
            t.S.WithdrawAsk(3, t.S.GetViewFor(3).HeroAsks[0].Id);
            Assert.Empty(t.S.GetViewFor(3).HeroAsks);
            t.S.AskForHero(3, 20);
            t.S.AskForHero(3, 21);
            t.S.MoveHero(1, 20, 1);
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            Assert.Empty(t.S.GetViewFor(3).HeroAsks);
        }

        [Fact]
        public void A_change_during_the_heros_turn_waits_for_its_end()
        {
            var t = Three();
            t.S.OpenHeroAction(20, Table.Options());
            t.S.NoteTurn(20);
            Assert.True(t.Skill(2, 20, "smite", 100).Ok);                      // the order is in: the hero is acting
            Assert.Contains("after this action", t.S.MoveHero(2, 20, 3).Message);
            Assert.Equal(2, t.S.OwnerOf(20));
            Assert.Equal(3, Assert.Single(t.S.GetViewFor(1).HeroMoves).Seat);
            t.S.CloseHeroAction();
            t.S.NoteTurn(20);                                                  // a free action first: still the same turn
            Assert.Equal(2, t.S.OwnerOf(20));
            t.S.NoteTurn(0);
            Assert.Equal(3, t.S.OwnerOf(20));
            Assert.Empty(t.S.GetViewFor(1).HeroMoves);
        }

        // Play test 2026-12-24: the last living hero was given away on its own turn. The change waited for the end of a turn nobody could play.
        [Fact]
        public void A_hero_waiting_for_an_order_goes_over_at_once_and_the_new_player_takes_the_turn()
        {
            var t = Three();
            t.S.OpenHeroAction(20, Table.Options());
            t.S.NoteTurn(20);
            Assert.True(t.S.MoveHero(2, 20, 1).Ok);
            Assert.Equal(1, t.S.OwnerOf(20));
            Assert.Empty(t.S.GetViewFor(1).HeroMoves);
            Assert.False(t.S.GetViewFor(2).HeroAction.YouMayAct);
            Assert.True(t.S.GetViewFor(1).HeroAction.YouMayAct);
            Assert.Equal(ResultCode.NotYours, t.Skill(2, 20, "smite", 100).Code);
            Assert.True(t.Skill(1, 20, "smite", 100).Ok);
        }

        [Fact]
        public void Giving_a_hero_away_does_not_end_Play_for_Them()
        {
            var t = Three();
            t.S.SetTakeover(1, 2, true);
            Assert.True(t.S.MoveHero(2, 20, 1).Ok);
            Assert.True(t.S.IsTakenOver(2));
            Assert.True(t.S.CanAct(1, 21));
        }

        [Fact]
        public void A_waiting_change_can_be_taken_back()
        {
            var t = Three();
            t.S.NoteTurn(20);
            t.S.MoveHero(2, 20, 3);
            t.S.MoveHero(2, 20, 2);
            t.S.NoteTurn(0);
            Assert.Equal(2, t.S.OwnerOf(20));
        }

        [Fact]
        public void Removing_a_player_drops_their_questions_and_what_was_on_its_way_to_them()
        {
            var t = Three();
            t.S.AskForHero(3, 20);
            t.S.NoteTurn(10);
            t.S.MoveHero(1, 10, 3);
            t.S.FreeSeat(1, 3);
            t.S.NoteTurn(0);
            Assert.Equal(1, t.S.OwnerOf(10));
            Assert.Empty(t.S.GetViewFor(2).HeroAsks);
        }

        [Fact]
        public void Asking_and_taking_it_back_over_and_over_floods_nobody()
        {
            var t = Three();
            int before = t.S.GetViewFor(1).Notices.Count;
            for (int i = 0; i < 50; i++)
            {
                t.S.AskForHero(3, 20);
                foreach (var a in t.S.GetViewFor(3).HeroAsks) t.S.WithdrawAsk(3, a.Id);
            }
            Assert.Equal(before + 1, t.S.GetViewFor(1).Notices.Count);
            t.S.NoteTurn(20);
            for (int i = 0; i < 50; i++) { t.S.MoveHero(2, 20, 3); t.S.MoveHero(2, 20, i % 2 == 0 ? 1 : 2); }
            Assert.Equal(before + 1, t.S.GetViewFor(1).Notices.Count);
        }

        [Fact]
        public void What_the_host_decided_mid_turn_only_the_host_takes_back()
        {
            var t = Three();
            t.S.NoteTurn(20);
            t.S.MoveHero(1, 20, 3);
            Assert.True(Assert.Single(t.S.GetViewFor(2).HeroMoves).ByHost);
            Assert.Equal(ResultCode.NotYours, t.S.MoveHero(2, 20, 2).Code);
            Assert.Equal(ResultCode.NotYours, t.S.MoveHero(2, 20, 1).Code);
            t.S.NoteTurn(0);
            Assert.Equal(3, t.S.OwnerOf(20));
        }

        [Fact]
        public void Asking_for_someone_who_left_meanwhile_changes_nothing()
        {
            var t = Three();
            t.S.AskForHero(3, 20);
            t.S.MarkAway(3);
            Assert.False(t.S.AnswerAsk(2, t.S.GetViewFor(2).HeroAsks[0].Id, true).Ok);
            Assert.Equal(2, t.S.OwnerOf(20));
        }
    }
}
