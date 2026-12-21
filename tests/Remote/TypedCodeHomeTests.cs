using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    /// <summary>Typed codes through the game's own web server (home network, router way, own port forward): same desk, same limits.</summary>
    public class TypedCodeHomeTests
    {
        private const string Room = "abcdefghijklmnop";
        private readonly List<string> _said = new List<string>();
        private readonly Dictionary<string, List<string>> _home = new Dictionary<string, List<string>>();
        private readonly Dictionary<string, int> _closed = new Dictionary<string, int>();
        private readonly string _link = SealedChannel.KeyToText(SealedChannel.NewKey());
        private long _now = 1000;
        private readonly TypedCodeDesk _desk;

        public TypedCodeHomeTests() { _desk = new TypedCodeDesk(Room, () => _link, _said.Add, null, () => _now); }

        private string Wrong(string code) { return code.Substring(0, 8) + (code[8] == '2' ? '3' : '2'); }

        private string RelayCode()
        {
            _desk.Ask();
            _desk.OnTag("K7MP");
            return _desk.Code;
        }

        /// <summary>Opens a home run and returns its guest end (or null when the desk closed it at once).</summary>
        private CodeGuestRun Open(string id, string typed, string room = TypedCodeDesk.HomeRoom)
        {
            _home[id] = new List<string>();
            _desk.ArriveHere(id, TypedCode.Normalise(typed).Substring(0, 4), _home[id].Add, c => _closed[id] = c);
            return _closed.ContainsKey(id) ? null : new CodeGuestRun(typed, room);
        }

        /// <summary>A whole home run; the link key it got, or null.</summary>
        private string Home(string id, string typed, string room = TypedCodeDesk.HomeRoom)
        {
            CodeGuestRun g = Open(id, typed, room);
            if (g == null) return null;
            _desk.Message(id, g.Start(_home[id].Last()));
            if (_closed.ContainsKey(id)) return null;
            string got, confirm = g.Finish(_home[id].Last(), out got);
            if (confirm == null) { _desk.Left(id); return null; }
            _desk.Message(id, confirm);
            Assert.Equal(1000, _closed[id]);
            return got;
        }

        private string Relay(string id, string typed)
        {
            var g = new CodeGuestRun(typed, Room);
            _desk.Arrive(id, typed.Replace("-", "").Substring(0, 4));
            string hello = _said.Last(s => s.StartsWith("m" + id + ":") || s.StartsWith("c" + id + ":"));
            if (!hello.StartsWith("m")) return null;
            _desk.Message(id, g.Start(hello.Substring(hello.IndexOf(':') + 1)));
            string answer = _said.Last(s => s.StartsWith("m" + id + ":") || s.StartsWith("c" + id + ":")), got;
            if (!answer.StartsWith("m")) return null;
            string confirm = g.Finish(answer.Substring(answer.IndexOf(':') + 1), out got);
            if (confirm == null) { _desk.Left(id); return null; }
            _desk.Message(id, confirm);
            return got;
        }

        [Fact]
        public void A_relay_code_also_works_at_home_and_nothing_of_it_goes_to_the_relay()
        {
            string code = RelayCode();
            int said = _said.Count;
            Assert.Equal(_link, Home("h1", code));
            Assert.Equal(_link, Home("h2", code.ToLowerInvariant().Replace("-", " ")));
            Assert.Equal(said, _said.Count);                         // home runs say nothing to the relay
            Assert.Equal(2, _desk.Joined);
            Assert.DoesNotContain(_home["h1"], s => s.Contains(_link));
        }

        [Fact]
        public void A_home_run_is_bound_to_the_home_room_not_the_relay_room()
        {
            string code = RelayCode();
            Assert.Null(Home("h1", code, Room));                     // the right code, but a run made for the relay room
            Assert.Equal(0, _desk.Joined);                           // the guest could not open the answer and left
        }

        [Fact]
        public void Wrong_tries_are_counted_together_over_the_relay_and_at_home()
        {
            string code = RelayCode(), wrong = Wrong(code);
            Assert.Null(Relay("1", wrong));
            Assert.Null(Relay("2", wrong));
            Assert.Null(Home("h1", wrong));
            Assert.Null(Home("h2", wrong));
            Assert.NotNull(_desk.Code);
            Assert.Null(Home("h3", wrong));                           // the fifth
            Assert.Null(_desk.Code);
            Assert.Equal(TypedCodeDesk.RanOut, _desk.Problem);
            Assert.Null(Home("h4", code));
            Assert.Equal(TypedCodeDesk.CloseNoCode, _closed["h4"]);
        }

        [Fact]
        public void At_most_three_runs_at_once_counted_together()
        {
            string code = RelayCode();
            _desk.Arrive("1", "K7MP");
            _desk.Arrive("2", "K7MP");
            Assert.NotNull(Open("h1", code));
            Assert.Null(Open("h2", code));
            Assert.Equal(1013, _closed["h2"]);
            _desk.Left("1");
            Assert.NotNull(Open("h3", code));
        }

        [Fact]
        public void Slow_home_runs_are_closed_and_cost_their_try()
        {
            string code = RelayCode();
            CodeGuestRun g = Open("h1", code);
            _desk.Message("h1", g.Start(_home["h1"].Last()));
            _now += TypedCodeDesk.RunMs + 1;
            _desk.Tick();
            Assert.Equal(TypedCodeDesk.CloseSlow, _closed["h1"]);
        }

        [Fact]
        public void A_code_made_without_the_relay_works_at_home_only()
        {
            _desk.AskHere();
            string code = _desk.Code;
            Assert.Matches("^[" + TypedCode.Alphabet + "]{4}-[" + TypedCode.Alphabet + "]{4}$", code);
            Assert.True(_desk.HomeOnly);
            Assert.False(_desk.Waiting);
            Assert.Empty(_said);                                       // the relay was not asked
            Assert.Equal(_link, Home("h1", code));
            _desk.Arrive("7", code.Substring(0, 4));                  // the relay cannot know it
            Assert.Equal("c7:" + TypedCodeDesk.CloseNoCode, _said.Last());
            _desk.Forget();
            Assert.Null(_desk.Code);
            Assert.DoesNotContain("x0:", _said);                       // nothing to tell the relay
        }

        [Fact]
        public void A_home_code_outlives_a_lost_relay_line_but_a_relay_code_does_not()
        {
            _desk.AskHere();
            string home = _desk.Code;
            _desk.LineLost();
            Assert.Equal(home, _desk.Code);
            Assert.Null(_desk.Problem);

            string relay = RelayCode();
            Assert.False(_desk.HomeOnly);
            Assert.NotNull(Open("h1", relay));
            _desk.LineLost();
            Assert.Null(_desk.Code);
            Assert.Equal(TypedCodeDesk.CloseNoCode, _closed["h1"]);  // its open home run is told, not left hanging
        }

        [Fact]
        public void A_home_code_runs_out_after_ten_minutes_like_any_code()
        {
            _desk.AskHere();
            string code = _desk.Code;
            _now += TypedCodeDesk.LifeMs;
            _desk.Tick();
            Assert.Null(_desk.Code);
            Assert.Null(Home("h1", code));
            Assert.Equal(TypedCodeDesk.CloseNoCode, _closed["h1"]);
        }

        [Fact]
        public void Asking_the_relay_replaces_a_home_code()
        {
            _desk.AskHere();
            string old = _desk.Code;
            string code = RelayCode();
            Assert.NotEqual(old, code);
            Assert.False(_desk.HomeOnly);
            Assert.Null(Home("h1", old));
        }
    }
}
