using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Group decisions through the real hub and core, with a scripted journey. Host = seat 1 (conn 1), guest Quinn = seat 2 (conn 2).</summary>
    public class DecisionTests
    {
        private const int Host = Rig.HostConn, Guest = Rig.GuestConn;
        private int _n;

        private static Rig Make(JourneySnapshot snap, FakeParty party = null)
        {
            var r = new Rig(party: party, journey: new FakeJourney { Snap = snap });
            r.Step(300);
            return r;
        }

        /// <summary>The host clicks a control in the game (what the input guard reports), then one frame passes.</summary>
        private static bool Click(Rig r, string kind, string option, string dialogType = null)
        {
            bool swallowed = r.Hub.OnNativeDecision(kind, option, dialogType);
            r.Hub.Pump();
            return swallowed;
        }

        private static bool Has(Rig r, int conn) { return r.View(conn).TryGetProperty("decision", out _); }
        private static JsonElement D(Rig r, int conn = Guest) { return r.View(conn).GetProperty("decision"); }
        private static string State(Rig r) { return D(r).GetProperty("state").GetString(); }
        private static string[] Keys(JsonElement e) { return e.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray(); }

        private JsonElement Send(Rig r, int conn, Dictionary<string, object> msg)
        {
            if (!msg.ContainsKey("id")) msg["id"] = "g" + (++_n);
            r.SayRaw(conn, JsonSerializer.Serialize(msg));
            r.Hub.Pump();
            return r.ResultFor(conn, (string)msg["id"]);
        }

        private JsonElement Vote(Rig r, int conn, string option, string id = null, ulong? v = null, string decision = null)
        {
            var d = Has(r, conn) ? D(r, conn) : default(JsonElement);
            var m = new Dictionary<string, object> { { "type", "vote" }, { "v", v ?? d.GetProperty("v").GetUInt64() }, { "decision", decision ?? d.GetProperty("id").GetString() }, { "option", option } };
            if (id != null) m["id"] = id;
            return Send(r, conn, m);
        }

        private JsonElement Ready(Rig r, int conn, bool ready = true)
        {
            var d = D(r, conn);
            return Send(r, conn, new Dictionary<string, object> { { "type", "ready" }, { "v", d.GetProperty("v").GetUInt64() }, { "decision", d.GetProperty("id").GetString() }, { "ready", ready } });
        }

        private JsonElement Decline(Rig r, int conn)
        {
            var d = D(r, conn);
            return Send(r, conn, new Dictionary<string, object> { { "type", "decline" }, { "v", d.GetProperty("v").GetUInt64() }, { "decision", d.GetProperty("id").GetString() } });
        }

        private JsonElement Propose(Rig r, int conn, string kind, string id = null)
        {
            var m = new Dictionary<string, object> { { "type", "propose" }, { "kind", kind } };
            if (id != null) m["id"] = id;
            return Send(r, conn, m);
        }

        // ---------------------------------------------------------------- shape of the view (what the page reads)

        [Fact]
        public void Fork_becomes_a_vote_with_exactly_the_fields_the_page_reads()
        {
            var r = Make(FakeJourney.AtFork());
            var d = D(r);
            // Same field names as tools/controller-mock/mock_server.py decision_out() for a vote.
            Assert.Equal(new[] { "id", "moment", "options", "picks", "result", "shape", "state", "subtitle", "title", "v", "waitingOn", "yourPick" }, Keys(d));
            Assert.StartsWith("d", d.GetProperty("id").GetString());
            Assert.Equal("vote", d.GetProperty("shape").GetString());
            Assert.Equal("fork", d.GetProperty("moment").GetString());
            Assert.Equal("Which road?", d.GetProperty("title").GetString());
            Assert.Equal("open", d.GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, d.GetProperty("result").ValueKind);
            Assert.Equal(JsonValueKind.Null, d.GetProperty("yourPick").ValueKind);
            Assert.Equal(0, d.GetProperty("picks").GetArrayLength());
            Assert.Equal(new[] { 1, 2 }, d.GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(JsonValueKind.Number, d.GetProperty("v").ValueKind);

            var o = d.GetProperty("options").EnumerateArray().ToList();
            Assert.Equal(new[] { "0", "1", "2" }, o.Select(x => x.GetProperty("id").GetString()));       // the unselectable sign is not offered
            Assert.Equal(new[] { "Left road", "Middle road", "Right road" }, o.Select(x => x.GetProperty("label").GetString()));
            Assert.Equal(new[] { "desc", "id", "label", "proposedBy", "tags" }, Keys(o[0]));              // mock _opt(): icon only when there is one
            Assert.Equal("Rough road: wheel damage", o[0].GetProperty("desc").GetString());
            Assert.Equal("Hospital ahead", o[0].GetProperty("tags")[0].GetProperty("text").GetString()); // markup stripped
            Assert.Equal("good", o[0].GetProperty("tags")[0].GetProperty("tone").GetString());
            Assert.Equal("Nothing is known about this road.", o[1].GetProperty("desc").GetString());
            Assert.Equal("Unscouted", o[1].GetProperty("tags")[0].GetProperty("text").GetString());
            Assert.Equal("neutral", o[1].GetProperty("tags")[0].GetProperty("tone").GetString());
            Assert.Equal("Combat road", o[2].GetProperty("desc").GetString());
            Assert.Equal("Resistance encounter ahead", o[2].GetProperty("tags")[0].GetProperty("text").GetString());
            Assert.Equal("bad", o[2].GetProperty("tags")[0].GetProperty("tone").GetString());
            Assert.Equal(JsonValueKind.Null, o[0].GetProperty("proposedBy").ValueKind);

            // Both seats see the same decision.
            Assert.Equal(d.GetProperty("id").GetString(), D(r, Host).GetProperty("id").GetString());
        }

        [Fact]
        public void Option_icons_appear_only_when_the_picture_exists()
        {
            var r = Make(FakeJourney.AtFork());
            Assert.False(D(r).GetProperty("options")[0].TryGetProperty("icon", out _));
            var store = new IconStore();
            r.Hub.Icons = store;
            store.Put("ui/road_rough_patch", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1 });
            r.Step();
            Assert.Equal("/icon/ui/road_rough_patch.png", D(r).GetProperty("options")[0].GetProperty("icon").GetString());
            Assert.False(D(r).GetProperty("options")[1].TryGetProperty("icon", out _));
        }

        [Fact]
        public void Agreed_fork_vote_calls_the_game_once_and_lingers_three_seconds()
        {
            var r = Make(FakeJourney.AtFork());
            ulong v = D(r).GetProperty("v").GetUInt64();
            Assert.Equal("ok", Rig.Code(Vote(r, Guest, "0")));
            var d = D(r, Host);
            Assert.Equal(2, d.GetProperty("picks")[0].GetProperty("seat").GetInt32());                   // picks are visible live, to everyone
            Assert.Equal("0", d.GetProperty("picks")[0].GetProperty("option").GetString());
            Assert.Equal("0", D(r, Guest).GetProperty("yourPick").GetString());
            Assert.Equal(JsonValueKind.Null, d.GetProperty("yourPick").ValueKind);
            Assert.Equal(new[] { 1 }, d.GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(v, d.GetProperty("v").GetUInt64());                                             // v does not move with picks
            Assert.Empty(r.Journey.Calls);

            Assert.True(Click(r, "Fork", "0"));                                            // the host's click is the host's vote
            d = D(r);
            Assert.Equal("resolved", d.GetProperty("state").GetString());
            var res = d.GetProperty("result");
            Assert.Equal(new[] { "dice", "how", "option", "text", "winnerSeat" }, Keys(res));
            Assert.Equal("0", res.GetProperty("option").GetString());
            Assert.Equal("agreed", res.GetProperty("how").GetString());
            Assert.Equal(JsonValueKind.Null, res.GetProperty("winnerSeat").ValueKind);
            Assert.Equal(0, res.GetProperty("dice").GetArrayLength());
            Assert.Equal("The coach takes the left road.", res.GetProperty("text").GetString());
            Assert.Equal(0, d.GetProperty("waitingOn").GetArrayLength());
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
            Assert.True(r.HasNotice(Guest, "Agreed: Left road"));

            r.Step(1000); r.Step(1000); r.Step(900);
            Assert.True(Has(r, Guest));                                                                   // 2.9 s: still shown
            r.Step(1200);
            Assert.False(Has(r, Guest));
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);                                           // and never called again, fork still on screen
            r.Step(1000);
            Assert.False(Has(r, Guest));
        }

        [Fact]
        public void Different_picks_go_to_the_dice_one_die_per_seat_and_the_winner_is_applied_once()
        {
            var r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(7); r.Dice.Rolls.Enqueue(7);      // tie: both roll again
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);     // seat 1 then seat 2
            Vote(r, Guest, "2");
            Assert.True(Click(r, "Fork", "0"));

            // The dice wait for a press: no numbers in the views or the notices yet.
            var d = D(r);
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, d.GetProperty("result").ValueKind);
            Assert.Equal("Waiting", r.Hub.RollingDice().Waiting ? "Waiting" : "rolling");
            for (int i = 0; i < 40; i++) r.Step(200);              // 8 s
            Assert.Equal("roll", State(r));
            Assert.False(r.HasNotice(Guest, "Dice: Ash 14, Quinn 9"));
            r.Hub.RollDice(2, "d999");                              // an old button
            Assert.Equal("roll", State(r));
            r.Hub.RollDice(2, d.GetProperty("id").GetString());
            r.Step(0);
            d = D(r);
            Assert.Equal("rolling", d.GetProperty("state").GetString());   // round one in the air: a tie, nothing decided yet
            Assert.Equal(System.Text.Json.JsonValueKind.Null, d.GetProperty("result").ValueKind);
            Assert.Equal(new[] { "1:7", "2:7" }, d.GetProperty("dice")[0].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));
            // Every thrown die says how long ago it was thrown, so each phone shows the same moment of the same tumble.
            Assert.All(d.GetProperty("dice")[0].GetProperty("rolls").EnumerateArray(), x => Assert.Equal(0, x.GetProperty("ago").GetInt64()));
            Assert.Equal(d.GetProperty("id").GetString(), r.Hub.RollingDice().Key);   // the Shared Screen throws from the same key as the phones
            for (int i = 0; i < 25; i++) r.Step(200);              // 5 s: it landed and paused; the dice wait for the tied players
            d = D(r);
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.All(d.GetProperty("dice")[0].GetProperty("rolls").EnumerateArray(), x => Assert.True(x.GetProperty("ago").GetInt64() >= HostDice.TumbleMs));   // a phone that wakes now finds them at rest
            Assert.Equal(new[] { 1, 2 }, d.GetProperty("tied").EnumerateArray().Select(x => x.GetInt32()));
            for (int i = 0; i < 50; i++) r.Step(200);              // 10 s more: nothing re-rolls by itself
            Assert.Equal("roll", State(r));
            Assert.Empty(r.Journey.Calls);
            r.Hub.RollDice(2, d.GetProperty("id").GetString());     // Quinn rolls again from the phone
            r.Step(0);
            d = D(r);
            Assert.Equal("resolved", d.GetProperty("state").GetString());
            var res = d.GetProperty("result");
            Assert.Equal("dice", res.GetProperty("how").GetString());
            Assert.Equal(1, res.GetProperty("winnerSeat").GetInt32());
            Assert.Equal("0", res.GetProperty("option").GetString());
            var rounds = res.GetProperty("dice").EnumerateArray().ToList();
            Assert.Equal(2, rounds.Count);
            Assert.All(rounds[0].GetProperty("rolls").EnumerateArray(), x => Assert.True(x.GetProperty("ago").GetInt64() >= HostDice.TumbleMs));
            Assert.All(rounds[1].GetProperty("rolls").EnumerateArray(), x => Assert.Equal(0, x.GetProperty("ago").GetInt64()));
            Assert.Equal(new[] { "1:7", "2:7" }, rounds[0].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));
            Assert.Equal(new[] { "1:14", "2:9" }, rounds[1].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));

            // The Shared Screen shows the same two rounds, and the game waits for them: two tumbles, the tie, time to read.
            HostDice dice = r.Hub.RollingDice();
            Assert.Equal(new[] { 2, 2 }, dice.Rounds.Select(x => x.Count));
            Assert.Equal(1, dice.WinnerSeat);
            for (int i = 0; i < 28; i++) r.Step(200);              // 5.6 s of 6.1 s: the last round tumbles, then is read
            Assert.Empty(r.Journey.Calls);
            Assert.True(Click(r, "Fork", "2"));                     // an impatient click is swallowed
            Assert.Equal("resolved", State(r));
            Assert.Empty(r.Journey.Calls);
            for (int i = 0; i < 4; i++) r.Step(200);
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
            Assert.Null(r.Hub.RollingDice());
            Assert.True(r.HasNotice(Guest, "Dice: Ash 14, Quinn 9"));
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Single(r.Journey.Calls);
        }

        // Play test 2026-12-10: after a tie the phones' prompt closed and the re-roll ran by itself on the Shared Screen.
        [Fact]
        public void After_a_tie_only_the_tied_players_roll_again_and_nothing_rolls_by_itself()
        {
            var r = Make(FakeJourney.AtFork());
            r.Connect(7, "", "Dana");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            r.Step(300);
            r.Dice.Rolls.Enqueue(12); r.Dice.Rolls.Enqueue(12); r.Dice.Rolls.Enqueue(3);   // seats 1, 2, 3: Ash and Quinn tie
            r.Dice.Rolls.Enqueue(5); r.Dice.Rolls.Enqueue(17);                            // the re-roll: Quinn wins
            Vote(r, Guest, "2");
            Vote(r, 7, "1");
            Assert.True(Click(r, "Fork", "0"));
            string id = D(r).GetProperty("id").GetString();
            r.Hub.RollDice(3, id);                                   // anyone may throw first: Dana
            for (int i = 0; i < 25; i++) r.Step(200);
            var d = D(r, 7);
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.Equal(new[] { 1, 2 }, d.GetProperty("tied").EnumerateArray().Select(x => x.GetInt32()));
            Assert.True(r.Hub.RollingDice().Rethrow);
            r.Hub.RollDice(3, id);                                   // Dana is not in the tie: no re-roll
            r.Step(0);
            Assert.Equal("roll", State(r));
            for (int i = 0; i < 100; i++) r.Step(200);              // 20 s: still waiting, not rolled by the PC
            Assert.Equal("roll", State(r));
            r.Hub.RollDice(2, id);                                   // Quinn, tied, rolls again on the phone
            r.Step(0);
            d = D(r, 7);
            Assert.Equal("resolved", d.GetProperty("state").GetString());
            Assert.Equal(2, d.GetProperty("result").GetProperty("winnerSeat").GetInt32());
            Assert.Equal(2, d.GetProperty("result").GetProperty("dice").GetArrayLength());
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Equal(new[] { "fork 2" }, r.Journey.Calls);
        }

        [Fact]
        public void Dice_are_dropped_if_the_fork_is_gone_and_still_count_if_the_guest_leaves()
        {
            var r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Click(r, "Fork", "0");
            r.Journey.Snap = FakeJourney.Road();
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Empty(r.Journey.Calls);
            Assert.Null(r.Hub.RollingDice());

            r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Click(r, "Fork", "0");
            r.Hub.NetClosed(Guest);
            for (int i = 0; i < 350; i++) r.Step(200);              // 70 s: nothing rolls by itself for a player who is away
            Assert.Empty(r.Journey.Calls);
            Assert.True(r.Hub.RollingDice().Waiting);
            r.Hub.RollDice(Session.HostSeat, null);                 // the host presses Roll on the Shared Screen
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);      // the guest's pick still counted
        }

        [Fact]
        public void Dice_roll_by_themselves_when_nobody_presses_and_when_the_host_chooses_again()
        {
            var r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Click(r, "Fork", "0");
            for (int i = 0; i < 300; i++) { r.SayRaw(Guest, "{\"type\":\"ping\"}"); r.Step(200); }   // 60 s: everyone is here, nobody presses
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);

            r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Click(r, "Fork", "0");
            Assert.True(Click(r, "Fork", "0"));                     // the same press twice does not roll
            Assert.True(r.Hub.RollingDice().Waiting);
            for (int i = 0; i < 5; i++) r.Step(200);
            Assert.True(Click(r, "Fork", "0"));                     // a gamepad has no Roll button to click
            Assert.False(r.Hub.RollingDice().Waiting);
        }

        [Fact]
        public void Dice_clock_shows_each_round_tumbling_then_landed()
        {
            var dice = new HostDice { StartMs = 1000 };
            dice.Rounds.Add(new List<HostDice.Die>());
            dice.Rounds.Add(new List<HostDice.Die>());
            int round; float tumble; bool last;
            dice.At(2300, out round, out tumble, out last);
            Assert.Equal("0 0.5 False", round + " " + tumble.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " " + last);
            dice.At(4000, out round, out tumble, out last);
            Assert.True(round == 0 && tumble >= 1f);
            dice.At(19000, out round, out tumble, out last);
            Assert.True(round == 1 && tumble >= 1f && last);
        }

        [Fact]
        public void Resent_and_late_requests_never_run_anything_twice()
        {
            var r = Make(FakeJourney.AtFork());
            var d = D(r);
            ulong v = d.GetProperty("v").GetUInt64();
            string did = d.GetProperty("id").GetString();
            Click(r, "Fork", "1");

            Assert.Equal("stale", Rig.Code(Vote(r, Guest, "1", v: v - 1)));                               // based on an older view
            Assert.Equal("stale", Rig.Code(Vote(r, Guest, "1", decision: "d9999")));                      // another decision
            Assert.Equal("stale", Rig.Code(Vote(r, Guest, "1", decision: "nonsense")));
            Assert.Equal("invalidOption", Rig.Code(Vote(r, Guest, "3")));                                 // the sign nobody may take
            Assert.Equal("open", State(r));
            Assert.Empty(r.Journey.Calls);

            var first = Vote(r, Guest, "1", id: "final");
            Assert.Equal("ok", Rig.Code(first));
            Assert.False(first.GetProperty("duplicate").GetBoolean());
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
            var again = Vote(r, Guest, "1", id: "final", v: v, decision: did);                            // the page re-sends after 3 s of silence
            Assert.Equal("ok", Rig.Code(again));
            Assert.True(again.GetProperty("duplicate").GetBoolean());
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);

            var late = Vote(r, Guest, "0", v: v, decision: did);                                          // changing your mind after it is settled
            Assert.Equal("stale", Rig.Code(late));
            Assert.Equal("That decision is already settled.", late.GetProperty("message").GetString());
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
        }

        [Fact]
        public void A_pick_can_change_until_everyone_has_picked()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Guest, "0");
            Vote(r, Guest, "2");
            Assert.Equal("2", D(r).GetProperty("yourPick").GetString());
            Assert.Equal(1, D(r).GetProperty("picks").GetArrayLength());
            Assert.Equal("open", State(r));
        }

        // ---------------------------------------------------------------- holding the coach

        [Fact]
        public void Coach_is_held_while_the_fork_vote_is_open_refreshed_each_second_and_released_after()
        {
            var r = Make(FakeJourney.AtFork());
            Assert.True(r.Hub.Decisions.Holding);
            Assert.Equal(new[] { true }, r.Journey.Holds);
            r.Step(500);
            Assert.Single(r.Journey.Holds);
            r.Step(600);
            Assert.Equal(new[] { true, true }, r.Journey.Holds);                                         // refreshed after a second
            r.Step(1000); r.Step(1000);
            Assert.Equal(4, r.Journey.Holds.Count);
            Assert.All(r.Journey.Holds, Assert.True);

            Vote(r, Guest, "0");
            Click(r, "Fork", "0");
            Assert.False(r.Hub.Decisions.Holding);
            Assert.False(r.Journey.Holds.Last());                                                         // released
            int count = r.Journey.Holds.Count;
            r.Step(1000); r.Step(1000);
            Assert.Equal(count, r.Journey.Holds.Count);                                                   // and not taken again
        }

        [Fact]
        public void Only_a_fork_holds_the_coach()
        {
            var r = Make(FakeJourney.AtNode());
            Assert.True(Has(r, Guest));
            r.Step(1100);
            Assert.Empty(r.Journey.Holds);
        }

        // ---------------------------------------------------------------- the moment goes away

        [Fact]
        public void Coach_taking_a_road_by_itself_calls_the_vote_off()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Guest, "0");
            var gone = FakeJourney.AtFork();
            gone.Fork.Open = false;                    // the host steered onto a branch: the game took it
            gone.Fork.SelectedIndex = 2;
            r.Journey.Snap = gone;
            r.Step(300);

            var d = D(r);
            Assert.Equal("cancelled", d.GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, d.GetProperty("result").ValueKind);
            Assert.Equal(DecisionDirector.ForkGone, d.GetProperty("why").GetString());
            Assert.True(r.HasNotice(Guest, DecisionDirector.ForkGone));
            Assert.False(r.Journey.Holds.Last());
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("stale", Rig.Code(Vote(r, Guest, "1")));
            r.Step(1000); r.Step(1000); r.Step(1100);
            Assert.False(Has(r, Guest));
            Assert.Empty(r.Journey.Calls);
        }

        [Fact]
        public void A_failed_read_does_not_call_a_vote_off()
        {
            var r = Make(FakeJourney.AtFork());
            r.Journey.ReadFails = true;
            r.Step(300); r.Step(300);
            Assert.Equal("open", State(r));
            Assert.Contains(r.Log, l => l.Contains("could not read the journey"));
        }

        [Fact]
        public void A_fight_starting_calls_off_a_road_decision()
        {
            var r = Make(FakeJourney.AtNode());
            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal("cancelled", State(r));
            Assert.True(r.HasNotice(Guest, DecisionDirector.FightStarted));
            Assert.Empty(r.Journey.Calls);
            r.Step(1000); r.Step(1000); r.Step(1100);
            Assert.False(Has(r, Guest));                                                                  // and it is not reopened during the fight
        }

        [Fact]
        public void A_new_fork_gets_a_new_decision()
        {
            var r = Make(FakeJourney.AtFork("f1"));
            string first = D(r).GetProperty("id").GetString();
            Vote(r, Guest, "0");
            Click(r, "Fork", "0");
            r.Journey.Snap = FakeJourney.AtFork("f2", three: false);
            r.Step(300);                                                                                  // the next decision replaces the afterglow at once
            Assert.Equal("open", State(r));
            Assert.NotEqual(first, D(r).GetProperty("id").GetString());
            Assert.Equal(2, D(r).GetProperty("options").GetArrayLength());
        }

        // ---------------------------------------------------------------- nobody else there

        [Fact]
        public void Host_alone_gets_the_plain_game_nothing_opens_and_nothing_is_held()
        {
            var j = new FakeJourney { Snap = FakeJourney.AtFork() };
            var r = new Rig(seatEveryone: false, journey: j);
            r.Connect(Host, r.HostToken, "Ash");
            r.Step(300); r.Step(1000);
            Assert.False(Has(r, Host));
            Assert.Empty(j.Holds);
            Assert.False(Click(r, "Fork", "0"));          // the click goes to the game
            Assert.False(Click(r, "LeaveInn", null));
            Assert.False(Click(r, "Retreat", null));
            Assert.Empty(j.Calls);
            Assert.False(r.S.PartyOpen);
        }

        [Fact]
        public void A_guest_who_left_holds_the_vote_until_the_host_removes_them_then_the_fork_is_the_hosts()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Guest, "2");
            r.Hub.NetClosed(Guest);
            r.Step(300);
            for (int i = 0; i < 60; i++) r.Step(60000);   // an hour: still waited for, no clock lets the vote go
            Assert.True(r.S.PartyOpen);
            Assert.Empty(r.Journey.Calls);
            Assert.True(r.Hub.KickSeat(2, forget: true));  // Remove in F8
            r.Step(300);
            Assert.False(r.S.PartyOpen);
            Assert.True(r.HasNotice(Host, DecisionDirector.HostAlone));
            Assert.False(r.Journey.Holds.Last());
            Assert.Empty(r.Journey.Calls);
            Assert.False(Click(r, "Fork", "0"));          // native again
        }

        [Fact]
        public void Playing_for_a_guest_who_left_lets_the_hosts_pick_stand()
        {
            var r = Make(FakeJourney.AtFork());
            Click(r, "Fork", "1");
            Assert.Equal("open", D(r, Host).GetProperty("state").GetString());
            r.Hub.NetClosed(Guest);
            r.Step(300);
            for (int i = 0; i < 10; i++) r.Step(60000);   // ten minutes: still waited for
            Assert.Empty(r.Journey.Calls);
            Assert.True(r.Hub.SetTakeover(2, true).Ok);   // Play for Them in F8
            r.Step(300);
            var res = D(r, Host).GetProperty("result");
            Assert.Equal("single", res.GetProperty("how").GetString());
            Assert.Equal(1, res.GetProperty("winnerSeat").GetInt32());
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
        }

        [Fact]
        public void An_away_seat_is_waited_for_until_the_host_plays_for_it()
        {
            var r = Make(FakeJourney.AtFork());
            r.Connect(7, "", "Dana");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            r.Step(300);
            Assert.Equal(new[] { 1, 2, 3 }, D(r).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            r.Hub.NetClosed(7);
            r.Step(300);
            for (int i = 0; i < 30; i++) { r.SayRaw(Guest, "{\"type\":\"ping\"}"); r.Step(10000); } // Quinn's phone stays awake; Dana's is gone five minutes
            Assert.Equal(new[] { 1, 2, 3 }, D(r).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal("away", r.View(Guest).GetProperty("seats").EnumerateArray().Single(x => x.GetProperty("seat").GetInt32() == 3).GetProperty("state").GetString()); // the page marks Dana "(phone asleep?)"
            r.Hub.SetTakeover(3, true);
            r.Step(300);
            Assert.Equal(new[] { 1, 2 }, D(r).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Vote(r, Guest, "0");
            Click(r, "Fork", "0");
            Assert.Equal("agreed", D(r).GetProperty("result").GetProperty("how").GetString());
        }

        // ---------------------------------------------------------------- the host's own clicks

        [Fact]
        public void Host_clicks_are_swallowed_or_let_through_as_agreed_with_the_guard()
        {
            var r = Make(FakeJourney.AtFork());
            r.Journey.IsReplaying = true;
            Assert.False(Click(r, "Fork", "0"));          // our own replay: let it through
            r.Journey.IsReplaying = false;
            Assert.Equal(0, D(r).GetProperty("picks").GetArrayLength());

            Assert.True(Click(r, "Fork", "3"));           // not one of the choices: swallowed, no pick
            Assert.Equal(0, D(r).GetProperty("picks").GetArrayLength());
            Assert.True(Click(r, "Fork", "2"));
            Assert.Equal("2", D(r, Host).GetProperty("yourPick").GetString());
            Assert.True(Click(r, "Fork", "1"));           // the host may change their mind too
            Assert.Equal("1", D(r, Host).GetProperty("yourPick").GetString());

            Assert.True(Click(r, "NodeOption", "271"));   // another control while the party decides: waits
            Assert.True(Click(r, "Retreat", null));
            Assert.True(Click(r, "LeaveInn", null));
            Assert.True(Click(r, "LeaveInn", "needs-region"));
            Assert.False(Click(r, "DialogYes", "confirm", "DiscardItem"));   // somebody else's dialog
            Assert.False(Click(r, "DialogYes", "confirm", "InnEmbark"));     // not while we are not leaving
            Assert.True(Click(r, "ConfessionConfirm", "denial"));            // nothing is signed past an open vote
            Assert.False(Click(r, "Mystery", null));
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("Which road? You: Middle road. Waiting for Quinn.", r.Hub.DecisionNotice());
        }

        [Fact]
        public void A_click_that_beats_the_next_read_opens_the_vote_and_counts()
        {
            var r = Make(FakeJourney.Road());
            Assert.False(Has(r, Guest));
            r.Journey.Snap = FakeJourney.AtFork();                      // the fork is on screen, the hub has not looked yet
            Assert.True(Click(r, "Fork", "0"));
            r.Hub.Pump();
            Assert.Equal("open", State(r));
            Assert.Equal(1, D(r).GetProperty("picks")[0].GetProperty("seat").GetInt32());
            Assert.True(r.Journey.Holds.Last());
        }

        [Fact]
        public void No_moment_no_swallow()
        {
            var r = Make(FakeJourney.Road());
            Assert.False(Click(r, "Fork", "0"));
            Assert.False(Click(r, "NodeOption", "271"));
            Assert.False(Click(r, "Region", "0"));
            Assert.False(Click(r, "Confession", "denial"));
            Assert.False(Click(r, "Embark", null));
            Assert.False(Click(r, "DialogYes", "lair"));
            Assert.False(Click(r, "LeaveInn", null));     // not at the Inn
            Assert.False(Click(r, "Retreat", null));      // not in a fight
            Assert.False(Has(r, Guest));
        }

        [Fact]
        public void A_fork_with_one_open_road_is_not_a_vote()
        {
            var s = FakeJourney.AtFork();
            s.Fork.Options[1].Selectable = false;
            s.Fork.Options[2].Selectable = false;
            var r = Make(s);
            Assert.False(Has(r, Guest));
            Assert.False(Click(r, "Fork", "0"));
            Assert.Empty(r.Journey.Holds);
        }

        // ---------------------------------------------------------------- the game says no

        [Fact]
        public void Game_refusal_is_told_and_the_host_takes_over()
        {
            var r = Make(FakeJourney.AtFork());
            r.Journey.Accept = false;
            Vote(r, Guest, "0");
            Click(r, "Fork", "0");
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);                                           // tried once
            Assert.Equal("resolved", State(r));
            string text = D(r).GetProperty("result").GetProperty("text").GetString();
            Assert.Equal("The game refused: The road is blocked. The host decides on the Shared Screen.", text);
            Assert.True(r.HasNotice(Guest, text));
            Assert.False(r.Journey.Holds.Last());

            r.Step(1000); r.Step(1000); r.Step(1100);
            Assert.False(Has(r, Guest));                                                                  // not asked again for the same fork
            Assert.False(Click(r, "Fork", "0"));                                           // the host's click reaches the game
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
        }

        // ---------------------------------------------------------------- the other moments

        [Fact]
        public void Encounter_choice_is_a_vote_with_the_proposing_heroes()
        {
            var r = Make(FakeJourney.AtNode());
            var d = D(r);
            Assert.Equal("node", d.GetProperty("moment").GetString());
            Assert.Equal("What do we do here?", d.GetProperty("title").GetString());
            Assert.Equal("A wrecked cart", d.GetProperty("subtitle").GetString());
            var o = d.GetProperty("options").EnumerateArray().ToList();
            Assert.Equal(new[] { "271", "269" }, o.Select(x => x.GetProperty("id").GetString()));
            Assert.Equal(271, o[0].GetProperty("proposedBy").GetInt32());                                // a hero id from heroes[]
            Assert.Equal("Search the wreck", o[0].GetProperty("label").GetString());
            Assert.Equal("Loot 2, Stress 1", o[0].GetProperty("desc").GetString());
            Assert.Equal("Foe: Flee", o[0].GetProperty("tags")[0].GetProperty("text").GetString());
            Assert.Equal("Dismas's idea", o[1].GetProperty("label").GetString());

            Vote(r, Guest, "269");
            Assert.True(Click(r, "NodeOption", "269"));
            Assert.Equal(new[] { "node 269" }, r.Journey.Calls);
            Assert.Equal("The party chose: Dismas's idea.", D(r).GetProperty("result").GetProperty("text").GetString());
        }

        [Fact]
        public void Confession_vote_chooses_and_signs_and_the_signature_waits_for_the_vote()
        {
            var r = Make(FakeJourney.AtConfession());
            var d = D(r);
            Assert.Equal("confession", d.GetProperty("moment").GetString());
            Assert.Equal("Which expedition?", d.GetProperty("title").GetString());
            Assert.Equal(new[] { "denial", "resentment" }, d.GetProperty("options").EnumerateArray().Select(x => x.GetProperty("id").GetString()));   // locked one left out
            Assert.Equal("A shorter road.", d.GetProperty("options")[0].GetProperty("desc").GetString());

            Assert.True(Click(r, "Confession", "resentment"));
            Assert.True(Click(r, "ConfessionConfirm", "resentment"));                       // blocked until settled
            Assert.Empty(r.Journey.Calls);
            Vote(r, Guest, "resentment");
            Assert.Equal(new[] { "confession resentment", "confirmConfession" }, r.Journey.Calls);
            Assert.False(Click(r, "ConfessionConfirm", "resentment"));
        }

        [Fact]
        public void Lair_prompt_is_a_two_way_vote()
        {
            var r = Make(FakeJourney.WithDialog(FakeJourney.Road(), "lair"));
            var d = D(r);
            Assert.Equal("lair", d.GetProperty("moment").GetString());
            Assert.Equal("Press on or leave?", d.GetProperty("title").GetString());
            Assert.Equal(new[] { "yes:Continue", "no:Leave" }, d.GetProperty("options").EnumerateArray().Select(x => x.GetProperty("id").GetString() + ":" + x.GetProperty("label").GetString()));
            Assert.True(Click(r, "DialogNo", "lair"));
            Vote(r, Guest, "no");
            Assert.Equal(new[] { "dialog no" }, r.Journey.Calls);
        }

        // ---------------------------------------------------------------- leaving the Inn

        [Fact]
        public void Place_card_offers_rest_at_the_inn_and_retreat_in_a_fight()
        {
            var r = Make(FakeJourney.AtInn(regionChosen: true));
            var p = r.View(Guest).GetProperty("place");
            Assert.Equal(new[] { "awake", "canPropose", "kind", "lines", "resting", "title", "where", "wishes" }, Keys(p));                     // mock PLACES
            Assert.Equal("inn", p.GetProperty("kind").GetString());
            Assert.Equal("At the Inn", p.GetProperty("title").GetString());
            Assert.Equal("The party is resting.", p.GetProperty("lines")[0].GetString());
            Assert.Equal(new[] { "rest" }, p.GetProperty("canPropose").EnumerateArray().Select(x => x.GetString()));

            r.Journey.Snap = FakeJourney.Road();
            r.Step(300);
            p = r.View(Guest).GetProperty("place");
            Assert.Equal("road", p.GetProperty("kind").GetString());
            Assert.Equal(0, p.GetProperty("canPropose").GetArrayLength());
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "rest")));
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "done")));                          // not in this slice
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "retreat")));

            r.Show(Fight.Select(Fight.Vann));
            p = r.View(Guest).GetProperty("place");
            Assert.Equal("combat", p.GetProperty("kind").GetString());
            Assert.Equal(new[] { "retreat" }, p.GetProperty("canPropose").EnumerateArray().Select(x => x.GetString()));
        }

        private static int[] Seats(Rig r, string key) { return r.View(Guest).GetProperty("place").GetProperty(key).EnumerateArray().Select(x => x.GetInt32()).ToArray(); }

        private Rig AtInnWithRegions()
        {
            var r = Make(FakeJourney.AtInn(false, false, "You still have 2 mastery points."));
            r.Journey.OnCall = c => { if (c.StartsWith("region ")) r.Journey.Snap = FakeJourney.AtInn(regionChosen: true); };
            return r;
        }

        private static void ShowResult(Rig r) { r.Step(1000); r.Step(1000); r.Step(1100); r.Step(300); }

        [Fact]
        public void The_inn_page_has_the_regions_the_wishes_and_the_reminders()
        {
            var r = AtInnWithRegions();
            var p = r.View(Guest).GetProperty("place");
            Assert.Equal(new[] { "The Sprawl", "Foetor" }, p.GetProperty("where").EnumerateArray().Select(x => x.GetProperty("label").GetString()));
            Assert.Equal("Goal: Reach the Inn with 3 torches", p.GetProperty("where")[0].GetProperty("tags")[0].GetProperty("text").GetString());
            Assert.Equal("failed", Rig.Code(Propose(r, Guest, "rest")));                                 // nobody chose a region yet
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "where:7")));
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "where:1")));
            Assert.True(Click(r, "Region", "0"));                                                        // the host chooses on the PC
            r.Step(300);
            Assert.Equal(new[] { "1:0", "2:1" }, r.View(Guest).GetProperty("place").GetProperty("wishes").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("option").GetString()));
            Assert.Equal(2, r.Hub.RegionPicks().Count);                                                  // name tags on the game's cards
            Assert.Empty(r.Journey.Calls);                                                               // the game is told nothing yet
            Assert.False(Has(r, Guest));
        }

        [Fact]
        public void At_an_Inn_where_the_run_ends_set_out_says_so_instead_of_asking_for_a_region()
        {
            var s = FakeJourney.AtInn();
            s.Region = null;                                                                             // the game offers no region there
            s.Inn.RunEnds = true;
            var r = Make(s);
            var res = Propose(r, Guest, "rest");
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal(DecisionDirector.RunEndsHere, res.GetProperty("message").GetString());
            Assert.Empty(Seats(r, "resting"));
            Assert.Empty(r.Journey.Calls);                                                               // nothing pressed in the game
        }

        [Fact]
        public void Nobody_is_ready_to_set_out_before_saying_where_they_want_to_go()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "rest")));
            Click(r, "LeaveInn", null);                                                                  // the host has not said where: not ready
            Assert.Equal(new[] { 1 }, Seats(r, "awake"));
            Assert.Empty(r.Journey.Calls.Where(c => c.StartsWith("region ")));
            Click(r, "Region", "1");
            Assert.True(Click(r, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls.Where(c => c.StartsWith("region ")).ToArray());

            var g = AtInnWithRegions();                                                                  // and the same for a guest
            Click(g, "Region", "1");
            var res = Propose(g, Guest, "rest");
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal(DecisionDirector.WhereFirst, res.GetProperty("message").GetString());
            Assert.Empty(Seats(g, "resting"));
        }

        [Fact]
        public void One_ready_from_everyone_and_the_coach_leaves()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "rest", "p1")));
            Assert.True(Propose(r, Guest, "rest", "p1").GetProperty("duplicate").GetBoolean());
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "rest")));                                     // twice is still one player
            r.Step(300);
            Assert.False(Has(r, Guest));
            Assert.Empty(r.Journey.Calls);
            Assert.Equal(new[] { 2 }, Seats(r, "resting"));
            Assert.Equal(new[] { 1 }, Seats(r, "awake"));
            Assert.StartsWith("Ready to set out: Quinn. Waiting for ", r.Hub.Panel.Banner);
            Propose(r, Guest, "unrest");
            Assert.Empty(Seats(r, "resting"));

            Assert.True(Click(r, "LeaveInn", null));
            Propose(r, Guest, "rest");
            Assert.Equal("resolved", State(r));
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls);
            Assert.Equal("busy", Rig.Code(Propose(r, Guest, "unrest")));
            ShowResult(r);
            Assert.Equal(new[] { "region 1", "advanceInn" }, r.Journey.Calls);
            Assert.True(Click(r, "DialogYes", "confirm", "InnEmbark"));                                  // the director answers the dialog itself
            Assert.False(Click(r, "DialogYes", "confirm", "DiscardItem"));
            r.Journey.Snap = FakeJourney.WithDialog(FakeJourney.AtInn(true));
            r.Step(300);
            r.Journey.Snap = FakeJourney.AtEmbark();
            r.Step(300); r.Step(1000);
            Assert.Equal(new[] { "region 1", "advanceInn", "dialog yes" }, r.Journey.Calls);
            r.Step(1000); r.Step(1000); r.Step(1000);
            Assert.Equal(new[] { "region 1", "advanceInn", "dialog yes", "embark" }, r.Journey.Calls);   // nothing new to read: no second question
            Assert.False(Has(r, Guest));
        }

        [Fact]
        public void Different_wishes_are_settled_by_the_dice_once_everyone_is_ready()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Click(r, "Region", "0");
            Propose(r, Guest, "rest");
            Assert.True(Click(r, "LeaveInn", null));
            r.Hub.Pump();
            Assert.Equal("roll", State(r));
            Assert.Equal(new[] { "openRegions" }, r.Journey.Calls);
        }

        [Fact]
        public void A_new_wish_asks_everyone_to_get_ready_again_but_agreeing_does_not()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Propose(r, Guest, "rest");
            Click(r, "Region", "1");
            r.Step(300);
            Assert.Equal(new[] { 2 }, Seats(r, "resting"));
            Click(r, "Region", "0");
            r.Step(300);
            Assert.Empty(Seats(r, "resting"));
        }

        [Fact]
        public void The_coach_stays_when_the_game_does_not_let_it_go_and_one_more_round_tries_again()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            Propose(r, Guest, "rest");
            Click(r, "LeaveInn", null);
            r.Journey.Accept = false;
            r.Journey.Refusal = "The bag is too full.";
            ShowResult(r);
            Assert.True(r.HasNotice(Guest, "The coach cannot leave yet: The bag is too full."));
            Assert.Empty(Seats(r, "resting"));
            r.Journey.Accept = true;
            r.Journey.Calls.Clear();
            Propose(r, Guest, "rest");
            Click(r, "LeaveInn", null);
            ShowResult(r);
            Assert.Equal(new[] { "region 1", "advanceInn" }, r.Journey.Calls);
            r.Step(1000); r.Step(1000); r.Step(1200);
            Assert.True(r.HasNotice(Guest, DecisionDirector.NoLeaveDialog));                             // and the dialog never came
            Assert.False(Click(r, "DialogYes", "confirm", "InnEmbark"));
        }

        [Fact]
        public void Nobody_leaves_while_something_must_stay_open_on_the_pc()
        {
            var r = AtInnWithRegions();
            int n = 0;
            r.Hub.Inn = new InnFeed(new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedInn { At = "inn", Stuck = "someone is choosing skills" }, r.Hub.Session, () => ++n);
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            Click(r, "LeaveInn", null);
            var res = Propose(r, Guest, "rest");
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("Not yet: someone is choosing skills", res.GetProperty("message").GetString());
            Assert.Empty(r.Journey.Calls);
        }

        [Fact]
        public void A_refused_region_is_chosen_on_the_pc_instead()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            Propose(r, Guest, "rest");
            r.Journey.Accept = false;
            Click(r, "LeaveInn", null);
            ShowResult(r);
            Assert.Empty(Seats(r, "resting"));
            Assert.False(Click(r, "Region", "1"));                                                       // the host's own click goes to the game now
            r.Journey.Accept = true;
            r.Journey.Snap = FakeJourney.AtInn(regionChosen: true);
            r.Journey.Calls.Clear();
            r.Step(300);
            Propose(r, Guest, "rest");
            Assert.True(Click(r, "LeaveInn", null));
            r.Step(300);
            Assert.Equal(new[] { "advanceInn" }, r.Journey.Calls);
        }

        [Fact]
        public void New_relationships_are_revealed_and_one_continue_from_anyone_goes_on()
        {
            var r = Make(FakeJourney.AtEmbark());
            r.Journey.Snap.Embark.Relationships = 2;
            r.Step(300);
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "go")));
            r.Step(1000); r.Step(1000); r.Step(1000);
            Assert.Equal(new[] { "reveal" }, r.Journey.Calls);
            r.Journey.Snap.Embark.RelationshipsApplied = true;
            r.Step(1000); r.Step(1000);
            Assert.Equal(new[] { "reveal" }, r.Journey.Calls);                                           // time to read
            Assert.False(Click(r, "Embark", null));                                                      // the game's own button works too
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "go")));
            Assert.Equal(new[] { "reveal", "embark" }, r.Journey.Calls);
        }

        // ---------------------------------------------------------------- no dead ends

        [Fact]
        public void A_choice_with_one_option_is_one_press_from_anyone()
        {
            var snap = FakeJourney.AtNode();
            snap.NodeChoice.Options.RemoveAt(1);                                                         // one selectable option left
            var r = Make(snap);
            var d = D(r);
            Assert.Equal(1, d.GetProperty("options").GetArrayLength());
            Vote(r, Guest, "271");
            Assert.Equal(new[] { "node 271" }, r.Journey.Calls);
            Assert.Equal("resolved", State(r));
        }

        [Fact]
        public void A_question_from_the_game_can_be_answered_on_the_phones_and_without_agreement_it_is_no()
        {
            var r = Make(FakeJourney.WithDialog(FakeJourney.Road()));
            var d = D(r);
            Assert.Equal("dialog", d.GetProperty("moment").GetString());
            Assert.Equal(new[] { "yes:Continue", "no:Leave" }, d.GetProperty("options").EnumerateArray().Select(x => x.GetProperty("id").GetString() + ":" + x.GetProperty("label").GetString()));
            Vote(r, Guest, "yes");
            Vote(r, Host, "no");
            Assert.Equal(new[] { "dialog no" }, r.Journey.Calls);
            Assert.Equal("resolved", State(r));

            var gone = Make(FakeJourney.WithDialog(FakeJourney.Road()));
            gone.Journey.Snap = FakeJourney.Road();                                                      // answered on the PC
            gone.Step(300);
            Assert.True(gone.HasNotice(Guest, DecisionDirector.DialogGone));
            Assert.Empty(gone.Journey.Calls);
        }

        // Play test 2026-12-10: "only Player 1's vote was needed to abandon the run". The host clicking the game's own
        // Yes went straight to the game, so the PC alone answered a question the phones were voting on.
        [Fact]
        public void Abandoning_the_run_needs_every_player_even_when_the_host_clicks_yes_on_the_pc()
        {
            JourneySnapshot abandon = FakeJourney.WithDialog(FakeJourney.Road());
            abandon.Dialog.Type = "AbandonRun";
            var r = Make(abandon);
            Assert.True(Click(r, "DialogYes", "confirm", "AbandonRun"));       // swallowed: it is the host's vote
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("yes", D(r, Host).GetProperty("yourPick").GetString());
            Assert.Equal("open", State(r));                                      // still waiting for Player 2
            Vote(r, Guest, "yes");
            Assert.Equal(new[] { "dialog yes" }, r.Journey.Calls);

            var split = Make(FakeJourney.WithDialog(FakeJourney.Road()));
            Assert.True(Click(split, "DialogYes", "confirm", null));
            Vote(split, Guest, "no");
            Assert.Equal(new[] { "dialog no" }, split.Journey.Calls);           // no agreement: the run goes on

            var phone = Make(FakeJourney.WithDialog(FakeJourney.Road()));      // Player 1 on the phone alone decides nothing either
            Vote(phone, Host, "yes");
            Assert.Empty(phone.Journey.Calls);
            Assert.Equal("open", State(phone));
        }

        // In a fight every road decision is called off, and this one was too: the vote flashed on the phones, and the
        // host's second click on Yes abandoned the run for everyone.
        [Fact]
        public void Abandoning_the_run_in_the_middle_of_a_fight_needs_every_player_too()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            JourneySnapshot abandon = FakeJourney.WithDialog(FakeJourney.Road());
            abandon.Dialog.Type = "AbandonRun";
            r.Journey.Snap = abandon;
            r.Step(1100);                                                        // in a fight the journey is read once a second
            Assert.Equal("open", State(r));                                      // the phones get it without a click on the PC
            Assert.True(Click(r, "DialogYes", "confirm", "AbandonRun"));       // the host's vote
            r.Step(1000); r.Step(1000);
            Assert.Equal("open", State(r));                                      // the fight does not call it off
            Assert.True(Click(r, "DialogYes", "confirm", "AbandonRun"));       // a second click is no answer either
            Assert.Empty(r.Journey.Calls);
            Vote(r, Guest, "yes");
            Assert.Equal(new[] { "dialog yes" }, r.Journey.Calls);

            var click = Make(FakeJourney.Road());                               // the click arrives before the next frame has opened the vote
            click.Show(Fight.Select(Fight.Vann));
            JourneySnapshot again = FakeJourney.WithDialog(FakeJourney.Road());
            again.Dialog.Type = "AbandonRun";
            click.Journey.Snap = again;
            Assert.True(Click(click, "DialogYes", "confirm", "AbandonRun"));
            click.Step(1000);
            Assert.Equal("open", State(click));
            Vote(click, Guest, "no");
            Assert.Equal(new[] { "dialog no" }, click.Journey.Calls);

            var notice = Make(FakeJourney.Road());                              // a notice with one button in a fight is still nobody's vote
            notice.Show(Fight.Select(Fight.Vann));
            JourneySnapshot one = FakeJourney.WithDialog(FakeJourney.Road());
            one.Dialog.HasDecline = false;
            notice.Journey.Snap = one;
            notice.Step(1100); notice.Step(1100);
            Assert.False(Has(notice, Guest));
        }

        [Fact]
        public void A_notice_with_one_button_and_other_dialogs_still_go_straight_to_the_game()
        {
            JourneySnapshot abandon = FakeJourney.WithDialog(FakeJourney.Road());
            abandon.Dialog.Type = "AbandonRun";
            var r = Make(abandon);
            Assert.False(Click(r, "DialogYes", "confirm", "TutorialNotice"));  // not the dialog being voted on
            var notice = Make(FakeJourney.WithDialog(FakeJourney.Road()));
            notice.Journey.Snap.Dialog.HasDecline = false;
            notice.Hub.Pump();
            Assert.False(Click(notice, "DialogYes", "confirm", null));          // a plain notice: nothing to vote on
        }

        // Play test 2026-12-10: "the Denial path in the new game was selected without P2 input". A new game unlocks one
        // expedition; a one-option vote was settled by the first press, so Player 1 (or the PC) chose for everyone.
        [Fact]
        public void The_only_expedition_of_a_new_game_waits_for_every_player()
        {
            var snap = FakeJourney.AtConfession();
            snap.Confession.Options.RemoveAt(1);                                 // only Denial unlocked
            var r = Make(snap);
            Assert.Equal(1, D(r).GetProperty("options").GetArrayLength());
            Assert.True(Click(r, "Confession", "denial"));
            Assert.True(Click(r, "ConfessionConfirm", "denial"));
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("open", State(r));
            Vote(r, Guest, "denial");
            Assert.Equal(new[] { "confession denial", "confirmConfession" }, r.Journey.Calls);
        }

        [Fact]
        public void The_first_fork_of_a_new_run_is_not_picked_by_a_vote_left_from_the_last_run()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Host, "0");
            Vote(r, Guest, "0");
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
            r.Journey.Snap = FakeJourney.Road();
            for (int i = 0; i < 20; i++) r.Step(300);                           // the run ends, a new one starts
            r.Journey.Snap = FakeJourney.AtFork();                              // same fork id as before
            for (int i = 0; i < 4; i++) r.Step(300);
            Assert.Equal("open", State(r));
            Vote(r, Host, "1");
            for (int i = 0; i < 150; i++) r.Step(300);                          // 45 s: Player 2's phone is locked and stops pinging
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);                  // nothing chosen without Player 2
            Assert.Equal("open", State(r));
            Assert.True(Click(r, "Fork", "1"));                                  // the PC does not get round the vote either
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
            Vote(r, Guest, "1");                                                 // Player 2 wakes the phone and votes
            Assert.Equal(new[] { "fork 0", "fork 1" }, r.Journey.Calls);
        }

        // Second report: Player 2 alone left the area and chose the road. Either seat alone decides nothing.
        [Fact]
        public void Player_two_alone_cannot_leave_or_choose_the_road()
        {
            var lair = Make(FakeJourney.WithDialog(FakeJourney.Road(), "lair"));
            Vote(lair, Guest, "no");                                             // "Leave"
            for (int i = 0; i < 100; i++) lair.Step(300);
            Assert.Empty(lair.Journey.Calls);
            Assert.Equal("open", State(lair));

            var quit = Make(FakeJourney.WithDialog(FakeJourney.Road()));        // a yes/no from the game (abandon, leave)
            Vote(quit, Guest, "yes");
            for (int i = 0; i < 100; i++) quit.Step(300);
            Assert.Empty(quit.Journey.Calls);

            var fork = Make(FakeJourney.AtFork());
            Vote(fork, Guest, "2");
            for (int i = 0; i < 100; i++) fork.Step(300);
            Assert.Empty(fork.Journey.Calls);
            Assert.True(Click(fork, "Fork", "2"));                               // the host agrees on the PC: now it goes
            Assert.Equal(new[] { "fork 2" }, fork.Journey.Calls);
        }

        // 2026-12-11: a vote waits for an away player until the host acts. Someone can step away in real life
        // while the others vote; a host who needs to move on presses Play for Them or Remove in F8. Never invisible:
        // the Shared Screen banner and F8's bottom line say who is waited for and what to press.
        [Fact]
        public void A_vote_waits_for_an_away_player_until_the_host_acts_and_says_so_on_the_shared_screen_and_f8()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Host, "1");
            Assert.Equal("Which road? You: Middle road. Waiting for Quinn.", r.Hub.DecisionNotice());
            for (int i = 0; i < 100; i++) r.Step(300);                          // 30 s quiet: Player 2 is away, still waited for
            Assert.Empty(r.Journey.Calls);
            Assert.Contains(Guest, D(r, Host).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal("Which road? You: Middle road. Waiting for Quinn (away): press F8 to play for them.", r.Hub.DecisionNotice());
            Assert.Equal(r.Hub.DecisionNotice(), r.Hub.Panel.Banner);
            Assert.Equal("The vote waits for Quinn, who is away. Play for Them or Remove lets the others go on.", r.Hub.Panel.Status);
            r.Hub.NetClosed(Guest);                                              // the server hangs up the silent line
            for (int i = 0; i < 120; i++) r.Step(60000);                        // two hours: no clock lets the vote go
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("open", D(r, Host).GetProperty("state").GetString());
            Assert.Equal("Which road? You: Middle road. Waiting for Quinn (away): press F8 to play for them.", r.Hub.DecisionNotice());
            Assert.True(r.Hub.SetTakeover(2, true).Ok);                          // Play for Them
            r.Step(300);
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
            r.Step(1000); r.Step(1000); r.Step(1100); r.Step(300);
            Assert.DoesNotContain("waits for", r.Hub.Panel.Status ?? "");

            var back = Make(FakeJourney.AtFork());                               // or the player simply comes back and answers
            Vote(back, Host, "1");
            back.Hub.NetClosed(Guest);
            for (int i = 0; i < 10; i++) back.Step(60000);
            back.Connect(9, back.GuestToken, "Quinn");
            back.Step(300);
            Assert.Equal("Which road? You: Middle road. Waiting for Quinn.", back.Hub.DecisionNotice());
            Vote(back, 9, "1");
            Assert.Equal(new[] { "fork 1" }, back.Journey.Calls);
        }

        // The host plays from their own phone and it went quiet: a click on the PC is still the host's vote.
        [Fact]
        public void A_host_whose_own_phone_is_away_still_votes_by_clicking_on_the_pc()
        {
            var r = Make(FakeJourney.Road());
            r.Connect(5, "", "Ash");
            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(r.S.PendingJoins()[0].PendingId).Code);
            r.Hub.NetClosed(5);
            for (int i = 0; i < 60; i++) { Ping(r, Guest); r.Step(300); }
            Assert.Equal(SeatState.Away, r.S.StateOf(1));
            r.Journey.Snap = FakeJourney.AtFork();
            r.Step(300);
            Vote(r, Guest, "0");
            Assert.Empty(r.Journey.Calls);                                       // the host's seat is waited for too
            Assert.True(Click(r, "Fork", "0"));
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
        }

        // 3 (2026-12-11): quit and menu questions are the host's alone. Never a vote, never held back by one.
        [Theory]
        [InlineData("AbandonRunMainMenu")]
        [InlineData("AbandonRunExitGame")]
        [InlineData("MainMenuExitGame")]
        [InlineData("HostMenu")]
        public void Quit_and_menu_questions_are_the_hosts_alone_even_while_a_vote_is_open(string type)
        {
            JourneySnapshot quit = FakeJourney.WithDialog(FakeJourney.Road());
            quit.Dialog.Type = type;
            var r = Make(quit);
            r.Step(300);
            Assert.False(Has(r, Guest));                                         // no card on the phones
            Assert.False(Click(r, "DialogYes", "confirm", type));               // straight to the game
            Assert.False(Click(r, "DialogNo", "confirm", type));
            Assert.False(r.S.PartyOpen);

            JourneySnapshot both = FakeJourney.WithDialog(FakeJourney.AtFork());
            both.Dialog.Type = type;
            var v = Make(FakeJourney.AtFork());                                  // a fork vote is open, the guest is away
            v.Hub.NetClosed(Guest);
            v.Journey.Snap = both;
            v.Step(300);
            Assert.Equal("fork", D(v, Host).GetProperty("moment").GetString());
            Assert.False(Click(v, "DialogYes", "confirm", type));               // "Finish the open vote first" does not block quitting
            Assert.NotEqual(DecisionDirector.FinishFirst, v.Hub.DecisionNotice());
            Assert.False(Click(v, "DialogYes", "confirm", null));               // also when only the screen read knows the type
            Assert.Empty(v.Journey.Calls);

            var dice = Make(FakeJourney.AtFork());                               // and while the dice are out
            dice.Dice.Rolls.Enqueue(14); dice.Dice.Rolls.Enqueue(9);
            Vote(dice, Guest, "2");
            Click(dice, "Fork", "0");
            dice.Journey.Snap = both;
            Assert.False(Click(dice, "DialogYes", "confirm", type));
        }

        [Theory]
        [InlineData("AbandonRun")]
        [InlineData("DiscardItem")]
        [InlineData("Default")]
        [InlineData("SomethingNew")]
        [InlineData(null)]
        public void Abandon_discard_and_unknown_questions_stay_votes(string type)
        {
            JourneySnapshot q = FakeJourney.WithDialog(FakeJourney.Road());
            q.Dialog.Type = type;
            var r = Make(q);
            Assert.Equal("dialog", D(r).GetProperty("moment").GetString());
            Assert.True(Click(r, "DialogYes", "confirm", type));                 // the host's vote, not the answer
            Assert.Empty(r.Journey.Calls);
            Vote(r, Guest, "yes");
            Assert.Equal(new[] { "dialog yes" }, r.Journey.Calls);
        }

        // play test 2026-12-23, four players: the coach left while one player's phone was reconnecting. Set out waits
        // like a vote does, until the host acts. Retreat and every other ready check do the same (his answer that evening).
        [Fact]
        public void Set_out_and_retreat_wait_for_an_away_player_until_the_host_acts()
        {
            var r = AtInnWithRegions();
            AddDana(r);
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            r.Hub.NetClosed(7);                                                  // Dana's Wi-Fi blips
            r.Hub.Pump();
            Propose(r, Guest, "rest");
            Assert.True(Click(r, "LeaveInn", null));
            Assert.False(Has(r, Guest));                                         // Dana is waited for
            Assert.Contains(3, Seats(r, "awake"));
            for (int i = 0; i < 600; i++) { Ping(r, Guest); r.Step(1000); }      // ten minutes: no clock lets the coach go
            Assert.Contains(3, Seats(r, "awake"));
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "unrest")));
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "rest")));             // the press that took the coach away in the play test
            Assert.True(Click(r, "LeaveInn", null));
            r.Step(300);
            Assert.Empty(r.Journey.Calls);
            Assert.EndsWith("Waiting for Dana (away): press F8 to play for them", r.Hub.Panel.Banner);
            Assert.Equal("The coach waits for Dana, who is away. Play for Them or Remove lets the others go on.", r.Hub.Panel.Status);
            Assert.True(r.Hub.SetTakeover(3, true).Ok);                          // Play for Them on the last one missing: off it goes, once
            r.Step(300); r.Step(300);
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls);

            var kicked = AtInnWithRegions();                                     // Remove does the same
            AddDana(kicked);
            Propose(kicked, Guest, "where:1");
            Click(kicked, "Region", "1");
            kicked.Hub.NetClosed(7);
            Propose(kicked, Guest, "rest");
            Assert.True(Click(kicked, "LeaveInn", null));
            kicked.Step(300);
            Assert.Empty(kicked.Journey.Calls);
            kicked.Hub.KickSeat(3, forget: true);
            kicked.Step(300); kicked.Step(300);
            Assert.Equal(new[] { "region 1" }, kicked.Journey.Calls);

            var early = AtInnWithRegions();                                      // but only when everyone else is ready
            AddDana(early);
            Propose(early, Guest, "where:1");
            Click(early, "Region", "1");
            early.Hub.NetClosed(7);
            Propose(early, Guest, "rest");
            early.Step(300);
            early.Hub.SetTakeover(3, true);
            early.Step(300); early.Step(300);
            Assert.Empty(early.Journey.Calls);                                   // the host has not said so yet
            Assert.True(Click(early, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, early.Journey.Calls);

            var back = AtInnWithRegions();                                       // back again: waited for like anyone
            AddDana(back);
            Propose(back, Guest, "where:1");
            Click(back, "Region", "1");   // the host says where too: everyone does before Set out
            string dana = back.Net.Last(7, "welcome").GetProperty("token").GetString();
            back.Hub.NetClosed(7);
            back.Step(5000);
            back.Connect(8, dana, "Dana");
            for (int i = 0; i < 3; i++) { Ping(back, Guest); Ping(back, 8); back.Step(5000); }
            Propose(back, Guest, "rest");
            Assert.True(Click(back, "LeaveInn", null));
            Assert.Empty(back.Journey.Calls);

            var f = Make(FakeJourney.Road());                                    // retreat
            AddDana(f);
            f.Show(Fight.Select(Fight.Vann));
            Propose(f, Guest, "retreat");
            Assert.True(Click(f, "Retreat", null));
            f.Hub.NetClosed(7);
            f.Hub.Pump();
            for (int i = 0; i < 20; i++) { Ping(f, Guest); f.Step(1000); }
            Assert.Equal(0, f.Journey.Count("retreat"));                         // no clock lets the others go
            Assert.Equal("The party waits for Dana, who is away. Play for Them or Remove lets the others go on.", f.Hub.Panel.Status);
            Assert.True(f.Hub.SetTakeover(3, true).Ok);
            f.Step(300);
            Assert.True(f.Journey.Count("retreat") >= 1);

            var played = AtInnWithRegions();                                     // a played-for seat never holds
            AddDana(played);
            Propose(played, Guest, "where:1");
            Click(played, "Region", "1");   // the host says where too: everyone does before Set out
            played.Hub.SetTakeover(3, true);
            played.Hub.NetClosed(7);
            played.Hub.Pump();
            Propose(played, Guest, "rest");
            Assert.True(Click(played, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, played.Journey.Calls);

            var removed = AtInnWithRegions();                                    // nor a removed one
            AddDana(removed);
            Propose(removed, Guest, "where:1");
            Click(removed, "Region", "1");   // the host says where too: everyone does before Set out
            removed.Hub.KickSeat(3, forget: true);
            removed.Hub.Pump();
            Propose(removed, Guest, "rest");
            Assert.True(Click(removed, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, removed.Journey.Calls);
        }

        [Fact]
        public void An_unanswered_retreat_goes_away_and_cannot_be_asked_again_at_once()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "retreat")));
            for (int i = 0; i < 31; i++) r.Step(1000);
            Assert.False(r.View(Guest).TryGetProperty("decision", out _) && State(r) == "open");
            Assert.Empty(r.Journey.Calls);
            var again = Make(FakeJourney.Road());
            again.Show(Fight.Select(Fight.Vann));
            Propose(again, Guest, "retreat");
            Assert.True(Click(again, "Retreat", null));
            Decline(again, Guest);
            again.Step(1000); again.Step(1000); again.Step(1100); again.Step(300);
            Assert.Equal("busy", Rig.Code(Propose(again, Guest, "retreat")));
        }

        // ---------------------------------------------------------------- holes found by the review of 2026-12-11

        private static void AddDana(Rig r)
        {
            r.Connect(7, "", "Dana");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            r.Step(300);
        }

        private static void Ping(Rig r, int conn) { r.SayRaw(conn, "{\"type\":\"ping\"}"); }

        // 1. The phone was already quiet (15 s without a ping, line open) when the question came up: no vote opened
        // and the host's click went straight to the game.
        [Fact]
        public void A_phone_already_quiet_when_the_question_appears_still_gets_the_vote()
        {
            var r = Make(FakeJourney.Road());
            for (int i = 0; i < 60; i++) r.Step(300);                           // 18 s: Player 2's phone is in a pocket
            Assert.Equal(SeatState.Away, r.S.StateOf(2));
            r.Journey.Snap = FakeJourney.AtFork();
            r.Step(300);
            Assert.True(r.S.PartyOpen);                                          // the vote opens all the same
            Assert.True(Click(r, "Fork", "0"));                                  // and the host's click is a vote, not the answer
            Assert.Empty(r.Journey.Calls);
            Vote(r, Guest, "0");
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);

            var fast = Make(FakeJourney.Road());
            for (int i = 0; i < 60; i++) fast.Step(300);
            fast.Journey.Snap = FakeJourney.AtFork();                            // the click beats the next look at the game
            Assert.True(Click(fast, "Fork", "0"));
            Assert.Empty(fast.Journey.Calls);
            Assert.True(fast.S.PartyOpen);
        }

        // 2. While ANOTHER vote was open the host could answer Yes to "abandon the run?" alone, and sign the expedition.
        [Fact]
        public void While_another_vote_is_open_the_host_cannot_say_yes_to_a_game_question_alone()
        {
            var r = Make(FakeJourney.AtFork());
            r.Journey.Snap = FakeJourney.WithDialog(FakeJourney.AtFork());
            r.Journey.Snap.Dialog.Type = "AbandonRun";
            r.Step(300);
            Assert.Equal("fork", D(r).GetProperty("moment").GetString());
            Assert.True(Click(r, "DialogYes", "confirm", "AbandonRun"));         // swallowed
            Assert.Equal(DecisionDirector.FinishFirst, r.Hub.DecisionNotice());
            Assert.False(Click(r, "DialogNo", "confirm", "AbandonRun"));         // No is always allowed
            Assert.Empty(r.Journey.Calls);
            Assert.Equal("open", State(r));
            r.Step(1000); r.Step(1000); r.Step(1100);
            Assert.StartsWith("Which road?", r.Hub.DecisionNotice());             // the banner goes back to the vote

            var dice = Make(FakeJourney.AtFork());                               // the same while the dice are out
            dice.Dice.Rolls.Enqueue(14); dice.Dice.Rolls.Enqueue(9);
            Vote(dice, Guest, "2");
            Click(dice, "Fork", "0");
            dice.Journey.Snap = FakeJourney.WithDialog(FakeJourney.AtFork());
            Assert.True(Click(dice, "DialogYes", "confirm", "AbandonRun"));
            Assert.False(Click(dice, "DialogNo", "confirm", "AbandonRun"));
            Assert.Empty(dice.Journey.Calls);

            var sign = Make(FakeJourney.WithDialog(FakeJourney.AtConfession())); // a question is being voted on: the expedition is not signed meanwhile
            Assert.Equal("dialog", D(sign).GetProperty("moment").GetString());
            Assert.True(Click(sign, "ConfessionConfirm", "denial"));
        }

        // 4. Found in review: the friend closes the tab, the host lets them in, then a fork vote. The seat has no
        // connection. It holds the vote like any away player (2026-12-11), but never invisibly: it shows as
        // Away, and the Shared Screen and F8 name it and say what to press.
        [Fact]
        public void A_device_let_in_after_it_left_holds_the_vote_visibly_until_the_host_acts()
        {
            var r = Make(FakeJourney.AtFork());
            r.Connect(7, "", "Dana");
            int waiting = r.S.PendingJoins()[0].PendingId;
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            Assert.Single(r.S.PendingJoins());                                   // the request stays while the phone is away
            Assert.Equal("Dana" + CoopHub.PhoneAsleep, r.Hub.Panel.Pending.Single(p => p.Id == waiting).Name);
            Assert.Equal("Dana (phone asleep)", r.Hub.GetPendingDetails().Single(p => p.Id == waiting).Name);
            Assert.Equal(JoinCode.Seated, r.Hub.ApprovePending(waiting).Code);   // Let Them In works all the same
            Assert.True(r.S.SeatExists(3));
            Vote(r, Guest, "0");
            Click(r, "Fork", "0");
            for (int i = 0; i < 30; i++) { Ping(r, Guest); r.Step(10000); }      // five minutes
            Assert.Empty(r.Journey.Calls);                                       // seat 3 is waited for
            Assert.Equal(SeatState.Away, r.S.StateOf(3));                        // and shown as away, not as connected
            Assert.False(r.Hub.Panel.Seats.Single(x => x.Seat == 3).Connected);
            Assert.Equal("Which road? You: Left road. Waiting for Dana (away): press F8 to play for them.", r.Hub.DecisionNotice());
            Assert.Equal("The vote waits for Dana, who is away. Play for Them or Remove lets the others go on.", r.Hub.Panel.Status);
            Assert.True(r.Hub.KickSeat(3, forget: true));                        // Remove
            r.Step(300);
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);

            // However a seat ends up without a connection, it shows as Away within a second and is named the same way.
            var b = Make(FakeJourney.AtFork());
            int direct = b.S.RequestJoin(b.S.SessionToken, "Dana").PendingId;
            b.S.ApproveSeat(Session.HostSeat, direct);
            Vote(b, Guest, "0");
            Click(b, "Fork", "0");
            Ping(b, Guest); b.Step(1100);
            Assert.Equal(SeatState.Away, b.S.StateOf(3));
            Assert.Contains("Waiting for Dana (away): press F8 to play for them.", b.Hub.DecisionNotice());
            b.Hub.SetTakeover(3, true);                                          // Play for Them
            b.Step(300);
            Assert.Equal(new[] { "fork 0" }, b.Journey.Calls);
        }

        [Fact]
        public void A_phone_that_locks_while_waiting_comes_back_to_the_same_request()
        {
            var r = new Rig(sealedLinks: true);
            r.Connect(7, "", "Dana");
            int waiting = r.S.PendingJoins()[0].PendingId;
            string token = r.Net.Last(7, "welcome").GetProperty("token").GetString();
            r.Hub.NetClosed(7);
            r.Step(1000);
            Assert.EndsWith(CoopHub.PhoneAsleep, r.Hub.Panel.Pending.Single().Name);
            r.Connect(8, token, "Dana");                                         // the phone wakes: its token is enough
            var w = r.Net.Last(8, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(waiting, r.S.PendingJoins().Single().PendingId);        // the same request, not a new one
            r.Step(1000);
            Assert.Equal("Dana", r.Hub.Panel.Pending.Single().Name);
            Assert.Equal(JoinCode.Seated, r.Hub.ApprovePending(waiting).Code);
            Assert.Equal("seated", r.Net.Last(8, "welcome").GetProperty("status").GetString());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_phone_accepted_while_it_was_away_walks_straight_in_when_it_wakes(bool asHost)
        {
            var r = new Rig(sealedLinks: true);
            r.Connect(7, "", "Dana");
            int waiting = r.S.PendingJoins()[0].PendingId;
            string token = r.Net.Last(7, "welcome").GetProperty("token").GetString();
            r.Hub.NetClosed(7);
            r.Step(1000);
            JoinResult j = asHost ? r.Hub.ClaimHost(waiting) : r.Hub.ApprovePending(waiting);   // "This is my own phone" / Let Them In
            Assert.Equal(JoinCode.Seated, j.Code);
            Assert.Empty(r.S.PendingJoins());
            r.Step(30000);
            r.Connect(8, token, "Dana");                                         // no asking again
            var w = r.Net.Last(8, "welcome");
            Assert.Equal("seated", w.GetProperty("status").GetString());
            Assert.Equal(asHost ? 1 : 3, w.GetProperty("seat").GetInt32());
            Assert.True(r.View(8).TryGetProperty("v", out _));                   // and it has its view
            Assert.Equal(SeatState.Connected, r.S.StateOf(asHost ? 1 : 3));
        }

        [Fact]
        public void A_waiting_request_with_no_device_expires_after_five_minutes_and_can_be_refused_before()
        {
            var r = Make(FakeJourney.Road());
            r.Connect(7, "", "Dana");
            int waiting = r.S.PendingJoins()[0].PendingId;
            string token = r.Net.Last(7, "welcome").GetProperty("token").GetString();
            r.Hub.NetClosed(7);
            r.Step(1000);
            for (int i = 0; i < 29; i++) { Ping(r, Guest); r.Step(10000); }      // 4 min 51 s
            Assert.Single(r.S.PendingJoins());
            for (int i = 0; i < 2; i++) { Ping(r, Guest); r.Step(10000); }
            Assert.Empty(r.S.PendingJoins());                                    // gone by itself
            Assert.Empty(r.Hub.Panel.Pending);
            JoinResult j = r.Hub.ApprovePending(waiting);
            Assert.Equal(JoinCode.Rejected, j.Code);
            Assert.Equal(CoopHub.NoLongerWaiting, j.Message);
            Assert.Equal(CoopHub.NoLongerWaiting, r.Hub.ClaimHost(waiting).Message);
            Assert.False(r.S.SeatExists(3));
            r.Connect(8, token, "Dana");                                         // much later: an ordinary new request
            Assert.Equal("pending", r.Net.Last(8, "welcome").GetProperty("status").GetString());
            Assert.NotEqual(waiting, r.S.PendingJoins().Single().PendingId);

            var no = Make(FakeJourney.Road());
            no.Connect(7, "", "Dana");
            int asleep = no.S.PendingJoins()[0].PendingId;
            no.Hub.NetClosed(7);
            no.Step(1000);
            Assert.True(no.Hub.RejectPending(asleep));                           // the host can still say No
            Assert.Empty(no.S.PendingJoins());
            Assert.Equal(CoopHub.NoLongerWaiting, no.Hub.ApprovePending(asleep).Message);
        }

        // 5. A yes meant for one question from the game was given to the next one.
        [Fact]
        public void An_answer_to_one_game_question_is_never_given_to_another()
        {
            JourneySnapshot first = FakeJourney.WithDialog(FakeJourney.Road());
            first.Dialog.Type = "DiscardItem"; first.Dialog.Title = "Discard?";
            JourneySnapshot second = FakeJourney.WithDialog(FakeJourney.Road());
            second.Dialog.Type = "AbandonRun"; second.Dialog.Title = "Abandon the run?";

            var r = Make(first);
            string id = D(r).GetProperty("id").GetString();
            Vote(r, Guest, "yes");
            r.Journey.Snap = second;                                             // the game moved on to another question
            r.Step(300);
            Assert.True(r.HasNotice(Guest, DecisionDirector.DialogGone));
            Assert.Empty(r.Journey.Calls);
            r.Step(300);
            Assert.NotEqual(id, D(r).GetProperty("id").GetString());             // the new question is a new vote
            Assert.Equal(0, D(r).GetProperty("picks").GetArrayLength());

            var late = Make(first);
            Vote(late, Guest, "yes");
            late.Journey.Snap = second;                                          // changed, and nobody has looked yet
            Vote(late, Host, "yes");                                             // the last yes arrives in that same moment
            Assert.Empty(late.Journey.Calls);
        }

        // 6. "Set out" stalled on a player who had just dropped, and switched "Play for Them" off.
        [Fact]
        public void Setting_out_does_not_wait_for_someone_who_just_dropped_and_leaves_play_for_them_on()
        {
            var r = AtInnWithRegions();
            AddDana(r);
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");   // the host says where too: everyone does before Set out
            r.Hub.SetTakeover(3, true);
            Propose(r, Guest, "rest");
            Assert.True(Click(r, "LeaveInn", null));
            Assert.True(r.S.IsTakenOver(3));                                     // the host still plays for Dana
            Assert.Equal("resolved", State(r));
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls);

            var gone = AtInnWithRegions();
            AddDana(gone);
            Propose(gone, Guest, "where:1");
            Click(gone, "Region", "1");   // the host says where too: everyone does before Set out
            gone.Hub.NetClosed(7);
            gone.Hub.SetTakeover(3, true);
            Propose(gone, Guest, "rest");
            Assert.True(Click(gone, "LeaveInn", null));
            Assert.Equal("resolved", State(gone));                               // the region vote does not wait for Dana either
            Assert.Equal(new[] { "region 1" }, gone.Journey.Calls);
        }

        // The host's own phone dropped (play test 2026-12-23, exactly this order): seats 2 and 3 were ready, 3 took it back
        // and pressed again. The host is waited for, and can still say so by pressing Embark on the PC.
        [Fact]
        public void The_coach_waits_for_the_host_whose_own_phone_dropped()
        {
            var r = AtInnWithRegions();
            r.Connect(5, "", "Ash");
            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(r.S.PendingJoins()[0].PendingId).Code);
            AddDana(r);
            foreach (int conn in new[] { Guest, 5, 7 }) Assert.Equal("ok", Rig.Code(Propose(r, conn, "where:1")));
            Propose(r, Guest, "rest");
            Propose(r, 7, "rest");
            r.Hub.NetClosed(5);
            for (int i = 0; i < 30; i++) { Ping(r, Guest); Ping(r, 7); r.Step(1000); }
            Assert.Equal(SeatState.Away, r.S.StateOf(1));
            Propose(r, 7, "unrest");
            Propose(r, 7, "rest");
            r.Step(300);
            Assert.Empty(r.Journey.Calls);
            Assert.Equal(new[] { 1 }, Seats(r, "awake"));
            Assert.True(Click(r, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls);
        }

        // A phone that went to sleep after its player got ready: the wish still counts, and the player is not called "back".
        [Fact]
        public void A_ready_players_region_counts_after_their_phone_went_to_sleep()
        {
            var r = AtInnWithRegions();
            AddDana(r);
            Propose(r, Guest, "where:1");
            Propose(r, 7, "where:1");
            Click(r, "Region", "0");
            Propose(r, 7, "rest");
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            Propose(r, Guest, "rest");
            Assert.True(Click(r, "LeaveInn", null));
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls.FindAll(c => c.StartsWith("region ")));  // 2 against 1, no dice
            Assert.Equal(SeatState.Away, r.S.StateOf(3));
        }

        // 7. A removed player's "ready" and region wish passed to whoever got that seat number next.
        [Fact]
        public void A_removed_players_ready_and_wish_do_not_pass_to_the_next_player_in_that_seat()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
            Propose(r, Guest, "rest");
            Assert.True(r.Hub.KickSeat(2, true));
            r.Connect(8, "", "Zed");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            r.Step(300);
            Assert.Equal("Zed", r.S.NameOf(2));
            var p = r.View(8).GetProperty("place");
            Assert.Equal(0, p.GetProperty("resting").GetArrayLength());
            Assert.Equal(0, p.GetProperty("wishes").GetArrayLength());
            Assert.Contains(2, p.GetProperty("awake").EnumerateArray().Select(x => x.GetInt32()));
        }

        // 8. A seat the host plays for kept its earlier pick: the host rolled dice against an absent player.
        [Fact]
        public void Playing_for_someone_withdraws_the_pick_they_made_before()
        {
            var r = Make(FakeJourney.AtFork());
            AddDana(r);
            Vote(r, 7, "2");
            r.Hub.SetTakeover(3, true);
            Vote(r, Guest, "0");
            Assert.True(Click(r, "Fork", "0"));
            Assert.Equal("agreed", D(r).GetProperty("result").GetProperty("how").GetString());
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
        }

        // 11. "Already handled" was only forgotten while a guest was connected, so the next Lair prompt got no vote.
        [Fact]
        public void The_next_lair_prompt_is_voted_on_even_if_the_guest_was_away_in_between()
        {
            var r = Make(FakeJourney.WithDialog(FakeJourney.Road(), "lair"));
            Vote(r, Guest, "yes");
            Assert.True(Click(r, "DialogYes", "lair"));
            Assert.Equal(new[] { "dialog yes" }, r.Journey.Calls);
            r.Hub.NetClosed(Guest);
            r.Hub.Pump();
            r.Step(61000);                                                       // Player 2 is gone for good
            r.Journey.Snap = FakeJourney.Road();
            r.Step(300); r.Step(300);
            r.Journey.Snap = FakeJourney.WithDialog(FakeJourney.Road(), "lair"); // the next Lair fight is won
            r.Step(300);
            r.Connect(9, r.GuestToken, "Quinn");                                 // and Player 2 is back
            r.Step(300);
            Assert.Equal("lair", r.View(9).GetProperty("decision").GetProperty("moment").GetString());
            Assert.Equal("open", r.View(9).GetProperty("decision").GetProperty("state").GetString());
        }

        // 12. After a tie nobody could roll for a tied player who had left or is played for (until the 45 s fallback).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void After_a_tie_the_hosts_press_counts_when_a_tied_player_is_gone_or_played_for(bool gone)
        {
            var r = Make(FakeJourney.AtFork());
            AddDana(r);
            r.Dice.Rolls.Enqueue(3); r.Dice.Rolls.Enqueue(12); r.Dice.Rolls.Enqueue(12);
            r.Dice.Rolls.Enqueue(5); r.Dice.Rolls.Enqueue(17);
            Vote(r, Guest, "2");
            Vote(r, 7, "1");
            Click(r, "Fork", "0");
            r.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 25; i++) { Ping(r, Guest); Ping(r, 7); r.Step(200); }
            r.Hub.RollDice(Session.HostSeat, null);                              // both tied players are here: not the host's roll
            r.Step(0);
            Assert.Equal("roll", D(r, 7).GetProperty("state").GetString());
            if (gone) { r.Hub.NetClosed(Guest); r.Hub.Pump(); } else r.Hub.SetTakeover(2, true);
            r.Step(0);
            Assert.Equal("Roll for Quinn", r.Hub.RollingDice().HostPress);       // the Shared Screen's button
            r.Hub.RollDice(Session.HostSeat, null);
            r.Step(0);
            var d = D(r, 7);
            Assert.Equal("roll", d.GetProperty("state").GetString());            // Quinn's die is thrown; Dana, who is here, throws her own
            Assert.True(d.GetProperty("part").GetBoolean());
            Assert.Equal(new[] { 3 }, d.GetProperty("tied").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(new[] { "2:5" }, d.GetProperty("dice")[1].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));
            Assert.Null(r.Hub.RollingDice().HostPress);
            Assert.Equal("Waiting for Dana to roll.", r.Hub.RollingDice().Note);
            r.Hub.RollDice(Session.HostSeat, null);                              // not the host's to throw
            r.Step(0);
            Assert.Equal("roll", D(r, 7).GetProperty("state").GetString());
            r.Hub.RollDice(3, null);
            r.Step(0);
            Assert.Equal("resolved", D(r, 7).GetProperty("state").GetString());
            Assert.Equal(3, D(r, 7).GetProperty("result").GetProperty("winnerSeat").GetInt32());
        }

        // The 45 s fallback is for players who are here and not pressing. For a tied player who is away nothing rolls
        // until the host presses "Roll for <name>".
        [Fact]
        public void After_a_tie_the_dice_never_roll_by_themselves_for_a_player_who_is_away()
        {
            var r = Make(FakeJourney.AtFork());
            AddDana(r);
            r.Dice.Rolls.Enqueue(3); r.Dice.Rolls.Enqueue(12); r.Dice.Rolls.Enqueue(12);
            r.Dice.Rolls.Enqueue(5); r.Dice.Rolls.Enqueue(17);
            Vote(r, Guest, "2");
            Vote(r, 7, "1");
            Click(r, "Fork", "0");
            r.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 25; i++) { Ping(r, Guest); Ping(r, 7); r.Step(200); }
            r.Hub.NetClosed(Guest);                                              // Quinn, tied, drops out
            r.Step(0);
            Assert.Equal("Which road? Tie! Quinn and Dana roll again. Quinn is away: press Roll for them.", r.Hub.DecisionNotice());
            for (int i = 0; i < 600; i++) { Ping(r, 7); r.Step(1000); }          // ten minutes: Dana, who is here and not pressing, got the 45 s roll
            Assert.Equal("roll", D(r, 7).GetProperty("state").GetString());
            Assert.Empty(r.Journey.Calls);
            Assert.Equal(new[] { "3:17" }, Rolled(D(r, 7), 1));                  // Quinn's die still lies there
            Assert.Equal("The dice wait for Quinn, who is away. Press Roll for Quinn on the Shared Screen.", r.Hub.Panel.Status);
            Assert.Equal(new[] { 2 }, D(r, 7).GetProperty("held").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal("Which road? Tie! Quinn rolls again. Quinn is away: press Roll for them.", r.Hub.DecisionNotice());
            r.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 40; i++) { Ping(r, 7); r.Step(200); }
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);

            var here = Make(FakeJourney.AtFork());                               // both tied players here, nobody presses: 45 s, as before
            AddDana(here);
            here.Dice.Rolls.Enqueue(3); here.Dice.Rolls.Enqueue(12); here.Dice.Rolls.Enqueue(12);
            here.Dice.Rolls.Enqueue(5); here.Dice.Rolls.Enqueue(17);
            Vote(here, Guest, "2");
            Vote(here, 7, "1");
            Click(here, "Fork", "0");
            here.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 60; i++) { Ping(here, Guest); Ping(here, 7); here.Step(1000); }
            Assert.Equal(new[] { "fork 1" }, here.Journey.Calls);
        }

        // 2026-12-11: an away player's die is thrown by the host only, on the first throw as after a tie. A present
        // player's press throws the dice of the players who are here; the roll goes on once every die is thrown.
        private static string[] Rolled(JsonElement d, int round = 0)
        {
            return d.GetProperty("dice")[round].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()).ToArray();
        }
        private static int[] Ints(JsonElement d, string key) { return d.GetProperty(key).EnumerateArray().Select(x => x.GetInt32()).ToArray(); }

        private Rig ThreeWaySplit(params int[] rolls)
        {
            var r = Make(FakeJourney.AtFork());
            AddDana(r);
            foreach (int v in rolls) r.Dice.Rolls.Enqueue(v);
            Vote(r, Guest, "2");
            Vote(r, 7, "1");
            Assert.True(Click(r, "Fork", "0"));
            return r;
        }

        [Fact]
        public void On_the_first_throw_a_guests_press_throws_the_present_dice_and_only_the_host_throws_an_away_players()
        {
            var r = ThreeWaySplit(3, 17, 9);                                     // seats 1, 2, 3
            r.Hub.NetClosed(7);                                                  // Dana is away before anyone rolls
            r.Hub.Pump();
            r.Step(0);
            var d = D(r);
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.Equal(new[] { 3 }, Ints(d, "held"));
            Assert.False(d.TryGetProperty("dice", out _));
            Assert.Equal("Which road? It's a tie. Anyone can press Roll. Dana is away: press Roll for them.", r.Hub.DecisionNotice());
            Assert.Equal("Roll the dice", r.Hub.RollingDice().HostPress);

            r.Hub.RollDice(2, d.GetProperty("id").GetString());                  // Quinn presses on the phone
            r.Step(0);
            d = D(r);
            Assert.Equal("roll", d.GetProperty("state").GetString());            // not settled: Dana's die still lies there
            Assert.True(d.GetProperty("part").GetBoolean());
            Assert.Equal(new[] { "1:3", "2:17" }, Rolled(d));                    // Dana's number is not sent
            Assert.Equal(new[] { 3 }, Ints(d, "held"));
            Assert.Equal("Roll for Dana", r.Hub.RollingDice().HostPress);
            Assert.Equal("Which road? It's a tie. Dana is away: press Roll for them.", r.Hub.DecisionNotice());
            Assert.Equal("The dice wait for Dana, who is away. Press Roll for Dana on the Shared Screen.", r.Hub.Panel.Status);
            r.Hub.RollDice(2, null);                                             // a guest cannot throw it
            for (int i = 0; i < 600; i++) { Ping(r, Guest); r.Step(1000); }      // nor ten minutes
            Assert.Equal("roll", State(r));
            Assert.Empty(r.Journey.Calls);

            r.Hub.RollDice(Session.HostSeat, null);                              // "Roll for Dana"
            r.Step(0);
            d = D(r);
            Assert.Equal("resolved", d.GetProperty("state").GetString());
            Assert.Equal(2, d.GetProperty("result").GetProperty("winnerSeat").GetInt32());
            Assert.Null(r.Hub.RollingDice().HostPress);
            for (int i = 0; i < 40; i++) { Ping(r, Guest); r.Step(200); }
            Assert.Equal(new[] { "fork 2" }, r.Journey.Calls);
        }

        [Fact]
        public void A_host_alone_at_the_pc_throws_their_own_die_then_rolls_for_everyone_who_is_away()
        {
            var r = ThreeWaySplit(3, 17, 9);
            r.Hub.NetClosed(Guest);
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            r.Step(0);
            Assert.Equal("Roll the dice", r.Hub.RollingDice().HostPress);
            for (int i = 0; i < 50; i++) r.Step(1000);                           // 45 s: the host is here and not pressing, so the host's own die rolls
            Assert.Equal(new[] { "1:3" }, Rolled(D(r, Host)));
            Assert.Equal("Roll for Quinn and Dana", r.Hub.RollingDice().HostPress);   // one press for those away, as after a tie
            for (int i = 0; i < 300; i++) r.Step(1000);                          // and nothing more by itself
            Assert.Equal(new[] { "1:3" }, Rolled(D(r, Host)));
            Assert.Equal("The dice wait for Quinn and Dana, who are away. Press Roll for Quinn and Dana on the Shared Screen.", r.Hub.Panel.Status);
            r.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Equal(new[] { "fork 2" }, r.Journey.Calls);

            var gamepad = ThreeWaySplit(3, 17, 9);                               // a host on a gamepad: choosing again is the press
            gamepad.Hub.NetClosed(Guest);
            gamepad.Hub.NetClosed(7);
            gamepad.Hub.Pump();
            for (int i = 0; i < 5; i++) gamepad.Step(200);
            Assert.True(Click(gamepad, "Fork", "0"));
            Assert.True(Click(gamepad, "Fork", "0"));                            // at once again: not a second press
            Assert.Equal(new[] { "1:3" }, Rolled(D(gamepad, Host)));
            for (int i = 0; i < 5; i++) gamepad.Step(200);
            Assert.True(Click(gamepad, "Fork", "0"));
            Assert.Equal("resolved", D(gamepad, Host).GetProperty("state").GetString());
        }

        [Fact]
        public void A_host_whose_own_phone_is_away_rolls_on_the_pc_and_a_guests_press_still_throws_the_hosts_die()
        {
            var r = Make(FakeJourney.AtFork());
            r.Connect(5, "", "Ash");
            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(r.S.PendingJoins()[0].PendingId).Code);
            r.Hub.NetClosed(5);
            r.Hub.Pump();
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Assert.Equal(SeatState.Away, r.S.StateOf(1));
            Assert.True(Click(r, "Fork", "0"));
            r.Hub.NetClosed(5); r.Hub.Pump();
            Assert.Empty(Ints(D(r), "held"));                                    // the host sits at the PC: never "away" for the dice
            Assert.Equal("Roll the dice", r.Hub.RollingDice().HostPress);
            r.Hub.RollDice(Session.HostSeat, null);                              // the Shared Screen's button
            r.Step(0);
            Assert.Equal("resolved", State(r));
        }

        [Fact]
        public void An_away_player_who_comes_back_before_the_host_rolls_throws_their_own_die()
        {
            var r = ThreeWaySplit(3, 17, 9);
            string dana = r.Net.Last(7, "welcome").GetProperty("token").GetString();
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            r.Hub.RollDice(2, null);
            r.Step(0);
            Assert.Equal(new[] { 3 }, Ints(D(r), "held"));
            r.Connect(8, dana, "Dana");                                          // back mid-roll
            r.Step(300);
            var d = r.View(8).GetProperty("decision");
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.Empty(Ints(d, "held"));                                       // her die is hers again
            Assert.Equal(new[] { "1:3", "2:17" }, Rolled(d));
            Assert.Equal("Roll the dice", r.Hub.RollingDice().HostPress);        // no longer "Roll for Dana": she is here
            Assert.Equal("Which road? It's a tie. Waiting for Dana to roll.", r.Hub.DecisionNotice());
            r.Hub.RollDice(3, null);
            r.Step(0);
            Assert.Equal("resolved", r.View(8).GetProperty("decision").GetProperty("state").GetString());
        }

        [Fact]
        public void A_player_removed_mid_roll_drops_out_at_once_and_the_rest_is_settled_again()
        {
            var r = ThreeWaySplit(3, 17, 9, 6, 11);                              // then the new roll: seats 1 and 2
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            r.Hub.RollDice(2, null);
            r.Step(0);
            Assert.Equal(new[] { "1:3", "2:17" }, Rolled(D(r)));
            string id = D(r).GetProperty("id").GetString();
            Assert.True(r.Hub.KickSeat(3, forget: true));                        // Remove in F8
            r.Step(0);
            var d = D(r);
            Assert.Equal(id, d.GetProperty("id").GetString());                   // the same decision
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.False(d.TryGetProperty("dice", out _));                       // the dice lie ready again, without Dana
            Assert.Empty(Ints(d, "held"));
            Assert.Equal(new[] { 2, 2 }, r.Hub.RollingDice().Rounds[0].Select(x => x.Seat).Concat(new[] { r.Hub.RollingDice().Rounds[0].Count }).Skip(1).ToArray());
            Assert.True(r.HasNotice(Guest, "Dana" + DecisionDirector.RolledAgain));
            r.Hub.RollDice(2, null);
            for (int i = 0; i < 40; i++) { Ping(r, Guest); r.Step(200); }
            Assert.Equal(new[] { "fork 2" }, r.Journey.Calls);                   // 6 against 11: Quinn's road

            var four = Make(FakeJourney.AtFork());                               // two against two, then 2 to 1: no dice left to roll
            AddDana(four);
            four.Connect(8, "", "Bo");
            four.Hub.ApprovePending(four.S.PendingJoins()[0].PendingId);
            four.Step(300);
            foreach (int v in new[] { 3, 17, 9, 4 }) four.Dice.Rolls.Enqueue(v);
            Vote(four, Guest, "0");
            Vote(four, 7, "1");
            Vote(four, 8, "1");
            Click(four, "Fork", "0");
            Assert.Equal("roll", State(four));
            four.Hub.KickSeat(3, forget: true);
            four.Step(0);
            Assert.Equal("majority", D(four).GetProperty("result").GetProperty("how").GetString());
            Assert.Equal(new[] { "fork 0" }, four.Journey.Calls);
            Assert.Null(four.Hub.RollingDice());
            Assert.True(four.HasNotice(Guest, "Dana" + DecisionDirector.DecidedWithout));
        }

        // 2026-12-23: the most votes win, the dice only settle a tie.
        [Fact]
        public void Two_against_one_takes_the_road_at_once_and_no_dice_come_out()
        {
            var r = Make(FakeJourney.AtFork());
            AddDana(r);
            Vote(r, Guest, "2");
            Vote(r, 7, "2");
            Assert.Equal("open", State(r));                                      // the host is still waited for
            Assert.True(Click(r, "Fork", "0"));
            Assert.Equal("majority", D(r).GetProperty("result").GetProperty("how").GetString());
            Assert.Null(r.Hub.RollingDice());
            Assert.Equal(new[] { "fork 2" }, r.Journey.Calls);
        }

        [Fact]
        public void Two_players_cannot_abandon_the_run_over_a_third()
        {
            JourneySnapshot abandon = FakeJourney.WithDialog(FakeJourney.Road());
            abandon.Dialog.Type = "AbandonRun";
            var r = Make(abandon);
            AddDana(r);
            Vote(r, Guest, "yes");
            Vote(r, 7, "no");
            Click(r, "DialogYes", "confirm", "AbandonRun");
            Assert.Equal("split", D(r).GetProperty("result").GetProperty("how").GetString());
            Assert.Equal(new[] { "dialog no" }, r.Journey.Calls);
            Assert.False(r.HasNotice(Guest, "Most votes: Yes (2 of 3)"));
        }

        [Fact]
        public void The_region_most_players_want_wins_without_dice()
        {
            var r = AtInnWithRegions();
            AddDana(r);
            Propose(r, Guest, "where:1");
            Propose(r, 7, "where:1");
            Click(r, "Region", "0");
            Propose(r, Guest, "rest");
            Propose(r, 7, "rest");
            Click(r, "LeaveInn", null);
            r.Hub.Pump();
            Assert.Null(r.Hub.RollingDice());
            Assert.Contains("region 1", r.Journey.Calls);
        }

        [Fact]
        public void A_tie_round_after_a_die_the_host_threw_waits_for_the_host_again()
        {
            var r = ThreeWaySplit(12, 5, 12, 4, 15);                             // Ash and Dana tie; then Dana wins
            r.Hub.NetClosed(7);
            r.Hub.Pump();
            r.Hub.RollDice(2, null);                                             // Quinn: the present dice
            r.Step(0);
            r.Hub.RollDice(Session.HostSeat, null);                              // "Roll for Dana"
            r.Step(0);
            Assert.Equal("rolling", State(r));
            for (int i = 0; i < 25; i++) { Ping(r, Guest); r.Step(200); }
            var d = D(r);
            Assert.Equal("roll", d.GetProperty("state").GetString());
            Assert.Equal(new[] { 1, 3 }, Ints(d, "tied"));
            Assert.Equal(new[] { 3 }, Ints(d, "held"));
            Assert.Equal("Roll again", r.Hub.RollingDice().HostPress);           // the host is tied: own die first
            r.Hub.RollDice(2, null);                                             // Quinn is not in the tie
            r.Step(0);
            Assert.False(D(r).TryGetProperty("part", out _));
            r.Hub.RollDice(Session.HostSeat, null);
            r.Step(0);
            d = D(r);
            Assert.Equal(new[] { "1:4" }, Rolled(d, 1));
            Assert.Equal(new[] { 3 }, Ints(d, "tied"));
            Assert.Equal("Roll for Dana", r.Hub.RollingDice().HostPress);
            for (int i = 0; i < 300; i++) { Ping(r, Guest); r.Step(1000); }
            Assert.Equal("roll", State(r));
            r.Hub.RollDice(Session.HostSeat, null);
            for (int i = 0; i < 40; i++) { Ping(r, Guest); r.Step(200); }
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
        }

        [Fact]
        public void A_played_for_players_die_is_the_hosts_to_throw_and_their_own_press_does_nothing()
        {
            var r = ThreeWaySplit(3, 17, 9);
            r.Hub.SetTakeover(3, true);                                          // after the picks were in: Dana keeps her die
            r.Step(0);
            Assert.Equal(new[] { 3 }, Ints(D(r), "held"));
            r.Hub.RollDice(3, null);
            r.Step(0);
            Assert.False(D(r).TryGetProperty("dice", out _));
            r.Hub.RollDice(Session.HostSeat, null);
            r.Step(0);
            Assert.Equal("Roll for Dana", r.Hub.RollingDice().HostPress);
            r.Hub.RollDice(Session.HostSeat, null);
            r.Step(0);
            Assert.Equal("resolved", State(r));
        }

        // 14. After a game update some of the game's own controls may no longer be caught: say so on the F8 panel.
        [Fact]
        public void Missing_vote_hooks_are_named_in_plain_words_for_the_f8_panel()
        {
            Assert.Null(Dd2CouchCoopPlus.Plugin.InputGuard.VoteGaps.Line(new string[0], new string[0]));
            string line = Dd2CouchCoopPlus.Plugin.InputGuard.VoteGaps.Line(
                new[] { "RoadIndicatorUIBhv.OnClick", "ConfirmationDialogBhv.OnConfirmPressed (patch failed)", "ConfirmationDialogBhv.OnDeclinePressed" },
                new[] { "region card" });
            Assert.Equal("Group votes are off for: road forks, the game's yes/no questions, the next region. The host's click decides there. Update the mod.", line);

            var r = Make(FakeJourney.Road());
            Assert.DoesNotContain("Group votes are off", r.Hub.Panel.Status);
            r.Hub.VoteGaps = () => line;
            r.S.AddNotice("anything");
            r.Step(300);
            Assert.EndsWith(line, r.Hub.Panel.Status);
        }

        // 15. The host plays from their own phone, which went quiet; they press Retreat on the PC.
        [Fact]
        public void A_retreat_click_on_the_pc_counts_as_ready_for_a_host_whose_own_phone_is_quiet()
        {
            var r = Make(FakeJourney.Road());
            r.Connect(5, "", "Ash");
            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(r.S.PendingJoins()[0].PendingId).Code);
            r.Show(Fight.Select(Fight.Vann));
            for (int i = 0; i < 60; i++) { Ping(r, Guest); r.Step(300); }       // the host's phone sleeps; Player 2's does not
            Assert.Equal(SeatState.Away, r.S.StateOf(1));
            Assert.True(Click(r, "Retreat", null));
            Assert.Equal(new[] { 1 }, D(r).GetProperty("ready").EnumerateArray().Select(x => x.GetInt32()));
        }

        // ---------------------------------------------------------------- retreat

        [Fact]
        public void Retreat_proposed_from_a_phone_and_declined_by_the_host()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal("ok", Rig.Code(Propose(r, Guest, "retreat")));
            var d = D(r);
            Assert.Equal("retreat", d.GetProperty("moment").GetString());
            Assert.Equal("Retreat?", d.GetProperty("title").GetString());
            Assert.True(d.GetProperty("canDecline").GetBoolean());
            Assert.False(d.GetProperty("hold").GetBoolean());
            Assert.Equal(new[] { 2 }, d.GetProperty("ready").EnumerateArray().Select(x => x.GetInt32()));

            Assert.Equal("ok", Rig.Code(Decline(r, Host)));
            d = D(r);
            Assert.Equal("cancelled", d.GetProperty("state").GetString());
            Assert.Equal(1, d.GetProperty("declinedBy").GetInt32());
            Assert.Empty(r.Journey.Calls);
            Assert.True(r.HasNotice(Guest, "Ash said no: Retreat?"));
            Assert.Equal("stale", Rig.Code(Ready(r, Guest)));
        }

        [Fact]
        public void Retreat_agreed_is_carried_out_once_and_retried_until_the_game_takes_it()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            r.Journey.Accept = false;                                    // an animation is playing: the game is not ready
            Assert.True(Click(r, "Retreat", null));       // the host's retreat button proposes it
            r.Hub.Pump();
            Assert.Equal(new[] { 1 }, D(r).GetProperty("ready").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Empty(r.Journey.Calls);
            Ready(r, Guest);
            Assert.True(r.Journey.Count("retreat") >= 1);
            r.Journey.Accept = true;
            r.Step();
            int tries = r.Journey.Count("retreat");
            r.Step(); r.Step(1000);
            Assert.Equal(tries, r.Journey.Count("retreat"));            // taken: no more calls
            Assert.DoesNotContain(r.View(Guest).GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString().StartsWith("The game did not allow"));
        }

        [Fact]
        public void Retreat_the_game_never_takes_ends_with_a_notice()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            r.Journey.Accept = false;
            r.Journey.Refusal = "Retreat is not possible in this fight.";
            Propose(r, Guest, "retreat");
            Click(r, "Retreat", null);
            for (int i = 0; i < 30; i++) r.Step();
            Assert.True(r.HasNotice(Guest, "The game did not allow the retreat: Retreat is not possible in this fight."));
            int tries = r.Journey.Count("retreat");
            r.Step(); r.Step();
            Assert.Equal(tries, r.Journey.Count("retreat"));
        }

        [Fact]
        public void Fight_ending_calls_an_open_retreat_check_off()
        {
            var r = Make(FakeJourney.Road());
            r.Show(Fight.Select(Fight.Vann));
            Propose(r, Guest, "retreat");
            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            Assert.Equal("cancelled", State(r));
            Assert.True(r.HasNotice(Guest, DecisionDirector.FightOver));
        }

        // ---------------------------------------------------------------- entering and leaving stops

        private static JourneySnapshot Stop(string nodeType, string kind = PlaceKinds.Node)
        {
            return new JourneySnapshot { Place = new PlaceInfo { Kind = kind, NodeType = nodeType } };
        }

        private static void FightAt(Rig r, JourneySnapshot place)
        {
            r.Journey.Snap = place;
            r.Show(Fight.Select(Fight.Vann));
            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());   // the fight is over
            r.Step(300);
        }

        [Theory]
        [InlineData("hospital", PlaceKinds.Hospital)]
        [InlineData("store", PlaceKinds.Hoarder)]
        [InlineData("shrine", PlaceKinds.Node)]
        [InlineData("dungeon", PlaceKinds.Node)]
        [InlineData("guardian", PlaceKinds.Node)]
        [InlineData("inn", PlaceKinds.Inn)]
        public void Entering_a_stop_never_asks_anybody_anything(string nodeType, string kind)
        {
            var r = Make(FakeJourney.Road());
            r.Hub.Decisions.ReadyAfterMajorFight = true;
            r.Journey.Snap = Stop(nodeType, kind);
            r.Journey.ChangeTick++;
            r.Step(300); r.Step(1000);
            Assert.False(Has(r, Guest));
            Assert.Empty(r.Journey.Holds);
            var place = r.View(Guest).GetProperty("place");
            Assert.DoesNotContain("done", place.GetProperty("canPropose").EnumerateArray().Select(x => x.GetString()));   // no "I'm done here" for simple stops
            Assert.Equal("invalidOption", Rig.Code(Propose(r, Guest, "done")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("combat")]
        [InlineData("resistance_encounter")]
        [InlineData("shrine")]
        [InlineData("hospital")]
        public void After_an_ordinary_fight_or_at_a_simple_stop_nobody_is_asked(string nodeType)
        {
            var r = Make(FakeJourney.Road());
            r.Hub.Decisions.ReadyAfterMajorFight = true;
            FightAt(r, Stop(nodeType, nodeType == null ? PlaceKinds.Road : PlaceKinds.Node));
            r.Step(1000);
            Assert.False(Has(r, Guest));
            Assert.Empty(r.Journey.Holds);
        }

        [Fact]
        public void After_a_major_fight_nothing_happens_while_the_option_is_off()
        {
            var r = Make(FakeJourney.Road());
            Assert.False(r.Hub.Decisions.ReadyAfterMajorFight);          // off until the hold is proven in the game
            FightAt(r, Stop("dungeon"));
            r.Step(1000);
            Assert.False(Has(r, Guest));
            Assert.Empty(r.Journey.Holds);
        }

        [Theory]
        [InlineData("dungeon")]
        [InlineData("GUARDIAN")]
        [InlineData("mountain")]
        public void After_a_major_fight_everyone_says_ready_and_the_coach_is_held_until_then(string nodeType)
        {
            var r = Make(FakeJourney.Road());
            r.Hub.Decisions.ReadyAfterMajorFight = true;
            FightAt(r, Stop(nodeType));

            var d = D(r);
            Assert.Equal("ready", d.GetProperty("shape").GetString());
            Assert.Equal("moveon", d.GetProperty("moment").GetString());
            Assert.Equal("Move on?", d.GetProperty("title").GetString());
            Assert.Equal("Ready", d.GetProperty("button").GetString());
            Assert.False(d.GetProperty("hold").GetBoolean());
            Assert.False(d.GetProperty("canDecline").GetBoolean());
            Assert.Equal(new[] { 1, 2 }, d.GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Assert.Equal(new[] { true }, r.Journey.Holds);
            r.Step(1100); r.Step(1000);
            Assert.Equal(new[] { true, true, true }, r.Journey.Holds);                                   // refreshed every second

            Assert.Equal("ok", Rig.Code(Ready(r, Guest)));
            Assert.True(r.Hub.Decisions.Holding);
            Assert.Equal("ok", Rig.Code(Ready(r, Host)));
            Assert.Equal("resolved", State(r));
            Assert.False(r.Hub.Decisions.Holding);
            Assert.False(r.Journey.Holds.Last());                                                         // let go
            Assert.Empty(r.Journey.Calls);                                                                // nothing is pressed in the game
            int holds = r.Journey.Holds.Count;
            r.Step(1000); r.Step(1000); r.Step(1100); r.Step(1000);
            Assert.False(Has(r, Guest));                                                                  // asked once per fight
            Assert.Equal(holds, r.Journey.Holds.Count);
        }

        [Fact]
        public void After_a_major_fight_an_away_seat_is_waited_for_until_the_host_plays_for_it()
        {
            var r = Make(FakeJourney.Road());
            r.Hub.Decisions.ReadyAfterMajorFight = true;
            r.Connect(7, "", "Dana");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            FightAt(r, Stop("guardian"));
            Assert.Equal(new[] { 1, 2, 3 }, D(r).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            Ready(r, Guest);
            Ready(r, Host);
            Assert.Equal("open", State(r));                                                               // Dana is still thinking
            r.Hub.NetClosed(7);
            r.Step(300);
            Assert.Equal("open", State(r));                                                               // Dana dropped off: still waited for
            for (int i = 0; i < 60; i++) { r.SayRaw(Guest, "{\"type\":\"ping\"}"); r.Step(1000); }
            Assert.Equal("open", State(r));
            r.Hub.SetTakeover(3, true);
            r.Step(300);
            Assert.Equal("resolved", State(r));
            Assert.False(r.Journey.Holds.Last());
        }

        [Fact]
        public void The_major_stop_list_is_configurable_and_the_lair_prompt_is_not_asked_twice()
        {
            var r = Make(FakeJourney.Road());
            r.Hub.Decisions.ReadyAfterMajorFight = true;
            r.Hub.Decisions.MajorNodeTypes.Add("cultist_camp");
            FightAt(r, Stop("cultist_camp"));
            Assert.Equal("moveon", D(r).GetProperty("moment").GetString());

            // Coach gone from the stop without the check (the hold did not hold): called off cleanly.
            r.Journey.Snap = FakeJourney.Road();
            r.Step(300);
            Assert.Equal("cancelled", State(r));
            Assert.True(r.HasNotice(Guest, DecisionDirector.MovedOn));
            Assert.False(r.Journey.Holds.Last());

            var lair = new Rig(journey: new FakeJourney { Snap = FakeJourney.Road() });
            lair.Hub.Decisions.ReadyAfterMajorFight = true;
            lair.Step(300);
            var prompt = FakeJourney.WithDialog(Stop("dungeon"), "lair");
            FightAt(lair, prompt);
            Assert.Equal("lair", D(lair).GetProperty("moment").GetString());                             // the vote, not a second question
            Vote(lair, Guest, "no");
            Click(lair, "DialogNo", "lair");
            lair.Journey.Snap = Stop("dungeon");
            lair.Step(1000); lair.Step(1000); lair.Step(1100); lair.Step(300);
            Assert.False(Has(lair, Guest));
        }

        // ---------------------------------------------------------------- odds and ends

        [Fact]
        public void Hub_without_journey_access_answers_plainly_and_sends_no_decision_fields()
        {
            var r = new Rig();
            var res = Send(r, Guest, new Dictionary<string, object> { { "type", "propose" }, { "kind", "rest" } });
            Assert.Equal("nothingToDecide", Rig.Code(res));
            Assert.False(Click(r, "Fork", "0"));
            Assert.Null(r.Hub.DecisionNotice());
            r.Step();
            Assert.False(r.View(Guest).TryGetProperty("decision", out _));
            Assert.False(r.View(Guest).TryGetProperty("place", out _));
        }

        [Fact]
        public void Malformed_and_unseated_decision_messages_are_refused()
        {
            var r = Make(FakeJourney.AtFork());
            Assert.Equal("badRequest", Rig.Code(Send(r, Guest, new Dictionary<string, object> { { "type", "vote" }, { "option", "0" } })));
            Assert.Equal("badRequest", Rig.Code(Send(r, Guest, new Dictionary<string, object> { { "type", "ready" }, { "v", 1 }, { "decision", "d1" }, { "ready", "yes" } })));
            Assert.Equal("badRequest", Rig.Code(Send(r, Guest, new Dictionary<string, object> { { "type", "propose" } })));
            r.Hub.NetConnected(7);
            r.Hub.NetText(7, "{\"type\":\"vote\",\"id\":\"x\",\"v\":1,\"decision\":\"d1\",\"option\":\"0\"}");
            r.Hub.Pump();
            Assert.Equal("notYours", Rig.Code(r.ResultFor(7, "x")));
            Assert.Equal(0, D(r).GetProperty("picks").GetArrayLength());
        }

        [Fact]
        public void Banner_follows_the_decision()
        {
            var r = Make(FakeJourney.AtFork());
            Assert.Equal("Which road? You: not picked yet. Waiting for Quinn.", r.Hub.Panel.Banner);
            Vote(r, Guest, "0");
            Assert.Equal("Which road? You: not picked yet. Everyone else has answered.", r.Hub.Panel.Banner);
            Click(r, "Fork", "0");
            Assert.Equal("Which road? The coach takes the left road.", r.Hub.Panel.Banner);
            r.Step(1000); r.Step(1000); r.Step(1100);
            Assert.Null(r.Hub.Panel.Banner);
        }

        [Fact]
        public void Outside_a_fight_the_corner_stays_clear_unless_the_host_has_no_phone_or_must_act()
        {
            var r = Make(FakeJourney.AtFork());
            Assert.NotNull(r.Hub.Panel.Banner);
            Assert.True(r.Hub.HostOnPhone);
            Assert.Null(r.Hub.Panel.Corner);                       // the vote is on the host's phone
            r.Hub.NetClosed(Rig.GuestConn);
            r.Step();
            Assert.Equal("The vote waits for Quinn, who is away. Press F8 to play for them or remove them.", r.Hub.Panel.Corner);
        }

        [Fact]
        public void A_host_without_a_phone_still_reads_the_vote_on_the_Shared_Screen()
        {
            var r = Make(FakeJourney.AtFork());
            r.Hub.NetClosed(Rig.HostConn);
            r.Step();
            Assert.StartsWith("Which road?", r.Hub.Panel.Corner);
            Assert.Equal(r.Hub.Panel.Banner, r.Hub.Panel.Corner);
        }

        [Fact]
        public void Journey_is_read_four_times_a_second_on_the_road_once_a_second_in_a_fight_and_on_every_event()
        {
            var r = Make(FakeJourney.Road());
            int before = r.Journey.Reads;
            for (int i = 0; i < 10; i++) r.Step(100);
            Assert.InRange(r.Journey.Reads - before, 3, 5);
            before = r.Journey.Reads;
            r.Journey.ChangeTick++;
            r.Step(10);
            Assert.Equal(before + 1, r.Journey.Reads);

            r.Show(Fight.Select(Fight.Vann));
            before = r.Journey.Reads;
            for (int i = 0; i < 20; i++) r.Step(100);
            Assert.InRange(r.Journey.Reads - before, 1, 3);
        }
        // Review 2026-12-24: "Everyone is ready. The coach is leaving", and it never left.
        [Fact]
        public void Set_out_remembers_that_the_host_let_someone_go_until_the_game_is_ready_for_it()
        {
            var r = AtInnWithRegions();
            AddDana(r);
            Propose(r, Guest, "where:1");
            Click(r, "Region", "1");
            r.Hub.NetClosed(7);
            Propose(r, Guest, "rest");
            Click(r, "LeaveInn", null);
            r.Step(1000);
            r.Journey.Snap.Inn.WaitingOnPlayer = false;            // the Inn is busy with something
            r.Step(1000);
            Assert.True(r.Hub.SetTakeover(3, true).Ok);
            r.Step(1000);
            Assert.Empty(r.Journey.Calls);
            r.Journey.Snap.Inn.WaitingOnPlayer = true;
            r.Step(1000); r.Step(300);
            Assert.Equal(new[] { "region 1" }, r.Journey.Calls);
        }

        // ---- a bag too full to drive (play test 2026-12-23) ----

        private static string HostScreen(Rig r) { JsonElement e; return r.View(Guest).TryGetProperty("hostScreen", out e) ? e.GetString() : null; }
        private static int? BagOver(Rig r) { JsonElement e; return r.View(Guest).TryGetProperty("bagOver", out e) ? e.GetInt32() : (int?)null; }

        [Fact]
        public void When_the_bag_is_no_longer_too_full_the_phones_get_the_road_back_and_its_window_is_closed()
        {
            JourneySnapshot s = FakeJourney.Road();
            var r = Make(s);
            s.HostScreen = "bag"; s.BagShown = s.BagOpen = true; s.BagOver = 2;
            r.Step(1000);
            Assert.Equal("bag", HostScreen(r));
            Assert.Equal(2, BagOver(r));
            r.Step(5000);
            Assert.Equal(0, r.Journey.Count("closeBag"));       // still too full: the game would refuse

            s.HostScreen = "heroes";                               // the host opens a hero sheet beside it to equip something
            s.BagOver = 0;
            r.Step(600);
            Assert.Equal("heroes", HostScreen(r));
            s.HostScreen = "bag";
            r.Step(600);
            Assert.Null(HostScreen(r));                            // at once: the driver's phone goes back to Drive
            Assert.Equal(0, BagOver(r));

            r.Journey.OnCall = c => { if (c == "closeBag") { s.HostScreen = null; s.BagShown = s.BagOpen = false; } };
            r.Step(DecisionDirector.BagCloseMs + 1000);
            Assert.Equal(1, r.Journey.Count("closeBag"));
            Assert.Null(BagOver(r));
            r.Step(5000);
            Assert.Equal(1, r.Journey.Count("closeBag"));
        }

        [Fact]
        public void A_bag_the_host_opened_stays_open_even_after_it_was_too_full()
        {
            JourneySnapshot s = FakeJourney.Road();
            var r = Make(s);
            s.HostScreen = "bag"; s.BagShown = s.BagOpen = true;
            r.Step(1000);
            s.BagOver = 1;
            r.Step(1000);
            Assert.Equal(1, BagOver(r));
            s.BagOver = 0;
            for (int i = 0; i < 8; i++) r.Step(1000);
            Assert.Equal(0, r.Journey.Count("closeBag"));
            Assert.Equal("bag", HostScreen(r));
        }

        [Fact]
        public void The_bag_waits_for_loot_and_questions_before_it_is_closed()
        {
            JourneySnapshot s = FakeJourney.Road();
            var r = Make(s);
            s.HostScreen = "bag"; s.BagShown = true; s.BagOver = 1;      // loot beside it
            r.Step(1000);
            s.BagOver = 0;
            for (int i = 0; i < 5; i++) r.Step(1000);
            Assert.Equal(0, r.Journey.Count("closeBag"));
            s.BagOpen = true;                                            // the loot is gone, the bag is still there
            FakeJourney.WithDialog(s);
            s.Dialog.Type = "DiscardItem";
            for (int i = 0; i < 5; i++) r.Step(1000);
            Assert.Equal(0, r.Journey.Count("closeBag"));
            s.Dialog = null;
            for (int i = 0; i < 50 && r.Journey.Count("closeBag") == 0; i++) r.Step(200);
            Assert.True(r.Journey.Count("closeBag") > 0);
        }

        [Fact]
        public void A_bag_the_host_opened_stays_open()
        {
            JourneySnapshot s = FakeJourney.Road();
            var r = Make(s);
            s.HostScreen = "bag"; s.BagShown = s.BagOpen = true;
            r.Step(8000);
            Assert.Equal("bag", HostScreen(r));
            Assert.Null(BagOver(r));
            Assert.Equal(0, r.Journey.Count("closeBag"));
        }

        [Fact]
        public void While_an_item_is_in_the_hosts_hand_the_bag_is_tried_again_later()
        {
            JourneySnapshot s = FakeJourney.Road();
            var r = Make(s);
            s.HostScreen = "bag"; s.BagShown = s.BagOpen = true; s.BagOver = 1;
            r.Step(1000);
            s.BagOver = 0;
            r.Journey.Accept = false;
            for (int i = 0; i < 50; i++) r.Step(100);
            int tries = r.Journey.Count("closeBag");
            Assert.InRange(tries, 2, 5);
            Assert.Null(HostScreen(r));
            r.Journey.Accept = true;
            r.Journey.OnCall = c => { s.HostScreen = null; s.BagShown = s.BagOpen = false; };
            r.Step(1100);
            Assert.Equal(tries + 1, r.Journey.Count("closeBag"));
        }
    }
}
