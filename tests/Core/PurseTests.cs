using System.Linq;
using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class PurseTests
    {
        [Fact]
        public void Two_simultaneous_requests_are_handed_out_strictly_one_at_a_time_in_order()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            Assert.True(t.Buy(2, "laudanum", 40).Ok);
            Assert.True(t.Buy(1, "bandage", 40).Ok);

            var first = t.S.NextPurseRequest();
            Assert.Equal("laudanum", first.ItemKey);
            Assert.Equal(2, first.Seat);
            Assert.Null(t.S.NextPurseRequest()); // second waits for the first to finish
            Assert.Null(t.S.NextPurseRequest());

            var view = t.S.GetViewFor(1).Purse;
            Assert.Equal("laudanum", view.InFlight.ItemKey);
            Assert.Equal(new[] { "bandage" }, view.Queued.Select(q => q.ItemKey).ToArray());

            t.S.CompletePurse(true);
            var second = t.S.NextPurseRequest();
            Assert.Equal("bandage", second.ItemKey);
            t.S.CompletePurse(false, "not enough relics");
            Assert.Null(t.S.NextPurseRequest());

            var notices = t.S.GetViewFor(2).Notices.Select(n => n.Text).ToList();
            Assert.Contains("Quinn: buy laudanum (40 relics)", notices);
            Assert.Contains("Ash: buy bandage failed - not enough relics", notices);
        }

        [Fact]
        public void Duplicate_purchase_tap_queues_only_once()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            var r = t.Req(2, ActionKind.PurseRequest, "buy-1");
            r.PurseKind = "buy"; r.ItemKey = "laudanum"; r.Cost = 40; r.Currency = "relics";
            Assert.True(t.S.Submit(r).Ok);
            Assert.True(t.S.Submit(r).Duplicate);
            Assert.NotNull(t.S.NextPurseRequest());
            t.S.CompletePurse(true);
            Assert.Null(t.S.NextPurseRequest());
        }

        [Fact]
        public void HostOnly_turns_guest_request_into_a_suggestion()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            Assert.Equal(ResultCode.NotYours, t.S.SetSpendingMode(2, SpendingMode.HostOnly).Code);
            Assert.True(t.S.SetSpendingMode(1, SpendingMode.HostOnly).Ok);

            Assert.True(t.Buy(2, "laudanum").Ok);
            Assert.True(t.Buy(2, "bandage").Ok);
            Assert.Null(t.S.NextPurseRequest()); // nothing is bought on a guest's say-so

            Assert.Empty(t.S.GetViewFor(2).Suggestions); // host only
            Assert.False(t.S.GetViewFor(2).Purse.YouMayBuy);
            var suggestions = t.S.GetViewFor(1).Suggestions;
            Assert.Equal(2, suggestions.Count);

            Assert.Equal(ResultCode.NotYours, t.S.AcceptSuggestion(2, suggestions[0].Id).Code);
            Assert.True(t.S.AcceptSuggestion(1, suggestions[0].Id).Ok);
            Assert.True(t.S.DismissSuggestion(1, suggestions[1].Id).Ok);
            Assert.Equal(ResultCode.NothingToDecide, t.S.AcceptSuggestion(1, suggestions[0].Id).Code);

            var q = t.S.NextPurseRequest();
            Assert.Equal(1, q.Seat);
            Assert.Equal(2, q.SuggestedBySeat);
            Assert.Equal("laudanum", q.ItemKey);
            Assert.Empty(t.S.GetViewFor(1).Suggestions);

            Assert.True(t.Buy(1, "torch").Ok); // host buys directly
            t.S.CompletePurse(true);
            Assert.Equal("torch", t.S.NextPurseRequest().ItemKey);
        }

        [Fact]
        public void Requests_need_an_open_purse_and_a_current_version()
        {
            var t = new Table();
            Assert.Equal(ResultCode.NothingToDecide, t.Buy(2, "laudanum").Code);
            t.S.OpenPurse("shop");
            ulong seen = t.S.Version;
            t.S.ClosePurse();
            t.S.OpenPurse("hospital");
            var r = t.Req(2, ActionKind.PurseRequest);
            r.PurseKind = "buy"; r.ItemKey = "laudanum"; r.BasedOnVersion = seen;
            Assert.Equal(ResultCode.Stale, t.S.Submit(r).Code);
            Assert.Equal(ResultCode.InvalidOption, t.Buy(2, "laudanum", -5).Code);
            Assert.Equal(ResultCode.InvalidOption, t.Buy(2, "").Code);
        }

        [Fact]
        public void Closing_the_purse_drops_waiting_requests_but_not_the_one_in_flight()
        {
            var t = new Table();
            t.S.OpenPurse("shop");
            t.Buy(1, "a"); t.Buy(2, "b");
            t.S.NextPurseRequest();
            t.S.ClosePurse();
            Assert.Null(t.S.NextPurseRequest());
            Assert.NotNull(t.S.GetViewFor(1).Purse.InFlight);
            t.S.CompletePurse(true);
            Assert.Null(t.S.GetViewFor(1).Purse.InFlight);
            Assert.Null(t.S.NextPurseRequest());
        }
    }
}
