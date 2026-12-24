using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Testing;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class InnFeedTests
    {
        private readonly ScriptedInn _game = new ScriptedInn { At = "inn" };
        private readonly Session _session = new Session(new FakeRandom(), new FakeClock());
        private readonly InnFeed _feed;
        private readonly Queue<int> _dice = new Queue<int>(new[] { 7, 7, 15 });
        private long _now;

        public InnFeedTests()
        {
            _session.CreateHostSeat("Ash");
            var j = _session.ApproveSeat(1, _session.RequestJoin(_session.SessionToken, "Max").PendingId);
            _session.Reconnect(j.Token);
            _feed = new InnFeed(_game, _session, () => _dice.Count > 0 ? _dice.Dequeue() : 1 + _dice.Count);
            Step();
        }

        private void Step(int n = 1) { while (n-- > 0) { _now += 1000; _feed.Update(_now, null); } }

        private string Ask(int seat, string verb, string offer = "", string hero = "0", string skill = "")
        {
            string answer = _feed.Handle(seat, new Dictionary<string, string> { ["verb"] = verb, ["offer"] = offer, ["hero"] = hero, ["skill"] = skill });
            Step();
            return answer;
        }

        private string Vote(int seat)
        {
            InnFeed.CartView c = _feed.Cart();
            string answer = _feed.Handle(seat, new Dictionary<string, string> { ["verb"] = "vote", ["cart"] = (c == null ? 0 : c.Stamp).ToString() });
            Step();
            return answer;
        }

        /// <summary>Ash plays 1 and 2, Max 3 and 4; Max's 4 has died, and two heroes are in reserve.</summary>
        private void MaxLostAHero()
        {
            _session.AssignHero(1, 3, 2);
            _session.AssignHero(1, 4, 2);
            _session.NoteParty(new uint[] { 1, 2, 3, 4 });
            _session.NoteParty(new uint[] { 1, 2, 3 });
            _game.Places = 1;
            _game.Reserve.Add(new InnRecruit { Id = 50, DataId = "vestal", Name = "Junia", ClassName = "Vestal" });
            _game.Reserve.Add(new InnRecruit { Id = 51, DataId = "leper", Name = "Baldwin", ClassName = "Leper" });
            Step();
        }

        [Fact]
        public void Whoever_lost_a_hero_picks_the_new_one_and_plays_them()
        {
            Assert.Contains("\"pickers\":[]", _feed.Json);
            MaxLostAHero();
            Assert.Contains("\"pickers\":[2]", _feed.Json);
            Assert.Contains("\"name\":\"Junia\",\"cls\":\"Vestal\"", _feed.Json);
            string about = _feed.Handle(1, new Dictionary<string, string> { ["verb"] = "about", ["hero"] = "50" });
            Assert.Contains("\"type\":\"heroinfo\",\"id\":50", about);
            Assert.Contains("\"name\":\"Wanderer\"", about);
            Assert.Contains("not free", Ask(2, "recruit", hero: "99"));
            Assert.Contains("\"ok\":true", Ask(2, "recruit", hero: "50"));
            Assert.Contains("recruit 50", _game.Bought);
            Assert.Equal(2, _session.OwnerOf(50));
            Assert.Equal("Max chose Junia (Vestal)", _session.GetViewFor(1).Notices[^1].Text);
            Assert.Contains("\"pickers\":[]", _feed.Json);
            Assert.Contains("\"recruits\":[]", _feed.Json);
            _session.NoteParty(new uint[] { 1, 2, 3, 50 });
            Assert.Equal(2, _session.OwnerOf(50));
        }

        [Fact]
        public void Everyone_sees_the_places_others_suggest_and_the_host_fills_any_of_them()
        {
            var j = _session.ApproveSeat(1, _session.RequestJoin(_session.SessionToken, "Dana").PendingId);
            _session.Reconnect(j.Token);
            MaxLostAHero();
            Assert.Contains("for Max to fill", Ask(3, "recruit", hero: "50"));
            Assert.Contains("\"ok\":true", Ask(3, "suggest", hero: "50"));
            Assert.Equal("Dana would like Junia (Vestal) to join", _session.GetViewFor(1).Notices[^1].Text);
            Assert.Contains("One moment", Ask(3, "suggest", hero: "51"));
            Ask(1, "recruit", hero: "50");                      // no name given: it is still Max's place
            Assert.Equal(2, _session.OwnerOf(50));
            Assert.Equal("Ash chose Junia (Vestal) for Max", _session.GetViewFor(1).Notices[^1].Text);
        }

        [Fact]
        public void Places_that_were_empty_before_the_game_started_are_open_to_every_player()
        {
            _session.NoteParty(new uint[] { 1, 2 });
            _game.Places = 2;
            _game.Reserve.Add(new InnRecruit { Id = 50, DataId = "vestal", Name = "Junia", ClassName = "Vestal" });
            _game.Reserve.Add(new InnRecruit { Id = 51, DataId = "leper", Name = "Baldwin", ClassName = "Leper" });
            var log = new List<string>();
            _feed.Log = log.Add;
            Step(2);
            Assert.Contains("\"pickers\":[0,0]", _feed.Json);
            Assert.Equal("party places: 2 empty, chosen by anyone, anyone, 2 heroes can join", Assert.Single(log));
            Assert.Contains("\"ok\":true", Ask(2, "recruit", hero: "50"));
            Assert.Equal(2, _session.OwnerOf(50));
            _feed.Handle(1, new Dictionary<string, string> { ["verb"] = "recruit", ["hero"] = "51", ["seat"] = "2" });
            Assert.Equal(2, _session.OwnerOf(51));              // the host gave the last one to Max as well
        }

        [Fact]
        public void A_choice_waits_for_the_games_own_screen_and_a_second_tap_changes_nothing()
        {
            MaxLostAHero();
            _game.Covered = 2;
            Assert.Contains("\"ok\":true", _feed.Handle(2, new Dictionary<string, string> { ["verb"] = "recruit", ["hero"] = "50" }));
            Assert.Contains("\"ok\":true", _feed.Handle(2, new Dictionary<string, string> { ["verb"] = "recruit", ["hero"] = "50" }));
            Assert.Contains("One moment", _feed.Handle(2, new Dictionary<string, string> { ["verb"] = "recruit", ["hero"] = "51" }));
            string problem;
            Assert.False(_feed.Clear(out problem));             // the party cannot leave half way
            Step(3);
            Assert.Equal(2, _session.OwnerOf(50));
            Assert.Single(_game.Bought.FindAll(x => x.StartsWith("recruit")));
        }

        [Fact]
        public void A_choice_that_never_opens_says_where_to_do_it()
        {
            MaxLostAHero();
            _game.Covered = 1000;
            Ask(2, "recruit", hero: "50");
            Step(InnFeed.RestWaitMs / 1000 + 1);
            Assert.Contains("Junia did not join: the choice did not open. Choose the new hero on the Shared Screen", _session.GetViewFor(1).Notices[^1].Text);
            Assert.Contains("\"pickers\":[2]", _feed.Json);
        }

        [Fact]
        public void The_host_picks_for_a_player_who_is_away()
        {
            MaxLostAHero();
            _session.MarkAway(2);
            Step();
            Assert.Contains("\"pickers\":[1]", _feed.Json);
            Ask(1, "recruit", hero: "51");
            Assert.Equal(1, _session.OwnerOf(51));
        }

        [Fact]
        public void Shop_offers_carry_their_item_id_for_the_wishlist()
        {
            string json = _feed.Json;
            Assert.Contains("\"id\":\"shop:1:ring\"", json);
            Assert.Contains("\"itemId\":\"ring\"", json);
            Assert.Contains("\"itemId\":\"salve\"", json);
            int repair = json.IndexOf("\"id\":\"repair:wheels\"");
            Assert.True(repair > 0);
            Assert.DoesNotContain("\"itemId\"", json.Substring(repair, json.IndexOf('}', repair) - repair));   // a repair is no item
        }

        [Fact]
        public void Points_are_split_and_dice_decide_the_odd_point()
        {
            Assert.NotNull(_feed.Dice);
            Assert.Equal(2, _feed.Dice.WinnerSeat);      // 7 (a 7 rolled again) against 15
            Assert.True(_feed.Dice.Waiting);
            Assert.Equal(1, _feed.PointsOf(1));
            Assert.Equal(1, _feed.PointsOf(2));          // not given away before someone rolls
            Assert.Contains("\"roll\":true", _feed.Json);
            Assert.True(_feed.RollNow(_now));
            Assert.False(_feed.RollNow(_now));
            Step(8);
            Assert.Null(_feed.Dice);
            Assert.Equal(1, _feed.PointsOf(1));
            Assert.Equal(2, _feed.PointsOf(2));
        }

        [Fact]
        public void Both_fill_one_cart_and_both_vote_to_check_out()
        {
            Ask(2, "add", "shop:0:salve");
            Ask(1, "add", "shop:0:salve");
            Ask(1, "add", "repair:wheels");
            Assert.Equal("22 Relics", _feed.Cart().Total);
            Assert.Equal(19, _feed.Cart().Left.Find(p => p.Kind != "mastery").N);
            Assert.Equal(3, _feed.Cart().Left.Find(p => p.Kind == "mastery").N);
            Assert.Contains("\"ok\":true", Vote(2));
            Step(3);
            Assert.Empty(_game.Bought);
            Assert.Equal("Max wants to check out", _feed.Cart().Status);
            Vote(1);
            Step(5);
            Assert.Equal(new[] { "repair:wheels", "shop:0:salve", "shop:0:salve" }, _game.Bought);
            Assert.Equal(19, _game.Relics);
            Assert.Empty(_feed.Cart().Lines); // it stays on the Shared Screen, empty
        }

        [Fact]
        public void A_change_to_the_cart_starts_the_vote_again()
        {
            Ask(1, "add", "shop:0:salve");
            int seen = _feed.Cart().Stamp;
            Vote(2);
            Ask(1, "add", "repair:wheels");
            Assert.False(_feed.Cart().AnyVote);
            Assert.Contains("just changed", _feed.Vote(1, seen));
            Vote(1);
            _feed.KeepShopping(2);
            Assert.False(_feed.Cart().AnyVote);
            Step(3);
            Assert.Empty(_game.Bought);
        }

        [Fact]
        public void A_cart_that_costs_too_much_cannot_be_checked_out()
        {
            Ask(1, "add", "shop:1:ring");
            Assert.Contains("all there is", Ask(1, "add", "shop:1:ring"));
            Ask(2, "add", "shop:0:salve"); Ask(2, "add", "shop:0:salve");
            Assert.Contains("5 Relics short", Vote(2));
            Ask(1, "take", "shop:0:salve");
            Assert.Contains("\"ok\":true", Vote(2));
        }

        [Fact]
        public void The_hosts_click_on_the_shelf_fills_the_cart_unless_the_host_is_alone()
        {
            Assert.True(_feed.ShelfClick("shop:1:ring"));
            Assert.Single(_feed.Cart().Lines);
            _session.SetTakeover(1, 2, true);
            Assert.False(_feed.ShelfClick("shop:0:salve"));
        }

        [Fact]
        public void If_the_other_voter_drops_out_the_vote_that_is_in_is_enough()
        {
            Ask(1, "add", "repair:wheels");
            Vote(1);
            Assert.Empty(_game.Bought);
            _session.SetTakeover(1, 2, true);
            Step(4);
            Assert.Single(_game.Bought);
        }

        [Fact]
        public void Points_work_on_any_hero_but_only_your_own_points()
        {
            _feed.RollNow(_now); Step(8);
            Assert.Contains("\"ok\":true", Ask(1, "master", hero: "102", skill: "slice"));
            Assert.Contains("\"ok\":false", Ask(1, "master", hero: "101", skill: "slice"));
            Assert.Equal(2, _feed.PointsOf(2));
            Assert.Equal(2, _game.Points);
        }

        [Fact]
        public void A_point_the_host_takes_off_again_is_still_the_hosts()
        {
            _feed.RollNow(_now); Step(8);
            _game.Points--; Step();
            Assert.Equal(0, _feed.PointsOf(1));
            _game.Points++; Step();
            Assert.Equal(1, _feed.PointsOf(1));
            Assert.Equal(2, _feed.PointsOf(2));
        }

        [Fact]
        public void A_road_shop_closes_only_when_everyone_is_done()
        {
            _game.At = null; Step();
            _game.At = "shop"; Step();
            Assert.False(_feed.HostLeaves());
            Step();
            Assert.Equal(0, _game.Left);
            Assert.Equal("Still shopping: Max", _feed.Waiting);
            Ask(2, "done");
            Step();
            Assert.Equal(1, _game.Left);
        }

        [Fact]
        public void A_new_player_in_a_seat_is_not_done_shopping_because_the_last_one_was()
        {
            _game.At = null; Step();
            _game.At = "shop"; Step();
            Ask(2, "done"); Step();
            _session.FreeSeat(1, 2); Step();
            _session.ApproveSeat(1, _session.RequestJoin(_session.SessionToken, "New").PendingId); Step();
            Assert.False(_feed.HostLeaves());
            Step(5);
            Assert.Equal(0, _game.Left);
        }

        [Fact]
        public void A_road_shop_waits_for_a_player_who_dropped_off_and_for_the_host()
        {
            _game.At = null; Step();
            _game.At = "shop"; Step();
            Ask(2, "done");
            Step(20);
            Assert.Equal(0, _game.Left);                         // the host is still shopping
            _session.MarkAway(2);
            Ask(2, "done"); Step();                              // Max takes it back, then drops off
            Assert.False(_feed.HostLeaves());
            Step(600);
            Assert.Equal(0, _game.Left);
            Assert.Equal("Still shopping: Max (away)", _feed.Waiting);
            Assert.Equal("The shop waits for Max, who is away. Play for Them or Remove lets the others go on.", _feed.AwayLine(false));
            _session.SetTakeover(1, 2, true);
            Step();
            Assert.Equal(1, _game.Left);
        }

        [Fact]
        public void A_treatment_goes_through_the_cart_and_names_its_hero()
        {
            _game.At = "hospital"; Step();
            Ask(1, "add", "heal:101");
            Assert.Equal("Heal (Odile)", _feed.Label(_feed.Cart().Lines[0].Offer));
            Vote(1); Vote(2);
            Step(3);
            Assert.Equal(new[] { "heal:101" }, _game.Bought);
        }

        [Fact]
        public void An_inn_item_needs_the_right_number_of_heroes_and_a_double_tap_uses_one()
        {
            var m = new Dictionary<string, string> { ["verb"] = "rest", ["offer"] = "4:lute", ["heroes"] = "101" };
            Assert.Contains("Pick 2 heroes", _feed.Handle(2, m));
            m["heroes"] = "101 102";
            Assert.Contains("\"ok\":true", _feed.Handle(2, m));
            Assert.Contains("\"ok\":false", _feed.Handle(2, m));
            Assert.Equal(1, _game.Songs);
        }

        [Fact]
        public void An_inn_item_waits_by_itself_while_the_shared_screen_is_cleared()
        {
            int songs = _game.Songs;
            _game.Covered = 3;
            var m = new Dictionary<string, string> { ["verb"] = "rest", ["offer"] = "4:lute", ["heroes"] = "101 102" };
            Assert.Contains("\"ok\":true", _feed.Handle(2, m));
            Assert.Contains("\"ok\":true", _feed.Handle(2, m)); // a second tap is the same use
            Assert.Contains("One moment", _feed.Handle(1, m));
            Assert.Equal(songs, _game.Songs);
            Step(6);
            Assert.Equal(songs - 1, _game.Songs);
        }

        [Fact]
        public void An_inn_item_that_cannot_be_used_is_given_up_with_nothing_spent()
        {
            int songs = _game.Songs;
            _game.Covered = 1000;
            var m = new Dictionary<string, string> { ["verb"] = "rest", ["offer"] = "4:lute", ["heroes"] = "101 102" };
            _feed.Handle(2, m);
            Step(60);
            _game.Covered = 0;
            Step(6);
            Assert.Equal(songs, _game.Songs);
        }

        [Fact]
        public void Someone_the_host_plays_for_does_not_keep_the_shop_open()
        {
            _game.At = "shop"; Step();
            _session.SetTakeover(1, 2, true);
            Assert.True(_feed.HostLeaves());
        }

        [Fact]
        public void A_shop_item_with_no_buy_cost_is_free_and_anything_paid_otherwise_is_left_out()
        {
            Assert.Equal(InnFeed.ShopPrice.Free, InnFeed.PriceKind(false, false, false));      // a pet: the game data has no m_buyCostId
            Assert.Equal(InnFeed.ShopPrice.Items, InnFeed.PriceKind(true, false, false));
            Assert.Equal(InnFeed.ShopPrice.Unsupported, InnFeed.PriceKind(true, true, false));
            Assert.Equal(InnFeed.ShopPrice.Unsupported, InnFeed.PriceKind(false, false, true));
        }

        [Fact]
        public void A_pet_in_the_shop_reaches_the_phones_as_free_and_can_be_checked_out()
        {
            _game.Pet = true;
            Step();
            string json = _feed.Json;
            int pet = json.IndexOf("\"id\":\"shop:2:pet_dog\"");
            Assert.True(pet > 0, json);
            string offer = json.Substring(pet, json.IndexOf('}', pet) - pet);
            Assert.Contains("\"sort\":\"pet\"", offer);
            Assert.Contains("\"cost\":0", offer);
            Assert.Contains("\"cur\":\"free\"", offer);
            Assert.DoesNotContain("\"id\":\"free\"", json);              // no purse for 'free'
            Ask(1, "add", "shop:2:pet_dog");
            Ask(2, "add", "shop:0:salve");
            Assert.Equal("8 Relics", _feed.Cart().Total);                // the pet adds nothing to the total
            Assert.Null(_feed.Cart().Short);
            Assert.DoesNotContain(_feed.Cart().Left, p => p.Kind == "" && p.N == 0);
            Vote(1); Vote(2);
            Step(5);
            Assert.Contains("shop:2:pet_dog", _game.Bought);
            Assert.Equal(33, _game.Relics);
            Assert.DoesNotContain("shop:2:pet_dog", _feed.Json);         // sold out
        }
    }
}
