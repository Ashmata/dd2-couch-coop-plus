using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    /// <summary>The game's side of typed codes (docs/typed-code.md): life, tries, and what it tells the relay.</summary>
    public class TypedCodeDeskTests
    {
        private const string Room = "abcdefghijklmnop";
        private readonly List<string> _said = new List<string>();
        private readonly string _link = SealedChannel.KeyToText(SealedChannel.NewKey());
        private long _now = 1000;
        private readonly TypedCodeDesk _desk;

        public TypedCodeDeskTests() { _desk = new TypedCodeDesk(Room, () => _link, _said.Add, null, () => _now); }

        private string Last(string guest) { return _said.Last(s => s.StartsWith("m" + guest + ":") || s.StartsWith("c" + guest + ":")); }
        private string Body(string line) { return line.Substring(line.IndexOf(':') + 1); }

        private string MakeCode()
        {
            _desk.Ask();
            Assert.Equal("t0:", _said.Last());
            Assert.True(_desk.Waiting);
            _desk.OnTag("K7MP");
            string code = _desk.Code;
            Assert.Matches("^K7MP-[" + TypedCode.Alphabet + "]{4}$", code);
            return code;
        }

        /// <summary>One guest's whole run; returns the link key it got, or null.</summary>
        private string Guest(string id, string typed)
        {
            var g = new CodeGuestRun(typed, Room);
            _desk.Arrive(id, typed.Replace("-", "").Substring(0, 4).ToUpperInvariant());
            string hello = Last(id);
            if (!hello.StartsWith("m")) return null;
            _desk.Message(id, g.Start(Body(hello)));
            string answer = Last(id), got;
            if (!answer.StartsWith("m")) return null;
            string confirm = g.Finish(Body(answer), out got);
            if (confirm == null) { _desk.Left(id); return null; }
            _desk.Message(id, confirm);
            Assert.Equal("c" + id + ":1000", _said.Last());
            return got;
        }

        [Fact]
        public void The_right_code_hands_over_the_link_key_and_can_be_used_again()
        {
            string code = MakeCode();
            Assert.Equal(_link, Guest("11", code));
            Assert.Equal(_link, Guest("12", code.ToLowerInvariant()));
            Assert.Equal(2, _desk.Joined);
            Assert.DoesNotContain(_said, s => s.Contains(_link)); // never in clear
            Assert.DoesNotContain(_said, s => s.Contains(code.Substring(5))); // the second half never goes to the relay
        }

        [Fact]
        public void Five_wrong_tries_kill_the_code()
        {
            string code = MakeCode(), wrong = code.Substring(0, 8) + (code[8] == '2' ? '3' : '2');
            for (int i = 0; i < 4; i++) Assert.Null(Guest("2" + i, wrong));
            Assert.NotNull(_desk.Code);
            Assert.Null(Guest("29", wrong));
            Assert.Null(_desk.Code);
            Assert.Equal(TypedCodeDesk.RanOut, _desk.Problem);
            Assert.Contains("x0:", _said);
            _desk.Arrive("30", "K7MP");
            Assert.Equal("c30:4404", _said.Last());
        }

        [Fact]
        public void A_good_join_gives_its_try_back()
        {
            string code = MakeCode(), wrong = code.Substring(0, 8) + (code[8] == '2' ? '3' : '2');
            for (int i = 0; i < 4; i++) Assert.Null(Guest("4" + i, wrong));
            for (int i = 0; i < 3; i++) Assert.Equal(_link, Guest("5" + i, code));
            Assert.NotNull(_desk.Code);
        }

        [Fact]
        public void A_guest_who_leaves_half_way_also_used_a_try()
        {
            string code = MakeCode();
            for (int i = 0; i < 5; i++)
            {
                string id = "6" + i;
                _desk.Arrive(id, "K7MP");
                _desk.Message(id, new CodeGuestRun(code, Room).Start(Body(Last(id))));
                _desk.Left(id);
            }
            Assert.Null(_desk.Code);
        }

        [Fact]
        public void A_code_lives_ten_minutes()
        {
            MakeCode();
            Assert.Equal(600, _desk.SecondsLeft);
            _now += TypedCodeDesk.LifeMs - 1;
            _desk.Tick();
            Assert.NotNull(_desk.Code);
            _now += 2;
            Assert.Null(_desk.Code);
            _desk.Tick();
            Assert.Equal("x0:", _said.Last());
        }

        [Fact]
        public void Slow_runs_are_closed_and_count()
        {
            string code = MakeCode();
            _desk.Arrive("7", "K7MP");
            _desk.Message("7", new CodeGuestRun(code, Room).Start(Body(Last("7"))));
            _now += TypedCodeDesk.RunMs + 1;
            _desk.Tick();
            Assert.Equal("c7:4408", _said.Last());
            Assert.False(_desk.Has("7"));
        }

        [Fact]
        public void Refuses_the_wrong_first_half_too_many_at_once_and_no_code()
        {
            _desk.Arrive("1", "K7MP");
            Assert.Equal("c1:4404", _said.Last()); // no code yet
            MakeCode();
            _desk.Arrive("2", "K7MQ");
            Assert.Equal("c2:4404", _said.Last());
            for (int i = 0; i < TypedCodeDesk.MaxRuns; i++) _desk.Arrive("3" + i, "K7MP");
            _desk.Arrive("39", "K7MP");
            Assert.Equal("c39:1013", _said.Last());
        }

        [Fact]
        public void A_new_code_replaces_the_old_one_and_the_relay_may_say_no()
        {
            string first = MakeCode();
            _desk.Arrive("1", "K7MP");
            _desk.Ask();
            Assert.Contains("c1:4404", _said);
            Assert.Contains("x0:", _said);
            Assert.Null(_desk.Code);
            _desk.OnTag("");
            Assert.Equal(TypedCodeDesk.NotAvailable, _desk.Problem);
            Assert.Null(_desk.Code);
            _desk.Ask();
            _desk.OnTag("ABCD");
            Assert.StartsWith("ABCD-", _desk.Code);
            Assert.NotEqual(first, _desk.Code);
        }

        [Fact]
        public void Asks_the_relay_again_then_gives_up()
        {
            _desk.Ask();
            for (int i = 0; i < 3; i++) { _now += TypedCodeDesk.AskAgainMs + 1; _desk.Tick(); }
            Assert.Equal(3, _said.Count(s => s == "t0:"));
            Assert.False(_desk.Waiting);
            Assert.Equal(TypedCodeDesk.NotAvailable, _desk.Problem);
            _desk.OnTag("K7MP"); // late answer: the relay is told to forget it
            Assert.Null(_desk.Code);
            Assert.Equal("x0:", _said.Last());
        }

        [Fact]
        public void Losing_the_relay_line_ends_the_code()
        {
            MakeCode();
            _desk.LineLost();
            Assert.Null(_desk.Code);
            Assert.NotNull(_desk.Problem);
        }

        [Fact]
        public void Without_a_link_key_nobody_is_let_in()
        {
            var said = new List<string>();
            var desk = new TypedCodeDesk(Room, () => null, said.Add, null, () => 5);
            desk.Ask();
            desk.OnTag("K7MP");
            desk.Arrive("1", "K7MP");
            Assert.Equal("c1:4404", said.Last());
        }
    }
}
