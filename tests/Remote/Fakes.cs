using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    internal static class T
    {
        public const string PublicIp = "93.184.216.34";
        public static IPAddress Ip(string s) { return IPAddress.Parse(s); }

        public static bool WaitUntil(Func<bool> cond, int ms = 5000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(10); }
            return cond();
        }
    }

    internal sealed class FakeNet : INetworkInfo
    {
        public List<LocalInterface> List = new List<LocalInterface>
        {
            new LocalInterface { Name = "Ethernet", Address = T.Ip("192.168.1.50"), Mask = T.Ip("255.255.255.0"), Gateway = T.Ip("192.168.1.1") }
        };
        public List<LocalInterface> GetInterfaces() { return List; }
    }

    internal sealed class FakeSsdp : ISsdpTransport
    {
        public List<SsdpReply> Replies = new List<SsdpReply>();
        public int Searches;
        public string[] LastTargets;
        public List<SsdpReply> Search(IPAddress localAddress, string[] searchTargets, int waitMs, CancellationToken ct)
        {
            Interlocked.Increment(ref Searches);
            LastTargets = searchTargets;
            return new List<SsdpReply>(Replies);
        }
    }

    /// <summary>Routes calls to scripted handlers; records everything.</summary>
    internal sealed class FakeHttp : IHttpTransport
    {
        public readonly List<Func<HttpCall, HttpReply>> Handlers = new List<Func<HttpCall, HttpReply>>();
        public readonly List<HttpCall> Calls = new List<HttpCall>();
        public HttpReply Send(HttpCall call)
        {
            lock (Calls) Calls.Add(call);
            foreach (var h in Handlers)
            {
                var r = h(call);
                if (r != null) return r;
            }
            return HttpReply.Fail("connection refused");
        }
    }

    /// <summary>An in-memory UPnP router at 192.168.1.1:5000.</summary>
    internal sealed class FakeIgd
    {
        public sealed class Entry { public string Client; public int InternalPort; public int Lease; public string Description; }

        public string DescriptionUrl = "http://192.168.1.1:5000/rootDesc.xml";
        public string ControlPath = "/ctl/IPConn";
        public string ServiceType = "urn:schemas-upnp-org:service:WANIPConnection:1";
        public string ExternalIp = T.PublicIp;
        public HashSet<int> ConflictPorts = new HashSet<int>();
        public bool OnlyPermanent;
        public bool FailAdds;
        public bool ReportWrongClient;
        public string DescriptionOverride;
        public HttpReply DescriptionReplyOverride;
        public readonly Dictionary<int, Entry> Mappings = new Dictionary<int, Entry>();
        public readonly List<KeyValuePair<int, int>> AddCalls = new List<KeyValuePair<int, int>>(); // port, lease
        public readonly List<int> DeleteCalls = new List<int>();
        public readonly List<HttpCall> SoapCalls = new List<HttpCall>();

        public SsdpReply Reply()
        {
            return new SsdpReply { From = T.Ip("192.168.1.1"), Location = DescriptionUrl, SearchTarget = Ssdp.GatewayTargets[0] };
        }

        public string DescriptionXml()
        {
            return DescriptionOverride ??
                "<?xml version=\"1.0\"?>\n<root xmlns=\"urn:schemas-upnp-org:device-1-0\"><specVersion><major>1</major><minor>0</minor></specVersion>" +
                "<device><deviceType>urn:schemas-upnp-org:device:InternetGatewayDevice:1</deviceType><friendlyName>Fake &amp; Router</friendlyName>" +
                "<serviceList><service><serviceType>urn:schemas-upnp-org:service:Layer3Forwarding:1</serviceType><controlURL>/ctl/L3F</controlURL></service></serviceList>" +
                "<deviceList><device><deviceType>urn:schemas-upnp-org:device:WANDevice:1</deviceType><deviceList><device>" +
                "<deviceType>urn:schemas-upnp-org:device:WANConnectionDevice:1</deviceType><serviceList><service>" +
                "<serviceType>" + ServiceType + "</serviceType><serviceId>urn:upnp-org:serviceId:WANIPConn1</serviceId>" +
                "<controlURL>" + ControlPath + "</controlURL><eventSubURL>/evt/IPConn</eventSubURL><SCPDURL>/WANIPCn.xml</SCPDURL>" +
                "</service></serviceList></device></deviceList></device></deviceList></device></root>";
        }

        private static string Arg(string body, string name)
        {
            var m = Regex.Match(body, "<" + name + ">([^<]*)</" + name + ">");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static HttpReply Fault(int code, string text)
        {
            return HttpReply.Of(500,
                "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><s:Fault>" +
                "<faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring><detail><UPnPError xmlns=\"urn:schemas-upnp-org:control-1-0\">" +
                "<errorCode>" + code + "</errorCode><errorDescription>" + text + "</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>");
        }

        private HttpReply Ok(string action, string inner)
        {
            return HttpReply.Of(200,
                "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><u:" + action +
                "Response xmlns:u=\"" + ServiceType + "\">" + inner + "</u:" + action + "Response></s:Body></s:Envelope>");
        }

        public HttpReply Handle(HttpCall c)
        {
            if (c.Url.Host != "192.168.1.1") return null;
            if (c.Method == "GET" && c.Url.ToString() == DescriptionUrl)
                return DescriptionReplyOverride ?? HttpReply.Of(200, DescriptionXml());
            if (c.Method != "POST" || c.Url.AbsolutePath != ControlPath) return HttpReply.Of(404, "");
            lock (SoapCalls) SoapCalls.Add(c);
            string body = Encoding.UTF8.GetString(c.Body);
            string action = c.Header("SOAPAction").Trim('"').Split('#')[1];
            switch (action)
            {
                case "GetExternalIPAddress":
                    return Ok(action, "<NewExternalIPAddress>" + ExternalIp + "</NewExternalIPAddress>");
                case "AddPortMapping":
                {
                    int port = int.Parse(Arg(body, "NewExternalPort"));
                    int lease = int.Parse(Arg(body, "NewLeaseDuration"));
                    AddCalls.Add(new KeyValuePair<int, int>(port, lease));
                    if (FailAdds) return Fault(501, "Action Failed");
                    if (ConflictPorts.Contains(port)) return Fault(718, "ConflictInMappingEntry");
                    if (OnlyPermanent && lease != 0) return Fault(725, "OnlyPermanentLeasesSupported");
                    Mappings[port] = new Entry
                    {
                        Client = Arg(body, "NewInternalClient"), InternalPort = int.Parse(Arg(body, "NewInternalPort")),
                        Lease = lease, Description = Arg(body, "NewPortMappingDescription")
                    };
                    return Ok(action, "");
                }
                case "GetSpecificPortMappingEntry":
                {
                    int port = int.Parse(Arg(body, "NewExternalPort"));
                    Entry e;
                    if (!Mappings.TryGetValue(port, out e)) return Fault(714, "NoSuchEntryInArray");
                    return Ok(action, "<NewInternalPort>" + e.InternalPort + "</NewInternalPort><NewInternalClient>" +
                        (ReportWrongClient ? "192.168.1.99" : e.Client) + "</NewInternalClient><NewEnabled>1</NewEnabled>" +
                        "<NewPortMappingDescription>" + e.Description + "</NewPortMappingDescription><NewLeaseDuration>" + e.Lease + "</NewLeaseDuration>");
                }
                case "DeletePortMapping":
                {
                    int port = int.Parse(Arg(body, "NewExternalPort"));
                    DeleteCalls.Add(port);
                    if (!Mappings.Remove(port)) return Fault(714, "NoSuchEntryInArray");
                    return Ok(action, "");
                }
            }
            return Fault(401, "Invalid Action");
        }
    }

    /// <summary>An in-memory NAT-PMP gateway.</summary>
    internal sealed class FakePmp : INatPmpTransport
    {
        public bool Present;
        public int AddressResult, MapResult;
        public string ExternalIp = T.PublicIp;
        public uint GrantLifetime = 0; // 0 = grant what was asked
        public int ForceExternalPort;
        public readonly Dictionary<int, int> Mappings = new Dictionary<int, int>(); // internal -> external
        public readonly List<byte[]> Requests = new List<byte[]>();

        public byte[] Exchange(IPAddress gateway, IPAddress localAddress, byte[] q, int totalTimeoutMs, CancellationToken ct)
        {
            if (!Present) return null;
            Requests.Add(q);
            if (q[1] == 0)
            {
                var r = new byte[12];
                r[1] = 128; r[3] = (byte)AddressResult; r[7] = 9;
                if (AddressResult != 0) return r.Take(8).ToArray();
                Buffer.BlockCopy(T.Ip(ExternalIp).GetAddressBytes(), 0, r, 8, 4);
                return r;
            }
            int ip = (q[4] << 8) | q[5], ep = (q[6] << 8) | q[7];
            uint life = ((uint)q[8] << 24) | ((uint)q[9] << 16) | ((uint)q[10] << 8) | q[11];
            var m = new byte[16];
            m[1] = (byte)(128 + q[1]); m[3] = (byte)MapResult; m[7] = 9;
            if (MapResult != 0) return m;
            if (life == 0) { Mappings.Remove(ip); ep = 0; }
            else
            {
                if (ForceExternalPort != 0) ep = ForceExternalPort;
                if (GrantLifetime != 0) life = GrantLifetime;
                Mappings[ip] = ep;
            }
            m[8] = q[4]; m[9] = q[5]; m[10] = (byte)(ep >> 8); m[11] = (byte)ep;
            m[12] = (byte)(life >> 24); m[13] = (byte)(life >> 16); m[14] = (byte)(life >> 8); m[15] = (byte)life;
            return m;
        }
    }

    /// <summary>A real UDP STUN responder on 127.0.0.1.</summary>
    internal sealed class FakeStunServer : IDisposable
    {
        private readonly UdpClient _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly Thread _t;
        public IPAddress Mapped = T.Ip(T.PublicIp);
        public int MappedPort = 40000;
        public bool UseXor = true;
        public bool WrongTransaction;
        public int Port { get { return ((IPEndPoint)_udp.Client.LocalEndPoint).Port; } }

        public FakeStunServer()
        {
            _t = new Thread(Loop) { IsBackground = true };
            _t.Start();
        }

        public static byte[] BuildResponse(byte[] request, IPAddress mapped, int port, bool xor)
        {
            var r = new byte[32];
            r[0] = 0x01; r[1] = 0x01; r[3] = 12;
            Buffer.BlockCopy(request, 4, r, 4, 16);
            r[20] = 0; r[21] = (byte)(xor ? 0x20 : 0x01); r[23] = 8;
            r[25] = 0x01;
            byte[] a = mapped.GetAddressBytes();
            if (xor)
            {
                port ^= 0x2112;
                a[0] ^= 0x21; a[1] ^= 0x12; a[2] ^= 0xA4; a[3] ^= 0x42;
            }
            r[26] = (byte)(port >> 8); r[27] = (byte)port;
            Buffer.BlockCopy(a, 0, r, 28, 4);
            return r;
        }

        private void Loop()
        {
            try
            {
                while (true)
                {
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] q = _udp.Receive(ref ep);
                    if (q.Length < 20) continue;
                    byte[] r = BuildResponse(q, Mapped, MappedPort, UseXor);
                    if (WrongTransaction) r[10] ^= 0xFF;
                    _udp.Send(r, r.Length, ep);
                }
            }
            catch { }
        }

        public void Dispose() { try { _udp.Close(); } catch { } }
    }

    internal sealed class FakeLookup : IPublicIpLookup
    {
        public string Address;
        public int Calls;
        public string Name { get { return "fake-lookup"; } }
        public IPAddress Lookup(int timeoutMs) { Calls++; return Address == null ? null : T.Ip(Address); }
    }

    internal sealed class FakeProc : IHelperProcess
    {
        public string Exe, Args;
        public volatile bool Exited, Killed;
        public Action<string> Emit;
        public bool HasExited { get { return Exited || Killed; } }
        public string Containment { get; set; } = "job";
        public void Kill() { Killed = true; }
        public bool WaitForExit(int ms) { return true; }
    }

    internal sealed class FakeRunner : IProcessRunner
    {
        public readonly List<FakeProc> Starts = new List<FakeProc>();
        /// <summary>Called for each start (index, process) after it is recorded: emit log lines, mark exited...</summary>
        public Action<int, FakeProc> OnStart;
        public bool ThrowOnStart;
        public FakeProc Last { get { lock (Starts) return Starts.Count == 0 ? null : Starts[Starts.Count - 1]; } }
        public int Count { get { lock (Starts) return Starts.Count; } }

        public IHelperProcess Start(string exePath, string arguments, Action<string> onOutputLine)
        {
            if (ThrowOnStart) throw new System.ComponentModel.Win32Exception(2);
            var p = new FakeProc { Exe = exePath, Args = arguments, Emit = onOutputLine };
            int idx;
            lock (Starts) { Starts.Add(p); idx = Starts.Count - 1; }
            if (OnStart != null) OnStart(idx, p);
            return p;
        }
    }

    /// <summary>The helper's local metrics page, answering according to the latest started fake process.</summary>
    internal sealed class FakeMetrics
    {
        public Func<int, string> HostnameForAttempt = i => "calm-river-test.trycloudflare.com";
        public Func<int, int> ReadyStatusForAttempt = i => 200;
        public bool Down;
        private readonly FakeRunner _runner;
        public FakeMetrics(FakeRunner runner) { _runner = runner; }

        public HttpReply Handle(HttpCall c)
        {
            if (c.Url.Host != "127.0.0.1") return null;
            if (Down || _runner.Count == 0) return HttpReply.Fail("connection refused");
            int i = _runner.Count - 1;
            if (c.Url.AbsolutePath == "/quicktunnel")
                return HttpReply.Of(200, "{\"hostname\":\"" + (HostnameForAttempt(i) ?? "") + "\"}");
            if (c.Url.AbsolutePath == "/ready")
            {
                int st = ReadyStatusForAttempt(i);
                return HttpReply.Of(st, "{\"status\":" + st + ",\"readyConnections\":" + (st == 200 ? 4 : 0) + "}");
            }
            return HttpReply.Of(404, "");
        }
    }
}
