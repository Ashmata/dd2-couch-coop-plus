using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class ManageTests
    {
        private static Table Open()
        {
            var t = new Table();
            t.S.OpenManagement();
            return t;
        }

        [Fact]
        public void Owner_change_is_handed_out_once_and_success_becomes_a_notice()
        {
            var t = Open();
            var r = t.ManageReq(2, 20, ManageVerb.EquipItem, "m-1");
            r.Slot = 1;
            var res = t.S.Submit(r);
            Assert.Equal(ResultCode.Ok, res.Code);
            Assert.Null(res.Instruction);

            var q = t.S.NextManageRequest();
            Assert.Equal(2, q.Seat);
            Assert.Equal(20u, q.HeroId);
            Assert.Equal(ManageVerb.EquipItem, q.Verb);
            Assert.Equal("3:trinket_stone", q.ItemKey);
            Assert.Equal(1, q.Slot);
            Assert.Equal("m-1", q.ActionId);
            Assert.Null(q.SkillId);
            Assert.Null(t.S.NextManageRequest());

            ulong before = t.S.Version;
            t.S.CompleteManage(true, "Quinn equipped Sharpening Stone");
            Assert.True(t.S.Version > before);
            Assert.Contains("Quinn equipped Sharpening Stone", t.S.GetViewFor(1).Notices.Select(n => n.Text));
            Assert.Null(t.S.NextManageRequest());

            var again = t.S.Submit(r);
            Assert.True(again.Duplicate);
            Assert.Equal(ResultCode.Ok, again.Code);
        }

        [Fact]
        public void Each_verb_carries_only_its_own_fields()
        {
            var t = Open();
            Assert.True(t.Manage(2, 20, ManageVerb.UnequipSkill).Ok);
            Assert.True(t.Manage(2, 20, ManageVerb.UnequipItem).Ok);
            var a = t.S.NextManageRequest();
            Assert.Equal("wicked_slice", a.SkillId);
            Assert.Null(a.Slot);
            t.S.CompleteManage(true);
            var b = t.S.NextManageRequest();
            Assert.Equal("trinket", b.SlotKind);
            Assert.Equal(0, b.Slot);
            Assert.Null(b.ItemKey);
        }

        [Fact]
        public void Two_seats_at_once_are_handed_out_strictly_one_at_a_time_in_order()
        {
            var t = Open();
            Assert.True(t.Manage(2, 20).Ok);
            Assert.True(t.Manage(1, 10, ManageVerb.EquipItem).Ok);

            Assert.Equal(20u, t.S.NextManageRequest().HeroId);
            Assert.Null(t.S.NextManageRequest());
            Assert.Null(t.S.NextManageRequest());
            t.S.CompleteManage(true, "one");
            Assert.Equal(10u, t.S.NextManageRequest().HeroId);
            t.S.CompleteManage(true, "two");
            Assert.Null(t.S.NextManageRequest());
        }

        [Fact]
        public void Only_the_owner_or_the_host_with_takeover_may_change_a_hero()
        {
            var t = Open();
            Assert.Equal(ResultCode.NotYours, t.Manage(2, 10).Code);
            Assert.Equal(ResultCode.NotYours, t.Manage(1, 20).Code);
            Assert.False(t.S.CanManage(1, 20));
            Assert.Null(t.S.NextManageRequest());

            t.S.SetTakeover(1, 2, true);
            Assert.True(t.S.CanManage(1, 20));
            Assert.True(t.Manage(1, 20).Ok);
            var q = t.S.NextManageRequest();
            Assert.Equal(1, q.Seat);
            Assert.Equal(20u, q.HeroId);
            t.S.CompleteManage(true);

            // The guest coming back ends the takeover, same as for actions.
            Assert.True(t.Manage(2, 21).Ok);
            Assert.False(t.S.IsTakenOver(2));
            Assert.Equal(ResultCode.NotYours, t.Manage(1, 20).Code);
        }

        [Fact]
        public void Closed_management_refuses_with_the_stored_reason()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NothingToDecide, t.Manage(2, 20).Code); // never opened
            t.S.OpenManagement();
            t.S.CloseManagement("In a fight");
            var r = t.Manage(2, 20);
            Assert.Equal(ResultCode.NothingToDecide, r.Code);
            Assert.Equal("In a fight", r.Message);
            Assert.Null(t.S.NextManageRequest());
        }

        [Fact]
        public void Request_based_on_a_version_before_management_opened_is_stale()
        {
            var t = Open();
            ulong seen = t.S.Version;
            t.S.CloseManagement("In a fight");
            t.S.OpenManagement();
            Assert.True(t.S.ManageVersion > seen);
            var r = t.ManageReq(2, 20, ManageVerb.EquipSkill);
            r.BasedOnVersion = seen;
            Assert.Equal(ResultCode.Stale, t.S.Submit(r).Code);
            Assert.True(t.Manage(2, 20).Ok); // unrelated later changes do not make it stale
        }

        [Fact]
        public void Opening_twice_changes_nothing()
        {
            var t = Open();
            ulong v = t.S.Version, mv = t.S.ManageVersion;
            t.S.OpenManagement();
            Assert.Equal(v, t.S.Version);
            Assert.Equal(mv, t.S.ManageVersion);
        }

        [Fact]
        public void Malformed_requests_are_bad_requests_and_are_not_remembered()
        {
            var t = Open();
            var r = t.ManageReq(2, 20, ManageVerb.EquipSkill, "bad");
            r.SkillId = null;
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
            r.SkillId = "wicked_slice";
            var fixedUp = t.S.Submit(r);
            Assert.True(fixedUp.Ok);
            Assert.False(fixedUp.Duplicate);

            r = t.ManageReq(2, 20, ManageVerb.EquipItem); r.ItemKey = "";
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
            r = t.ManageReq(2, 20, ManageVerb.UnequipItem); r.SlotKind = "hat";
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
            r = t.ManageReq(2, 20, ManageVerb.EquipItem); r.Slot = -1;
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
            r = t.ManageReq(2, 20, (ManageVerb)99);
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
            // Bad shape wins even when management is closed.
            t.S.CloseManagement("In a fight");
            r = t.ManageReq(2, 20, ManageVerb.EquipSkill); r.SkillId = null;
            Assert.Equal(ResultCode.BadRequest, t.S.Submit(r).Code);
        }

        [Fact]
        public void Duplicate_id_returns_the_original_and_is_not_handed_out_twice()
        {
            var t = Open();
            var first = t.Manage(2, 20, ManageVerb.EquipSkill, "m-1");
            var again = t.Manage(2, 20, ManageVerb.EquipSkill, "m-1");
            Assert.True(first.Ok);
            Assert.True(again.Duplicate);
            Assert.Equal(first.Code, again.Code);
            Assert.Equal(first.Message, again.Message);
            Assert.Null(again.Instruction);

            Assert.NotNull(t.S.NextManageRequest());
            t.S.CompleteManage(true);
            Assert.Null(t.S.NextManageRequest());
        }

        [Fact]
        public void Failed_change_is_private_and_a_repeat_of_its_id_reports_Failed()
        {
            var t = Open();
            Assert.True(t.Manage(2, 20, ManageVerb.EquipItem, "m-1").Ok);
            t.S.NextManageRequest();
            ulong before = t.S.Version;
            int notices = t.S.GetViewFor(1).Notices.Count;
            t.S.CompleteManage(false, "The bag is full");

            Assert.True(t.S.Version > before);
            Assert.Equal(notices, t.S.GetViewFor(1).Notices.Count); // no public notice
            var again = t.Manage(2, 20, ManageVerb.EquipItem, "m-1");
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.Equal("The bag is full", again.Message);
            Assert.True(again.Duplicate);
            Assert.Null(t.S.NextManageRequest());
            // Same id from the other seat is a different action.
            Assert.True(t.Manage(1, 10, ManageVerb.EquipItem, "m-1").Ok);
        }

        [Fact]
        public void Queue_holds_sixteen_and_then_says_busy()
        {
            var t = Open();
            for (int i = 0; i < Session.MaxManageQueue; i++) Assert.True(t.Manage(2, 20).Ok);
            Assert.Equal(ResultCode.Busy, t.Manage(2, 20).Code);
            Assert.Equal(16, t.S.GetViewFor(2).Manage.QueuedCount);
            t.S.NextManageRequest(); // one in flight frees a place
            Assert.True(t.Manage(1, 10).Ok);
        }

        [Fact]
        public void No_changes_while_any_hero_action_is_open_or_in_flight()
        {
            var t = Open();
            t.S.OpenHeroAction(10, Table.Options());
            Assert.True(t.S.ManagementOpen); // the adapter decides when to close
            var r = t.Manage(2, 20);
            Assert.Equal(ResultCode.Busy, r.Code);
            Assert.Equal("Wait for the current turn to finish", r.Message);

            t.Skill(1, 10, "guard", null);
            Assert.Equal(ResultCode.Busy, t.Manage(2, 20).Code);
            t.S.CompleteHeroAction(true);
            Assert.True(t.Manage(2, 20).Ok);
        }

        [Fact]
        public void Hero_cannot_be_reassigned_while_a_change_for_it_is_queued_or_in_flight()
        {
            var t = Open();
            t.Manage(2, 20);
            Assert.Equal(ResultCode.Busy, t.S.AssignHero(1, 20, 1).Code);
            Assert.True(t.S.AssignHero(1, 21, 1).Ok); // other heroes are free
            t.S.NextManageRequest();
            Assert.Equal(ResultCode.Busy, t.S.AssignHero(1, 20, 1).Code);
            t.S.CompleteManage(true);
            Assert.True(t.S.AssignHero(1, 20, 1).Ok);
        }

        [Fact]
        public void Closing_drops_queued_changes_but_not_the_one_in_flight()
        {
            var t = Open();
            t.Manage(1, 10, ManageVerb.EquipSkill, "a");
            t.Manage(2, 20, ManageVerb.EquipSkill, "b");
            t.S.NextManageRequest();
            t.S.CloseManagement("In a fight");

            Assert.Null(t.S.NextManageRequest());
            var view = t.S.GetViewFor(1).Manage;
            Assert.NotNull(view.InFlight);
            Assert.Equal(0, view.QueuedCount);
            t.S.CompleteManage(true, "Ash changed a skill");
            Assert.Null(t.S.GetViewFor(1).Manage.InFlight);
            Assert.Null(t.S.NextManageRequest());

            // The dropped one never ran, and its sender can find that out.
            var dropped = t.Manage(2, 20, ManageVerb.EquipSkill, "b");
            Assert.Equal(ResultCode.Failed, dropped.Code);
            Assert.Equal("In a fight", dropped.Message);
            Assert.True(t.Manage(1, 10, ManageVerb.EquipSkill, "a").Ok);
        }

        [Fact]
        public void Seat_going_away_keeps_its_queued_changes()
        {
            var t = Open();
            t.Manage(2, 20);
            t.Manage(2, 21);
            t.S.MarkAway(2);
            Assert.Equal(SeatState.Away, t.S.StateOf(2));
            Assert.Equal(20u, t.S.NextManageRequest().HeroId);
            t.S.CompleteManage(true);
            Assert.Equal(21u, t.S.NextManageRequest().HeroId);
        }

        [Fact]
        public void View_shows_state_reason_progress_and_whose_heroes_you_may_change()
        {
            var t = new Table();
            var closed = t.S.GetViewFor(2).Manage;
            Assert.False(closed.Open);
            Assert.Null(closed.InFlight);

            t.S.OpenManagement();
            t.Manage(2, 20, ManageVerb.UnequipItem);
            t.Manage(1, 10);
            t.S.NextManageRequest();

            var guest = t.S.GetViewFor(2).Manage;
            Assert.True(guest.Open);
            Assert.Equal(t.S.ManageVersion, guest.Version);
            Assert.Null(guest.Why);
            Assert.Equal(1, guest.QueuedCount);
            Assert.Equal(2, guest.InFlight.Seat);
            Assert.Equal(20u, guest.InFlight.HeroId);
            Assert.Equal(ManageVerb.UnequipItem, guest.InFlight.Verb);
            Assert.Equal(new uint[] { 20, 21 }, guest.YouMayManage.ToArray());
            Assert.Equal(new uint[] { 10, 11 }, t.S.GetViewFor(1).Manage.YouMayManage.ToArray());

            t.S.SetTakeover(1, 2, true);
            Assert.Equal(new uint[] { 10, 11, 20, 21 }, t.S.GetViewFor(1).Manage.YouMayManage.ToArray());
            Assert.Empty(t.S.GetViewFor(4).Manage.YouMayManage); // not seated

            ulong v = t.S.Version;
            t.S.CloseManagement("In a fight");
            Assert.True(t.S.Version > v);
            var after = t.S.GetViewFor(2).Manage;
            Assert.False(after.Open);
            Assert.Equal("In a fight", after.Why);
            Assert.Equal(0, after.QueuedCount);
        }
    }
}
