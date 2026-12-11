using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>
    /// A "what is my address" web lookup. Behind an interface because HTTPS inside the game's Mono runtime
    /// can behave differently from desktop .NET; the plugin may swap in its own implementation.
    /// </summary>
    public interface IPublicIpLookup
    {
        string Name { get; }
        /// <summary>Returns a public IPv4 address or null. Should not throw (callers guard anyway).</summary>
        IPAddress Lookup(int timeoutMs);
    }

    /// <summary>GET a URL that replies with the caller's IPv4 address as plain text.</summary>
    public sealed class HttpsTextIpLookup : IPublicIpLookup
    {
        private readonly string _url;
        public HttpsTextIpLookup(string url) { _url = url; }
        public string Name { get { return _url; } }

        public IPAddress Lookup(int timeoutMs)
        {
            try
            {
#pragma warning disable SYSLIB0014 // HttpWebRequest is what net472 / Unity Mono offer without extra references
                var req = (HttpWebRequest)WebRequest.Create(_url);
#pragma warning restore SYSLIB0014
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = false;
                req.UserAgent = "dd2-couch-coop-plus";
                req.Proxy = null;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.OK) return null;
                    using (var st = resp.GetResponseStream())
                    {
                        var buf = new byte[64];
                        int n = 0, got;
                        while (n < buf.Length && (got = st.Read(buf, n, buf.Length - n)) > 0) n += got;
                        return PublicAddress.ParseLookupReply(Encoding.ASCII.GetString(buf, 0, n));
                    }
                }
            }
            catch { return null; }
        }
    }

    public enum AddressAgreement { Unknown, Match, Mismatch }
    public enum PublicAddressState { Idle, Working, Done }

    public sealed class PublicAddressResult
    {
        public PublicAddressState State;
        public IPAddress StunAddress;
        public string StunServer;
        public IPAddress LookupAddress;
        public string LookupSource;
        /// <summary>STUN answer if there is one, otherwise the web lookup. Null when nothing answered.</summary>
        public IPAddress Best;
        public bool SourcesDisagree;
        public string Explanation;

        /// <summary>Mismatch means the router is not the device facing the internet (double or carrier NAT).</summary>
        public AddressAgreement CompareWithRouter(IPAddress routerReported)
        {
            if (routerReported == null || Best == null) return AddressAgreement.Unknown;
            return routerReported.Equals(Best) ? AddressAgreement.Match : AddressAgreement.Mismatch;
        }
    }

    public sealed class PublicAddressOptions
    {
        public List<string> StunServers = new List<string> { "stun.l.google.com:19302", "stun.cloudflare.com:3478" };
        public List<IPublicIpLookup> Lookups = new List<IPublicIpLookup>
        {
            new HttpsTextIpLookup("https://api.ipify.org"),
            new HttpsTextIpLookup("https://checkip.amazonaws.com")
        };
        public int StunTimeoutMs = 2000;
        public int LookupTimeoutMs = 4000;
        /// <summary>Replaceable for tests: (host, port, timeoutMs, ct) -> address or null.</summary>
        public Func<string, int, int, CancellationToken, IPAddress> StunQuery = Stun.Query;
    }

    /// <summary>Finds this network's public IPv4 address without asking the router. Start() then poll Result.</summary>
    public sealed class PublicAddress
    {
        private readonly PublicAddressOptions _o;
        private readonly Action<string> _log;
        private volatile PublicAddressResult _result = new PublicAddressResult { State = PublicAddressState.Idle };
        private readonly object _gate = new object();
        private CancellationTokenSource _cts;

        public PublicAddress(PublicAddressOptions options, Action<string> log)
        {
            _o = options ?? new PublicAddressOptions();
            _log = log ?? (s => { });
        }

        public PublicAddressResult Result { get { return _result; } }

        public void Start()
        {
            try
            {
                CancellationTokenSource cts;
                lock (_gate)
                {
                    if (_cts != null) { try { _cts.Cancel(); } catch { } }
                    cts = _cts = new CancellationTokenSource();
                }
                _result = new PublicAddressResult { State = PublicAddressState.Working };
                var t = new Thread(() => DiscoverBlocking(cts.Token)) { IsBackground = true, Name = "dd2ss-pubaddr" };
                t.Start();
            }
            catch { _result = Done(new PublicAddressResult()); }
        }

        public void Cancel()
        {
            lock (_gate) { if (_cts != null) { try { _cts.Cancel(); } catch { } _cts = null; } }
        }

        /// <summary>Strict: optional surrounding whitespace, then exactly one public dotted-quad IPv4.</summary>
        public static IPAddress ParseLookupReply(string text)
        {
            if (text == null) return null;
            IPAddress a;
            if (!AddressClassifier.TryParseIPv4Strict(text.Trim(' ', '\r', '\n', '\t'), out a)) return null;
            return AddressClassifier.Classify(a) == AddressClass.Public ? a : null;
        }

        public static bool SplitHostPort(string s, int defaultPort, out string host, out int port)
        {
            host = null; port = defaultPort;
            if (string.IsNullOrEmpty(s)) return false;
            int c = s.LastIndexOf(':');
            if (c < 0) { host = s; return true; }
            host = s.Substring(0, c);
            return host.Length > 0 && int.TryParse(s.Substring(c + 1), out port) && port > 0 && port < 65536;
        }

        /// <summary>Runs on the calling thread (not the Unity main thread). Never throws.</summary>
        public PublicAddressResult DiscoverBlocking(CancellationToken ct)
        {
            var r = new PublicAddressResult { State = PublicAddressState.Working };
            _result = r;
            try
            {
                // The web lookup runs alongside STUN so the total wait stays short.
                var lookups = new List<IPublicIpLookup>(_o.Lookups ?? new List<IPublicIpLookup>());
                string lookupSource = null;
                Task<IPAddress> web = Task.Run(() =>
                {
                    foreach (var l in lookups)
                    {
                        if (ct.IsCancellationRequested) return null;
                        try
                        {
                            var a = l.Lookup(_o.LookupTimeoutMs);
                            if (a != null && AddressClassifier.Classify(a) == AddressClass.Public) { lookupSource = l.Name; return a; }
                        }
                        catch { }
                    }
                    return null;
                });

                foreach (string server in _o.StunServers ?? new List<string>())
                {
                    if (ct.IsCancellationRequested) break;
                    string host; int port;
                    if (!SplitHostPort(server, 3478, out host, out port)) continue;
                    IPAddress a = null;
                    try { a = _o.StunQuery(host, port, _o.StunTimeoutMs, ct); } catch { }
                    if (a != null && AddressClassifier.Classify(a) == AddressClass.Public)
                    {
                        r.StunAddress = a;
                        r.StunServer = server;
                        break;
                    }
                }

                try
                {
                    int budget = _o.LookupTimeoutMs * Math.Max(1, lookups.Count) + 500;
                    if (web.Wait(budget, ct)) { r.LookupAddress = web.Result; r.LookupSource = lookupSource; }
                }
                catch { }
            }
            catch (Exception e) { Log("public address check error: " + e.GetType().Name); }
            return _result = Done(r);
        }

        private PublicAddressResult Done(PublicAddressResult r)
        {
            r.Best = r.StunAddress ?? r.LookupAddress;
            r.SourcesDisagree = r.StunAddress != null && r.LookupAddress != null && !r.StunAddress.Equals(r.LookupAddress);
            r.Explanation = r.Best == null
                ? "Could not find this network's public internet address."
                : r.SourcesDisagree
                    ? "Two checks gave different public addresses; this network may use more than one."
                    : "Your public internet address was found.";
            r.State = PublicAddressState.Done;
            if (r.Best == null) Log("public address: no answer from STUN or web lookup");
            return r;
        }

        private void Log(string s) { try { _log(s); } catch { } }
    }
}
