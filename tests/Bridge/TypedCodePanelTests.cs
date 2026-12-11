using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The F8 panel's typed-code line (dd2-62, docs/typed-code.md).</summary>
    public class TypedCodePanelTests
    {
        private static RemotePanelModel Show(string code, int seconds = 0, bool waiting = false, string problem = null, RemoteRoute route = RemoteRoute.Relay)
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, Method = RemoteMethod.Relay, BaseUrl = "https://play.example.dev/g/abcdefghijklmnop/" };
            return RemotePanelPresenter.Build(new RemotePanelInput
            {
                Status = on, Wanted = true, Route = route, RelayHost = "play.example.dev", Pin = "123456", Link = "https://play.example.dev/g/abcdefghijklmnop/#k=x",
                TypedCode = code, TypedCodeSeconds = seconds, TypedCodeWaiting = waiting, TypedCodeProblem = problem
            });
        }

        [Fact]
        public void Shows_the_code_where_to_type_it_and_how_long_it_lasts()
        {
            RemotePanelModel m = Show("K7MP-3QXD", 545);
            Assert.Equal("Friend can't scan? They type K7MP-3QXD at play.example.dev. Works 10 more minutes or until 5 wrong tries.", m.TypedCode);
            Assert.Equal("New Code", m.TypedCodeButton);
            Assert.Contains("1 more minute ", Show("K7MP-3QXD", 30).TypedCode);
        }

        [Fact]
        public void Offers_a_code_asks_and_says_what_went_wrong()
        {
            Assert.Equal("Code to Type", Show("").TypedCodeButton);
            RemotePanelModel w = Show("", waiting: true);
            Assert.Null(w.TypedCodeButton);
            Assert.Contains("Asking play.example.dev", w.TypedCode);
            Assert.Equal(TypedCodeDesk.NotAvailable, Show("", problem: TypedCodeDesk.NotAvailable).TypedCode);
        }

        [Fact]
        public void Nothing_without_a_desk_and_other_ways_name_their_own_address()
        {
            Assert.Null(Show(null).TypedCode);
            // Since home typed codes: the tunnel's view shows the code with its own address (HomeTypedCodePanelTests).
            Assert.Contains("They open https://play.example.dev and type K7MP-3QXD", Show("K7MP-3QXD", 300, route: RemoteRoute.Tunnel).TypedCode);
        }
    }
}
