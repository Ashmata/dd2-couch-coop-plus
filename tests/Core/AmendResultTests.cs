using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    /// <summary>A repeated actionId reports what finally happened, not just that the request was accepted.</summary>
    public class AmendResultTests
    {
        [Fact]
        public void Refused_hero_action_makes_a_repeat_of_its_id_report_Failed()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            Assert.True(t.Skill(2, 20, "smite", 101, "tap-1").Ok);
            t.S.CompleteHeroAction(false, "The game refused that order");

            var again = t.Skill(2, 20, "smite", 101, "tap-1");
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.Equal("The game refused that order", again.Message);
            Assert.True(again.Duplicate);
            Assert.Null(again.Instruction);

            // The decision is open again; a fresh id goes through, and success leaves it Ok.
            var retry = t.Skill(2, 20, "guard", null, "tap-2");
            Assert.NotNull(retry.Instruction);
            t.S.CompleteHeroAction(true);
            Assert.Equal(ResultCode.Ok, t.Skill(2, 20, "guard", null, "tap-2").Code);
            Assert.Equal(ResultCode.Failed, t.Skill(2, 20, "smite", 101, "tap-1").Code);
        }

        [Fact]
        public void Refused_hero_action_without_a_message_still_gets_a_sentence()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            t.Skill(2, 20, "smite", 101, "tap-1");
            t.S.CompleteHeroAction(false);
            var again = t.Skill(2, 20, "smite", 101, "tap-1");
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.False(string.IsNullOrEmpty(again.Message));
        }

        [Fact]
        public void Failed_purchase_makes_a_repeat_of_its_id_report_Failed()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            var good = t.Req(1, ActionKind.PurseRequest, "buy-ok");
            good.PurseKind = "buy"; good.ItemKey = "bandage";
            var bad = t.Req(2, ActionKind.PurseRequest, "buy-1");
            bad.PurseKind = "buy"; bad.ItemKey = "laudanum"; bad.Cost = 40; bad.Currency = "relics";
            Assert.True(t.S.Submit(good).Ok);
            Assert.True(t.S.Submit(bad).Ok);

            t.S.NextPurseRequest();
            t.S.CompletePurse(true);
            t.S.NextPurseRequest();
            t.S.CompletePurse(false, "not enough relics");

            Assert.Equal(ResultCode.Ok, t.S.Submit(good).Code);
            var again = t.S.Submit(bad);
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.Equal("not enough relics", again.Message);
            Assert.True(again.Duplicate);
            Assert.Null(t.S.NextPurseRequest());
        }

        [Fact]
        public void Purchase_dropped_by_closing_the_shop_reports_Failed_on_repeat()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            var r = t.Req(2, ActionKind.PurseRequest, "buy-1");
            r.PurseKind = "buy"; r.ItemKey = "laudanum";
            Assert.True(t.S.Submit(r).Ok);
            t.S.ClosePurse();
            Assert.Equal(ResultCode.Failed, t.S.Submit(r).Code);
        }

        [Fact]
        public void Failed_accepted_suggestion_is_reported_to_the_guest_who_suggested_it()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            t.S.SetSpendingMode(1, SpendingMode.HostOnly);
            var r = t.Req(2, ActionKind.PurseRequest, "sug-1");
            r.PurseKind = "buy"; r.ItemKey = "laudanum";
            Assert.True(t.S.Submit(r).Ok);
            t.S.AcceptSuggestion(1, t.S.GetViewFor(1).Suggestions[0].Id);
            t.S.NextPurseRequest();
            t.S.CompletePurse(false, "sold out");
            var again = t.S.Submit(r);
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.Equal("sold out", again.Message);
        }

        [Fact]
        public void AmendResult_only_touches_ids_the_seat_actually_sent()
        {
            var t = new Table();
            t.S.OpenHeroAction(20, Table.Options());
            t.Skill(2, 20, "smite", 101, "tap-1");
            Assert.False(t.S.AmendResult(2, "never-sent", ResultCode.Failed, "x"));
            Assert.False(t.S.AmendResult(1, "tap-1", ResultCode.Failed, "x")); // other seat
            Assert.False(t.S.AmendResult(9, "tap-1", ResultCode.Failed, "x"));
            Assert.True(t.S.AmendResult(2, "tap-1", ResultCode.Failed, "It fizzled"));
            var again = t.Skill(2, 20, "smite", 101, "tap-1");
            Assert.Equal(ResultCode.Failed, again.Code);
            Assert.Equal("It fizzled", again.Message);
        }
    }
}
