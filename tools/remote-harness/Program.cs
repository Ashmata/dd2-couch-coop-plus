using System;
using System.Collections.Generic;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;

namespace RemoteHarness
{
    /// <summary>
    /// Manual runs of the remote-play library outside the game.
    ///   live                      read-only checks: interfaces, SSDP + GetExternalIPAddress, NAT-PMP address
    ///                             request, one STUN query, helper lookup + "cloudflared --version".
    ///                             Changes nothing on the router and starts no tunnel.
    ///   run auto|direct|tunnel|manual --allow-network-changes [port]
    ///                             the real coordinator. MAY open a router port and/or start a tunnel:
    ///                             only with the project owner's go-ahead. Press Enter to stop and undo.
    /// </summary>
    internal static class Program
    {
        private static void Log(string s) { Console.WriteLine("    [log] " + s); }

        private static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0] : "";
            if (cmd == "live") return Live(args.Length > 1 ? args[1] : null);
            if (cmd == "run" && args.Length >= 3 && Array.IndexOf(args, "--allow-network-changes") >= 0) return Run(args);
            Console.WriteLine("usage: RemoteHarness live [path-to-cloudflared.exe]");
            Console.WriteLine("       RemoteHarness run auto|direct|tunnel|manual --allow-network-changes [port]   (changes the network; needs go-ahead)");
            return 2;
        }

        private static int Live(string helperPath)
        {
            var ct = CancellationToken.None;
            var net = new SystemNetworkInfo();
            var ifaces = net.GetInterfaces();
            Console.WriteLine("== IPv4 interfaces: " + ifaces.Count);
            foreach (var i in ifaces)
                Console.WriteLine("   " + i.Address + " mask " + i.Mask + " gateway " + (i.Gateway == null ? "-" : i.Gateway.ToString()) + "  (" + i.Name + ")");

            Console.WriteLine("== SSDP discovery (3 s per interface), then GetExternalIPAddress only");
            var ssdp = new UdpSsdpTransport();
            var http = new SocketHttpTransport();
            int gateways = 0;
            foreach (var i in ifaces)
            {
                var replies = ssdp.Search(i.Address, Ssdp.GatewayTargets, 3000, ct);
                Console.WriteLine("   " + i.Address + ": " + replies.Count + " repl" + (replies.Count == 1 ? "y" : "ies"));
                var seen = new HashSet<string>();
                foreach (var r in replies)
                {
                    if (!seen.Add(r.Location)) continue;
                    Uri u; string why;
                    if (!Uri.TryCreate(r.Location, UriKind.Absolute, out u) || !UpnpIgd.IsAllowedRouterUrl(u, i, out why))
                    {
                        Console.WriteLine("     refused location " + r.Location);
                        continue;
                    }
                    var d = http.Send(new HttpCall { Url = u });
                    if (!d.Completed || d.Status != 200) { Console.WriteLine("     description fetch failed: " + (d.Error ?? ("http " + d.Status))); continue; }
                    var svc = UpnpIgd.ParseDescription(d.Text, u, i, out why);
                    if (svc == null) { Console.WriteLine("     " + r.Location + ": " + why); continue; }
                    gateways++;
                    var ex = UpnpIgd.Invoke(http, svc, "GetExternalIPAddress", 3000);
                    string ip = ex.Ok ? ex.Get("NewExternalIPAddress") : null;
                    Console.WriteLine("     gateway " + svc.ServiceType + " at " + svc.ControlUrl + ": external address " +
                                      (ip ?? ("unavailable (" + ex.Failure + ")")) + " -> " + AddressClassifier.Classify(ip));
                }
            }
            Console.WriteLine("   UPnP gateways usable: " + gateways);

            Console.WriteLine("== NAT-PMP external address request (read-only opcode 0)");
            var pmp = new UdpNatPmpTransport();
            var done = new HashSet<string>();
            foreach (var i in ifaces)
            {
                if (i.Gateway == null || !done.Add(i.Gateway.ToString())) continue;
                byte[] r = pmp.Exchange(i.Gateway, i.Address, NatPmp.EncodeExternalAddressRequest(), 1750, ct);
                NatPmpAddressReply a;
                if (!NatPmp.TryDecodeExternalAddress(r, out a)) Console.WriteLine("   " + i.Gateway + ": no answer");
                else if (a.ResultCode != 0) Console.WriteLine("   " + i.Gateway + ": " + NatPmp.DescribeResult(a.ResultCode));
                else Console.WriteLine("   " + i.Gateway + ": external address " + a.ExternalAddress + " -> " + AddressClassifier.Classify(a.ExternalAddress));
            }
            if (done.Count == 0) Console.WriteLine("   no default gateway");

            Console.WriteLine("== STUN (one request to stun.l.google.com:19302)");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var stun = Stun.Query("stun.l.google.com", 19302, 3000, ct);
            Console.WriteLine("   " + (stun == null ? "no answer" : "public address " + Mask(stun.ToString()) + " -> " + AddressClassifier.Classify(stun)) + " in " + sw.ElapsedMilliseconds + " ms");

            Console.WriteLine("== Tunnel helper lookup and version (no tunnel is started)");
            var loc = new HelperLocator { PluginFolder = AppContext.BaseDirectory, ExplicitPath = helperPath };
            var found = loc.Find();
            if (found == null) Console.WriteLine("   not found");
            else
            {
                Console.WriteLine("   found (" + found.Source + "): " + found.Path);
                string v = TunnelHelper.ProbeVersion(new SystemProcessRunner(), found.Path, 5000);
                Console.WriteLine("   version: " + (v ?? "no output"));
                sw.Restart();
                string h = FileHash.Sha256Hex(found.Path);
                Console.WriteLine("   sha256: " + (h ?? "unreadable") + " (" + sw.ElapsedMilliseconds + " ms, " + new System.IO.FileInfo(found.Path).Length + " bytes)");
            }
            return 0;
        }

        /// <summary>Keeps the public address out of pasted reports: shows only the first two parts.</summary>
        private static string Mask(string ip)
        {
            var p = ip.Split('.');
            return p.Length == 4 ? p[0] + "." + p[1] + ".x.x" : ip;
        }

        private static int Run(string[] args)
        {
            var o = new RemoteAccessOptions();
            switch (args[1])
            {
                case "auto": o.Mode = RemoteMode.Auto; break;
                case "direct": o.Mode = RemoteMode.DirectOnly; break;
                case "tunnel": o.Mode = RemoteMode.TunnelOnly; break;
                case "manual": o.Mode = RemoteMode.Manual; break;
                default: return 2;
            }
            int port;
            if (int.TryParse(args[args.Length - 1], out port)) o.Port = port;
            var ra = RemoteAccess.CreateDefault(o, AppContext.BaseDirectory, null, null, Log);
            Console.CancelKeyPress += (s, e) => ra.Stop();
            ra.Start();
            string last = null;
            Console.WriteLine("Press Enter to stop and undo.");
            var stop = new ManualResetEvent(false);
            new Thread(() => { Console.ReadLine(); stop.Set(); }) { IsBackground = true }.Start();
            while (!stop.WaitOne(200))
            {
                var s = ra.Status;
                string line = s.Phase + " | " + s.Method + " | " + s.Step + " | " + (s.BaseUrl ?? "-");
                if (line == last) continue;
                last = line;
                Console.WriteLine(line);
                foreach (string h in s.AllowedHosts) Console.WriteLine("   allow Host:   " + h);
                foreach (string h in s.AllowedOrigins) Console.WriteLine("   allow Origin: " + h);
                foreach (string w in s.Warnings) Console.WriteLine("   warning: " + w);
                if (s.Instructions != null && s.Phase == RemotePhase.Failed)
                    foreach (string st in s.Instructions.Steps) Console.WriteLine("   step: " + st);
            }
            ra.Stop();
            Console.WriteLine("stopped: " + ra.Status.Phase);
            return 0;
        }
    }
}
