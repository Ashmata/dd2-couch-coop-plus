using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public enum TunnelState { Idle, Starting, Running, Failed, Stopped }

    /// <summary>Immutable snapshot.</summary>
    public sealed class TunnelResult
    {
        public TunnelState State;
        public string Hostname;        // name.trycloudflare.com
        public string Url;             // https://name.trycloudflare.com
        public string Explanation;     // plain language
        public string Detail;          // technical
        public bool HelperMissing;
        public bool HelperTampered;    // bundled file does not match the pinned SHA-256
        public bool HashVerified;      // bundled file matched the pinned SHA-256
        public bool UnexpectedExit;
        public bool UsedHttp2;
        public HelperSource HelperSource;
        public string Containment;     // "job" or "exit-handler"
        public int MetricsPort;
    }

    public sealed class TunnelOptions
    {
        public int LocalPort = 26953;
        /// <summary>Folder containing the plugin DLL; the bundled helper is expected at helper\cloudflared.exe below it.</summary>
        public string PluginFolder;
        public string ExplicitHelperPath;
        /// <summary>SHA-256 (hex) of the bundled helper, set by the packaging step. Null/empty = not configured (warning only).</summary>
        public string PinnedSha256;
        /// <summary>Informational: the cloudflared release the packaging step bundled.</summary>
        public string PinnedVersion;
        public int StartTimeoutMs = 30000;
        public int PollIntervalMs = 300;
        public int MetricsPortFirst = 20241;
        public int MetricsPortLast = 20299;
        /// <summary>Replaceable for tests.</summary>
        public Func<int, bool> IsPortFree = TunnelHelper.IsLoopbackPortFree;
        /// <summary>Where the private temp folder is created. Default: the user's temp folder.</summary>
        public string TempRoot;
    }

    /// <summary>
    /// Runs a Cloudflare quick tunnel (cloudflared) pointing at our local web server. Start() returns at
    /// once; poll Result. Stop() kills the helper. Nothing here throws to the caller.
    /// </summary>
    public sealed class TunnelHelper
    {
        /// <summary>The copy in the mod's own "helper" folder is not the exact build the mod checks for. Nothing is bundled any more, so this is usually a newer copy put there by hand.</summary>
        public const string TamperedText = "The cloudflared.exe in the mod's helper folder is not the exact copy the mod checks for, so it was not run. Take it out of that folder and install Cloudflare's program the normal way instead.";
        public const string MissingText = "Cloudflare's tunnel program (cloudflared) is not installed. Install it yourself from Cloudflare; the mod does not include it.";
        /// <summary>Where the mod looks, in plain words, for the panel.</summary>
        public const string WhereText = "The mod looks for cloudflared.exe in: the path set as \"Tunnel program\" in the settings file, Program Files\\cloudflared, the WinGet links folder (winget install Cloudflare.cloudflared puts it there), and every folder on your PATH. Its own helper folder is checked first, but only takes the one copy it was built to check (cloudflared 2026.11.2).";

        private static readonly Regex HostRx = new Regex(@"^[a-z0-9-]+\.trycloudflare\.com\z", RegexOptions.CultureInvariant);
        private static readonly Regex JsonHostRx = new Regex("\"hostname\"\\s*:\\s*\"([^\"\\\\]*)\"", RegexOptions.CultureInvariant);
        private static readonly Regex LogUrlRx = new Regex(@"https://([a-z0-9-]+\.trycloudflare\.com)(?![a-z0-9.-])", RegexOptions.CultureInvariant);

        private enum Wait { Ok, Cancelled, ExitedEarly, NoAddress, NotReady }

        private readonly TunnelOptions _o;
        private readonly IProcessRunner _runner;
        private readonly IHttpTransport _http;
        private readonly HelperLocator _locator;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private readonly Queue<string> _lines = new Queue<string>();
        private IHelperProcess _proc;
        private string _tempDir;
        private int _epoch;
        private CancellationTokenSource _cts;
        private volatile TunnelResult _result = new TunnelResult { State = TunnelState.Idle };
        private volatile bool _quicHint, _registeredHint;
        private volatile string _logHost;

        public TunnelHelper(TunnelOptions options, IProcessRunner runner, IHttpTransport http, HelperLocator locator, Action<string> log)
        {
            _o = options ?? new TunnelOptions();
            _runner = runner; _http = http;
            _locator = locator ?? new HelperLocator { PluginFolder = _o.PluginFolder, ExplicitPath = _o.ExplicitHelperPath };
            _log = log ?? (s => { });
        }

        public static TunnelHelper CreateDefault(TunnelOptions options, Action<string> log)
        {
            return new TunnelHelper(options, new SystemProcessRunner(), new SocketHttpTransport(), null, log);
        }

        public HelperLocator Locator { get { return _locator; } }

        /// <summary>Current state. Also notices if a running helper has died.</summary>
        public TunnelResult Result
        {
            get
            {
                var r = _result;
                if (r.State == TunnelState.Running)
                {
                    IHelperProcess p;
                    lock (_gate) { p = _proc; }
                    bool dead = false;
                    try { dead = p != null && p.HasExited; } catch { }
                    if (dead)
                    {
                        lock (_gate)
                        {
                            if (_proc != p || _result.State != TunnelState.Running) return _result;
                            _proc = null;
                            _result = new TunnelResult
                            {
                                State = TunnelState.Failed, UnexpectedExit = true, HelperSource = r.HelperSource,
                                Explanation = "The tunnel helper stopped unexpectedly.", Detail = "helper process exited",
                                UsedHttp2 = r.UsedHttp2, Containment = r.Containment, MetricsPort = r.MetricsPort
                            };
                        }
                        Log("tunnel helper exited unexpectedly");
                        CleanupTemp();
                    }
                }
                return _result;
            }
        }

        /// <summary>Last output lines of the helper (up to 200), oldest first. For diagnostics.</summary>
        public List<string> RecentLog()
        {
            lock (_lines) { return new List<string>(_lines); }
        }

        public static bool IsValidHostname(string h)
        {
            return h != null && h.Length <= 80 && HostRx.IsMatch(h) && h != "api.trycloudflare.com" && h[0] != '-';
        }

        /// <summary>Reads {"hostname":"x.trycloudflare.com"}; null unless the value is a valid quick-tunnel name.</summary>
        public static string ParseQuickTunnelJson(string json)
        {
            if (json == null || json.Length > 4096) return null;
            var m = JsonHostRx.Match(json);
            if (!m.Success) return null;
            string h = m.Groups[1].Value;
            return IsValidHostname(h) ? h : null;
        }

        public static string HostnameFromLogLine(string line)
        {
            if (line == null) return null;
            foreach (Match m in LogUrlRx.Matches(line))
                if (IsValidHostname(m.Groups[1].Value)) return m.Groups[1].Value;
            return null;
        }

        public static bool LineSuggestsQuicBlocked(string line)
        {
            if (line == null) return false;
            string l = line.ToLowerInvariant();
            if (l.Contains("no recent network activity")) return true;
            if (!l.Contains("quic")) return false;
            return l.Contains("fail") || l.Contains("timeout") || l.Contains("timed out") || l.Contains("error") || l.Contains("blocked");
        }

        public static bool IsLoopbackPortFree(int port)
        {
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port);
                l.ExclusiveAddressUse = true;
                l.Start();
                l.Stop();
                return true;
            }
            catch { return false; }
        }

        public static string BuildArguments(string configPath, int localPort, int metricsPort, bool http2)
        {
            return "tunnel --config \"" + configPath + "\" --no-autoupdate" + (http2 ? " --protocol http2" : "") +
                   " --url http://127.0.0.1:" + localPort + " --metrics 127.0.0.1:" + metricsPort;
        }

        public void Start()
        {
            try
            {
                CancellationTokenSource cts;
                lock (_gate)
                {
                    if (_cts != null) return;
                    cts = _cts = new CancellationTokenSource();
                }
                _result = new TunnelResult { State = TunnelState.Starting };
                var t = new Thread(() => RunBlocking(cts.Token)) { IsBackground = true, Name = "dd2ss-tunnel" };
                t.Start();
            }
            catch (Exception e) { Fail("The tunnel helper could not be started.", "start: " + e.GetType().Name, null); }
        }

        /// <summary>Starts the helper and waits for its address on the calling thread (not the Unity main thread). Never throws.</summary>
        public TunnelResult RunBlocking(CancellationToken ct)
        {
            try
            {
                KillCurrent();
                int epoch;
                lock (_gate) { epoch = _epoch; }
                lock (_lines) { _lines.Clear(); }
                _result = new TunnelResult { State = TunnelState.Starting };

                var loc = _locator.Find();
                if (loc == null)
                    return Fail(MissingText, "cloudflared.exe not found", r => r.HelperMissing = true);

                bool hashVerified = false;
                if (loc.Source == HelperSource.Bundled)
                {
                    if (string.IsNullOrEmpty(_o.PinnedSha256))
                        Log("warning: no pinned hash is configured for the bundled tunnel helper; it was not verified");
                    else
                    {
                        string actual = FileHash.Sha256Hex(loc.Path); // ~53 MB: we are on a worker thread
                        if (!FileHash.Matches(actual, _o.PinnedSha256))
                            return Fail(TamperedText, "bundled helper hash mismatch (" + (actual ?? "unreadable") + ")",
                                r => { r.HelperTampered = true; r.HelperSource = HelperSource.Bundled; });
                        hashVerified = true;
                    }
                }
                else Log("using a tunnel helper installed on this PC (" + loc.Source + "), not the bundled one");

                string cfg = CreatePrivateConfig();
                if (cfg == null) return Fail("The tunnel helper could not be started.", "could not create the private config file", null);

                bool http2 = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (ct.IsCancellationRequested || Stale(epoch)) return Stopped();
                    int mport = PickMetricsPort();
                    if (mport < 0) { CleanupTemp(); return Fail("The tunnel helper could not be started.", "no free local metrics port", null); }
                    _quicHint = false; _registeredHint = false; _logHost = null;

                    IHelperProcess p;
                    try
                    {
                        Log("starting the tunnel helper" + (http2 ? " (http2)" : "") + ", metrics port " + mport);
                        p = _runner.Start(loc.Path, BuildArguments(cfg, _o.LocalPort, mport, http2), OnLine);
                    }
                    catch (Exception e)
                    {
                        CleanupTemp();
                        return Fail("The tunnel helper could not be started.", "process start: " + e.GetType().Name + " " + e.Message, null);
                    }
                    bool stale;
                    lock (_gate)
                    {
                        stale = epoch != _epoch;
                        if (!stale) _proc = p;
                    }
                    if (stale) { SafeKill(p); CleanupTemp(); return Stopped(); }

                    string host;
                    Wait w = WaitForAddress(p, mport, ct, epoch, out host);
                    if (w == Wait.Ok)
                    {
                        lock (_gate)
                        {
                            if (epoch == _epoch)
                            {
                                _result = new TunnelResult
                                {
                                    State = TunnelState.Running, Hostname = host, Url = "https://" + host, UsedHttp2 = http2,
                                    HelperSource = loc.Source, HashVerified = hashVerified, Containment = p.Containment, MetricsPort = mport,
                                    Explanation = "The tunnel is running."
                                };
                                if (p.Containment != "job")
                                    Log("note: the helper is not tied to the game by a Windows job; it is stopped on normal exit only");
                                Log("tunnel address issued: " + host);
                                return _result;
                            }
                        }
                        SafeKill(p); CleanupTemp();
                        return Stopped();
                    }

                    lock (_gate) { if (_proc == p) _proc = null; }
                    SafeKill(p);
                    if (w == Wait.Cancelled) { CleanupTemp(); return Stopped(); }
                    if (!http2 && (_quicHint || w == Wait.NotReady))
                    {
                        Log("the tunnel could not connect (UDP looks blocked); retrying once over http2");
                        http2 = true;
                        continue;
                    }
                    CleanupTemp();
                    Action<TunnelResult> mark = r => { r.UsedHttp2 = http2; r.HelperSource = loc.Source; };
                    switch (w)
                    {
                        case Wait.ExitedEarly: return Fail("The tunnel helper stopped before it gave an address.", "helper exited during start", mark);
                        case Wait.NotReady: return Fail("The helper got an address but could not connect to the tunnel service.", "no edge connection within the time limit", mark);
                        default: return Fail("The helper started but no address was issued.", "no hostname within the time limit", mark);
                    }
                }
                CleanupTemp();
                return Fail("The helper started but no address was issued.", "retries exhausted", null);
            }
            catch (Exception e)
            {
                KillCurrent();
                return Fail("The tunnel helper could not be started.", "unexpected: " + e.GetType().Name + " " + e.Message, null);
            }
        }

        private Wait WaitForAddress(IHelperProcess p, int mport, CancellationToken ct, int epoch, out string host)
        {
            host = null;
            var sw = Stopwatch.StartNew();
            string baseUrl = "http://127.0.0.1:" + mport;
            while (true)
            {
                if (ct.IsCancellationRequested || Stale(epoch)) return Wait.Cancelled;
                if (p.HasExited) return Wait.ExitedEarly;
                if (host == null)
                {
                    var r = _http.Send(new HttpCall { Url = new Uri(baseUrl + "/quicktunnel"), TimeoutMs = 1000, MaxBytes = 4096 });
                    if (r != null && r.Completed && r.Status == 200) host = ParseQuickTunnelJson(r.Text);
                    if (host == null) host = _logHost; // fallback: the address as printed in the helper's log
                }
                if (host != null)
                {
                    if (_registeredHint) return Wait.Ok;
                    var r = _http.Send(new HttpCall { Url = new Uri(baseUrl + "/ready"), TimeoutMs = 1000, MaxBytes = 4096 });
                    if (r != null && r.Completed && (r.Status == 200 || r.Status == 404)) return Wait.Ok;
                }
                if (sw.ElapsedMilliseconds >= _o.StartTimeoutMs) return host == null ? Wait.NoAddress : Wait.NotReady;
                ct.WaitHandle.WaitOne(_o.PollIntervalMs);
            }
        }

        private void OnLine(string line)
        {
            if (line == null) return;
            if (line.Length > 600) line = line.Substring(0, 600);
            lock (_lines)
            {
                _lines.Enqueue(line);
                while (_lines.Count > 200) _lines.Dequeue();
            }
            if (LineSuggestsQuicBlocked(line)) _quicHint = true;
            if (line.IndexOf("Registered tunnel connection", StringComparison.OrdinalIgnoreCase) >= 0) _registeredHint = true;
            if (_logHost == null)
            {
                string h = HostnameFromLogLine(line);
                if (h != null) _logHost = h;
            }
        }

        private bool Stale(int epoch) { lock (_gate) { return epoch != _epoch; } }

        private int PickMetricsPort()
        {
            for (int p = _o.MetricsPortFirst; p <= _o.MetricsPortLast; p++)
            {
                try { if (_o.IsPortFree(p)) return p; } catch { }
            }
            return -1;
        }

        /// <summary>An empty config in a folder of our own, so a player's own cloudflared settings are never read.</summary>
        private string CreatePrivateConfig()
        {
            try
            {
                string root = string.IsNullOrEmpty(_o.TempRoot) ? Path.GetTempPath() : _o.TempRoot;
                string dir = Path.Combine(root, "dd2ss-tunnel-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string cfg = Path.Combine(dir, "config.yml");
                File.WriteAllBytes(cfg, new byte[0]);
                lock (_gate) { _tempDir = dir; }
                return cfg;
            }
            catch { return null; }
        }

        private void CleanupTemp()
        {
            string dir;
            lock (_gate) { dir = _tempDir; _tempDir = null; }
            if (dir == null) return;
            // Only ever removes the one file and the one folder this object created.
            try { File.Delete(Path.Combine(dir, "config.yml")); } catch { }
            try { Directory.Delete(dir, false); } catch { }
        }

        private static void SafeKill(IHelperProcess p)
        {
            if (p == null) return;
            try { p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
        }

        private void KillCurrent()
        {
            IHelperProcess p;
            lock (_gate) { p = _proc; _proc = null; }
            SafeKill(p);
            CleanupTemp();
        }

        private TunnelResult Stopped()
        {
            return _result = new TunnelResult { State = TunnelState.Stopped, Explanation = "The tunnel is off." };
        }

        private TunnelResult Fail(string explanation, string detail, Action<TunnelResult> mark)
        {
            var r = new TunnelResult { State = TunnelState.Failed, Explanation = explanation, Detail = detail };
            if (mark != null) mark(r);
            Log("tunnel failed: " + detail);
            return _result = r;
        }

        /// <summary>Kills the helper and removes the temp config. Idempotent, never throws, returns within about 3 seconds.</summary>
        public void Stop()
        {
            try
            {
                CancellationTokenSource cts;
                bool had;
                lock (_gate) { _epoch++; cts = _cts; _cts = null; had = _proc != null; }
                if (cts != null) { try { cts.Cancel(); } catch { } }
                var t = Task.Run(() => KillCurrent());
                try { t.Wait(3000); } catch { }
                if (had) Log("tunnel helper stopped");
                var s = _result.State;
                if (s != TunnelState.Idle) Stopped();
            }
            catch { }
        }

        /// <summary>Runs "cloudflared --version" (no tunnel) and returns its first output line, or null. Blocking; bounded by timeoutMs.</summary>
        public static string ProbeVersion(IProcessRunner runner, string exePath, int timeoutMs)
        {
            IHelperProcess p = null;
            try
            {
                string first = null;
                p = runner.Start(exePath, "--version", l => { if (first == null && !string.IsNullOrEmpty(l)) first = l; });
                p.WaitForExit(timeoutMs);
                var sw = Stopwatch.StartNew();
                while (first == null && sw.ElapsedMilliseconds < 500) Thread.Sleep(20); // output arrives on another thread
                return first;
            }
            catch { return null; }
            finally { if (p != null) { try { p.Kill(); } catch { } } }
        }

        private void Log(string s) { try { _log(s); } catch { } }
    }
}
