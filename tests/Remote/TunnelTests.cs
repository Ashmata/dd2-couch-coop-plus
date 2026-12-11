using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Dd2CouchCoopPlus.Plugin.Remote;
using Xunit;

namespace Dd2CouchCoopPlus.Remote.Tests
{
    internal sealed class TunnelRig : IDisposable
    {
        public FakeRunner Runner = new FakeRunner();
        public FakeHttp Http = new FakeHttp();
        public FakeMetrics Metrics;
        public HelperLocator Locator;
        public TunnelOptions Options;
        public TunnelHelper Tunnel;
        public List<string> Log = new List<string>();
        public string Root = Path.Combine(Path.GetTempPath(), "dd2ss-test-" + Guid.NewGuid().ToString("N"));
        public string PluginDir;

        public TunnelRig(bool helperPresent = true)
        {
            PluginDir = Path.Combine(Root, "plugin");
            Directory.CreateDirectory(Path.Combine(PluginDir, "helper"));
            Directory.CreateDirectory(Path.Combine(Root, "tmp"));
            Metrics = new FakeMetrics(Runner);
            Http.Handlers.Add(Metrics.Handle);
            Locator = new HelperLocator { PluginFolder = PluginDir, GetEnv = n => null };
            if (helperPresent) File.WriteAllBytes(Locator.BundledPath, new byte[] { 1, 2, 3 });
            Options = new TunnelOptions
            {
                LocalPort = 26953, PluginFolder = PluginDir, StartTimeoutMs = 400, PollIntervalMs = 20,
                IsPortFree = p => p >= 20243, TempRoot = Path.Combine(Root, "tmp")
            };
            Tunnel = new TunnelHelper(Options, Runner, Http, Locator, s => { lock (Log) Log.Add(s); });
        }

        public string[] TempEntries() { return Directory.GetFileSystemEntries(Path.Combine(Root, "tmp")); }

        public void Dispose()
        {
            try { Tunnel.Stop(); } catch { }
            try { Directory.Delete(Root, true); } catch { } // test scratch folder only
        }
    }

    public class TunnelTests
    {
        public const string Sha123 = "039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"; // sha256 of bytes 01 02 03

        [Fact]
        public void Starts_with_private_empty_config_and_reads_the_address()
        {
            using (var g = new TunnelRig())
            {
                string cfgSeen = null; long cfgLen = -1;
                g.Runner.OnStart = (i, p) =>
                {
                    var m = System.Text.RegularExpressions.Regex.Match(p.Args, "--config \"([^\"]+)\"");
                    cfgSeen = m.Groups[1].Value;
                    cfgLen = new FileInfo(cfgSeen).Length;
                };
                g.Tunnel.Start();
                Assert.True(T.WaitUntil(() => g.Tunnel.Result.State == TunnelState.Running));
                var r = g.Tunnel.Result;
                Assert.Equal("calm-river-test.trycloudflare.com", r.Hostname);
                Assert.Equal("https://calm-river-test.trycloudflare.com", r.Url);
                Assert.Equal(20243, r.MetricsPort); // first free one in 20241-20299
                Assert.Equal(HelperSource.Bundled, r.HelperSource);
                Assert.False(r.UsedHttp2);

                var p0 = g.Runner.Starts.Single();
                Assert.Equal(g.Locator.BundledPath, p0.Exe);
                Assert.Equal("tunnel --config \"" + cfgSeen + "\" --no-autoupdate --url http://127.0.0.1:26953 --metrics 127.0.0.1:20243", p0.Args);
                Assert.Equal(0, cfgLen);
                Assert.StartsWith(g.Options.TempRoot, cfgSeen);
                Assert.Contains(g.Http.Calls, c => c.Url.ToString() == "http://127.0.0.1:20243/quicktunnel");
                // Info-level log lines never carry the command line or user paths.
                Assert.DoesNotContain(g.Log, l => l.Contains(g.Root) || l.Contains("--config"));

                g.Tunnel.Stop();
                Assert.True(p0.Killed);
                Assert.Equal(TunnelState.Stopped, g.Tunnel.Result.State);
                Assert.Null(g.Tunnel.Result.Hostname);
                Assert.Empty(g.TempEntries()); // temp config and its folder are gone
                g.Tunnel.Stop(); // idempotent
            }
        }

        [Fact]
        public void Missing_helper_is_reported_plainly()
        {
            using (var g = new TunnelRig(helperPresent: false))
            {
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.True(r.HelperMissing);
                Assert.Equal(TunnelHelper.MissingText, r.Explanation);
                Assert.Empty(g.Runner.Starts);
            }
        }

        [Theory]
        [InlineData("calm-river-test.trycloudflare.com", true)]
        [InlineData("a.trycloudflare.com", true)]
        [InlineData("Calm.trycloudflare.com", false)]
        [InlineData("evil.com", false)]
        [InlineData("x.trycloudflare.com.evil.com", false)]
        [InlineData("a.b.trycloudflare.com", false)]
        [InlineData("trycloudflare.com", false)]
        [InlineData(".trycloudflare.com", false)]
        [InlineData("x.trycloudflare.com:8080", false)]
        [InlineData("x.trycloudflare.com/path", false)]
        [InlineData("x.trycloudflare.com\n", false)]
        [InlineData("https://x.trycloudflare.com", false)]
        [InlineData("x y.trycloudflare.com", false)]
        [InlineData("api.trycloudflare.com", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Hostname_validation(string host, bool ok)
        {
            Assert.Equal(ok, TunnelHelper.IsValidHostname(host));
            Assert.Equal(ok ? host : null, TunnelHelper.ParseQuickTunnelJson("{\"hostname\":\"" + host + "\"}"));
        }

        [Fact]
        public void Json_and_log_parsing()
        {
            Assert.Equal("ab-cd.trycloudflare.com", TunnelHelper.ParseQuickTunnelJson("{ \"hostname\" : \"ab-cd.trycloudflare.com\" }\n"));
            Assert.Null(TunnelHelper.ParseQuickTunnelJson("{\"hostname\":\"\"}"));
            Assert.Null(TunnelHelper.ParseQuickTunnelJson("<html>"));
            Assert.Null(TunnelHelper.ParseQuickTunnelJson(null));
            Assert.Equal("ab-cd.trycloudflare.com", TunnelHelper.HostnameFromLogLine("2026-12-06T10:00:00Z INF |  https://ab-cd.trycloudflare.com   |"));
            Assert.Null(TunnelHelper.HostnameFromLogLine("failed to request quick Tunnel: Post \"https://api.trycloudflare.com/tunnel\": timeout"));
            Assert.Null(TunnelHelper.HostnameFromLogLine("see https://x.trycloudflare.com.evil.example/"));
            Assert.True(TunnelHelper.LineSuggestsQuicBlocked("ERR Failed to dial a quic connection error=\"failed to dial to edge with quic: timeout: no recent network activity\""));
            Assert.False(TunnelHelper.LineSuggestsQuicBlocked("INF Initial protocol quic"));
        }

        [Fact]
        public void Odd_hostname_from_metrics_is_never_accepted()
        {
            using (var g = new TunnelRig())
            {
                g.Metrics.HostnameForAttempt = i => "evil.example.com";
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.Equal("The helper started but no address was issued.", r.Explanation);
                Assert.Null(r.Hostname);
                Assert.True(g.Runner.Starts.All(p => p.Killed));
                Assert.Empty(g.TempEntries());
            }
        }

        [Fact]
        public void Falls_back_to_the_log_when_metrics_is_unavailable()
        {
            using (var g = new TunnelRig())
            {
                g.Metrics.Down = true;
                g.Runner.OnStart = (i, p) =>
                {
                    p.Emit("INF Requesting new quick Tunnel on trycloudflare.com...");
                    p.Emit("INF |  https://log-only-name.trycloudflare.com  |");
                    p.Emit("INF Registered tunnel connection connIndex=0 protocol=quic");
                };
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Running, r.State);
                Assert.Equal("log-only-name.trycloudflare.com", r.Hostname);
                Assert.Equal(3, g.Tunnel.RecentLog().Count);
            }
        }

        [Fact]
        public void Quic_blocked_retries_once_with_http2()
        {
            using (var g = new TunnelRig())
            {
                g.Metrics.HostnameForAttempt = i => i == 0 ? "" : "second-try.trycloudflare.com";
                g.Runner.OnStart = (i, p) =>
                {
                    if (i == 0) p.Emit("ERR Failed to dial a quic connection error=\"failed to dial to edge with quic: timeout: no recent network activity\"");
                };
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Running, r.State);
                Assert.True(r.UsedHttp2);
                Assert.Equal("second-try.trycloudflare.com", r.Hostname);
                Assert.Equal(2, g.Runner.Count);
                Assert.DoesNotContain("--protocol", g.Runner.Starts[0].Args);
                Assert.True(g.Runner.Starts[0].Killed);
                Assert.Contains(" --no-autoupdate --protocol http2 --url http://127.0.0.1:26953 ", g.Runner.Starts[1].Args);
                Assert.False(g.Runner.Starts[1].Killed);
            }
        }

        [Fact]
        public void Address_without_a_connection_also_retries_with_http2_then_fails()
        {
            using (var g = new TunnelRig())
            {
                g.Metrics.ReadyStatusForAttempt = i => 503;
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.Equal(2, g.Runner.Count);
                Assert.True(r.UsedHttp2);
                Assert.Equal("The helper got an address but could not connect to the tunnel service.", r.Explanation);
            }
        }

        [Fact]
        public void No_retry_without_a_quic_hint()
        {
            using (var g = new TunnelRig())
            {
                g.Metrics.HostnameForAttempt = i => "";
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.Equal(1, g.Runner.Count);
                Assert.Equal("The helper started but no address was issued.", r.Explanation);
            }
        }

        [Fact]
        public void Helper_that_dies_during_start_or_cannot_start()
        {
            using (var g = new TunnelRig())
            {
                g.Runner.OnStart = (i, p) => p.Exited = true;
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.Equal("The tunnel helper stopped before it gave an address.", r.Explanation);
                Assert.Empty(g.TempEntries());

                g.Runner.ThrowOnStart = true;
                r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal("The tunnel helper could not be started.", r.Explanation);
                Assert.Empty(g.TempEntries());
            }
        }

        [Fact]
        public void Unexpected_exit_is_detected_and_reported()
        {
            using (var g = new TunnelRig())
            {
                Assert.Equal(TunnelState.Running, g.Tunnel.RunBlocking(CancellationToken.None).State);
                g.Runner.Last.Exited = true;
                var r = g.Tunnel.Result;
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.True(r.UnexpectedExit);
                Assert.Equal("The tunnel helper stopped unexpectedly.", r.Explanation);
                Assert.Null(r.Hostname);
                Assert.Empty(g.TempEntries());
            }
        }

        [Fact]
        public void Stop_during_start_kills_the_helper_quickly()
        {
            using (var g = new TunnelRig())
            {
                g.Options.StartTimeoutMs = 20000;
                g.Metrics.HostnameForAttempt = i => "";
                g.Tunnel.Start();
                Assert.True(T.WaitUntil(() => g.Runner.Count == 1));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                g.Tunnel.Stop();
                Assert.True(sw.ElapsedMilliseconds < 3500);
                Assert.True(g.Runner.Last.Killed);
                Assert.True(T.WaitUntil(() => g.Tunnel.Result.State == TunnelState.Stopped));
                Thread.Sleep(100);
                Assert.Equal(1, g.Runner.Count); // no restart behind our back
                Assert.Empty(g.TempEntries());
            }
        }

        [Fact]
        public void No_free_metrics_port()
        {
            using (var g = new TunnelRig())
            {
                g.Options.IsPortFree = p => false;
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.Empty(g.Runner.Starts);
            }
        }

        [Fact]
        public void Lookup_order_is_bundled_then_explicit_then_system()
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var env = new Dictionary<string, string>
            {
                { "ProgramFiles(x86)", Path.Combine("X:", "pf86") }, { "PATH", Path.Combine("X:", "bin") + ";" + Path.Combine("X:", "other") }
            };
            var loc = new HelperLocator
            {
                PluginFolder = Path.Combine("X:", "game", "plugins", "dd2"), ExplicitPath = Path.Combine("X:", "my", "cf.exe"),
                FileExists = p => have.Contains(p), GetEnv = n => env.ContainsKey(n) ? env[n] : null
            };
            string bundled = Path.Combine("X:", "game", "plugins", "dd2", "helper", "cloudflared.exe");
            string system = Path.Combine("X:", "pf86", "cloudflared", "cloudflared.exe");
            string onPath = Path.Combine("X:", "other", "cloudflared.exe");
            Assert.Equal(bundled, loc.BundledPath);
            var c = loc.Candidates();
            Assert.Equal(new[] { HelperSource.Bundled, HelperSource.ExplicitPath, HelperSource.System }, c.Take(3).Select(x => x.Source).ToArray());
            Assert.Equal(system, c[2].Path);

            Assert.Null(loc.Find());
            have.Add(onPath);
            Assert.Equal(onPath, loc.Find().Path);
            Assert.Equal(HelperSource.System, loc.Find().Source);
            have.Add(system);
            Assert.Equal(system, loc.Find().Path);
            have.Add(loc.ExplicitPath);
            Assert.Equal(HelperSource.ExplicitPath, loc.Find().Source);
            have.Add(bundled);
            Assert.Equal(HelperSource.Bundled, loc.Find().Source);

            loc.FileExists = p => { throw new UnauthorizedAccessException(); };
            Assert.Null(loc.Find()); // never throws
        }

        [Fact]
        public void Bundled_helper_with_matching_pinned_hash_runs()
        {
            using (var g = new TunnelRig())
            {
                g.Options.PinnedSha256 = Sha123.ToUpperInvariant();
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Running, r.State);
                Assert.True(r.HashVerified);
            }
        }

        [Fact]
        public void Bundled_helper_with_wrong_hash_is_refused()
        {
            using (var g = new TunnelRig())
            {
                g.Options.PinnedSha256 = Sha123;
                File.WriteAllBytes(g.Locator.BundledPath, new byte[] { 1, 2, 3, 4 }); // "changed or damaged"
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Failed, r.State);
                Assert.True(r.HelperTampered);
                Assert.False(r.HelperMissing);
                Assert.Equal(TunnelHelper.TamperedText, r.Explanation);
                Assert.Empty(g.Runner.Starts);
            }
        }

        [Fact]
        public void No_pinned_hash_warns_but_runs()
        {
            using (var g = new TunnelRig())
            {
                g.Options.PinnedSha256 = "";
                var r = g.Tunnel.RunBlocking(CancellationToken.None);
                Assert.Equal(TunnelState.Running, r.State);
                Assert.False(r.HashVerified);
                Assert.Contains(g.Log, l => l.StartsWith("warning:") && l.Contains("not verified"));
            }
        }

        [Fact]
        public void File_hash_is_cached_per_path_size_and_time()
        {
            string f = Path.Combine(Path.GetTempPath(), "dd2ss-hash-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                File.WriteAllBytes(f, new byte[] { 1, 2, 3 });
                int before = FileHash.ComputeCount;
                Assert.Equal(Sha123, FileHash.Sha256Hex(f));
                Assert.Equal(Sha123, FileHash.Sha256Hex(f));
                Assert.Equal(before + 1, FileHash.ComputeCount);

                File.WriteAllBytes(f, new byte[] { 9, 9, 9 }); // same size: only the time differs
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(5));
                Assert.NotEqual(Sha123, FileHash.Sha256Hex(f));
                Assert.Equal(before + 2, FileHash.ComputeCount);

                Assert.Null(FileHash.Sha256Hex(f + ".missing"));
                Assert.False(FileHash.Matches(null, Sha123));
                Assert.False(FileHash.Matches(Sha123, null));
            }
            finally { try { File.Delete(f); } catch { } }
        }

        [Fact]
        public void Fetcher_is_an_unused_stub()
        {
            var r = new NotAvailableHelperFetcher().Fetch(new HelperFetchRequest { UserConsented = true }, CancellationToken.None);
            Assert.False(r.Available);
            Assert.Equal("https://github.com/cloudflare/cloudflared/releases/download/2026.11.2/cloudflared-windows-amd64.exe", HelperRelease.UrlFor("2026.11.2"));
        }

        [Fact]
        public void Real_process_runner_captures_output_contains_and_kills_the_child()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            var lines = new List<string>();
            // A harmless system command that would otherwise run for ~20 s.
            var p = new SystemProcessRunner().Start("cmd.exe", "/c \"echo hello-from-child & ping -n 20 127.0.0.1 >nul\"", l => { lock (lines) lines.Add(l); });
            try
            {
                Assert.True(T.WaitUntil(() => { lock (lines) return lines.Contains("hello-from-child "); }, 5000) ||
                            lines.Any(l => l.Trim() == "hello-from-child"));
                Assert.Equal("job", p.Containment);
                Assert.False(p.HasExited);
                p.Kill();
                Assert.True(p.WaitForExit(3000));
                Assert.True(p.HasExited);
                p.Kill(); // idempotent
            }
            finally { p.Kill(); }
        }
    }
}
