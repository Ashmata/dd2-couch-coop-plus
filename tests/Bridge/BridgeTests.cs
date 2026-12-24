using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public class JoinTests
    {
        [Fact]
        public void Join_is_pending_until_the_host_accepts_then_seated_with_a_view()
        {
            var r = new Rig(seatEveryone: false);
            r.Connect(5, "", "  Quinn  ");

            var w = r.Net.Last(5, "welcome");
            Assert.Equal("pending", w.GetProperty("status").GetString());
            Assert.Equal(0, w.GetProperty("seat").GetInt32());
            Assert.Equal(1, w.GetProperty("protocol").GetInt32());
            Assert.Equal("Quinn", w.GetProperty("name").GetString());
            string token = w.GetProperty("token").GetString();
            Assert.False(string.IsNullOrEmpty(token));
            Assert.Empty(r.Net.For(5, "view"));
            Assert.Single(r.Hub.Panel.Pending);

            r.Hub.ApprovePending(r.Hub.Panel.Pending[0].Id);

            var msgs = r.Net.For(5);
            var seated = msgs[msgs.Count - 2];
            Assert.Equal("welcome", seated.GetProperty("type").GetString());
            Assert.Equal("seated", seated.GetProperty("status").GetString());
            Assert.Equal(2, seated.GetProperty("seat").GetInt32());
            Assert.Equal(token, seated.GetProperty("token").GetString());
            var view = msgs[msgs.Count - 1];
            Assert.Equal("view", view.GetProperty("type").GetString());
            Assert.Equal(2, view.GetProperty("you").GetProperty("seat").GetInt32());
            Assert.False(view.GetProperty("you").GetProperty("isHost").GetBoolean());
        }

        [Fact]
        public void Refused_device_is_told_and_stays_refused()
        {
            var r = new Rig(seatEveryone: false);
            r.Connect(5, "", "Mallory");
            string token = r.Net.Last(5, "welcome").GetProperty("token").GetString();
            Assert.True(r.Hub.RejectPending(r.Hub.Panel.Pending[0].Id));
            Assert.Equal("rejected", r.Net.Last(5, "welcome").GetProperty("status").GetString());

            r.Connect(6, token, "Mallory");
            Assert.Equal("rejected", r.Net.Last(6, "welcome").GetProperty("status").GetString());
            Assert.Empty(r.S.PendingJoins());
        }

        [Fact]
        public void Reconnect_with_token_returns_the_same_seat_and_a_view()
        {
            var r = new Rig();
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();
            Assert.Equal(SeatState.Away, r.S.StateOf(2));

            r.Connect(9, r.GuestToken, "ignored");
            var w = r.Net.Last(9, "welcome");
            Assert.Equal("seated", w.GetProperty("status").GetString());
            Assert.Equal(2, w.GetProperty("seat").GetInt32());
            Assert.Equal("Quinn", w.GetProperty("name").GetString());
            Assert.Equal(2, r.View(9).GetProperty("you").GetProperty("seat").GetInt32());
            Assert.Equal(SeatState.Connected, r.S.StateOf(2));
        }

        [Fact]
        public void Unknown_token_from_an_earlier_session_becomes_a_new_join_request()
        {
            var r = new Rig(seatEveryone: false);
            r.Connect(5, "00000000000000000000000000000000", "Quinn");
            Assert.Equal("pending", r.Net.Last(5, "welcome").GetProperty("status").GetString());
        }

        [Fact]
        public void Second_connection_for_a_seat_retires_the_first()
        {
            var r = new Rig();
            r.Connect(9, r.GuestToken, "Quinn");
            Assert.Single(r.Net.For(Rig.GuestConn, "bye"));
            Assert.Contains(Rig.GuestConn, r.Net.Closed);

            // The old socket closing must not mark the seat away: the new one is live.
            r.Hub.NetClosed(Rig.GuestConn);
            r.Hub.Pump();
            Assert.Equal(SeatState.Connected, r.S.StateOf(2));

            r.Net.Clear();
            r.Show(Fight.Select(Fight.Vann));
            Assert.Empty(r.Net.For(Rig.GuestConn));
            Assert.NotEmpty(r.Net.For(9, "view"));
        }

        [Fact]
        public void Ping_gets_pong_and_keeps_the_seat_present_and_silence_marks_it_away()
        {
            var r = new Rig();
            r.Say(Rig.GuestConn, new { type = "ping", n = 7 });
            r.Hub.Pump();
            Assert.Equal(7, r.Net.Last(Rig.GuestConn, "pong").GetProperty("n").GetInt32());

            for (int i = 0; i < 16; i++) r.Step(1000);
            Assert.Equal(SeatState.Away, r.S.StateOf(2));
            var seat2 = r.View(Rig.HostConn).GetProperty("seats").EnumerateArray().First(s => s.GetProperty("seat").GetInt32() == 2);
            Assert.Equal("away", seat2.GetProperty("state").GetString());

            r.Say(Rig.GuestConn, new { type = "ping", n = 8 });
            r.Hub.Pump();
            Assert.Equal(SeatState.Connected, r.S.StateOf(2));
        }

        [Fact]
        public void Rename_changes_the_name_everyone_sees()
        {
            var r = new Rig();
            r.Say(Rig.GuestConn, new { type = "rename", name = "Clayton" });
            r.Hub.Pump();
            Assert.Equal("Clayton", r.View(Rig.HostConn).GetProperty("seats")[1].GetProperty("name").GetString());
        }

        [Fact]
        public void Garbage_and_unseated_orders_do_no_harm()
        {
            var r = new Rig();
            r.Hub.NetConnected(7);
            r.Hub.NetText(7, "not json");
            r.Hub.NetText(7, "{\"type\":\"act\",\"id\":\"x\",\"v\":1,\"kind\":\"pass\",\"hero\":271}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"act\",\"id\":\"y\",\"v\":\"abc\",\"kind\":\"pass\",\"hero\":271}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"act\",\"v\":1,\"kind\":\"pass\",\"hero\":271}");
            r.Hub.Pump();
            Assert.Equal("notYours", Rig.Code(r.Net.Last(7, "result")));
            var bad = r.Net.For(Rig.GuestConn, "result");
            Assert.Equal(2, bad.Count);
            Assert.All(bad, b => Assert.Equal("badRequest", Rig.Code(b)));
            Assert.Empty(r.Game.Calls);
        }
    }

    public class ViewTests
    {
        [Fact]
        public void View_matches_the_protocol_field_names()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            JsonElement v = r.View(Rig.GuestConn);

            Assert.Equal(new[] { "type", "v", "you", "seats", "inCombat", "round", "heroes", "asks", "enemies", "order", "turn", "notices" },
                         v.EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "seat", "name", "isHost" }, v.GetProperty("you").EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "seat", "name", "state", "takeover", "slow" }, v.GetProperty("seats")[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "id", "name", "cls", "owner", "rank", "alive", "hp", "hpMax", "stress" },
                         v.GetProperty("heroes")[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "id", "name", "rank", "size", "alive", "hp", "hpMax" },
                         v.GetProperty("enemies")[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "v", "phase", "actor", "actorName", "actorIsHero", "owner", "ownerName", "youMayAct", "canPass", "skills" },
                         v.GetProperty("turn").EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "id", "name", "kind", "targets" },
                         v.GetProperty("turn").GetProperty("skills")[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "v", "text" }, v.GetProperty("notices")[0].EnumerateObject().Select(p => p.Name).ToArray());

            Assert.True(v.GetProperty("inCombat").GetBoolean());
            Assert.Equal(1, v.GetProperty("round").GetInt32());
            Assert.Equal("connected", v.GetProperty("seats")[0].GetProperty("state").GetString());
        }

        [Fact]
        public void Guest_hero_turn_guest_may_act_with_skills_host_may_not()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));

            var turn = r.View(Rig.GuestConn).GetProperty("turn");
            Assert.Equal("choose", turn.GetProperty("phase").GetString());
            Assert.Equal(271, turn.GetProperty("actor").GetInt32());
            Assert.Equal("Vann", turn.GetProperty("actorName").GetString());
            Assert.True(turn.GetProperty("actorIsHero").GetBoolean());
            Assert.Equal(2, turn.GetProperty("owner").GetInt32());
            Assert.Equal("Quinn", turn.GetProperty("ownerName").GetString());
            Assert.True(turn.GetProperty("youMayAct").GetBoolean());
            Assert.True(turn.GetProperty("canPass").GetBoolean());
            var skills = turn.GetProperty("skills");
            Assert.Equal(2, skills.GetArrayLength()); // no pass entry, no unusable entry
            Assert.Equal("slice", skills[0].GetProperty("id").GetString());
            Assert.Equal("skill", skills[0].GetProperty("kind").GetString());
            Assert.Equal(new[] { 279, 280 }, skills[0].GetProperty("targets").EnumerateArray().Select(t => t.GetInt32()).ToArray());
            Assert.Equal("move", skills[1].GetProperty("kind").GetString());

            var hostTurn = r.View(Rig.HostConn).GetProperty("turn");
            Assert.Equal("choose", hostTurn.GetProperty("phase").GetString());
            Assert.False(hostTurn.GetProperty("youMayAct").GetBoolean());
            Assert.Equal(2, hostTurn.GetProperty("skills").GetArrayLength()); // to follow along; only youMayAct allows an order
        }

        [Fact]
        public void Others_can_follow_the_acting_player()
        {
            var r = new Rig();
            var detail = new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedDetail(r.Game);
            r.Hub.Detail = detail;
            r.Show(Fight.Select(Fight.Vann));
            r.SayRaw(Rig.GuestConn, "{\"type\":\"look\",\"skill\":\"slice\"}");
            r.Step(); r.Step();
            Assert.Equal("slice", r.Net.Last(Rig.HostConn, "at").GetProperty("picked").GetString());
            int marked = detail.Highlights.Count;
            r.SayRaw(Rig.HostConn, "{\"type\":\"look\",\"skill\":\"slice\",\"hero\":" + Fight.Vann + "}");
            r.Step();
            Assert.Equal(2, r.Net.Last(Rig.HostConn, "look").GetProperty("targets").GetArrayLength());
            Assert.Equal(marked, detail.Highlights.Count); // watching changes nothing on the Shared Screen
        }

        [Fact]
        public void The_icon_key_lists_what_the_moves_could_add()
        {
            var r = new Rig();
            var detail = new Dd2CouchCoopPlus.Plugin.Coop.Testing.ScriptedDetail(r.Game);
            r.Hub.Detail = detail;
            r.Show(Fight.Select(Fight.Vann));
            r.SayRaw(Rig.GuestConn, "{\"type\":\"look\",\"moves\":" + Fight.Vann + "}");
            r.Step();
            var m = r.Net.Last(Rig.GuestConn, "moves");
            Assert.True(m.GetProperty("turn").GetBoolean());
            Assert.Equal(2, m.GetProperty("effects").GetArrayLength());        // each effect once, however many moves give it
            var blind = m.GetProperty("effects")[0];
            Assert.Equal("Blind", blind.GetProperty("name").GetString());
            Assert.Equal("slice", blind.GetProperty("by")[0].GetProperty("skill").GetString());   // his usable moves, not the made-up equipped ones
            Assert.Equal("the target", blind.GetProperty("by")[0].GetProperty("on").GetString());
            Assert.Empty(detail.Highlights);                                   // reading changes nothing on the Shared Screen
        }

        [Fact]
        public void Markup_is_stripped_ranks_are_one_based_and_corpses_keep_their_rank()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            var v = r.View(Rig.GuestConn);

            var skills = v.GetProperty("turn").GetProperty("skills");
            Assert.Equal("Wicked Slice", skills[0].GetProperty("name").GetString());
            Assert.Equal("Move", skills[1].GetProperty("name").GetString());

            var heroes = v.GetProperty("heroes");
            Assert.Equal(4, heroes.GetArrayLength());
            Assert.Equal(new[] { 1, 2, 3, 4 }, heroes.EnumerateArray().Select(h => h.GetProperty("rank").GetInt32()).ToArray());
            var vann = heroes[1];
            Assert.Equal("Vann", vann.GetProperty("name").GetString());
            Assert.Equal("Man-at-Arms", vann.GetProperty("cls").GetString());
            Assert.Equal(2, vann.GetProperty("owner").GetInt32());
            Assert.Equal(1, heroes[0].GetProperty("owner").GetInt32()); // unassigned = host

            var enemies = v.GetProperty("enemies");
            Assert.Equal(new[] { 279, 280, 281 }, enemies.EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToArray());
            Assert.Equal(1, enemies[0].GetProperty("rank").GetInt32());
            Assert.Equal(new[] { 271, 279, 269, 280 }, v.GetProperty("order").EnumerateArray().Select(e => e.GetInt32()).ToArray());
            Assert.DoesNotContain("<", TextClean.Plain("a <b>b</b> <sprite name=\"x\">  c"));
            Assert.Equal("a b c", TextClean.Plain("a <b>b</b> <sprite name=\"x\">  c"));
        }

        [Fact]
        public void A_description_keeps_the_games_lines_and_marks_what_blocks_it()
        {
            Assert.Equal("On Turn Start: 5%\n[token_dodge]\nBLOCKED BY: Slow", TextClean.Lines("<b>On Turn Start:</b>  5%\r\n\n  [token_dodge] \n<i>BLOCKED BY: Slow</i>\n"));
            Assert.Equal("", TextClean.Lines(null));
            Assert.Equal("", TextClean.Lines(" \n\n"));
            // Never longer than asked, however many lines there are.
            for (int max = 1; max < 40; max++) Assert.True(TextClean.Lines("first line here\nsecond line\nthird one", max).Length <= max, "max " + max);

            Assert.Equal("5% [token_dodge]\n[!]Blocked by: Slow", TextClean.MarkBlocked("5% [token_dodge]\nBlocked by: Slow", "BLOCKED BY:"));
            Assert.Equal("Not BLOCKED BY: anything", TextClean.MarkBlocked("Not BLOCKED BY: anything", "BLOCKED BY:"));
            Assert.Equal("5%", TextClean.MarkBlocked("5%", ""));   // a language without the label: nothing is marked
        }

        [Fact]
        public void Phases_idle_enemy_acting()
        {
            var r = new Rig();
            Assert.Equal("idle", r.Hub.BuildViewJson(2).Contains("\"phase\":\"idle\"") ? "idle" : "?");

            r.Show(Fight.Busy(Fight.EnemyA));
            var turn = r.View(Rig.GuestConn).GetProperty("turn");
            Assert.Equal("enemy", turn.GetProperty("phase").GetString());
            Assert.False(turn.GetProperty("actorIsHero").GetBoolean());
            Assert.Equal("Lost Soul", turn.GetProperty("actorName").GetString());
            Assert.Equal(0, turn.GetProperty("owner").GetInt32());

            r.Show(Fight.Busy(Fight.Vann, true));
            Assert.Equal("acting", r.View(Rig.GuestConn).GetProperty("turn").GetProperty("phase").GetString());

            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            var idle = r.View(Rig.GuestConn);
            Assert.Equal("idle", idle.GetProperty("turn").GetProperty("phase").GetString());
            Assert.False(idle.GetProperty("inCombat").GetBoolean());
            Assert.Equal(0, idle.GetProperty("heroes").GetArrayLength());
        }

        [Fact]
        public void Views_go_out_only_when_something_visible_changed_and_v_always_rises()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v1 = r.View(Rig.GuestConn).GetProperty("v").GetUInt64();
            r.Net.Clear();

            r.Show(Fight.Select(Fight.Vann)); // same content, new object
            r.Step();
            Assert.Empty(r.Net.Sent);

            var hurt = Fight.Select(Fight.Vann);
            hurt.FindActor(Fight.EnemyA).Hp = 5;
            ulong turnBefore = r.S.GetViewFor(2).HeroAction.OpenedAtVersion;
            r.Show(hurt); // hp changed: no session change, still a new view
            var v = r.View(Rig.GuestConn);
            Assert.True(v.GetProperty("v").GetUInt64() > v1);
            Assert.Equal(5, v.GetProperty("enemies")[0].GetProperty("hp").GetInt32());
            Assert.Equal(turnBefore, v.GetProperty("turn").GetProperty("v").GetUInt64()); // the open choice is untouched
            Assert.Single(r.Net.For(Rig.HostConn, "view"));
        }

        [Fact]
        public void A_corpse_that_is_a_legal_target_is_listed_so_it_can_be_picked()
        {
            var r = new Rig();
            var s = Fight.Select(Fight.Vann);
            s.Skills[0].TargetIds.Add(Fight.Corpse);
            r.Show(s);
            var ids = r.View(Rig.GuestConn).GetProperty("enemies").EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToArray();
            Assert.Contains(281, ids);
        }

        [Fact]
        public void Polls_five_times_a_second_in_combat_once_a_second_outside_and_at_once_on_a_game_event()
        {
            var r = new Rig();
            int before = r.Game.Reads;
            for (int i = 0; i < 20; i++) r.Step(100); // 2 s idle
            Assert.InRange(r.Game.Reads - before, 2, 3);

            r.Hub.RequestPoll();
            before = r.Game.Reads;
            r.Hub.Pump();
            Assert.Equal(1, r.Game.Reads - before);

            r.Show(Fight.Busy(Fight.EnemyA));
            before = r.Game.Reads;
            for (int i = 0; i < 20; i++) r.Step(50); // 1 s in combat
            Assert.InRange(r.Game.Reads - before, 5, 6);
        }

        [Fact]
        public void Party_is_announced_and_unassigned_heroes_stay_with_the_host()
        {
            var r = new Rig();
            r.Show(Fight.Busy(Fight.EnemyA));
            Assert.Equal(4, r.Hub.Panel.Party.Count);
            Assert.Equal(1, r.Hub.Panel.Party.First(h => h.Id == Fight.Dismas).OwnerSeat);
            Assert.Equal(2, r.Hub.Panel.Party.First(h => h.Id == Fight.Vann).OwnerSeat);
            int notices = r.View(Rig.GuestConn).GetProperty("notices").GetArrayLength();

            var s = Fight.Busy(Fight.EnemyA);
            s.Actors.RemoveAll(a => a.Id == 276);
            r.Show(s);
            var n = r.View(Rig.GuestConn).GetProperty("notices");
            Assert.Equal(notices + 1, n.GetArrayLength());
            Assert.StartsWith("The party changed", n[n.GetArrayLength() - 1].GetProperty("text").GetString());
        }
    }

    public class OrderTests
    {
        [Fact]
        public void Act_runs_exactly_once_and_a_duplicate_id_gets_the_same_answer()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);

            var first = r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "tap-1", v: v);
            Assert.Equal("ok", Rig.Code(first));
            Assert.False(first.GetProperty("duplicate").GetBoolean());
            Assert.Equal(new[] { "skill 271 slice 279" }, r.Game.Calls.ToArray());
            Assert.Equal("acting", r.View(Rig.GuestConn).GetProperty("turn").GetProperty("phase").GetString());
            Assert.Contains(r.View(Rig.GuestConn).GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString() == "Vann used Wicked Slice");

            var again = r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "tap-1", v: v);
            Assert.Equal("ok", Rig.Code(again));
            Assert.True(again.GetProperty("duplicate").GetBoolean());
            Assert.Equal(first.GetProperty("message").GetString(), again.GetProperty("message").GetString());
            Assert.Single(r.Game.Calls);

            // A different tap while the order is under way is refused, with no game call.
            Assert.Equal("busy", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyB, v: v)));
            Assert.Single(r.Game.Calls);
        }

        [Fact]
        public void Pass_uses_the_pass_route()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "pass", Fight.Vann)));
            Assert.Equal(new[] { "pass 271" }, r.Game.Calls.ToArray());

            var r2 = new Rig();
            r2.Show(Fight.Select(Fight.Vann, withPass: false));
            Assert.False(r2.View(Rig.GuestConn).GetProperty("turn").GetProperty("canPass").GetBoolean());
            Assert.Equal("invalidOption", Rig.Code(r2.Act(Rig.GuestConn, "pass", Fight.Vann)));
            Assert.Empty(r2.Game.Calls);
        }

        [Fact]
        public void Stale_version_is_refused()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann, turn: 1));
            ulong old = r.TurnV(Rig.GuestConn);
            r.Show(Fight.Busy(Fight.EnemyA));
            r.Show(Fight.Select(Fight.Vann, turn: 2)); // a new choice opened
            Assert.True(r.TurnV(Rig.GuestConn) > old);

            var res = r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: old);
            Assert.Equal("stale", Rig.Code(res));
            Assert.False(string.IsNullOrEmpty(res.GetProperty("message").GetString()));
            Assert.Empty(r.Game.Calls);
        }

        [Fact]
        public void Wrong_seat_and_illegal_choices_are_refused()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);

            Assert.Equal("notYours", Rig.Code(r.Act(Rig.HostConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: v)));
            Assert.Equal("invalidOption", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "locked", Fight.EnemyA, v: v)));
            Assert.Equal("invalidOption", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.Dismas, v: v)));
            Assert.Equal("nothingToDecide", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Dismas, "slice", Fight.EnemyA, v: v)));
            Assert.Empty(r.Game.Calls);

            r.Show(Fight.Busy(Fight.EnemyA));
            Assert.Equal("nothingToDecide", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: r.S.Version)));
            Assert.Empty(r.Game.Calls);
        }

        [Fact]
        public void Game_refusal_gives_failed_reopens_the_choice_and_a_resend_gets_failed_again()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);
            r.Game.Accept = false;

            var res = r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "f1", v: v);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Contains("the game said no", res.GetProperty("message").GetString());
            Assert.Single(r.Net.For(Rig.GuestConn, "result")); // one result per id, never an ok first
            Assert.False(r.Hub.Tracker.InFlight);

            var turn = r.View(Rig.GuestConn).GetProperty("turn");
            Assert.Equal("choose", turn.GetProperty("phase").GetString());
            Assert.True(turn.GetProperty("youMayAct").GetBoolean());
            Assert.Equal(v, turn.GetProperty("v").GetUInt64());

            var resend = r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, id: "f1", v: v);
            Assert.Equal("failed", Rig.Code(resend));
            Assert.True(resend.GetProperty("duplicate").GetBoolean());
            Assert.Single(r.Game.Calls);

            r.Game.Accept = true;
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: v)));
            Assert.Equal(2, r.Game.Calls.Count);
        }

        [Fact]
        public void In_flight_order_completes_when_the_snapshot_moves_on()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA);
            Assert.True(r.Hub.Tracker.InFlight);
            Assert.NotNull(r.S.GetViewFor(2).HeroAction);

            r.Show(Fight.Busy(Fight.Vann, true)); // animation
            Assert.False(r.Hub.Tracker.InFlight);
            Assert.Null(r.S.GetViewFor(2).HeroAction);
            Assert.Equal("acting", r.View(Rig.GuestConn).GetProperty("turn").GetProperty("phase").GetString());

            r.Show(Fight.Select(Fight.Dismas, turn: 2)); // next hero: a new choice, for the host
            var host = r.View(Rig.HostConn).GetProperty("turn");
            Assert.True(host.GetProperty("youMayAct").GetBoolean());
            Assert.False(r.View(Rig.GuestConn).GetProperty("turn").GetProperty("youMayAct").GetBoolean());
        }

        [Fact]
        public void Free_action_same_hero_new_choice_completes_the_old_and_opens_the_new()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);
            r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA);

            var next = Fight.Select(Fight.Vann);
            next.Skills[0].TargetIds.Remove(Fight.EnemyA); // select came back with different options
            r.Show(next);
            Assert.False(r.Hub.Tracker.InFlight);
            var turn = r.View(Rig.GuestConn).GetProperty("turn");
            Assert.Equal("choose", turn.GetProperty("phase").GetString());
            Assert.True(turn.GetProperty("v").GetUInt64() > v);
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyB)));
        }

        [Fact]
        public void Order_the_game_never_carried_out_reopens_after_two_seconds()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA);

            r.Step(1700); // still the same select state
            Assert.True(r.Hub.Tracker.InFlight);
            Assert.Equal("acting", r.View(Rig.GuestConn).GetProperty("turn").GetProperty("phase").GetString());

            r.Step(400);
            Assert.False(r.Hub.Tracker.InFlight);
            var v = r.View(Rig.GuestConn);
            Assert.Equal("choose", v.GetProperty("turn").GetProperty("phase").GetString());
            Assert.True(v.GetProperty("turn").GetProperty("youMayAct").GetBoolean());
            Assert.Contains(v.GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString() == TurnTracker.NotPerformedMessage);

            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA)));
            Assert.Equal(2, r.Game.Calls.Count);
        }

        [Fact]
        public void Native_action_closes_the_open_choice()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);
            Assert.NotNull(r.S.GetViewFor(2).HeroAction);

            r.Show(Fight.Busy(Fight.Vann, true)); // the host clicked with the mouse
            Assert.Null(r.S.GetViewFor(2).HeroAction);
            Assert.Equal("nothingToDecide", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA, v: v)));
            Assert.Empty(r.Game.Calls);
        }

        [Fact]
        public void Leaving_combat_closes_the_choice_and_a_failed_read_does_not()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            r.Game.ReadFails = true;
            r.Step();
            Assert.NotNull(r.S.GetViewFor(2).HeroAction);

            r.Game.ReadFails = false;
            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            Assert.Null(r.S.GetViewFor(2).HeroAction);
            Assert.Equal("idle", r.View(Rig.GuestConn).GetProperty("turn").GetProperty("phase").GetString());
        }

        [Fact]
        public void Same_situation_seen_again_does_not_reopen_the_choice()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            ulong v = r.TurnV(Rig.GuestConn);
            for (int i = 0; i < 5; i++) r.Show(Fight.Select(Fight.Vann));
            Assert.Equal(v, r.S.GetViewFor(2).HeroAction.OpenedAtVersion);
        }
    }

    public class GuardTests
    {
        [Fact]
        public void Guard_blocks_on_a_guest_turn_and_releases_afterwards()
        {
            var r = new Rig();
            Assert.False(r.GuardBlocked);

            r.Show(Fight.Select(Fight.Vann));
            Assert.True(r.GuardBlocked);
            Assert.Equal("Quinn is choosing for Vann", r.GuardReason);

            r.Show(Fight.Busy(Fight.Vann, true));
            Assert.False(r.GuardBlocked);
            Assert.Null(r.GuardReason);

            r.Show(Fight.Select(Fight.Dismas, turn: 2)); // host's own hero
            Assert.False(r.GuardBlocked);

            r.Show(Fight.Select(Fight.Vann, turn: 3));
            Assert.True(r.GuardBlocked);
            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            Assert.False(r.GuardBlocked);
            Assert.Equal(new[] { false, true, false, true, false }, r.GuardHistory.ToArray());
        }

        [Fact]
        public void Guard_toggle_switches_blocking_off()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            Assert.True(r.GuardBlocked);
            r.Hub.GuardEnabled = false;
            r.Hub.Pump();
            Assert.False(r.GuardBlocked);
            r.Hub.GuardEnabled = true;
            r.Hub.Pump();
            Assert.True(r.GuardBlocked);
        }

        [Fact]
        public void Takeover_lets_the_host_act_and_releases_the_guard()
        {
            var r = new Rig();
            r.Hub.NetClosed(Rig.GuestConn); // the guest's browser is gone
            r.Show(Fight.Select(Fight.Vann));
            Assert.True(r.GuardBlocked);
            Assert.Equal("Waiting for Quinn (away): press F8 to play for them", r.Hub.Panel.Banner);
            Assert.False(r.View(Rig.HostConn).GetProperty("turn").GetProperty("youMayAct").GetBoolean());

            Assert.True(r.Hub.SetTakeover(2, true).Ok);
            r.Hub.Pump();
            Assert.False(r.GuardBlocked);
            var turn = r.View(Rig.HostConn).GetProperty("turn");
            Assert.True(turn.GetProperty("youMayAct").GetBoolean());
            Assert.True(turn.GetProperty("skills").GetArrayLength() > 0);
            Assert.True(r.View(Rig.HostConn).GetProperty("seats")[1].GetProperty("takeover").GetBoolean());

            Assert.Equal("ok", Rig.Code(r.Act(Rig.HostConn, "skill", Fight.Vann, "slice", Fight.EnemyA)));
            Assert.Single(r.Game.Calls);

            // The guest returning ends the takeover, and the guard is back on their next turn.
            r.Show(Fight.Busy(Fight.EnemyA));
            r.Connect(9, r.GuestToken, "Quinn");
            r.Show(Fight.Select(Fight.Vann, turn: 2));
            Assert.True(r.GuardBlocked);
            Assert.Equal("Quinn's turn: Vann", r.Hub.Panel.Banner);
            Assert.Equal("Quinn's turn: Vann", r.Hub.Panel.Corner);  // in a fight the corner shows it
        }

        [Fact]
        public void Host_reassigns_heroes_also_one_whose_turn_waits_for_an_order()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            Assert.True(r.GuardBlocked);
            Assert.True(r.Hub.CycleOwner(Fight.Vann).Ok);   // 2 -> 1: the host takes this turn
            r.Step();
            Assert.False(r.GuardBlocked);
            Assert.True(r.Hub.CycleOwner(Fight.Vann).Ok);
            r.Step();
            Assert.True(r.GuardBlocked);

            Assert.True(r.Hub.CycleOwner(Fight.Dismas).Ok); // 1 -> 2
            Assert.Equal(2, r.S.OwnerOf(Fight.Dismas));
            Assert.True(r.Hub.CycleOwner(Fight.Dismas).Ok); // 2 -> 1 (only two seats exist)
            Assert.Equal(1, r.S.OwnerOf(Fight.Dismas));
            Assert.Contains("Vann's turn: Quinn may act", r.Hub.Panel.Status);
        }
    }
}
