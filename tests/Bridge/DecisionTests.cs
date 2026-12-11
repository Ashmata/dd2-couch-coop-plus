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
            Assert.Equal("resolved", d.GetProperty("state").GetString());
            var res = d.GetProperty("result");
            Assert.Equal("dice", res.GetProperty("how").GetString());
            Assert.Equal(1, res.GetProperty("winnerSeat").GetInt32());
            Assert.Equal("0", res.GetProperty("option").GetString());
            var rounds = res.GetProperty("dice").EnumerateArray().ToList();
            Assert.Equal(2, rounds.Count);
            Assert.Equal(new[] { "1:7", "2:7" }, rounds[0].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));
            Assert.Equal(new[] { "1:14", "2:9" }, rounds[1].GetProperty("rolls").EnumerateArray().Select(x => x.GetProperty("seat").GetInt32() + ":" + x.GetProperty("value").GetInt32()));

            // The Shared Screen shows the same two rounds, and the game waits for them: two tumbles, the tie, time to read.
            HostDice dice = r.Hub.RollingDice();
            Assert.Equal(new[] { 2, 2 }, dice.Rounds.Select(x => x.Count));
            Assert.Equal(1, dice.WinnerSeat);
            for (int i = 0; i < 48; i++) r.Step(200);              // 9.6 s of 10.2 s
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
            for (int i = 0; i < 40; i++) r.Step(200);
            Assert.Equal(new[] { "fork 0" }, r.Journey.Calls);
        }

        [Fact]
        public void Dice_roll_by_themselves_when_nobody_presses_and_when_the_host_chooses_again()
        {
            var r = Make(FakeJourney.AtFork());
            r.Dice.Rolls.Enqueue(14); r.Dice.Rolls.Enqueue(9);
            Vote(r, Guest, "2");
            Click(r, "Fork", "0");
            for (int i = 0; i < 300; i++) r.Step(200);             // 60 s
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
        public void Guest_leaving_before_the_host_picked_hands_the_fork_back_to_the_host()
        {
            var r = Make(FakeJourney.AtFork());
            Vote(r, Guest, "2");
            r.Hub.NetClosed(Guest);
            r.Step(300);
            Assert.False(r.S.PartyOpen);
            Assert.True(r.HasNotice(Host, DecisionDirector.HostAlone));
            Assert.False(r.Journey.Holds.Last());
            Assert.Empty(r.Journey.Calls);
            Assert.False(Click(r, "Fork", "0"));          // native again
        }

        [Fact]
        public void Guest_leaving_after_the_host_picked_lets_the_hosts_pick_stand()
        {
            var r = Make(FakeJourney.AtFork());
            Click(r, "Fork", "1");
            Assert.Equal("open", D(r, Host).GetProperty("state").GetString());
            r.Hub.NetClosed(Guest);
            r.Step(300);
            var res = D(r, Host).GetProperty("result");
            Assert.Equal("single", res.GetProperty("how").GetString());
            Assert.Equal(1, res.GetProperty("winnerSeat").GetInt32());
            Assert.Equal(new[] { "fork 1" }, r.Journey.Calls);
        }

        [Fact]
        public void Away_seats_are_not_waited_for()
        {
            var r = Make(FakeJourney.AtFork());
            r.Connect(7, "", "Dana");
            r.Hub.ApprovePending(r.S.PendingJoins()[0].PendingId);
            r.Step(300);
            Assert.Equal(new[] { 1, 2, 3 }, D(r).GetProperty("waitingOn").EnumerateArray().Select(x => x.GetInt32()));
            r.Hub.NetClosed(7);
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
            Assert.False(Click(r, "ConfessionConfirm", "denial"));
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
        public void One_ready_from_everyone_and_the_coach_leaves()
        {
            var r = AtInnWithRegions();
            Propose(r, Guest, "where:1");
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

            Assert.True(Click(r, "LeaveInn", "needs-region"));                                           // the host has no wish and goes along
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
            Assert.False(Click(r, "DialogYes", "confirm", "Default"));                                   // a click on the PC goes to the game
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
        public void After_a_major_fight_an_away_seat_is_not_waited_for()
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
            Assert.Equal("resolved", State(r));                                                           // Dana left: not waited for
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
    }
}
