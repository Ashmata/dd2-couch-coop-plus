using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Typed codes at the game's own address: the real web server, a real WebSocket client, the real desk.</summary>
    public class HomeTypedCodeTests : IDisposable
    {
        private readonly MiniServer _server;
        private readonly string _link = SealedChannel.KeyToText(SealedChannel.NewKey());
        private readonly TypedCodeDesk _desk;
        private readonly List<int> _hubSaw = new List<int>();

        public HomeTypedCodeTests()
        {
            _server = new MiniServer(Encoding.UTF8.GetBytes("<html>page</html>"), s => { });
            _desk = new TypedCodeDesk("abcdefghijklmnop", () => _link, _ => { });
            _server.CodeDoor = new CodeDoor(() => _desk);
            _server.OnClientOpened += c => { lock (_hubSaw) _hubSaw.Add(c.Id); };
            _server.Start(0);
        }

        public void Dispose() { _server.Stop(); }

        private ClientWebSocket Open(string half, string origin = null)
        {
            var ws = new ClientWebSocket();
            if (origin != null) ws.Options.SetRequestHeader("Origin", origin);
            ws.ConnectAsync(new Uri("ws://127.0.0.1:" + _server.Port + "/ws?code=" + half), CancellationToken.None).Wait(5000);
            return ws;
        }

        private static string Read(ClientWebSocket ws)
        {
            var buf = new byte[4096];
            var r = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
            if (!r.Wait(5000)) return null;
            return r.Result.MessageType == WebSocketMessageType.Close ? "close " + (int)ws.CloseStatus : Encoding.UTF8.GetString(buf, 0, r.Result.Count);
        }

        private static void Say(ClientWebSocket ws, string text)
        {
            ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, CancellationToken.None).Wait(5000);
        }

        /// <summary>The page's whole run against the server; the link key, or why not.</summary>
        private string Run(string typed)
        {
            string code = TypedCode.Normalise(typed);
            using (var ws = Open(code.Substring(0, 4)))
            {
                var g = new CodeGuestRun(code, TypedCodeDesk.HomeRoom);
                string hello = Read(ws);
                if (hello == null || hello.StartsWith("close")) return hello;
                Say(ws, g.Start(hello));
                string answer = Read(ws), got;
                if (answer == null || answer.StartsWith("close")) return answer;
                string confirm = g.Finish(answer, out got);
                if (confirm == null) return "wrong";
                Say(ws, confirm);
                return Read(ws) == "close 1000" ? got : "no goodbye";
            }
        }

        /// <summary>The close code of the first frame the server sends, read off a plain socket.</summary>
        private int RawCloseCode(string half)
        {
            using (var c = new System.Net.Sockets.TcpClient())
            {
                c.Connect(System.Net.IPAddress.Loopback, _server.Port);
                c.ReceiveTimeout = 5000;
                var s = c.GetStream();
                byte[] req = Encoding.ASCII.GetBytes("GET /ws?code=" + half + " HTTP/1.1\r\nHost: 127.0.0.1:" + _server.Port + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                    + "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==\r\n\r\n");
                s.Write(req, 0, req.Length);
                var head = new StringBuilder();
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) head.Append((char)s.ReadByte());
                Assert.StartsWith("HTTP/1.1 101", head.ToString());
                int op = s.ReadByte(), len = s.ReadByte();
                if ((op & 15) != 8 || len < 2) return -op;
                return s.ReadByte() << 8 | s.ReadByte();
            }
        }

        private static WebSocketException Refused(Func<ClientWebSocket> open)
        {
            try { using (open()) { } }
            catch (AggregateException e) { return e.InnerException as WebSocketException; }
            return null;
        }

        [Fact]
        public void A_guest_at_home_types_the_code_and_gets_the_link_key_without_the_hub_seeing_it()
        {
            _desk.AskHere();
            Assert.Equal(_link, Run(_desk.Code));
            Assert.Equal(_link, Run(_desk.Code.ToLowerInvariant()));
            Assert.Equal(2, _desk.Joined);
            lock (_hubSaw) Assert.Empty(_hubSaw);   // code connections never reach the hub
        }

        [Fact]
        public void Wrong_codes_cost_tries_and_the_fifth_kills_the_code()
        {
            _desk.AskHere();
            string code = _desk.Code, wrong = code.Substring(0, 8) + (code[8] == '2' ? '3' : '2');
            for (int i = 0; i < 5; i++) Assert.Equal("wrong", Run(wrong));
            Thread.Sleep(300);
            Assert.Null(_desk.Code);
            Assert.Equal(TypedCodeDesk.RanOut, _desk.Problem);
            Assert.Equal("close " + TypedCodeDesk.CloseNoCode, Run(code));
        }

        [Fact]
        public void No_live_code_or_another_first_half_is_told_so()
        {
            Assert.Equal("close " + TypedCodeDesk.CloseNoCode, Run("K7MP-3QXD"));
            _desk.AskHere();
            string other = _desk.Code[0] == 'Z' ? "Y" + _desk.Code.Substring(1) : "Z" + _desk.Code.Substring(1);
            Assert.Equal("close " + TypedCodeDesk.CloseNoCode, Run(other));
        }

        [Fact]
        public void Bad_requests_are_refused_before_any_run()
        {
            _desk.AskHere();
            string half = _desk.Code.Substring(0, 4);
            Assert.NotNull(Refused(() => Open("k7mp")));                            // not the page's shape
            Assert.NotNull(Refused(() => Open("K7M0")));
            Assert.NotNull(Refused(() => Open(half, "https://evil.example")));      // another website
            Assert.NotNull(Refused(() => Open(half + "&kid=AAAAAAAAAAA")));         // not a mix of both kinds
            _server.CodeDoor = null;
            Assert.NotNull(Refused(() => Open(half)));                              // typed codes off here
        }

        [Fact]
        public void The_same_origin_page_is_let_in()
        {
            _desk.AskHere();
            using (var ws = Open(_desk.Code.Substring(0, 4), "http://127.0.0.1:" + _server.Port))
                Assert.StartsWith("{\"type\":\"code\"", Read(ws));
        }

        [Fact]
        public void At_most_three_runs_then_busy_and_the_server_caps_code_sockets()
        {
            _desk.AskHere();
            string half = _desk.Code.Substring(0, 4);
            var open = new List<ClientWebSocket>();
            try
            {
                for (int i = 0; i < 3; i++) { var ws = Open(half); open.Add(ws); Assert.StartsWith("{\"type\":\"code\"", Read(ws)); }
                Assert.Equal(1013, RawCloseCode(half));      // the desk's limit (.NET's client refuses 1013; browsers take it)
            }
            finally { foreach (var ws in open) ws.Dispose(); }
        }

        [Fact]
        public void A_door_without_a_desk_says_no_code()
        {
            _server.CodeDoor = new CodeDoor(() => null);
            Assert.Equal("close " + TypedCodeDesk.CloseNoCode, Run("K7MP-3QXD"));
        }
    }

    /// <summary>The F8 panel's typed-code line on ways other than the relay.</summary>
    public class HomeTypedCodePanelTests
    {
        private static RemotePanelModel Show(RemoteRoute route, string link, string code, bool homeOnly = false, int seconds = 300)
        {
            var on = new RemoteStatus { Phase = RemotePhase.On, BaseUrl = link };
            return RemotePanelPresenter.Build(new RemotePanelInput
            {
                Status = on, Wanted = true, Route = route, RelayHost = "play.example.dev", Pin = "123456", Link = link,
                TypedCode = code, TypedCodeSeconds = seconds, TypedCodeHomeOnly = homeOnly, LanAddress = "192.168.1.20", Port = 26953
            });
        }

        [Fact]
        public void Own_port_and_tunnel_say_which_address_to_open()
        {
            Assert.Equal("Friend can't scan? They open 203.0.113.9:26953 and type K7MP-3QXD. Works 5 more minutes or until 5 wrong tries.",
                Show(RemoteRoute.OwnPort, "http://203.0.113.9:26953/#k=x", "K7MP-3QXD").TypedCode);
            Assert.Contains("They open https://calm-fox.trycloudflare.com and type K7MP-3QXD",
                Show(RemoteRoute.Tunnel, "https://calm-fox.trycloudflare.com/#k=x", "K7MP-3QXD").TypedCode);
            RemotePanelModel none = Show(RemoteRoute.Router, "http://203.0.113.9:26953/#k=x", "");
            Assert.Equal("Code to Type", none.TypedCodeButton);
        }

        [Fact]
        public void A_code_made_without_the_relay_on_the_relay_view_points_to_the_home_address()
        {
            Assert.Contains("They open 192.168.1.20:26953 and type K7MP-3QXD",
                Show(RemoteRoute.Relay, "https://play.example.dev/g/abcdefghijklmnop/#k=x", "K7MP-3QXD", homeOnly: true).TypedCode);
            Assert.Contains("They type K7MP-3QXD at play.example.dev",
                Show(RemoteRoute.Relay, "https://play.example.dev/g/abcdefghijklmnop/#k=x", "K7MP-3QXD").TypedCode);
        }
    }
}
