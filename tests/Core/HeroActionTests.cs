using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class HeroActionTests
    {
        [Fact]
        public void Owner_gets_one_execute_and_double_tap_returns_original_result()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            ulong v = t.S.Version;

            var first = t.Skill(2, 20, "smite", 101, "tap-1");
            Assert.Equal(ResultCode.Ok, first.Code);
            Assert.NotNull(first.Instruction);
            Assert.Equal(InstructionKind.ExecuteHeroAction, first.Instruction.Kind);
            Assert.Equal("smite", first.Instruction.SkillId);
            Assert.Equal(101u, first.Instruction.TargetId);
            Assert.Equal(HeroActionState.InFlight, t.S.GetViewFor(2).HeroAction.State);

            var again = t.Skill(2, 20, "smite", 101, "tap-1", v);
            Assert.Equal(first.Code, again.Code);
            Assert.Equal(first.Message, again.Message);
            Assert.True(again.Duplicate);
            Assert.Null(again.Instruction); // only one Execute, ever

            // A second, different tap while the first is in flight is refused too.
            var other = t.Skill(2, 20, "guard", null, "tap-2", v);
            Assert.Equal(ResultCode.Busy, other.Code);
            Assert.Null(other.Instruction);
        }

        [Fact]
        public void Duplicate_of_a_rejection_returns_the_same_rejection()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            var a = t.Skill(1, 20, "smite", 100, "x");
            var b = t.Skill(1, 20, "smite", 100, "x");
            Assert.Equal(ResultCode.NotYours, a.Code);
            Assert.Equal(ResultCode.NotYours, b.Code);
            Assert.True(b.Duplicate);
        }

        [Fact]
        public void Action_log_remembers_the_last_64_ids_per_seat()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            t.Skill(2, 20, "nope", null, "first");
            for (int i = 0; i < 63; i++) t.Skill(2, 20, "nope", null, "f" + i);
            Assert.True(t.Skill(2, 20, "nope", null, "first").Duplicate);   // still remembered
            t.Skill(2, 20, "nope", null, "one-more");
            Assert.False(t.Skill(2, 20, "nope", null, "first").Duplicate);  // pushed out
            // Same id from another seat is a different action.
            Assert.False(t.Skill(1, 20, "nope", null, "one-more").Duplicate);
        }

        [Fact]
        public void Tap_after_the_turn_moved_on_is_stale()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            ulong seen = t.S.Version;
            t.S.CloseHeroAction();
            t.S.OpenHeroAction(10, Table.Options());

            var r = t.Skill(2, 20, "smite", 100, null, seen);
            Assert.Equal(ResultCode.Stale, r.Code);
            Assert.Null(r.Instruction);
            Assert.False(string.IsNullOrEmpty(r.Message));
        }

        [Fact]
        public void Unrelated_changes_do_not_make_a_request_stale()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            ulong seen = t.S.Version;
            t.S.AddNotice("something else happened");
            Assert.Equal(ResultCode.Ok, t.Skill(2, 20, "guard", null, null, seen).Code);
        }

        [Fact]
        public void Wrong_seat_is_refused_and_nothing_to_decide_when_closed()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NothingToDecide, t.Skill(2, 20, "smite", 100).Code);
            t.S.OpenHeroAction(20, Table.Options());
            Assert.Equal(ResultCode.NotYours, t.Skill(1, 20, "smite", 100).Code);
            Assert.Equal(ResultCode.NothingToDecide, t.Skill(2, 21, "smite", 100).Code); // other hero, current version
            Assert.False(t.S.GetViewFor(1).HeroAction.YouMayAct);
            Assert.True(t.S.GetViewFor(2).HeroAction.YouMayAct);
        }

        [Fact]
        public void Invalid_skill_or_target_is_refused()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options(), canPass: false);
            Assert.Equal(ResultCode.InvalidOption, t.Skill(2, 20, "fireball", 100).Code);
            Assert.Equal(ResultCode.InvalidOption, t.Skill(2, 20, "smite", 999).Code);
            Assert.Equal(ResultCode.InvalidOption, t.Skill(2, 20, "smite", null).Code);
            Assert.Equal(ResultCode.InvalidOption, t.Skill(2, 20, "guard", 100).Code);
            var pass = t.Req(2, ActionKind.HeroPass); pass.HeroId = 20;
            Assert.Equal(ResultCode.InvalidOption, t.S.Submit(pass).Code);
            Assert.Equal(ResultCode.Ok, t.Skill(2, 20, "guard", null).Code);
        }

        [Fact]
        public void Pass_produces_a_pass_instruction()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            var pass = t.Req(2, ActionKind.HeroPass); pass.HeroId = 20;
            var r = t.S.Submit(pass);
            Assert.True(r.Ok);
            Assert.True(r.Instruction.Pass);
        }

        [Fact]
        public void Takeover_lets_host_act_and_ends_when_player_returns()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            Assert.False(t.S.CanAct(1, 20));
            Assert.Equal(ResultCode.NotYours, t.S.SetTakeover(2, 2, true).Code);

            t.S.MarkAway(2);
            Assert.True(t.S.SetTakeover(1, 2, true).Ok);
            Assert.True(t.S.CanAct(1, 20));
            Assert.True(t.S.GetViewFor(1).HeroAction.YouMayAct);
            var r = t.Skill(1, 20, "smite", 100);
            Assert.True(r.Ok);
            Assert.Equal(1, r.Instruction.ActingSeat);

            t.S.Reconnect(t.GuestToken);
            Assert.False(t.S.IsTakenOver(2));
            Assert.False(t.S.CanAct(1, 20));
        }

        [Fact]
        public void Takeover_can_be_kept_on_return_by_option()
        {
            var t = new Table(new SessionOptions { AutoClearTakeoverOnReturn = false });
            t.S.SetTakeover(1, 2, true);
            t.S.Touch(2);
            Assert.True(t.S.IsTakenOver(2));
            Assert.True(t.S.CanAct(2, 20)); // owner can still act too
            t.S.SetTakeover(1, 2, false);
            Assert.False(t.S.CanAct(1, 20));
        }

        [Fact]
        public void Reassign_is_blocked_while_the_hero_acts_and_host_only()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NotYours, t.S.AssignHero(2, 10, 2).Code);
            t.S.OpenHeroAction(20, Table.Options());
            Assert.True(t.S.AssignHero(1, 20, 1).Ok);  // still waiting for an order: goes at once
            Assert.True(t.S.AssignHero(1, 20, 2).Ok);
            Assert.True(t.S.AssignHero(1, 21, 1).Ok); // another hero is fine

            t.Skill(2, 20, "guard", null);
            Assert.Equal(ResultCode.Busy, t.S.AssignHero(1, 20, 1).Code); // still in flight
            t.S.CompleteHeroAction(true);
            Assert.True(t.S.AssignHero(1, 20, 1).Ok);
            Assert.Equal(1, t.S.OwnerOf(20));
        }

        [Fact]
        public void Unowned_heroes_belong_to_the_host()
        {
            var t = new Table();
            Assert.Equal(1, t.S.OwnerOf(77));
            Assert.True(t.S.CanAct(1, 77));
            Assert.False(t.S.CanAct(2, 77));
        }

        [Fact]
        public void Failed_execute_reopens_and_success_closes_free_action_opens_new_decision()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            Assert.True(t.Skill(2, 20, "guard", null).Ok);
            t.S.CompleteHeroAction(false, "The game refused that");
            Assert.Equal(HeroActionState.Open, t.S.GetViewFor(2).HeroAction.State);

            Assert.NotNull(t.Skill(2, 20, "guard", null).Instruction);
            t.S.CompleteHeroAction(true);
            Assert.Null(t.S.GetViewFor(2).HeroAction);

            t.S.OpenHeroAction(20, Table.Options()); // free action: same hero again
            Assert.NotNull(t.Skill(2, 20, "smite", 100).Instruction);
        }

        [Fact]
        public void Malformed_requests_are_refused()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(null).Code);
            Assert.Equal(ResultCode.BadRequest, t.Skill(2, 20, "guard", null, new string('a', 65)).Code);
            Assert.Equal(ResultCode.NotYours, t.Skill(3, 20, "guard", null).Code); // empty seat
        }
    }
}
