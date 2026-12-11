using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class FreeSeatTests
    {
        [Fact]
        public void Freed_seat_is_gone_its_heroes_go_to_the_host_and_its_token_no_longer_works()
        {
            var t = new Table();
            var r = t.S.FreeSeat(1, 2);
            Assert.True(r.Ok);
            Assert.False(t.S.SeatExists(2));
            Assert.Equal(1, t.S.OwnerOf(20));
            Assert.Equal(1, t.S.OwnerOf(21));
            Assert.True(t.S.CanAct(1, 20));
            Assert.Equal(JoinCode.Rejected, t.S.Reconnect(t.GuestToken).Code);
            Assert.Equal(new[] { 1 }, t.S.GetViewFor(1).Seats.Select(s => s.Seat).ToArray());
            Assert.Contains("Quinn was removed; their heroes go to Ash", t.S.GetViewFor(1).Notices.Select(n => n.Text));
        }

        [Fact]
        public void Device_accepted_again_gets_a_clean_seat_not_a_second_one()
        {
            var t = new Table();
            t.S.SetTakeover(1, 2, true);
            t.S.FreeSeat(1, 2);
            string token = t.Join("Quinn");
            var j = t.S.Reconnect(token);
            Assert.Equal(2, j.Seat);                       // the same number is free again
            Assert.False(t.S.IsTakenOver(2));              // nothing carried over
            Assert.False(t.S.CanAct(2, 20));               // the old heroes stay with the host
            Assert.Equal(new[] { 1, 2 }, t.S.GetViewFor(1).Seats.Select(s => s.Seat).ToArray());
        }

        [Fact]
        public void Only_the_host_frees_and_never_the_host_seat()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NotYours, t.S.FreeSeat(2, 2).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.FreeSeat(1, 1).Code);
            Assert.Equal(ResultCode.InvalidOption, t.S.FreeSeat(1, 3).Code);
            Assert.True(t.S.SeatExists(2));
            Assert.True(t.S.FreeSeat(1, 2).Ok);
            Assert.Equal(ResultCode.InvalidOption, t.S.FreeSeat(1, 2).Code); // twice is harmless
        }

        [Fact]
        public void Old_seat_cannot_act_after_it_is_freed()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            t.S.FreeSeat(1, 2);
            Assert.Equal(ResultCode.NotYours, t.Skill(2, 20, "smite", 100).Code);
            Assert.NotNull(t.Skill(1, 20, "smite", 100).Instruction); // the host may now give the order
        }

        [Fact]
        public void Turn_in_flight_from_the_freed_seat_completes_normally()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            Assert.NotNull(t.Skill(2, 20, "smite", 100, "x1").Instruction);
            t.S.FreeSeat(1, 2);
            t.S.CompleteHeroAction(false, "blocked");          // re-opens, no crash
            Assert.True(t.S.CanAct(1, 20));
            Assert.NotNull(t.Skill(1, 20, "smite", 100).Instruction);
            t.S.CompleteHeroAction(true);
            Assert.Null(t.S.GetViewFor(1).HeroAction);
        }

        [Fact]
        public void Vote_stops_waiting_for_the_freed_seat_and_its_pick_is_withdrawn()
        {
            var t = new Table();
            t.Join("Mira");                                    // seat 3
            t.S.OpenVote("Which road?", Table.Roads());
            Assert.True(t.Pick(1, "left").Ok);
            Assert.True(t.Pick(2, "right").Ok);
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code); // Mira has not picked
            t.S.FreeSeat(1, 2);
            var last = t.Pick(3, "left");
            Assert.NotNull(last.Instruction);                  // only Ash and Mira left, both left: no dice
            Assert.Equal(PartyOutcome.Unanimous, last.Instruction.Party.Outcome);
            Assert.Equal(0, t.Random.RollCount);
        }

        [Fact]
        public void Vote_waiting_only_on_the_freed_seat_settles_on_ResolveIfComplete()
        {
            var t = new Table();
            t.S.OpenVote("Which road?", Table.Roads());
            Assert.True(t.Pick(1, "left").Ok);
            t.S.FreeSeat(1, 2);
            var r = t.S.ResolveIfComplete();
            Assert.NotNull(r.Instruction);
            Assert.Equal("left", r.Instruction.Party.OptionId);
        }

        [Fact]
        public void Ready_check_waiting_on_the_freed_seat_completes_and_its_ready_is_withdrawn()
        {
            var t = new Table();
            t.S.OpenConfirm("Embark?");
            Assert.True(t.S.Submit(t.Req(2, ActionKind.ConfirmReady)).Ok);
            t.S.FreeSeat(1, 2);
            Assert.Equal(ResultCode.Waiting, t.S.ResolveIfComplete().Code); // Quinn's ready went with Quinn; the host still decides
            var r = t.S.Submit(t.Req(1, ActionKind.ConfirmReady));
            Assert.Equal(InstructionKind.ConfirmCompleted, r.Instruction.Kind);
        }

        [Fact]
        public void Freed_seats_waiting_purchases_suggestions_and_hero_changes_are_dropped()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            t.S.OpenManagement();
            Assert.True(t.Buy(2, "laudanum").Ok);
            Assert.True(t.Buy(1, "bandage").Ok);
            Assert.True(t.Buy(2, "torch").Ok);
            Assert.True(t.Manage(2, 20).Ok);
            Assert.True(t.Manage(2, 21).Ok);
            Assert.True(t.Manage(1, 10).Ok);

            var inFlight = t.S.NextPurseRequest();             // laudanum is already with the game
            var change = t.S.NextManageRequest();              // so is the change to hero 20
            t.S.FreeSeat(1, 2);

            var purse = t.S.GetViewFor(1).Purse;
            Assert.Equal("laudanum", purse.InFlight.ItemKey);
            Assert.Equal(new[] { "bandage" }, purse.Queued.Select(q => q.ItemKey).ToArray());
            t.S.CompletePurse(true);
            Assert.Equal("bandage", t.S.NextPurseRequest().ItemKey);

            Assert.Equal(20u, change.HeroId);
            Assert.Equal(1, t.S.GetViewFor(1).Manage.QueuedCount);
            t.S.CompleteManage(false, "no");
            Assert.Equal(10u, t.S.NextManageRequest().HeroId);
        }

        [Fact]
        public void Freed_seats_suggestions_are_dropped_but_accepted_ones_stay()
        {
            var t = new Table();
            t.S.SetSpendingMode(1, SpendingMode.HostOnly);
            t.S.OpenPurse("shop");
            Assert.True(t.Buy(2, "laudanum").Ok);
            Assert.True(t.Buy(2, "torch").Ok);
            var sugg = t.S.GetViewFor(1).Suggestions;
            Assert.Equal(2, sugg.Count);
            Assert.True(t.S.AcceptSuggestion(1, sugg[0].Id).Ok);
            t.S.FreeSeat(1, 2);
            Assert.Empty(t.S.GetViewFor(1).Suggestions);
            Assert.Equal("laudanum", t.S.NextPurseRequest().ItemKey); // the host accepted it, so it is the host's request now
        }
    }
}
