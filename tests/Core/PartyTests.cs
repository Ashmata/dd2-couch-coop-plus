using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class PartyTests
    {
        [Fact]
        public void Unanimous_vote_goes_through_without_dice()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            var a = t.Pick(1, "left");
            Assert.True(a.Ok);
            Assert.Null(a.Instruction);

            // Partner sees who picked, not what.
            var view = t.S.GetViewFor(2).Party;
            Assert.Equal(new[] { 1 }, view.PickedSeats.ToArray());
            Assert.Null(view.YourPick);
            Assert.Null(view.Result);
            Assert.Equal(new[] { 2 }, view.WaitingOnSeats.ToArray());

            var b = t.Pick(2, "left");
            Assert.Equal(InstructionKind.ApplyVote, b.Instruction.Kind);
            Assert.Equal(PartyOutcome.Unanimous, b.Instruction.Party.Outcome);
            Assert.Equal("left", b.Instruction.Party.OptionId);
            Assert.Empty(b.Instruction.Party.Rounds);
            Assert.Equal(0, t.Random.RollCount);

            view = t.S.GetViewFor(2).Party;
            Assert.True(view.Resolved);
            Assert.Equal(2, view.Result.Picks.Count);
            Assert.Equal(ResultCode.NothingToDecide, t.Pick(1, "right").Code);
        }

        [Fact]
        public void Pick_can_change_until_resolution()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            t.Pick(1, "right");
            Assert.Equal("right", t.S.GetViewFor(1).Party.YourPick);
            Assert.Equal(ResultCode.InvalidOption, t.Pick(1, "up").Code);
            var r = t.Pick(2, "right");
            Assert.Equal(PartyOutcome.Unanimous, r.Instruction.Party.Outcome);
        }

        [Fact]
        public void Split_vote_is_settled_by_dice_with_tie_then_reroll()
        {
            var t = new Table();
            t.Random.Script(7, 7, 3, 12); // round 1 tie, round 2 seat 2 wins
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            var r = t.Pick(2, "right");

            var res = r.Instruction.Party;
            Assert.Equal(PartyOutcome.Dice, res.Outcome);
            Assert.Equal(2, res.WinningSeat);
            Assert.Equal("right", res.OptionId);
            Assert.Equal(2, res.Rounds.Count);
            Assert.Equal(new[] { 7, 7 }, res.Rounds[0].Rolls.Select(x => x.Value).ToArray());
            Assert.Equal(new[] { 3, 12 }, res.Rounds[1].Rolls.Select(x => x.Value).ToArray());
            Assert.Equal(0, t.Random.Remaining);

            var view = t.S.GetViewFor(1);
            Assert.Equal(2, view.Party.Result.Rounds.Count);
            Assert.Contains(view.Notices, n => n.Text == "Dice: Ash 7, Quinn 7");
            Assert.Contains(view.Notices, n => n.Text == "Dice: Ash 3, Quinn 12");
        }

        [Fact]
        public void Three_way_tie_rerolls_only_the_tied_seats()
        {
            var t = new Table();
            t.Join("Bo");
            t.Random.Script(15, 15, 4, 2, 9);
            t.S.OpenVote("Fork", new[] { new VoteOption("left", "Left"), new VoteOption("right", "Right"), new VoteOption("on", "Straight on") });
            t.Pick(1, "left"); t.Pick(2, "right");
            var res = t.Pick(3, "on").Instruction.Party;
            Assert.Equal(new[] { 1, 2, 3 }, res.Rounds[0].Rolls.Select(x => x.Seat).ToArray());
            Assert.Equal(new[] { 1, 2 }, res.Rounds[1].Rolls.Select(x => x.Seat).ToArray());
            Assert.Equal(2, res.WinningSeat);
            Assert.Equal("right", res.OptionId);
        }

        [Fact]
        public void Endless_ties_stop_after_20_rerolls_and_lowest_seat_wins()
        {
            var t = new Table();
            t.Random.DefaultRoll = 5;
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(2, "right");
            var res = t.Pick(1, "left").Instruction.Party;
            Assert.Equal(21, res.Rounds.Count); // first roll + 20 re-rolls
            Assert.Equal(1, res.WinningSeat);
            Assert.Equal("left", res.OptionId);
        }

        [Fact]
        public void Custom_dice_sides_are_passed_to_the_dice()
        {
            var t = new Table();
            t.Random.Script(6, 1);
            t.S.OpenVote("Fork", Table.Roads(), sides: 6);
            t.Pick(1, "left");
            Assert.Equal(1, t.Pick(2, "right").Instruction.Party.WinningSeat);
        }

        [Fact]
        public void ResolveVoteNow_with_one_pick_lets_it_stand()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(2, "right");
            var r = t.S.ResolveVoteNow();
            Assert.True(r.Ok);
            Assert.Equal(PartyOutcome.SinglePick, r.Instruction.Party.Outcome);
            Assert.Equal("right", r.Instruction.Party.OptionId);
            Assert.Equal(2, r.Instruction.Party.WinningSeat);
            Assert.Equal(0, t.Random.RollCount);
            Assert.Equal(ResultCode.NothingToDecide, t.S.ResolveVoteNow().Code);
        }

        [Fact]
        public void ResolveVoteNow_with_no_pick_returns_NoPick()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            var r = t.S.ResolveVoteNow();
            Assert.Equal(ResultCode.NoPick, r.Code);
            Assert.Null(r.Instruction);
            Assert.Equal(PartyOutcome.NoPick, t.S.GetViewFor(1).Party.Result.Outcome);
        }

        [Fact]
        public void ResolveVoteNow_with_different_picks_among_some_seats_rolls_dice()
        {
            var t = new Table();
            t.Join("Bo");
            t.Random.Script(2, 19);
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left"); t.Pick(3, "right");
            var res = t.S.ResolveVoteNow().Instruction.Party;
            Assert.Equal(PartyOutcome.Dice, res.Outcome);
            Assert.Equal(3, res.WinningSeat);
            Assert.Equal(new[] { 1, 3 }, res.Rounds[0].Rolls.Select(x => x.Seat).ToArray());
        }

        // 2026-12-11: a vote waits for an away player until the host acts. No clock lets it go.
        [Fact]
        public void An_away_seat_holds_a_vote_until_the_host_plays_for_it_or_removes_it()
        {
            var t = new Table();
            t.S.MarkAway(2);
            t.Clock.NowMs += 3600000;                             // an hour: still waited for
            t.S.Tick();
            t.S.OpenVote("Fork", Table.Roads());
            Assert.Null(t.Pick(1, "left").Instruction);
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            Assert.True(t.S.SetTakeover(1, 2, true).Ok);           // Play for Them
            Assert.Equal("left", t.S.ResolveIfComplete().Instruction.Party.OptionId);

            var gone = new Table();
            gone.S.MarkAway(2);
            gone.S.OpenVote("Fork", Table.Roads());
            Assert.Null(gone.Pick(1, "left").Instruction);
            Assert.True(gone.S.FreeSeat(1, 2).Ok);                 // Remove
            Assert.Equal("left", gone.S.ResolveIfComplete().Instruction.Party.OptionId);
        }

        [Fact]
        public void ResolveIfComplete_does_not_finish_a_vote_because_the_missing_seat_went_away()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            t.S.MarkAway(2);
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            t.Clock.NowMs += 600000;                              // ten minutes with the line closed: still waited for
            t.S.Tick();
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            t.S.Reconnect(t.GuestToken);
            Assert.Equal("left", t.Pick(2, "left").Instruction.Party.OptionId);   // back, and answers
        }

        [Fact]
        public void Vote_pick_based_on_an_older_vote_is_stale()
        {
            var t = new Table();
            t.S.OpenVote("Fork 1", Table.Roads());
            ulong seen = t.S.Version;
            t.S.OpenVote("Fork 2", Table.Roads());
            var r = t.Req(2, ActionKind.VotePick); r.OptionId = "left"; r.BasedOnVersion = seen;
            Assert.Equal(ResultCode.Stale, t.S.Submit(r).Code);
        }

        [Fact]
        public void BothConfirm_needs_everyone_and_allows_unready()
        {
            var t = new Table();
            t.S.OpenConfirm("Embark");
            Assert.Null(t.S.Submit(t.Req(2, ActionKind.ConfirmReady)).Instruction);
            Assert.True(t.S.GetViewFor(1).Party.MustBeUnanimousNoDice);
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.ReadySeats.ToArray());

            t.S.Submit(t.Req(2, ActionKind.ConfirmUnready));
            Assert.Null(t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Instruction); // guest took it back
            Assert.Equal(ResultCode.InvalidOption, t.S.Submit(t.Req(2, ActionKind.ConfirmDecline)).Code);

            var done = t.S.Submit(t.Req(2, ActionKind.ConfirmReady));
            Assert.Equal(InstructionKind.ConfirmCompleted, done.Instruction.Kind);
            Assert.Equal(0, t.Random.RollCount);
            Assert.Equal(ResultCode.NothingToDecide, t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Code);
        }

        [Fact]
        public void BothConfirm_waits_for_an_away_seat_until_the_host_plays_for_it()
        {
            var t = new Table();
            t.Clock.NowMs = 16000;
            t.S.Tick();
            t.S.OpenConfirm("Embark");
            Assert.Null(t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Instruction);
            t.S.SetTakeover(1, 2, true);
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.ResolveIfComplete().Instruction.Kind);
        }

        // Play test 2026-12-23: the party left while the host's own phone was reconnecting.
        [Fact]
        public void A_host_whose_controller_is_away_is_waited_for_too()
        {
            var t = new Table(new SessionOptions { HostAlwaysPresent = false });
            t.Clock.NowMs = 16000;
            t.S.Touch(2);
            t.Clock.NowMs = 17000;
            t.S.Tick(); // host controller is away, guest is present
            Assert.Equal(SeatState.Away, t.S.StateOf(1));
            t.S.OpenConfirm("Embark");
            Assert.Null(t.S.Submit(t.Req(2, ActionKind.ConfirmReady)).Instruction);
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Instruction.Kind);
        }

        [Fact]
        public void A_seat_the_host_plays_for_is_not_waited_for_and_a_ping_does_not_end_that()
        {
            var t = new Table();
            t.S.SetTakeover(1, 2, true);
            t.S.Touch(2);                                   // the phone on the table keeps pinging
            Assert.True(t.S.IsTakenOver(2));
            t.S.OpenConfirm("Embark");
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Instruction.Kind);
            t.S.OpenConfirm("Again");
            t.S.Submit(t.Req(2, ActionKind.ConfirmReady));  // the player is back: doing something ends it
            Assert.False(t.S.IsTakenOver(2));
        }

        [Fact]
        public void A_vote_can_be_settled_with_the_picks_that_are_in()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NothingToDecide, t.S.ResolveVoteNow(2).Code);
            t.S.OpenVote("Go on?", new[] { new VoteOption("yes", "Continue") });
            Assert.Equal(ResultCode.NothingToDecide, t.S.ResolveVoteNow(2).Code);
            var r = t.Req(2, ActionKind.VotePick); r.OptionId = "yes";
            Assert.Null(t.S.Submit(r).Instruction);
            Assert.Equal("yes", t.S.ResolveVoteNow(2).Instruction.Party.OptionId);
        }

        [Fact]
        public void Retreat_decline_cancels()
        {
            var t = new Table();
            t.S.OpenConfirm("Retreat", declineCancels: true);
            t.S.Submit(t.Req(1, ActionKind.ConfirmReady));
            var r = t.S.Submit(t.Req(2, ActionKind.ConfirmDecline));
            Assert.Equal(InstructionKind.ConfirmCancelled, r.Instruction.Kind);
            Assert.Equal(PartyOutcome.Declined, r.Instruction.Party.Outcome);
            Assert.Equal(2, r.Instruction.Party.WinningSeat);
        }

        [Fact]
        public void Duplicate_final_vote_pick_does_not_resolve_twice()
        {
            var t = new Table();
            t.Random.Script(9, 4);
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            var req = t.Req(2, ActionKind.VotePick, "final"); req.OptionId = "right";
            Assert.NotNull(t.S.Submit(req).Instruction);
            var again = t.S.Submit(req);
            Assert.True(again.Duplicate);
            Assert.Null(again.Instruction);
            Assert.Equal(2, t.Random.RollCount);
        }
    }
}
