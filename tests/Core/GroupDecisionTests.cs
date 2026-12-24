using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    /// <summary>Rules added for group decisions: live picks, propose, afterglow, calling off, answers kept for the adapter.</summary>
    public class GroupDecisionTests
    {
        [Fact]
        public void Picks_are_visible_live_to_everyone_by_default()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            var view = t.S.GetViewFor(2).Party;
            Assert.Equal(new[] { "1:left" }, view.Picks.Select(p => p.Seat + ":" + p.OptionId));
            Assert.Null(view.YourPick);
            t.Pick(1, "right");                                   // changing your mind shows too
            Assert.Equal(new[] { "1:right" }, t.S.GetViewFor(2).Party.Picks.Select(p => p.Seat + ":" + p.OptionId));
        }

        // Review 2026-12-11: a seat the host plays for kept the pick it made before, so the host rolled dice against an absent player.
        [Fact]
        public void A_played_for_seat_loses_its_pick_and_its_ready()
        {
            var t = new Table();
            t.Join("Dana");
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(3, "right");
            Assert.True(t.S.SetTakeover(1, 3, true).Ok);
            Assert.Empty(t.S.GetViewFor(1).Party.Picks);
            t.Pick(1, "left");
            var r = t.Pick(2, "left");
            Assert.NotNull(r.Instruction);
            Assert.Equal(PartyOutcome.Unanimous, r.Instruction.Party.Outcome);   // no dice against the absent player
            Assert.Equal(0, t.Random.RollCount);

            var c = new Table();
            c.Join("Dana");
            c.S.OpenConfirm("Retreat?", true);
            c.S.Submit(c.Req(3, ActionKind.ConfirmReady));
            c.S.SetTakeover(1, 3, true);
            Assert.Empty(c.S.GetViewFor(1).Party.ReadySeats);
        }

        // A player removed while the dice are still being thrown drops out: the vote is settled again from the other picks.
        [Fact]
        public void A_dice_vote_is_settled_again_without_a_removed_seat()
        {
            var t = new Table();
            t.Join("Dana");
            int id = t.S.OpenVote("Fork", new[] { new VoteOption("left", "Left"), new VoteOption("right", "Right"), new VoteOption("on", "Straight on") });
            t.Random.Script(4, 9, 15);
            t.Pick(1, "left"); t.Pick(2, "right");
            var first = t.Pick(3, "on").Instruction;
            Assert.Equal(3, first.Party.WinningSeat);
            Assert.Null(t.S.RerollWithout(4));                      // no such pick
            t.S.FreeSeat(1, 3);
            t.Random.Script(11, 2);
            var again = t.S.RerollWithout(3);
            Assert.Equal(id, again.DecisionId);
            Assert.Equal(PartyOutcome.Dice, again.Party.Outcome);
            Assert.Equal(new[] { 1, 2 }, again.Party.Rounds[0].Rolls.Select(x => x.Seat).ToArray());
            Assert.Equal("left", again.Party.OptionId);
            Assert.Equal(new[] { 1, 2 }, t.S.GetViewFor(1).Party.Result.Picks.Select(x => x.Seat).ToArray());

            var four = new Table();                                 // two against two, and one of them is removed: now it is 2 to 1
            four.Join("Dana"); four.Join("Bo");
            four.S.OpenVote("Fork", Table.Roads());
            four.Random.Script(4, 9, 15, 2);
            four.Pick(1, "left"); four.Pick(2, "left"); four.Pick(3, "right"); four.Pick(4, "right");
            four.S.FreeSeat(1, 4);
            var most = four.S.RerollWithout(4).Party;
            Assert.Equal(PartyOutcome.Majority, most.Outcome);
            Assert.Equal("left", most.OptionId);
            Assert.Null(four.S.RerollWithout(3));                   // settled without dice now
        }

        [Fact]
        public void Hidden_picks_are_still_available_as_an_option()
        {
            var t = new Table(new SessionOptions { LivePicks = false });
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            Assert.Empty(t.S.GetViewFor(2).Party.Picks);
            Assert.Equal(new[] { 1 }, t.S.GetViewFor(2).Party.PickedSeats.ToArray());
            t.Pick(2, "left");
            Assert.Equal(2, t.S.GetViewFor(2).Party.Picks.Count);  // shown once settled
        }

        [Fact]
        public void Opening_version_does_not_move_with_picks_and_older_requests_are_stale()
        {
            var t = new Table();
            ulong before = t.S.Version;
            int id = t.S.OpenVote("Fork", Table.Roads());
            ulong opened = t.S.GetViewFor(1).Party.OpenedAtVersion;
            t.Pick(1, "left");
            Assert.Equal(opened, t.S.GetViewFor(1).Party.OpenedAtVersion);

            var old = t.Req(2, ActionKind.VotePick);
            old.OptionId = "left"; old.BasedOnVersion = before; old.DecisionId = id;
            Assert.Equal(ResultCode.Stale, t.S.Submit(old).Code);
            var wrong = t.Req(2, ActionKind.VotePick);
            wrong.OptionId = "left"; wrong.DecisionId = id + 100;
            Assert.Equal(ResultCode.Stale, t.S.Submit(wrong).Code);
            var good = t.Req(2, ActionKind.VotePick);
            good.OptionId = "left"; good.DecisionId = id;
            Assert.NotNull(t.S.Submit(good).Instruction);
            var late = t.Req(2, ActionKind.VotePick);
            late.OptionId = "right"; late.DecisionId = id;
            var r = t.S.Submit(late);
            Assert.Equal(ResultCode.Stale, r.Code);
            Assert.Equal("That decision is already settled.", r.Message);
        }

        [Fact]
        public void One_die_per_voting_seat_and_only_the_tied_top_seats_roll_again()
        {
            var t = new Table();
            t.Join("Dana");
            t.S.OpenVote("Fork", new[] { new VoteOption("a", "A"), new VoteOption("b", "B"), new VoteOption("c", "C") });
            t.Random.Script(15, 15, 3,   // seats 1 and 2 tie at the top, seat 3 is out
                            4, 9);        // only 1 and 2 roll again
            t.Pick(1, "a");
            t.Pick(2, "b");
            var done = t.Pick(3, "c");
            var p = done.Instruction.Party;
            Assert.Equal(PartyOutcome.Dice, p.Outcome);
            Assert.Equal(new[] { 1, 2, 3 }, p.Rounds[0].Rolls.Select(x => x.Seat));
            Assert.Equal(new[] { 1, 2 }, p.Rounds[1].Rolls.Select(x => x.Seat));
            Assert.Equal(2, p.WinningSeat);
            Assert.Equal("b", p.OptionId);                         // the winning seat's option wins
            Assert.Equal(5, t.Random.RollCount);
        }

        // Ashmata, 2026-12-23: the most votes win; the dice only settle a tie. In the game a 2 to 1 vote had gone to the
        // dice and the one player won it with a 20.
        [Fact]
        public void Two_against_one_is_settled_without_dice()
        {
            var t = new Table();
            t.Join("Dana");
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            Assert.Null(t.Pick(2, "left").Instruction);             // two agree, but Dana is still waited for
            var p = t.Pick(3, "right").Instruction.Party;
            Assert.Equal(PartyOutcome.Majority, p.Outcome);
            Assert.Equal("left", p.OptionId);
            Assert.Equal(0, p.WinningSeat);
            Assert.Empty(p.Rounds);
            Assert.Equal(0, t.Random.RollCount);
            Assert.Contains(t.S.GetViewFor(1).Notices, n => n.Text.StartsWith("Most votes: ") && n.Text.EndsWith("(2 of 3)"));
        }

        [Fact]
        public void With_four_players_two_one_one_is_a_majority_and_two_two_goes_to_the_dice()
        {
            var roads = new[] { new VoteOption("a", "A"), new VoteOption("b", "B"), new VoteOption("c", "C") };
            var t = new Table();
            t.Join("Dana"); t.Join("Bo");
            t.S.OpenVote("Fork", roads);
            t.Pick(1, "a"); t.Pick(2, "b"); t.Pick(3, "c");
            var most = t.Pick(4, "b").Instruction.Party;
            Assert.Equal(PartyOutcome.Majority, most.Outcome);
            Assert.Equal("b", most.OptionId);

            t.S.OpenVote("Fork", roads);
            t.Random.Script(2, 3, 19, 5);
            t.Pick(1, "a"); t.Pick(2, "a"); t.Pick(3, "b");
            var tie = t.Pick(4, "b").Instruction.Party;
            Assert.Equal(PartyOutcome.Dice, tie.Outcome);
            Assert.Equal(new[] { 1, 2, 3, 4 }, tie.Rounds[0].Rolls.Select(x => x.Seat));
            Assert.Equal("b", tie.OptionId);
        }

        [Fact]
        public void A_question_that_needs_everyone_has_no_majority_and_no_dice()
        {
            var t = new Table();
            t.Join("Dana");
            t.S.OpenVote("Abandon the run?", new[] { new VoteOption("yes", "Yes"), new VoteOption("no", "No") }, 0, "no");
            t.Pick(1, "yes"); t.Pick(2, "yes");
            var p = t.Pick(3, "no").Instruction.Party;
            Assert.Equal(PartyOutcome.NotAgreed, p.Outcome);
            Assert.Equal("no", p.OptionId);
            Assert.Equal(0, t.Random.RollCount);
        }

        [Fact]
        public void Propose_starts_a_ready_check_with_the_proposer_ready()
        {
            var t = new Table();
            var ask = t.Req(2, ActionKind.ConfirmPropose, "p1");
            ask.Title = "Retreat?"; ask.DeclineCancels = true;
            var r = t.S.Submit(ask);
            Assert.True(r.Ok);
            Assert.Null(r.Instruction);
            var v = t.S.GetViewFor(1).Party;
            Assert.Equal(PartyKind.BothConfirm, v.Kind);
            Assert.Equal("Retreat?", v.Title);
            Assert.True(v.DeclineAllowed);
            Assert.Equal(new[] { 2 }, v.ReadySeats.ToArray());
            Assert.Equal(new[] { 1 }, v.WaitingOnSeats.ToArray());

            var again = t.S.Submit(ask);                           // the same request re-sent
            Assert.True(again.Ok && again.Duplicate);
            Assert.Equal(v.DecisionId, t.S.GetViewFor(1).Party.DecisionId);

            var second = t.Req(1, ActionKind.ConfirmPropose);
            second.Title = "Leave the Inn?";
            Assert.Equal(ResultCode.Busy, t.S.Submit(second).Code);
            var untitled = t.Req(1, ActionKind.ConfirmPropose);
            Assert.Equal(ResultCode.InvalidOption, t.S.Submit(untitled).Code);

            var done = t.S.Submit(t.Req(1, ActionKind.ConfirmReady));
            Assert.Equal(InstructionKind.ConfirmCompleted, done.Instruction.Kind);
        }

        [Fact]
        public void Propose_by_the_only_present_seat_completes_at_once()
        {
            var t = new Table();
            t.S.MarkAway(2);
            t.Clock.NowMs += 10000;                               // past the ten seconds a dropped connection is waited for
            var ask = t.Req(1, ActionKind.ConfirmPropose);
            ask.Title = "Leave the Inn?";
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.Submit(ask).Instruction.Kind);
        }

        [Fact]
        public void Votes_cannot_be_declined()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            Assert.NotEqual(ResultCode.Ok, t.S.Submit(t.Req(2, ActionKind.ConfirmDecline)).Code);
            Assert.True(t.S.PartyOpen);
        }

        [Fact]
        public void Settled_decision_stays_three_seconds_then_goes()
        {
            var t = new Table();
            int id = t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            t.Pick(2, "left");
            Assert.False(t.S.PartyOpen);
            Assert.Equal(id, t.S.PartyDecisionId);
            t.Clock.NowMs += 2999;
            Assert.False(t.S.ExpireResolvedParty());
            t.S.Tick();
            Assert.NotNull(t.S.GetViewFor(2).Party);
            t.Clock.NowMs += 1;
            ulong v = t.S.Version;
            Assert.True(t.S.Tick());
            Assert.Null(t.S.GetViewFor(2).Party);
            Assert.True(t.S.Version > v);
            Assert.Equal(0, t.S.PartyDecisionId);
        }

        [Fact]
        public void An_open_decision_never_expires_and_a_new_one_replaces_the_afterglow()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Clock.NowMs += 60000;
            t.S.Tick();
            Assert.True(t.S.PartyOpen);
            t.Pick(1, "left");
            t.Pick(2, "left");
            int next = t.S.OpenConfirm("Set out?");
            Assert.Equal(next, t.S.GetViewFor(1).Party.DecisionId);
            Assert.True(t.S.PartyOpen);
        }

        [Fact]
        public void Retention_can_be_switched_off()
        {
            var t = new Table(new SessionOptions { PartyRetainMs = 0 });
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            t.Pick(2, "left");
            t.Clock.NowMs += 600000;
            t.S.Tick();
            Assert.NotNull(t.S.GetViewFor(1).Party);
        }

        [Fact]
        public void Cancel_keeps_the_decision_visible_as_cancelled_with_its_reason()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(2, "left");
            Assert.True(t.S.CancelParty("The coach took a road on its own."));
            Assert.False(t.S.CancelParty("again"));
            var v = t.S.GetViewFor(2).Party;
            Assert.True(v.Resolved);
            Assert.Equal(PartyOutcome.Cancelled, v.Result.Outcome);
            Assert.Equal("The coach took a road on its own.", v.Result.Reason);
            Assert.Single(v.Result.Picks);
            Assert.Equal("The coach took a road on its own.", t.S.GetViewFor(2).Notices.Last().Text);
            Assert.NotEqual(ResultCode.Ok, t.Pick(1, "left").Code);
            t.Clock.NowMs += 3000;
            t.S.Tick();
            Assert.Null(t.S.GetViewFor(2).Party);
        }

        [Fact]
        public void A_host_with_no_other_seat_or_only_played_for_seats_settles_it_alone()
        {
            var alone = new Table(withGuest: false);
            Assert.False(alone.S.AnyGuestCounted);
            alone.S.OpenVote("Fork", Table.Roads());
            Assert.Equal(PartyOutcome.SinglePick, alone.Pick(1, "right").Instruction.Party.Outcome);

            var t = new Table();
            t.S.MarkAway(2);
            Assert.False(t.S.AnyGuestPresent);
            Assert.True(t.S.AnyGuestCounted);                      // away, but still a player at the table
            t.S.SetTakeover(1, 2, true);
            t.S.OpenVote("Fork", Table.Roads());
            var p = t.Pick(1, "right").Instruction.Party;
            Assert.Equal(PartyOutcome.SinglePick, p.Outcome);
            Assert.Equal(1, p.WinningSeat);

            t.S.OpenConfirm("Set out?");
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.Submit(t.Req(1, ActionKind.ConfirmReady)).Instruction.Kind);
        }

        // Ashmata, 2026-12-11: in a ready check (Inn "Set out", retreat) a seat whose connection drops is waited for ten
        // seconds, so a Wi-Fi blip does not leave it behind. After that, and for a seat that only went quiet, the others go.
        [Fact]
        public void A_ready_check_gives_a_dropped_connection_ten_seconds_then_goes_without_it()
        {
            var t = new Table();
            t.S.OpenConfirm("Retreat?", true);
            t.S.Submit(t.Req(1, ActionKind.ConfirmReady));
            t.S.MarkAway(2);                                        // the line drops
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            Assert.True(t.S.HoldsReadyCheck(2));
            t.Clock.NowMs += 9000;
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);   // a blip under ten seconds holds
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            t.Clock.NowMs += 1000;
            Assert.False(t.S.HoldsReadyCheck(2));
            Assert.Equal(InstructionKind.ConfirmCompleted, t.S.ResolveIfComplete().Instruction.Kind);   // over ten: the others go

            var back = new Table();
            back.S.OpenConfirm("Retreat?", true);
            back.S.Submit(back.Req(1, ActionKind.ConfirmReady));
            back.S.MarkAway(2);
            back.Clock.NowMs += 5000;
            back.S.Reconnect(back.GuestToken);                      // back within the grace: waited for like anyone
            back.Clock.NowMs += 20000;
            back.S.Touch(2);
            Assert.Equal(ResultCode.Waiting, back.S.ResolveIfComplete().Code);

            var quiet = new Table();                                // quiet only (line open): as before, not waited for once away
            quiet.S.OpenConfirm("Retreat?", true);
            quiet.S.Submit(quiet.Req(1, ActionKind.ConfirmReady));
            quiet.Clock.NowMs += 15000;
            quiet.S.Tick();
            Assert.Equal(InstructionKind.ConfirmCompleted, quiet.S.ResolveIfComplete().Instruction.Kind);

            var played = new Table();                               // played for: never holds, grace or not
            played.S.OpenConfirm("Retreat?", true);
            played.S.SetTakeover(1, 2, true);
            played.S.MarkAway(2);
            Assert.False(played.S.HoldsReadyCheck(2));
            Assert.Equal(InstructionKind.ConfirmCompleted, played.S.Submit(played.Req(1, ActionKind.ConfirmReady)).Instruction.Kind);

            var removed = new Table();                              // removed: gone at once
            removed.S.OpenConfirm("Retreat?", true);
            removed.S.MarkAway(2);
            removed.S.FreeSeat(1, 2);
            Assert.False(removed.S.HoldsReadyCheck(2));
            Assert.Equal(InstructionKind.ConfirmCompleted, removed.S.Submit(removed.Req(1, ActionKind.ConfirmReady)).Instruction.Kind);
        }

        // Play test 2026-12-10: a locked phone stops pinging, goes away after 15 s, and the vote used to settle on
        // Player 1's pick alone (abandon run, the first road of a new run).
        [Fact]
        public void A_phone_gone_quiet_or_disconnected_is_waited_for_so_one_player_cannot_decide_alone()
        {
            var t = new Table();
            t.S.OpenVote("Abandon the run?", new List<VoteOption> { new VoteOption("yes", "Yes"), new VoteOption("no", "No") });
            Assert.Equal(ResultCode.Ok, t.Pick(1, "yes").Code);
            t.Clock.NowMs += 20000;
            t.S.Tick();                                             // Player 2 is away now
            Assert.False(t.S.AnyGuestPresent);
            Assert.True(t.S.AnyGuestCounted);
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            t.Clock.NowMs += 600000;
            t.S.Tick();                                             // ten minutes quiet, line still open: still waited for
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            t.S.MarkAway(2);                                        // the line closes: nothing changes
            t.Clock.NowMs += 3600000;
            t.S.Tick();                                             // an hour later: still waited for
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            ulong v = t.S.Version;
            t.S.FreeSeat(1, 2);                                     // the host removes Player 2: the host's pick stands
            Assert.True(t.S.Tick());                                // every view hears who is waited for now
            Assert.True(t.S.Version > v);
            Assert.Equal(PartyOutcome.SinglePick, t.S.ResolveIfComplete().Instruction.Party.Outcome);
        }

        // Second report: Player 2 alone left the area and chose the road while Player 1 (the host, playing on a phone)
        // had gone quiet. Not seat 1 specific: the host's own phone is waited for in the same way.
        [Theory]
        [InlineData("Leave?")]
        [InlineData("Which road?")]
        public void Player_two_alone_cannot_decide_while_the_hosts_phone_is_quiet(string title)
        {
            var t = new Table(new SessionOptions { HostAlwaysPresent = false });
            t.S.OpenVote(title, new List<VoteOption> { new VoteOption("yes", "Yes"), new VoteOption("no", "No") });
            t.Clock.NowMs += 14000;
            Assert.Equal(ResultCode.Ok, t.Pick(2, "yes").Code);                // Player 2 is heard from; Player 1 is not
            t.Clock.NowMs += 6000;
            t.S.Tick();
            Assert.Equal(SeatState.Away, t.S.StateOf(1));
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);   // still waiting for Player 1
            Assert.Equal(new[] { 1 }, t.S.GetViewFor(2).Party.WaitingOnSeats.ToArray());
            t.Random.Script(14, 9);
            var back = t.Pick(1, "no");                                         // Player 1 answers: both count
            Assert.Equal(PartyOutcome.Dice, back.Instruction.Party.Outcome);
        }

        [Fact]
        public void A_seat_is_waited_for_in_a_vote_whether_it_is_away_or_back()
        {
            var t = new Table();
            t.S.OpenVote("Fork", Table.Roads());
            t.Pick(1, "left");
            t.S.MarkAway(2);
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
            t.S.Reconnect(t.GuestToken);
            Assert.True(t.S.AnyGuestPresent);
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            t.S.MarkAway(2);
            t.Clock.NowMs += 600000;
            Assert.Equal(new[] { 2 }, t.S.GetViewFor(1).Party.WaitingOnSeats.ToArray());
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code);
        }

        [Fact]
        public void Adapter_answers_are_remembered_per_seat_and_given_back_as_duplicates()
        {
            var t = new Table();
            Assert.Null(t.S.Recall(2, "x1"));
            var first = t.S.Remember(2, "x1", ResultCode.InvalidOption, "That cannot be suggested here.");
            Assert.False(first.Duplicate);
            var again = t.S.Recall(2, "x1");
            Assert.True(again.Duplicate);
            Assert.Equal(ResultCode.InvalidOption, again.Code);
            Assert.Equal("That cannot be suggested here.", again.Message);
            Assert.Null(t.S.Recall(1, "x1"));                      // per seat
            t.S.Remember(2, "x1", ResultCode.Ok, "changed");       // the first answer stands
            Assert.Equal(ResultCode.InvalidOption, t.S.Recall(2, "x1").Code);
            Assert.True(t.S.Submit(t.Req(2, ActionKind.ConfirmReady, "x1")).Duplicate);   // Submit sees it too
        }
    }
}
