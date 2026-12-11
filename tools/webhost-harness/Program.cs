using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dd2CouchCoopPlus.Plugin.Web;

namespace WebHostHarness
{
    /// <summary>
    /// Runs the plugin's web server outside the game.
    ///   --selftest          start on a free port, run every check, exit 0 if all pass
    ///   --serve [--port N] [--drop-after S]
    ///                       serve the page like the game would (default port 26953) until Ctrl+C;
    ///                       with --drop-after, cut all connections once, S seconds after the first one
    ///   --serve-v3 ...      the real server, hub and rules with a scripted game and the real page (see ServeV3.cs)
    /// </summary>
    internal static partial class Program
    {
        private static readonly ConcurrentQueue<Action> PumpJobs = new ConcurrentQueue<Action>();
        private static volatile bool _pumping = true;
        private static bool _verbose;
        private static int _pass, _fail;

        private static int Main(string[] args)
        {
            var a = new List<string>(args);
            _verbose = a.Contains("--verbose");
            if (a.Contains("--selftest")) return SelfTest().GetAwaiter().GetResult();
            if (a.Contains("--serve-v3")) return ServeV3(a);
            if (a.Contains("--serve"))
            {
                int port = 26953;
                int i = a.IndexOf("--port");
                if (i >= 0 && i + 1 < a.Count) int.TryParse(a[i + 1], out port);
                int dropAfter = 0;
                i = a.IndexOf("--drop-after");
                if (i >= 0 && i + 1 < a.Count) int.TryParse(a[i + 1], out dropAfter);
                return Serve(port, dropAfter);
            }
            Console.WriteLine("usage: WebHostHarness --selftest [--verbose] | --serve [--port N] [--drop-after S]");
            Console.WriteLine("       WebHostHarness --serve-v3 [--port N] [--pin 123456] [--auto-accept] [--legacy-off] [--fight-after S] [--verbose]");
            return 2;
        }

        private static void ServerLog(string line)
        {
            if (_verbose) Console.WriteLine("    [Dd2CouchCoopPlus][web] " + line);
        }

        /// <summary>Stands in for Unity's main thread: the only thread that touches the session.</summary>
        private static Thread StartPump(ExperimentSession session, int autoBumpMs)
        {
            var t = new Thread(() =>
            {
                var next = DateTime.UtcNow.AddMilliseconds(autoBumpMs);
                while (_pumping)
                {
                    session.Pump();
                    Action job;
                    while (PumpJobs.TryDequeue(out job)) job();
                    if (autoBumpMs > 0 && DateTime.UtcNow >= next)
                    {
                        next = DateTime.UtcNow.AddMilliseconds(autoBumpMs);
                        session.Bump("automatic 10 s tick");
                    }
                    Thread.Sleep(5);
                }
            }) { IsBackground = true, Name = "pump" };
            t.Start();
            return t;
        }

        private static int Serve(int port, int dropAfterSeconds)
        {
            _verbose = true;
            var page = ExperimentSession.LoadPage(typeof(Program).Assembly);
            if (page == null) { Console.WriteLine("page resource missing"); return 1; }
            var session = new ExperimentSession(page, ServerLog);
            session.Start(port, 4);
            var notes = new List<string>();
            foreach (var c in NetInfo.FindLanAddresses(notes))
            {
                Console.WriteLine("candidate: " + c);
                Console.WriteLine("open http://" + c.Address + ":" + session.Port + "/?t=" + session.Token);
            }
            foreach (var n in notes) Console.WriteLine("note: " + n);
            Console.WriteLine("open http://127.0.0.1:" + session.Port + "/?t=" + session.Token + "  (this PC only)");
            Console.WriteLine("Counter goes up every 10 s. Ctrl+C to stop.");
            StartPump(session, 10000);
            if (dropAfterSeconds > 0)
            {
                // Once, some seconds after the first controller appears: cut all connections like a network drop.
                var dropper = new Thread(() =>
                {
                    while (session.ConnectionCount == 0) Thread.Sleep(100);
                    Thread.Sleep(dropAfterSeconds * 1000);
                    session.DropAllConnections();
                }) { IsBackground = true };
                dropper.Start();
            }
            var done = new ManualResetEventSlim();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; done.Set(); };
            done.Wait();
            _pumping = false;
            session.Stop();
            return 0;
        }

        // ---------------------------------------------------------------- self-test

        private static void Check(string name, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (ok || detail == "" ? "" : "   -> " + detail));
        }

        private static async Task<int> SelfTest()
        {
            var page = ExperimentSession.LoadPage(typeof(Program).Assembly);
            Check("page is embedded", page != null && page.Length > 1000);
            if (page == null) return 1;

            var session = new ExperimentSession(page, ServerLog);
            session.Start(0);
            int port = session.Port;
            string token = session.Token;
            string host = "127.0.0.1:" + port;
            StartPump(session, 0);
            Console.WriteLine("self-test server on " + host + " (.NET " + Environment.Version + ")");

            try
            {
                // ---- plain HTTP
                string r = Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
                Check("GET / returns the page", Status(r) == 200 && r.IndexOf("<!doctype html", StringComparison.OrdinalIgnoreCase) >= 0 && r.Contains("<title>") && r.Contains("</html>"), First(r));
                Check("GET / carries the page's Content-Security-Policy", r.Contains("\r\nContent-Security-Policy: " + MiniServer.PageCsp + "\r\n"));
                Check("GET / has the required headers",
                    r.Contains("Content-Type: text/html; charset=utf-8") && r.Contains("Cache-Control: no-store") &&
                    r.Contains("Referrer-Policy: no-referrer") && r.Contains("X-Content-Type-Options: nosniff") && r.Contains("Connection: close"));
                Check("GET /?t=... (address as guests open it) returns the page", Status(Http(port, "GET /?t=" + token + " HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 200);
                r = Http(port, "GET /health HTTP/1.1\r\nHost: " + host + "\r\n\r\n");
                Check("GET /health returns ok", Status(r) == 200 && r.EndsWith("\r\n\r\nok"), First(r));
                Check("Host localhost:port accepted on loopback", Status(Http(port, "GET /health HTTP/1.1\r\nHost: localhost:" + port + "\r\n\r\n")) == 200);
                Check("unknown path -> 404", Status(Http(port, "GET /nope HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 404);
                Check("path tricks -> 404", Status(Http(port, "GET /../Web/WebHost.cs HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 404 &&
                                             Status(Http(port, "GET /index.html HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 404);
                Check("wrong Host name -> 403", Status(Http(port, "GET / HTTP/1.1\r\nHost: evil.example:" + port + "\r\n\r\n")) == 403);
                Check("Host with wrong port -> 403", Status(Http(port, "GET / HTTP/1.1\r\nHost: 127.0.0.1:1\r\n\r\n")) == 403);
                Check("Host without port -> 403", Status(Http(port, "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n")) == 403);
                Check("Host of another machine -> 403", Status(Http(port, "GET / HTTP/1.1\r\nHost: 192.0.2.55:" + port + "\r\n\r\n")) == 403);
                Check("missing Host -> 403", Status(Http(port, "GET / HTTP/1.1\r\n\r\n")) == 403);
                Check("two Host headers -> 400", Status(Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\nHost: evil.example\r\n\r\n")) == 400);
                Check("POST -> 405", Status(Http(port, "POST / HTTP/1.1\r\nHost: " + host + "\r\nContent-Length: 0\r\n\r\n")) == 405);
                Check("garbage request line -> 400", Status(Http(port, "hello\r\n\r\n")) == 400);
                Check("headers over 8 KB -> 431", Status(Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\nX-Pad: " + new string('a', 9000) + "\r\n\r\n")) == 431);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                r = Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\n", 9000); // never finishes the headers
                sw.Stop();
                Check("unfinished request is dropped after about 5 s", r == "" && sw.ElapsedMilliseconds >= 4500 && sw.ElapsedMilliseconds < 7500, sw.ElapsedMilliseconds + " ms, got '" + First(r) + "'");

                // ---- WebSocket admission
                string up = "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n";
                Check("/ws without token -> 403", Status(Http(port, "GET /ws HTTP/1.1\r\nHost: " + host + "\r\n" + up + "\r\n")) == 403);
                Check("/ws with wrong token -> 403", Status(Http(port, "GET /ws?t=" + new string('0', 32) + " HTTP/1.1\r\nHost: " + host + "\r\n" + up + "\r\n")) == 403);
                Check("/ws with token prefix only -> 403", Status(Http(port, "GET /ws?t=" + token.Substring(0, 31) + " HTTP/1.1\r\nHost: " + host + "\r\n" + up + "\r\n")) == 403);
                Check("/ws with foreign Origin -> 403", Status(Http(port, "GET /ws?t=" + token + " HTTP/1.1\r\nHost: " + host + "\r\nOrigin: http://evil.example\r\n" + up + "\r\n")) == 403);
                Check("/ws with wrong Host -> 403", Status(Http(port, "GET /ws?t=" + token + " HTTP/1.1\r\nHost: evil.example:" + port + "\r\n" + up + "\r\n")) == 403);
                Check("/ws without upgrade headers -> 400", Status(Http(port, "GET /ws?t=" + token + " HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 400);

                // Raw handshake: checks the accept key from RFC 6455 and the unmasked-frame rule.
                using (var raw = new TcpClient("127.0.0.1", port))
                {
                    var st = raw.GetStream();
                    st.ReadTimeout = 5000;
                    var req = Encoding.ASCII.GetBytes("GET /ws?t=" + token + " HTTP/1.1\r\nHost: " + host + "\r\nOrigin: http://" + host + "\r\n" + up + "\r\n");
                    st.Write(req, 0, req.Length);
                    string head = ReadUntilBlankLine(st);
                    Check("upgrade with same Origin -> 101 with the RFC accept key", head.StartsWith("HTTP/1.1 101") && head.Contains("Sec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo="), First(head));
                    st.Write(new byte[] { 0x81, 0x02, (byte)'h', (byte)'i' }, 0, 4); // unmasked: forbidden for clients
                    var f = new byte[4];
                    int got = ReadSome(st, f, 4);
                    Check("unmasked client frame -> close 1002", got == 4 && f[0] == 0x88 && ((f[2] << 8) | f[3]) == 1002, got + " bytes");
                }

                // ---- protocol
                var c1 = await Connect(port, token, host);
                await Send(c1, "{\"type\":\"hello\",\"seatToken\":\"\"}");
                var welcome = await Expect(c1, "welcome");
                string seat = welcome != null && welcome.ContainsKey("seatToken") ? welcome["seatToken"] : "";
                Check("hello -> welcome with a new 128-bit seat token", seat.Length == 32 && welcome["resumed"] == "false" && welcome.ContainsKey("serverTime"));
                var state0 = await Expect(c1, "state");
                Check("welcome is followed by the current state", state0 != null && state0.ContainsKey("counter"));

                await Send(c1, "{\"type\":\"ping\",\"n\":7}");
                var pong = await Expect(c1, "pong");
                Check("ping -> pong with the same number", pong != null && pong["n"] == "7");

                await Send(c1, "{\"type\":\"tap\",\"id\":\"aaa\",\"label\":\"first\"}");
                var t1 = await Expect(c1, "tapResult");
                await Send(c1, "{\"type\":\"tap\",\"id\":\"aaa\",\"label\":\"first\"}");
                var t2 = await Expect(c1, "tapResult");
                await Send(c1, "{\"type\":\"tap\",\"id\":\"bbb\",\"label\":\"second \\\"quoted\\\" <b>\"}");
                var t3 = await Expect(c1, "tapResult");
                Check("tap counted once", t1 != null && t1["count"] == "1" && t1["repeat"] == "false");
                Check("same tap id again -> same count, not counted twice", t2 != null && t2["count"] == "1" && t2["repeat"] == "true" && t2["id"] == "aaa");
                Check("a different tap id -> count 2", t3 != null && t3["count"] == "2");

                await Send(c1, "this is not json");
                var err = await Expect(c1, "error");
                await Send(c1, "{\"type\":\"ping\",\"n\":8}");
                Check("unreadable message -> error reply, connection stays up", err != null && (await Expect(c1, "pong"))?["n"] == "8");

                var cNoHello = await Connect(port, token, host);
                await Send(cNoHello, "{\"type\":\"tap\",\"id\":\"zzz\",\"label\":\"x\"}");
                Check("tap before hello is refused", await Expect(cNoHello, "error") != null);

                // ---- server push to every client
                var c2 = await Connect(port, token, host);
                await Send(c2, "{\"type\":\"hello\",\"seatToken\":\"\"}");
                var w2 = await Expect(c2, "welcome");
                await Expect(c2, "state");
                Check("second client gets a different seat", w2 != null && w2["seatToken"] != seat);
                await Send(c2, "{\"type\":\"tap\",\"id\":\"aaa\",\"label\":\"other seat\"}");
                var t4 = await Expect(c2, "tapResult");
                Check("tap ids are remembered per seat", t4 != null && t4["count"] == "1" && t4["repeat"] == "false");
                PumpJobs.Enqueue(() => session.Bump("pushed by test \"quote\" ok"));
                var p1 = await Expect(c1, "state");
                var p2 = await Expect(c2, "state");
                Check("server push reaches both clients", p1 != null && p2 != null && p1["counter"] == "1" && p2["counter"] == "1" && p1["hostMessage"] == "pushed by test \"quote\" ok",
                    p1 == null ? "client 1 got nothing" : p1["counter"]);
                Check("connection count is 3", session.ConnectionCount == 3, session.ConnectionCount.ToString());

                // ---- reconnect: drop without goodbye (like a phone going to sleep), come back with the seat token
                c1.Abort();
                await WaitFor(() => session.ConnectionCount == 2);
                Check("dropped client is noticed", session.ConnectionCount == 2, session.ConnectionCount.ToString());
                var c1b = await Connect(port, token, host);
                await Send(c1b, "{\"type\":\"hello\",\"seatToken\":\"" + seat + "\"}");
                var wb = await Expect(c1b, "welcome");
                Check("reconnect with seat token -> same seat", wb != null && wb["seatToken"] == seat && wb["resumed"] == "true");
                var sb = await Expect(c1b, "state");
                Check("reconnect gets the current state straight away", sb != null && sb["counter"] == "1");
                await Send(c1b, "{\"type\":\"tap\",\"id\":\"aaa\",\"label\":\"first\"}");
                var t5 = await Expect(c1b, "tapResult");
                await Send(c1b, "{\"type\":\"tap\",\"id\":\"ccc\",\"label\":\"third\"}");
                var t6 = await Expect(c1b, "tapResult");
                Check("tap from before the drop is still remembered after reconnect", t5 != null && t5["count"] == "1" && t5["repeat"] == "true");
                Check("new tap after reconnect continues the count (3)", t6 != null && t6["count"] == "3");

                var c3 = await Connect(port, token, host);
                await Send(c3, "{\"type\":\"hello\",\"seatToken\":\"" + new string('f', 32) + "\"}");
                var w3 = await Expect(c3, "welcome");
                Check("made-up seat token is not accepted; a new seat is issued", w3 != null && w3["resumed"] == "false" && w3["seatToken"] != new string('f', 32));
                await CloseNicely(c3);
                await CloseNicely(cNoHello);
                await WaitFor(() => session.ConnectionCount == 2);
                Check("clean close by the client is noticed", session.ConnectionCount == 2, session.ConnectionCount.ToString());

                // ---- limits
                await Send(c1b, "{\"type\":\"ping\",\"n\":1,\"pad\":\"" + new string('x', 8000) + "\"}");
                Check("message just under 8 KB is accepted", (await Expect(c1b, "pong")) != null);
                await Send(c1b, "{\"type\":\"ping\",\"n\":1,\"pad\":\"" + new string('x', 9000) + "\"}");
                Check("oversize message -> close 1009", await ExpectClose(c1b) == 1009);

                var cf = await Connect(port, token, host);
                await cf.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes("{\"type\":")), WebSocketMessageType.Text, false, CancellationToken.None);
                Check("fragmented message -> close 1003", await ExpectClose(cf) == 1003);

                var cb = await Connect(port, token, host);
                await cb.SendAsync(new ArraySegment<byte>(new byte[] { 1, 2, 3 }), WebSocketMessageType.Binary, true, CancellationToken.None);
                Check("binary message -> close 1003", await ExpectClose(cb) == 1003);

                var cr = await Connect(port, token, host);
                try { for (int i = 0; i < 60; i++) await Send(cr, "{\"type\":\"ping\",\"n\":" + i + "}"); } catch (Exception) { }
                Check("more than 30 messages in a second -> close 1008", await ExpectClose(cr) == 1008);

                await WaitFor(() => session.ConnectionCount == 1);
                var many = new List<ClientWebSocket>();
                for (int i = 0; i < MiniServer.MaxWebSockets - 1; i++) many.Add(await Connect(port, token, host));
                await WaitFor(() => session.ConnectionCount == MiniServer.MaxWebSockets);
                int over = Status(Http(port, "GET /ws?t=" + token + " HTTP/1.1\r\nHost: " + host + "\r\n" + up + "\r\n"));
                Check("17th controller -> 503", session.ConnectionCount == MiniServer.MaxWebSockets && over == 503, "count " + session.ConnectionCount + ", status " + over);
                Check("page still served while all controller slots are in use", Status(Http(port, "GET / HTTP/1.1\r\nHost: " + host + "\r\n\r\n")) == 200);
                foreach (var m in many) m.Abort();
                await WaitFor(() => session.ConnectionCount == 1);
                Check("slots are freed when controllers drop", session.ConnectionCount == 1, session.ConnectionCount.ToString());

                // ---- shutdown
                _pumping = false;
                session.Stop();
                Check("stop closes live connections", await ExpectClose(c2) != -2);
                bool refused = false;
                try { using (var t = new TcpClient()) { t.Connect("127.0.0.1", port); } } catch (SocketException) { refused = true; }
                Check("port is released after stop", refused);
            }
            catch (Exception e)
            {
                Check("self-test ran to the end", false, e.ToString());
            }

            await LowLevel(page);
            await V3(page);

            Console.WriteLine();
            Console.WriteLine("RESULT: " + _pass + " passed, " + _fail + " failed");
            return _fail == 0 ? 0 : 1;
        }

        /// <summary>MiniServer on its own: events, Send, large frames, server-side Close.</summary>
        private static async Task LowLevel(byte[] page)
        {
            try
            {
                var events = new ConcurrentQueue<string>();
#pragma warning disable CS0618 // version 1 token link, on purpose
                var server = new MiniServer(page, "tok", ServerLog);
#pragma warning restore CS0618
                server.OnClientConnected += id => { events.Enqueue("open " + id); };
                server.OnText += (id, text) => { events.Enqueue("text " + id + " " + text); };
                server.OnClientClosed += id => events.Enqueue("closed " + id);
                server.Start(0);
                var c = await Connect(server.Port, "tok", "127.0.0.1:" + server.Port);
                await Send(c, "héllo ✓");
                await WaitFor(() => events.Count >= 2);
                Check("MiniServer raises connect and text events (UTF-8 intact)", string.Join("|", events) == "open 1|text 1 héllo ✓", string.Join("|", events));
                Check("MiniServer.Send to a live id works, unknown id is refused", server.Send(1, "direct") && !server.Send(99, "x") && await ReceiveText(c) == "direct");
                string big = new string('y', 70000);
                server.Broadcast(big);
                Check("large server message (64-bit length frame) arrives whole", await ReceiveText(c) == big);
                string sealedSize = new string('z', 350000); // a 256 KB view is about 342 KB once sealed
                Check("a message the size of the largest sealed view is sent", server.Send(1, sealedSize) && await ReceiveText(c, 10000) == sealedSize);
                Check("a message over 512 KB is refused, the connection stays up",
                    !server.Send(1, new string('z', 512 * 1024 + 1)) && server.Send(1, "still here") && await ReceiveText(c) == "still here");
                server.Close(1, 1000, "bye");
                Check("MiniServer.Close -> client sees close 1000", await ExpectClose(c) == 1000);
                try { await c.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (Exception) { }
                await WaitFor(() => events.Count >= 3);
                Check("closed event fires once the client answers the close", events.Count == 3 && server.ConnectionCount == 0, string.Join("|", events));
                server.Stop();
                server.Stop();
                Check("Stop twice is harmless", true);
            }
            catch (Exception e)
            {
                Check("low-level checks ran to the end", false, e.ToString());
            }
        }

        // ---------------------------------------------------------------- helpers

        private static string Http(int port, string request, int timeoutMs = 5000)
        {
            try
            {
                using (var c = new TcpClient("127.0.0.1", port))
                {
                    var st = c.GetStream();
                    st.ReadTimeout = timeoutMs;
                    var b = Encoding.ASCII.GetBytes(request);
                    st.Write(b, 0, b.Length);
                    var ms = new System.IO.MemoryStream();
                    var buf = new byte[4096];
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
            catch (Exception e) { return "EXCEPTION " + e.GetType().Name + " " + e.Message; }
        }

        private static int Status(string response)
        {
            int code;
            return response.Length >= 12 && response.StartsWith("HTTP/1.1 ") && int.TryParse(response.Substring(9, 3), out code) ? code : -1;
        }

        private static string First(string s)
        {
            int i = s.IndexOf('\r');
            return i < 0 ? (s.Length > 80 ? s.Substring(0, 80) : s) : s.Substring(0, i);
        }

        private static string ReadUntilBlankLine(NetworkStream st)
        {
            var sb = new StringBuilder();
            while (!sb.ToString().EndsWith("\r\n\r\n"))
            {
                int b = st.ReadByte();
                if (b < 0) break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private static int ReadSome(NetworkStream st, byte[] buf, int want)
        {
            int n = 0;
            try
            {
                while (n < want)
                {
                    int g = st.Read(buf, n, want - n);
                    if (g <= 0) break;
                    n += g;
                }
            }
            catch (Exception) { }
            return n;
        }

        private static async Task<ClientWebSocket> Connect(int port, string token, string host)
        {
            var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Origin", "http://" + host);
            ws.Options.KeepAliveInterval = TimeSpan.Zero;
            using (var cts = new CancellationTokenSource(5000))
                await ws.ConnectAsync(new Uri("ws://" + host + "/ws?t=" + token), cts.Token);
            return ws;
        }

        private static Task Send(ClientWebSocket ws, string text)
        {
            return ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, CancellationToken.None);
        }

        /// <summary>Next text message; null on close or timeout. Close status lands in ws.CloseStatus.</summary>
        private static async Task<string> ReceiveText(ClientWebSocket ws, int timeoutMs = 5000)
        {
            var buf = new byte[16384];
            var ms = new System.IO.MemoryStream();
            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                {
                    while (true)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token);
                        if (r.MessageType == WebSocketMessageType.Close) return null;
                        ms.Write(buf, 0, r.Count);
                        if (r.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
                    }
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>Reads until a message of the given type arrives (skipping others, e.g. state pushes).</summary>
        private static async Task<Dictionary<string, string>> Expect(ClientWebSocket ws, string type)
        {
            for (int i = 0; i < 20; i++)
            {
                string text = await ReceiveText(ws);
                if (text == null) return null;
                var m = MiniJson.ParseFlat(text);
                if (m == null) { Console.WriteLine("      server sent unparseable JSON: " + text); return null; }
                string t;
                if (m.TryGetValue("type", out t) && t == type) return m;
            }
            return null;
        }

        /// <summary>Close code the server sent; -1 if the line just dropped, -2 on timeout while still open.</summary>
        private static async Task<int> ExpectClose(ClientWebSocket ws)
        {
            for (int i = 0; i < 100; i++)
            {
                string text = await ReceiveText(ws);
                if (text != null) continue;
                if (ws.CloseStatus.HasValue) return (int)ws.CloseStatus.Value;
                return ws.State == WebSocketState.Open ? -2 : -1;
            }
            return -2;
        }

        private static async Task CloseNicely(ClientWebSocket ws)
        {
            using (var cts = new CancellationTokenSource(5000))
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
        }

        private static async Task WaitFor(Func<bool> condition, int timeoutMs = 5000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition() && DateTime.UtcNow < until) await Task.Delay(20);
        }
    }
}
