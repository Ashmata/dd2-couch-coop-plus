using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Testing;
using Dd2CouchCoopPlus.Plugin.Icons;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class CampFeedTests
    {
        private readonly ScriptedCamp _game = new ScriptedCamp();
        private readonly Session _session;
        private readonly CampFeed _feed;
        private long _now;

        public CampFeedTests()
        {
            _session = new Session(new FakeRandom(), new FakeClock());
            _session.CreateHostSeat("Ash");
            foreach (string name in new[] { "Max", "Sam" }) _session.ApproveSeat(1, _session.RequestJoin(_session.SessionToken, name).PendingId);
            _feed = new CampFeed(_game, _session, null);
        }

        private void Open(string screen) { _game.Now = screen; Step(); }
        private void Step() { _now += 2000; _feed.Update(_now, null); }

        private string Ask(int seat, string verb, params string[] kv)
        {
            var m = new Dictionary<string, string> { ["verb"] = verb };
            for (int i = 0; i < kv.Length; i += 2) m[kv[i]] = kv[i + 1];
            string answer = _feed.Handle(seat, m, null);
            Step();
            return answer;
        }

        [Fact]
        public void The_party_sets_out_when_everyone_is_ready_and_a_change_asks_again()
        {
            Open("heroSelect");
            Assert.Contains("Fill all four", Ask(2, "ready", "on", "true"));
            for (int i = 0; i < 4; i++) _game.Pick.Slots[i] = (uint)(501 + i);
            Step();
            Ask(2, "ready", "on", "true");
            Assert.False(_feed.EmbarkPressed());              // the host's Embark on the PC is the host's Ready
            Assert.Equal("2 of 3 Ready to Embark. Waiting for Sam", _feed.Waiting);
            _game.Pick.Slots[0] = 505;                        // another hero: everyone is asked again
            Ask(3, "ready", "on", "true");
            Assert.DoesNotContain("embark", _game.Calls);
            Ask(2, "ready", "on", "true");
            Ask(2, "ready", "on", "false");
            Assert.False(_feed.EmbarkPressed());
            Assert.DoesNotContain("embark", _game.Calls);
            Ask(2, "ready", "on", "true");
            Assert.Equal(1, _game.Calls.Count(c => c == "embark"));
        }

        [Fact]
        public void The_Altar_is_left_when_everyone_has_pressed_Embark()
        {
            Open("altar");
            Assert.Null(_feed.Waiting);
            Assert.Equal("0 of 3 Ready to Embark", _feed.AltarWaiting);
            Ask(2, "ready", "on", "true");
            Assert.False(_feed.EmbarkPressed());
            Assert.Equal("2 of 3 Ready to Embark. Waiting for Sam", _feed.AltarWaiting);
            Step();
            Assert.Contains("\"wait\":[3],\"in\":2", _feed.Json);
            _game.Refuse = "A reward is being shown on the Shared Screen";
            Assert.Contains("A reward", Ask(3, "ready", "on", "true"));
            Assert.Equal("2 of 3 Ready to Embark. Waiting for Sam", _feed.AltarWaiting); // the others need not press again
            _game.Refuse = null;
            Ask(3, "ready", "on", "true");
            Assert.Equal(1, _game.Calls.Count(c => c == "embark"));
            Assert.Null(_feed.AltarWaiting);
            Assert.True(_feed.EmbarkPressed()); // already leaving: the game decides
        }

        // 2026-12-23: choosing heroes and the Altar wait for a player whose phone dropped off, like a vote.
        [Theory]
        [InlineData("heroSelect", true)]
        [InlineData("heroSelect", false)]
        [InlineData("altar", true)]
        [InlineData("altar", false)]
        public void An_away_player_is_waited_for_until_the_host_plays_for_them_or_removes_them(string screen, bool remove)
        {
            Open(screen);
            for (int i = 0; i < 4; i++) _game.Pick.Slots[i] = (uint)(501 + i);
            for (int i = 0; i < 4; i++) _feed.CycleSlot(0);     // place 1 back with who had it: nothing changes
            Step();
            _session.MarkAway(3);
            Assert.Null(_feed.AwayLine(false));                 // nobody is ready, so nobody is held up yet
            Ask(2, "ready", "on", "true");
            Assert.False(_feed.EmbarkPressed());
            for (int i = 0; i < 300; i++) Step();               // ten minutes
            Assert.DoesNotContain("embark", _game.Calls);
            Assert.Equal("2 of 3 Ready to Embark. Waiting for Sam (away)", screen == "altar" ? _feed.AltarWaiting : _feed.Waiting);
            Assert.Equal("The party waits for Sam, who is away. Play for Them or Remove lets the others go on.", _feed.AwayLine(false));
            if (remove) _session.FreeSeat(1, 3); else _session.SetTakeover(1, 3, true);
            Step();
            if (remove && screen == "heroSelect")               // Sam's place went to the host: another party, so everyone is asked again
            {
                Assert.DoesNotContain("embark", _game.Calls);
                Ask(2, "ready", "on", "true");
                _feed.EmbarkPressed();
            }
            Step();
            Assert.Equal(1, _game.Calls.Count(c => c == "embark"));
        }

        [Fact]
        public void An_away_players_empty_place_says_who_is_waited_for()
        {
            Open("heroSelect");
            for (int i = 0; i < 4; i++) _game.Pick.Slots[i] = 0u;
            Step();
            Assert.Null(_feed.AwayLine(false));
            _session.MarkAway(3);
            Assert.Contains("The party waits for Sam, who is away.", _feed.AwayLine(false));
            _session.SetTakeover(1, 3, true);
            Step();
            Assert.Null(_feed.AwayLine(false));
        }

        [Fact]
        public void Removing_a_player_on_hero_selection_never_sets_out_by_itself()
        {
            Open("heroSelect");
            for (int i = 0; i < 4; i++) _game.Pick.Slots[i] = (uint)(501 + i);
            Step();
            Ask(2, "ready", "on", "true");
            _feed.EmbarkPressed();
            Step();
            _session.MarkAway(3);
            _session.FreeSeat(1, 3);
            Step(); Step();
            Ask(2, "ready", "on", "true");                      // the host has not said so for the new party
            Step();
            Assert.DoesNotContain("embark", _game.Calls);
        }

        [Fact]
        public void Letting_go_of_an_away_player_does_not_set_out_while_someone_else_is_not_ready()
        {
            Open("altar");
            _session.MarkAway(3);
            Ask(2, "ready", "on", "true");
            _session.SetTakeover(1, 3, true);
            Step(); Step();
            Assert.DoesNotContain("embark", _game.Calls);       // the host has not said so
            _feed.EmbarkPressed();
            Assert.Equal(1, _game.Calls.Count(c => c == "embark"));
        }

        [Fact]
        public void Embark_closes_a_reward_card_first_and_stops_if_someone_is_not_ready()
        {
            Open("altar");
            Ask(1, "ready", "on", "true");
            Ask(2, "ready", "on", "true");
            _game.Reward = 3;
            Ask(3, "ready", "on", "true");                    // the press and one look: still closing
            Assert.DoesNotContain("embark", _game.Calls);
            Ask(2, "ready", "on", "false");
            _game.Reward = 0;
            Step();
            Assert.DoesNotContain("embark", _game.Calls);     // Max changed their mind meanwhile
            _game.Reward = 2;
            Ask(2, "ready", "on", "true");
            Step();
            Assert.Equal(1, _game.Calls.Count(c => c == "embark"));
        }

        [Fact]
        public void A_reward_card_that_never_closes_gives_up_and_only_the_last_player_presses_again()
        {
            Open("altar");
            Ask(1, "ready", "on", "true");
            Ask(2, "ready", "on", "true");
            _game.Reward = 1000;
            _game.Refuse = "A reward is being shown on the Shared Screen";
            Ask(3, "ready", "on", "true");
            for (int i = 0; i < 6; i++) Step();
            Assert.Equal("2 of 3 Ready to Embark. Waiting for Sam", _feed.AltarWaiting);
        }

        private sealed class Pictures : IIconIndex
        {
            public readonly HashSet<string> All = new HashSet<string>();
            public bool Has(string key) { return All.Contains(key); }
            public int Revision { get { return All.Count; } }
        }

        [Fact]
        public void A_hero_moves_between_own_places_only_and_late_pictures_are_sent_again()
        {
            Open("heroSelect");                               // places 1 and 2: Ash, 3: Max, 4: Sam
            _feed.CycleSlot(1);                               // place 2: Max
            Ask(2, "place", "slot", "2", "hero", "503");
            Ask(2, "place", "slot", "1", "hero", "503");
            Assert.Equal(new uint[] { 0, 503, 0, 0 }, _game.Pick.Slots);
            Assert.Contains("plays that hero", Ask(3, "place", "slot", "3", "hero", "503"));
            Assert.Contains("plays that place", Ask(2, "place", "slot", "3", "hero", "503"));

            var pics = new Pictures();
            string first = _feed.Handle(2, new Dictionary<string, string> { ["verb"] = "info", ["hero"] = "503" }, pics);
            Assert.Contains("\"fit\":[40,40,100,60]", first);
            Assert.DoesNotContain("\"icon\"", first);
            _feed.FreshInfos(pics);
            pics.All.Add(IconStore.Key(IconStore.Skill, "s1"));
            var again = _feed.FreshInfos(pics);
            Assert.Equal(2, again.Single().Key);
            Assert.Contains("\"icon\"", again.Single().Value);
            Assert.Empty(_feed.FreshInfos(pics));
        }

        [Fact]
        public void Places_are_shared_out_and_heroes_go_to_whoever_plays_the_place()
        {
            Open("heroSelect");
            Assert.Equal(new[] { 1, 1, 2, 3 }, _feed.PanelSlots().Select(s => s.OwnerSeat));
            Ask(2, "place", "slot", "2", "hero", "503");
            Ask(3, "place", "slot", "3", "hero", "504");
            Assert.Equal(2, _session.OwnerOf(503));
            Assert.Equal(3, _session.OwnerOf(504));
            _feed.CycleSlot(3);
            Assert.Equal(1, _session.OwnerOf(504));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_away_player_still_gets_a_place_and_the_host_gets_it_when_they_are_removed(bool playedFor)
        {
            _session.MarkAway(3);
            if (playedFor) _session.SetTakeover(1, 3, true);
            Open("heroSelect");
            Assert.Equal(new[] { 1, 1, 2, 3 }, _feed.PanelSlots().Select(s => s.OwnerSeat));
            _session.FreeSeat(1, 3);
            Step();
            Assert.Equal(new[] { 1, 1, 2, 1 }, _feed.PanelSlots().Select(s => s.OwnerSeat));
        }

        [Fact]
        public void Guests_only_fill_their_own_places_and_may_take_one_from_the_host()
        {
            Open("heroSelect");
            Assert.Contains("\"ok\":false", Ask(2, "place", "slot", "0", "hero", "501"));
            Assert.Contains("\"ok\":false", Ask(2, "seat", "slot", "3"));
            Assert.Contains("\"ok\":true", Ask(2, "seat", "slot", "0"));
            Ask(2, "place", "slot", "0", "hero", "501");
            Assert.Equal(new[] { "place 0 501" }, _game.Calls);
            Assert.Contains("\"ok\":false", Ask(3, "skill", "hero", "501", "skill", "s2", "on", "true"));
            Assert.Contains("heroinfo", Ask(2, "skill", "hero", "501", "skill", "s2", "on", "true"));
        }

        [Fact]
        public void Unlocking_one_thing_after_another_needs_no_second_hold_while_the_reward_card_closes()
        {
            Open("altar");
            _game.Candles = 9;
            _game.BuyShows = 2;
            Assert.Contains("Unlocked", Ask(2, "buy", "id", "w1", "entry", "table:t0", "cost", "2"));
            // The first reward card is still up: the next two holds are kept, not refused.
            string kept = _feed.Handle(2, new Dictionary<string, string> { ["verb"] = "buy", ["id"] = "w2", ["entry"] = "table:t1", ["cost"] = "2" }, null);
            Assert.Contains("\"ok\":true", kept);
            Assert.Contains(CampFeed.Queued, kept);
            Assert.Contains(CampFeed.Queued, _feed.Handle(3, new Dictionary<string, string> { ["verb"] = "buy", ["id"] = "w3", ["entry"] = "table:t2", ["cost"] = "2" }, null));
            Assert.Equal(1, _game.Calls.Count(x => x.StartsWith("buy ")));
            var notes = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < 12; i++) { Step(); notes.AddRange(_feed.LateNotes()); }
            Assert.Equal(new[] { "buy table:t0 2", "buy table:t1 2", "buy table:t2 2" }, _game.Calls.Where(x => x.StartsWith("buy ")).ToArray());   // in the order they were held
            Assert.Equal(new[] { 2, 3 }, notes.Select(n => n.Key).ToArray());                                  // each player hears about their own, once
            Assert.All(notes, n => Assert.Contains("Unlocked", n.Value));
            Assert.Equal(3, _game.Candles);
            Assert.Empty(_feed.LateNotes());
        }

        [Fact]
        public void A_kept_purchase_gives_up_with_the_reason_when_the_reward_card_never_closes()
        {
            Open("altar");
            _game.Reward = 100000;
            Assert.Contains(CampFeed.Queued, Ask(2, "buy", "id", "n1", "entry", "table:t0", "cost", "2"));
            var notes = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < 8; i++) { Step(); notes.AddRange(_feed.LateNotes()); }
            Assert.Single(notes);
            Assert.Contains("\"ok\":false", notes[0].Value);
            Assert.Equal(5, _game.Candles);
            Step();
            Assert.Empty(_feed.LateNotes());                    // and it is not tried again
        }

        [Fact]
        public void One_press_never_spends_twice_and_the_host_can_turn_spending_off()
        {
            Open("altar");
            Assert.Contains("Tempest", Ask(2, "buy", "id", "x1", "entry", "track:leper", "cost", "3"));
            Assert.Null(Ask(2, "buy", "id", "x1", "entry", "track:leper", "cost", "3"));
            Assert.Equal(2, _game.Candles);
            _feed.GuestsMaySpend = false;
            Assert.Contains("\"ok\":false", Ask(2, "buy", "id", "x2", "entry", "track:leper", "cost", "1"));
            Assert.Equal(2, _game.Candles);
        }

        [Fact]
        public void Single_candles_can_go_towards_an_upgrade_but_never_more_than_its_price()
        {
            Open("altar");
            Assert.Contains("1 candle put in", Ask(2, "buy", "id", "g1", "entry", "track:leper", "cost", "3", "give", "1"));
            Assert.Equal(4, _game.Candles);
            foreach (string bad in new[] { "0", "-1", "3", "x" })
                Assert.Contains("\"ok\":false", Ask(2, "buy", "id", "b" + bad, "entry", "track:leper", "cost", "2", "give", bad));
            Assert.Equal(4, _game.Candles);
        }

        [Fact]
        public void Greyed_out_skills_say_why()
        {
            var front = new SkillPreview { LaunchRanks = new[] { true, true, false, false }, TargetRanks = new[] { false, false, true, true } };
            Assert.Equal("Wrong position: works from ranks 1, 2, now in rank 4", CombatLook.Why("invalid_launch", front, 4));
            Assert.Equal("Nobody it can reach: it hits ranks 3, 4", CombatLook.Why("invalid_target", front, 1));
            Assert.Equal("On cooldown: 2 more turns", CombatLook.Why(null, new SkillPreview { CooldownLeft = 2 }, 1));
            Assert.Equal("", CombatLook.Why(null, front, 1));
        }
    }
}
