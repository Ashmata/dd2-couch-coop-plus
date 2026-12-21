using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;

namespace WebHostHarness
{
    /// <summary>
    /// Protocol version 3 against the real server and the real hub (docs/protocol.md): link key id, sealed
    /// frames, the hi / hello / welcome handshake, the host's Accept, address checks, the remote allow-list, forwarded
    /// addresses. The test client is a .NET WebSocket with a <see cref="SealedChannel"/> in the client role.
    /// </summary>
    internal static partial class Program
    {
        /// <summary>No fight, nothing to read: the hub only has to seat people and send views.</summary>
        private sealed class QuietGame : IGameCombat
        {
            public bool TryReadSnapshot(out CombatSnapshot snap, out string error) { snap = new CombatSnapshot(); error = null; return true; }
            public bool TryUseSkill(uint actor, string skill, uint target, out string error) { error = "no game"; return false; }
            public bool TryPass(uint actor, out string error) { error = "no game"; return false; }
        }

        private sealed class ServerTransport : ICoopTransport
        {
            private readonly MiniServer _server;
            public ServerTransport(MiniServer server) { _server = server; }
            public bool Send(int connId, string text) { return _server.Send(connId, text); }
            public void Close(int connId, int code, string reason) { _server.Close(connId, code, reason); }
        }

        /// <summary>A controller page stand-in: one WebSocket, one client channel.</summary>
        private sealed class Guest
        {
            public ClientWebSocket Ws;
            public SealedChannel Channel;
            public string Sid;

            public Task Say(string json) { return Send(Ws, Channel.Seal(json)); }

            /// <summary>Next message, opened. Null on close, timeout, or a frame that does not open.</summary>
            public async Task<Dictionary<string, string>> Next(string type, int timeoutMs = 5000)
            {
                for (int i = 0; i < 20; i++)
                {
                    string frame = await ReceiveText(Ws, timeoutMs);
                    if (frame == null) return null;
                    if (!Channel.TryOpen(frame, out string json, out string error)) { Console.WriteLine("      frame did not open: " + error); return null; }
                    if (json.StartsWith("{\"type\":\"" + type + "\"")) return MiniJson.ParseFlat(json) ?? new Dictionary<string, string> { { "type", type }, { "raw", json } };
                }
                return null;
            }

            public Task Hello(string token = "", string name = "Guest", string peer = null)
            {
                return Say("{\"type\":\"hello\",\"token\":\"" + token + "\",\"name\":\"" + name + "\",\"peer\":\"" + (peer ?? Sid) + "\"}");
            }
        }

        private static readonly ConcurrentQueue<Action> HubJobs = new ConcurrentQueue<Action>();

        /// <summary>Runs something on the hub's own thread (the stand-in for Unity's main thread) and waits for it.</summary>
        private static T OnHub<T>(Func<T> job)
        {
            var done = new ManualResetEventSlim();
            T result = default(T);
            HubJobs.Enqueue(() => { try { result = job(); } finally { done.Set(); } });
            if (!done.Wait(5000)) throw new TimeoutException("hub thread did not run the job");
            return result;
        }

        private static void OnHub(Action job) { OnHub(() => { job(); return 0; }); }

        private static async Task<ClientWebSocket> Dial(string connectTo, string path, string hostHeader, string origin, params string[] headers)
        {
            var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.Zero;
            if (hostHeader != null) ws.Options.SetRequestHeader("Host", hostHeader);
            if (origin != null) ws.Options.SetRequestHeader("Origin", origin);
            for (int i = 0; i + 1 < headers.Length; i += 2) ws.Options.SetRequestHeader(headers[i], headers[i + 1]);
            using (var cts = new CancellationTokenSource(5000))
                await ws.ConnectAsync(new Uri("ws://" + connectTo + path), cts.Token);
            return ws;
        }

        /// <summary>Opens a sealed connection and reads the server's hi. Null hi = the hi did not arrive first or did not open.</summary>
        private static async Task<Guest> Join(byte[] key, string connectTo, string hostHeader = null, string origin = null, params string[] headers)
        {
            var g = new Guest { Channel = SealedChannel.ForClient(key) };
            Guests.Add(g);
            g.Ws = await Dial(connectTo, "/ws?kid=" + SealedChannel.KeyId(key), hostHeader, origin ?? "http://" + (hostHeader ?? connectTo), headers);
            string first = await ReceiveText(g.Ws);
            if (first != null && g.Channel.TryOpen(first, out string json, out _))
            {
                var hi = MiniJson.ParseFlat(json);
                if (hi != null && hi.TryGetValue("type", out string t) && t == "hi") hi.TryGetValue("sid", out g.Sid);
                LastHi = hi;
            }
            else LastHi = null;
            return g;
        }

        private static Dictionary<string, string> LastHi;
        private static readonly List<Guest> Guests = new List<Guest>();

        /// <summary>Drops every test connection except the ones named, so the 16-controller limit is never what a check runs into.</summary>
        private static async Task HangUpAllBut(MiniServer server, params Guest[] keep)
        {
            foreach (var g in Guests) if (Array.IndexOf(keep, g) < 0 && g.Ws != null) g.Ws.Abort();
            Guests.RemoveAll(g => Array.IndexOf(keep, g) < 0);
            await WaitFor(() => server.ConnectionCount <= keep.Length);
        }

        private static async Task V3(byte[] page)
        {
            Console.WriteLine();
            Console.WriteLine("protocol version 3 (real MiniServer + real CoopHub, sealed test client)");
            MiniServer server = null;
            bool pumping = true;
            try
            {
                var clock = new StopwatchClock();
                var session = new Session(new CryptoRandom(), clock);
                session.CreateHostSeat("Host");
#pragma warning disable CS0618 // the token constructor: this run also proves version 1 links can be switched off
                server = new MiniServer(page, session.SessionToken, ServerLog);
#pragma warning restore CS0618
                var hub = new CoopHub(session, clock, new QuietGame(), new ServerTransport(server), s => ServerLog("hub: " + s));
                var srv = server;

                // Before the hub is joined to the server nobody knows any key id.
                srv.Start(0);
                int port = srv.Port;
                string host = "127.0.0.1:" + port;
                string up = "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n";
                Func<string, string, string, int> wsStatus = (path, hostHeader, extra) =>
                    Status(Http(port, "GET " + path + " HTTP/1.1\r\nHost: " + hostHeader + "\r\n" + extra + up + "\r\n"));
                Check("/ws?kid= before any key check is installed -> 403", wsStatus("/ws?kid=" + hub.KeyId, host, "") == 403);

                HubServerLink.Wire(hub, srv);
                var pump = new Thread(() =>
                {
                    while (pumping)
                    {
                        Action job;
                        while (HubJobs.TryDequeue(out job)) job();
                        hub.Pump();
                        Thread.Sleep(5);
                    }
                }) { IsBackground = true, Name = "hub-pump" };
                pump.Start();

                byte[] key;
                Check("the hub's link key parses and names itself", SealedChannel.TryParseKey(hub.KeyText, out key) && SealedChannel.KeyId(key) == hub.KeyId);
                string link = hub.BuildJoinUrl("http://" + host + "/");
                Check("join link is base + /#k=<key>, no query", link == "http://" + host + "/#k=" + hub.KeyText && !link.Contains("?"), link.Substring(0, Math.Min(link.Length, 40)));

                // ---- page
                string r = Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
                Check("GET / needs no secret and carries CSP and no-referrer",
                    Status(r) == 200 && r.Contains("\r\nContent-Security-Policy: " + MiniServer.PageCsp + "\r\n") && r.Contains("Referrer-Policy: no-referrer"), First(r));
                Check("CSP allows what the one-file page needs and nothing from elsewhere",
                    MiniServer.PageCsp.Contains("script-src 'unsafe-inline'") && MiniServer.PageCsp.Contains("connect-src 'self' ws: wss:") &&
                    MiniServer.PageCsp.Contains("img-src 'self' data:") && MiniServer.PageCsp.Contains("frame-ancestors 'none'") && !MiniServer.PageCsp.Contains("http"));
                Check("CSP is sent with the page only, and the page body does not contain the key",
                    !Http(port, "GET /health HTTP/1.1\r\nHost: " + host + "\r\n\r\n").Contains("Content-Security-Policy") && !r.Contains(hub.KeyText));

                // ---- admission by key id
                var other = SealedChannel.NewKey();
                Check("/ws?kid=<unknown id> -> 403 before upgrading", wsStatus("/ws?kid=" + SealedChannel.KeyId(other), host, "") == 403);
                Check("/ws?kid=<malformed> -> 403", wsStatus("/ws?kid=short", host, "") == 403 && wsStatus("/ws?kid=" + hub.KeyId + "x", host, "") == 403 &&
                                                    wsStatus("/ws?kid=", host, "") == 403 && wsStatus("/ws", host, "") == 403);
                Check("/ws?kid=<the key itself> -> 403", wsStatus("/ws?kid=" + hub.KeyText, host, "") == 403);
                Check("/ws?kid=<right id> with a foreign Origin -> 403", wsStatus("/ws?kid=" + hub.KeyId, host, "Origin: http://evil.example\r\n") == 403);

                // ---- handshake
                var g1 = await Join(key, host);
                Check("server speaks first: a sealed hi that opens with the link key", LastHi != null && g1.Sid != null);
                Check("hi says protocol 3 and sid is the server channel's id, and asks for nothing else",
                    LastHi != null && LastHi["protocol"] == "3" && LastHi.Count == 4 && LastHi.ContainsKey("e") && g1.Sid == g1.Channel.PeerId, g1.Sid);
                await g1.Hello(name: "Quinn");
                var w = await g1.Next("welcome");
                Check("hello naming the server's id -> welcome, status pending, protocol 3", w != null && w["status"] == "pending" && w["protocol"] == "3");
                Check("welcome.echo is the client's own connection id", w != null && w.ContainsKey("echo") && w["echo"] == g1.Channel.LocalId);
                string token1 = w == null ? "" : w["token"];
                await g1.Say("{\"type\":\"ping\",\"n\":5}");
                var pong = await g1.Next("pong");
                Check("sealed ping -> sealed pong", pong != null && pong["n"] == "5");

                var d = OnHub(() => hub.GetPendingDetails().ToList());
                Check("Accept prompt data: a loopback device is 'this PC'", d.Count == 1 && d[0].Name == "Quinn" && d[0].How == "this PC", d.Count == 1 ? d[0].How + " / " + d[0].From : d.Count + " pending");
                OnHub(() => hub.ApprovePending(d[0].Id));
                w = await g1.Next("welcome");
                var view = await g1.Next("view");
                Check("host accepts -> seated welcome, then a view, both sealed", w != null && w["status"] == "seated" && w["seat"] == "2" && view != null);

                var gWrong = await Join(key, host);
                await gWrong.Hello(peer: g1.Sid); // a real id, but another connection's
                Check("hello naming another connection's id -> close 1008, no welcome", await ExpectClose(gWrong.Ws) == 1008);
                var gNoPeer = await Join(key, host);
                await gNoPeer.Say("{\"type\":\"hello\",\"token\":\"\",\"name\":\"x\"}");
                Check("hello without peer -> close 1008", await ExpectClose(gNoPeer.Ws) == 1008);

                var gGarbage = await Join(key, host);
                await Send(gGarbage.Ws, "{\"type\":\"hello\",\"token\":\"\",\"name\":\"plain text\"}");
                Check("unsealed JSON on a sealed connection -> close 1008", await ExpectClose(gGarbage.Ws) == 1008);
                var gForged = await Join(key, host);
                var forger = SealedChannel.ForClient(other);
                await Send(gForged.Ws, forger.Seal("{\"type\":\"hello\",\"token\":\"\",\"name\":\"x\",\"peer\":\"" + gForged.Sid + "\"}"));
                Check("frame sealed with another key -> close 1008", await ExpectClose(gForged.Ws) == 1008);
                var gReplay = await Join(key, host);
                await gReplay.Hello(name: "Replay");
                await gReplay.Next("welcome");
                string again = gReplay.Channel.Seal("{\"type\":\"ping\",\"n\":1}");
                await Send(gReplay.Ws, again);
                await gReplay.Next("pong");
                await Send(gReplay.Ws, again);
                Check("the same frame twice -> close 1008", await ExpectClose(gReplay.Ws) == 1008);
                OnHub(() => { foreach (var p in hub.GetPendingDetails().ToList()) hub.RejectPending(p.Id); });

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var gSilent = await Join(key, host);
                int silentCode = await ExpectClose(gSilent.Ws);
                sw.Stop();
                Check("no hello within 5 s of hi -> close 1008", silentCode == 1008 && sw.ElapsedMilliseconds >= 4500 && sw.ElapsedMilliseconds < 8000, silentCode + " after " + sw.ElapsedMilliseconds + " ms");

                await HangUpAllBut(srv, g1);

                // ---- sealed sizes
                await g1.Say("{\"type\":\"ping\",\"n\":9,\"pad\":\"" + new string('x', 8192 - 40) + "\"}");
                Check("an 8 KB message, sealed (about 11 KB on the wire), is accepted", (await g1.Next("pong"))?["n"] == "9");
                var gBig = await Join(key, host);
                await Send(gBig.Ws, new string('A', 11500));
                Check("a sealed-connection frame over the 11 KB limit -> close 1009", await ExpectClose(gBig.Ws) == 1009);

                // ---- reconnect with the device token; second device retires the first
                var g1b = await Join(key, host);
                await g1b.Hello(token: token1);
                w = await g1b.Next("welcome");
                Check("reconnect with the device token -> same seat at once", w != null && w["status"] == "seated" && w["seat"] == "2" && await g1b.Next("view") != null);
                var bye = await g1.Next("bye");
                Check("the older connection of that seat gets a sealed bye and is closed", bye != null && await ExpectClose(g1.Ws) == 1000);

                await HangUpAllBut(srv, g1b);

                // ---- the way in: the link key, then the host's Accept
                var gp = await Join(key, host);
                await gp.Hello(name: "Dana");
                w = await gp.Next("welcome");
                Check("a new device with the link -> pending, no seat", w != null && w["status"] == "pending" && w["seat"] == "0" && !w.ContainsKey("triesLeft"));
                Thread.Sleep(600);                                   // a seated device would have its view by now
                await gp.Say("{\"type\":\"ping\",\"n\":6}");
                string nextFrame = await ReceiveText(gp.Ws, 5000), nextJson = null;
                Check("... and it is sent no view while it waits: the next thing it hears is the answer to its own ping",
                    nextFrame != null && gp.Channel.TryOpen(nextFrame, out nextJson, out _) && nextJson.StartsWith("{\"type\":\"pong\"") && OnHub(() => hub.GetPendingDetails().Count) == 1, nextJson);
                var g1c = await Join(key, host);
                await g1c.Hello(token: token1);
                w = await g1c.Next("welcome");
                Check("a seated device's token opens its seat without asking the host again", w != null && w["status"] == "seated" && w["seat"] == "2");
                OnHub(() => { foreach (var p in hub.GetPendingDetails().ToList()) hub.RejectPending(p.Id); });
                w = await gp.Next("welcome");
                Check("the host says No -> rejected", w != null && w["status"] == "rejected");

                await HangUpAllBut(srv, g1c);

                // ---- remote allow-list: Host and Origin
                const string relayName = "play.example.dev"; // a name without a port, as the relay's is
                const string direct = "93.184.216.34:26953";
                Func<string, int> pageStatus = h => Status(Http(port, "GET / HTTP/1.1\r\nHost: " + h + "\r\n\r\n"));
                Check("relay and public hosts are refused while remote play is off", pageStatus(relayName) == 403 && pageStatus(direct) == 403);
                srv.SetRemoteAllowList(new[] { relayName, direct }, new[] { "https://" + relayName, "http://" + direct });
                Check("allow-list host accepted: bare, :443, :80, any letter case",
                    pageStatus(relayName) == 200 && pageStatus(relayName + ":443") == 200 && pageStatus(relayName + ":80") == 200 && pageStatus(relayName.ToUpperInvariant()) == 200);
                Check("allow-list host with a port is exact", pageStatus(direct) == 200 && pageStatus("93.184.216.34:26954") == 403 && pageStatus("93.184.216.34") == 403);
                Check("hosts not on the list are still refused",
                    pageStatus("evil.example.dev") == 403 && pageStatus(relayName + ".evil.example") == 403 && pageStatus("x" + relayName) == 403 && pageStatus(relayName + ":8080") == 403);
                Check("local hosts still work with the list on", pageStatus(host) == 200 && pageStatus("localhost:" + port) == 200);
                string kidPath = "/ws?kid=" + hub.KeyId;
                Check("allow-list Origin accepted only as listed",
                    wsStatus(kidPath, relayName, "Origin: https://evil.example\r\n") == 403 &&
                    wsStatus(kidPath, relayName, "Origin: https://" + relayName + ".evil.example\r\n") == 403 &&
                    wsStatus(kidPath, relayName, "Origin: null\r\n") == 403 &&
                    wsStatus(kidPath, host, "Origin: http://" + relayName + "\r\n") == 403);

                // ---- passed on by a proxy on this PC (the relay line's shape): loopback socket, allow-list Host, https Origin, forwarded address
                var gt = await Join(key, host, relayName, "https://" + relayName, "CF-Connecting-IP", "198.51.100.23", "X-Forwarded-For", "203.0.113.200, 10.0.0.1");
                Check("proxied connection (allow-list Host + https Origin) is upgraded and gets hi", gt.Sid != null);
                await gt.Hello(name: "Proxied");
                await gt.Next("welcome");
                var gf = await Join(key, host, relayName + ":443", "https://" + relayName + ":443", "X-Forwarded-For", "203.0.113.200, 10.0.0.1");
                await gf.Hello(name: "Forwarded");
                await gf.Next("welcome");
                var gd = await Join(key, host, direct, "http://" + direct, "X-Forwarded-For", "not an address");
                await gd.Hello(name: "NoAddress");
                await gd.Next("welcome");
                var gl = await Join(key, host, null, null, "X-Forwarded-For", "garbage, 1.2.3.4");
                await gl.Hello(name: "Local");
                await gl.Next("welcome");
                d = OnHub(() => hub.GetPendingDetails().ToList());
                Func<string, PendingDetail> by = n => d.FirstOrDefault(p => p.Name == n) ?? new PendingDetail { How = "(missing)", From = "" };
                Check("CF-Connecting-IP from a loopback socket is shown, shortened, as 'internet (proxy)'",
                    by("Proxied").How == "internet (proxy)" && by("Proxied").From == "198.51.x.x", by("Proxied").How + " / " + by("Proxied").From);
                Check("X-Forwarded-For: first hop only", by("Forwarded").How == "internet (proxy)" && by("Forwarded").From == "203.0.x.x", by("Forwarded").How + " / " + by("Forwarded").From);
                Check("allow-list host from loopback with an unreadable forwarded header -> proxy, address not reported",
                    by("NoAddress").How == "internet (proxy)" && by("NoAddress").From == "address not reported", by("NoAddress").How + " / " + by("NoAddress").From);
                Check("local host from loopback with a junk forwarded header -> this PC", by("Local").How == "this PC", by("Local").How + " / " + by("Local").From);
                OnHub(() => { foreach (var p in hub.GetPendingDetails().ToList()) hub.RejectPending(p.Id); });

                // A socket that is NOT from loopback: the same header must be ignored.
                string lan = null;
                foreach (var c in NetInfo.FindLanAddresses(new List<string>())) { lan = c.Address.ToString(); break; }
                if (lan == null) Console.WriteLine("SKIP  forwarded header from a non-loopback socket (this PC has no home-network address to connect through)");
                else
                {
                    string lanHost = lan + ":" + port;
                    var gn = await Join(key, lanHost, null, null, "CF-Connecting-IP", "198.51.100.23", "X-Forwarded-For", "198.51.100.23");
                    await gn.Hello(name: "Lan");
                    await gn.Next("welcome");
                    d = OnHub(() => hub.GetPendingDetails().ToList());
                    Check("forwarded headers from a non-loopback socket are ignored: the socket's own address is shown",
                        by("Lan").How == "home network" && by("Lan").From == lan, by("Lan").How + " / " + by("Lan").From + " (connected through " + lan + ")");
                    OnHub(() => { foreach (var p in hub.GetPendingDetails().ToList()) hub.RejectPending(p.Id); });
                }

                await HangUpAllBut(srv, g1c);
                srv.ClearRemoteAllowList();
                Check("clearing the allow-list refuses the remote hosts again", pageStatus(relayName) == 403 && pageStatus(direct) == 403 && pageStatus(host) == 200 &&
                    wsStatus(kidPath, host, "Origin: https://" + relayName + "\r\n") == 403);

                // ---- kick
                OnHub(() => hub.KickSeat(2));
                bye = await g1c.Next("bye");
                Check("kick: the device gets a sealed bye, then close 1000", bye != null && bye["message"] == CoopHub.Kicked && await ExpectClose(g1c.Ws) == 1000);
                var g1d = await Join(key, host);
                await g1d.Hello(token: token1);
                w = await g1d.Next("welcome");
                Check("kick without forget: the device may come straight back", w != null && w["status"] == "seated");
                OnHub(() => hub.KickSeat(2, true));
                await g1d.Next("bye");
                var g1e = await Join(key, host);
                await g1e.Hello(token: token1);
                w = await g1e.Next("welcome");
                Check("kick with forget: the same token must be accepted again", w != null && w["status"] == "pending" && w["token"] != token1);

                await HangUpAllBut(srv);

                // ---- version 1 links
                var legacy = await Connect(port, session.SessionToken, host);
                await Send(legacy, "{\"type\":\"hello\",\"token\":\"\",\"name\":\"Old link\"}");
                var lw = await Expect(legacy, "welcome");
                Check("version 1 link (/ws?t=) still works while AllowLegacyToken is true: plain welcome, protocol 1",
                    lw != null && lw["status"] == "pending" && lw["protocol"] == "1" && !lw.ContainsKey("echo"));
                hub.AllowLegacyToken = false;
                Check("AllowLegacyToken = false: /ws?t=<right token> -> 403", wsStatus("/ws?t=" + session.SessionToken, host, "") == 403);
                Check("... while a sealed link is still welcome", (await Join(key, host)).Sid != null);
                hub.AllowLegacyToken = true;
                srv.AllowLegacyToken = false;
                Check("the server's own switch refuses version 1 as well", wsStatus("/ws?t=" + session.SessionToken, host, "") == 403);
                var noToken = new MiniServer(page, ServerLog);
                noToken.Start(0);
                Check("a server made without a token never accepts /ws?t=", Status(Http(noToken.Port, "GET /ws?t= HTTP/1.1\r\nHost: 127.0.0.1:" + noToken.Port + "\r\n" + up + "\r\n")) == 403 &&
                    Status(Http(noToken.Port, "GET /ws HTTP/1.1\r\nHost: 127.0.0.1:" + noToken.Port + "\r\n" + up + "\r\n")) == 403);
                noToken.Stop();

                // ---- a new key (the F8 panel's New Link)
                var seatedBefore = await Join(key, host);
                await seatedBefore.Hello(name: "Quinn");
                w = await seatedBefore.Next("welcome");
                string token2 = w == null ? "" : w["token"];
                int newest = OnHub(() => hub.GetPendingDetails().ToList()).Last().Id;
                OnHub(() => hub.ApprovePending(newest));
                w = await seatedBefore.Next("welcome");
                string seat2 = w == null ? "" : w["seat"];
                string oldKid = hub.KeyId;
                OnHub(() => hub.RotateKey());
                bye = await seatedBefore.Next("bye");
                Check("new link key: everyone on the old link gets a sealed bye saying so, then close 1000",
                    w != null && w["status"] == "seated" && bye != null && bye["message"].Contains("new link") && await ExpectClose(seatedBefore.Ws) == 1000);
                Check("new link key: the old id is refused, the new one accepted", wsStatus("/ws?kid=" + oldKid, host, "") == 403 &&
                    SealedChannel.TryParseKey(hub.KeyText, out key) && (await Join(key, host)).Sid != null);
                var back = await Join(key, host);
                await back.Hello(token: token2);
                w = await back.Next("welcome");
                Check("new link key: a seated device's token gets its seat back on the new link, no new Accept", w != null && w["status"] == "seated" && w["seat"] == seat2 && await back.Next("view") != null);
                var stranger = await Join(key, host);
                await stranger.Hello(name: "Eve");
                w = await stranger.Next("welcome");
                Check("new link key: a stranger with the new link still waits for the host", w != null && w["status"] == "pending" && w["seat"] == "0");
            }
            catch (Exception e)
            {
                Check("version 3 checks ran to the end", false, e.ToString());
            }
            finally
            {
                pumping = false;
                if (server != null) server.Stop();
            }
        }
    }
}
