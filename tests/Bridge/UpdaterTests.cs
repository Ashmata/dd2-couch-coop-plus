using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Coop.Update;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Fake network: each URL answers from a table; every request is recorded.</summary>
    public sealed class FakeWeb : IUpdateWeb
    {
        public readonly List<string> Asked = new List<string>();
        public readonly Dictionary<string, Func<WebAnswer>> Answers = new Dictionary<string, Func<WebAnswer>>();
        public WebAnswer Get(string url, int timeoutMs)
        {
            Asked.Add(url);
            Func<WebAnswer> a;
            return Answers.TryGetValue(url, out a) ? a() : new WebAnswer { Status = 404, Body = new MemoryStream() };
        }
        public void Ok(string url, byte[] body) { Answers[url] = () => new WebAnswer { Status = 200, Length = body.Length, Body = new MemoryStream(body) }; }
        public void Ok(string url, string body) { Ok(url, Encoding.UTF8.GetBytes(body)); }
        public void Moved(string url, string to) { Answers[url] = () => new WebAnswer { Status = 302, Location = to, Body = new MemoryStream() }; }
    }

    public sealed class FakeFiles : IUpdateFiles
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public string Folder { get { return "T"; } }
        private sealed class Sink : MemoryStream
        {
            private readonly FakeFiles _f; private readonly string _p;
            public Sink(FakeFiles f, string p) { _f = f; _p = p; }
            private bool _done;
            protected override void Dispose(bool disposing) { if (!_done) { _done = true; _f.Files[_p] = ToArray(); } base.Dispose(disposing); }
        }
        public Stream Create(string path) { Files[path] = new byte[0]; return new Sink(this, path); }
        public Stream OpenRead(string path) { return new MemoryStream(Files[path]); }
        public bool Exists(string path) { return Files.ContainsKey(path); }
        public void Move(string from, string to) { Files[to] = Files[from]; Files.Remove(from); }
        public void Delete(string path) { Files.Remove(path); }
        public IEnumerable<string> List() { return Files.Keys.ToList(); }
    }

    public sealed class FakeStarter : IUpdateStarter
    {
        public readonly List<string> Started = new List<string>();
        public bool Start(string exe, string args, string workDir) { Started.Add(exe + " " + args); return true; }
    }

    public sealed class FakeStore : IUpdateStore
    {
        public bool CheckOn { get; set; } = true;
        public string Dismissed { get; set; } = "";
        public string LastRun { get; set; } = "";
    }

    public class UpdaterTests
    {
        private static readonly byte[] SetupBytes = Encoding.ASCII.GetBytes("pretend this is Setup 1.0.1");
        private static string Sha(byte[] b) { using (var s = SHA256.Create()) return Updater.Hex(s.ComputeHash(b)); }
        private const string AssetUrl = "https://github.com/Ashmata/dd2-couch-coop-plus/releases/download/v1.0.1/DD2-Couch-Co-op-Plus-1.0.1-Setup.exe";
        private const string CdnUrl = "https://release-assets.githubusercontent.com/github-production-release-asset/1/abc?sig=x";

        /// <summary>A trimmed answer of GitHub's GET /repos/{owner}/{repo}/releases/latest.</summary>
        public static string Latest(string tag = "v1.0.1", bool pre = false, bool draft = false, string digest = null, string extra = "")
        {
            digest = digest ?? "sha256:" + Sha(SetupBytes);
            return "{\n  \"url\": \"https://api.github.com/repos/Ashmata/dd2-couch-coop-plus/releases/1\",\n  \"html_url\": \"https://github.com/Ashmata/dd2-couch-coop-plus/releases/tag/" + tag + "\",\n" +
                   "  \"id\": 1, \"tag_name\": \"" + tag + "\", \"target_commitish\": \"main\", \"name\": \"DD2 Couch Co-op+ " + tag + "\",\n" +
                   "  \"draft\": " + (draft ? "true" : "false") + ", \"prerelease\": " + (pre ? "true" : "false") + ",\n" +
                   "  \"author\": { \"login\": \"Ashmata\", \"id\": 7 }, \"created_at\": \"2026-12-12T10:00:00Z\",\n" +
                   "  \"assets\": [\n" +
                   "    { \"name\": \"DD2-Couch-Co-op-Plus-1.0.1.zip\", \"size\": 9000, \"digest\": \"sha256:" + new string('0', 64) + "\", \"browser_download_url\": \"https://github.com/x.zip\" },\n" +
                   "    { \"name\": \"DD2-Couch-Co-op-Plus-1.0.1-Setup.exe\", \"content_type\": \"application/x-msdownload\", \"size\": " + SetupBytes.Length + ", " + (digest == "" ? "" : "\"digest\": \"" + digest + "\", ") + "\"browser_download_url\": \"" + AssetUrl + "\" }\n" +
                   "  ],\n  \"body\": \"## New\\r\\n- **Updates** in F8 \\u2013 see [the notes](https://example.com)\\r\\n<script>x</script>![img](http://a/b.png)\"" + extra + "\n}";
        }

        private sealed class Rig
        {
            public FakeWeb Web = new FakeWeb();
            public FakeFiles Files = new FakeFiles();
            public FakeStarter Starter = new FakeStarter();
            public FakeStore Store = new FakeStore();
            public List<string> Log = new List<string>();
            public Updater U;
            public Rig(string current = "1.0.0") { U = new Updater(current, Web, Files, Starter, Store, Log.Add, null); }
        }

        private static Rig Available(string json = null)
        {
            var r = new Rig();
            r.Web.Ok(Updater.LatestUrl, json ?? Latest());
            r.U.Begin();
            return r;
        }

        [Theory]
        [InlineData("1.0.0", "1.0.1", true)]
        [InlineData("1.0.1", "1.0.0", false)]
        [InlineData("1.0.0", "v1.0.0", false)]
        [InlineData("1.9.9", "1.10.0", true)]
        [InlineData("1.0.0", "2.0.0", true)]
        [InlineData("1.0.1-beta", "1.0.1", true)]
        [InlineData("1.0.1", "1.0.2-rc.1", true)]
        [InlineData("1.0.0", "nonsense", false)]
        [InlineData("1.0.0", "1.0", false)]
        public void VersionCompare(string a, string b, bool newer) { Assert.Equal(newer, SemVer.Newer(a, b)); }

        [Fact]
        public void ParsesTheSampleAnswer()
        {
            ReleaseInfo r = ReleaseInfo.Parse(Latest());
            Assert.Equal("1.0.1", r.Version.ToString());
            Assert.False(r.Draft); Assert.False(r.Prerelease);
            Assert.Equal(2, r.Assets.Count);
            ReleaseAsset s = r.Setup();
            Assert.Equal(AssetUrl, s.Url);
            Assert.Equal(SetupBytes.Length, s.Size);
            Assert.Null(ReleaseInfo.Parse("not json"));
            Assert.Null(ReleaseInfo.Parse("{\"message\":\"Not Found\"}"));
        }

        [Fact]
        public void NotesArePlainAndCapped()
        {
            string n = Updater.PlainNotes(ReleaseInfo.Parse(Latest()).Body);
            Assert.Equal("New\n• Updates in F8 \u2013 see the notes\nx", n);
            Assert.DoesNotContain("http", n);
            string big = Updater.PlainNotes(new string('a', 5000));
            Assert.Equal(Updater.NotesCap + 1, big.Length);
        }

        [Fact]
        public void NewerReleaseIsShown()
        {
            Rig r = Available();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Available, v.Phase);
            Assert.Equal("1.0.1", v.Version);
            Assert.Equal("Update available: 1.0.1", UpdateText.Line(v));
            Assert.Equal(new[] { UpdateChoice.Notes, UpdateChoice.Install, UpdateChoice.Dismiss }, UpdateText.Choices(v));
            Assert.Equal(new[] { Updater.LatestUrl }, r.Web.Asked);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void PreReleaseAndDraftAreIgnored(bool pre, bool draft)
        {
            Rig r = Available(Latest(pre: pre, draft: draft));
            Assert.Equal(UpdatePhase.Idle, r.U.View().Phase);
            Rig s = Available(Latest(tag: "v1.0.2-rc.1"));
            Assert.Equal(UpdatePhase.Idle, s.U.View().Phase);
        }

        [Fact]
        public void PrivateRepo404IsQuiet()
        {
            var r = new Rig();
            r.U.Begin(); // the fake answers 404 to everything
            Assert.Equal(UpdatePhase.Idle, r.U.View().Phase);
            Assert.False(r.U.View().Shown);
            Assert.Contains(r.Log, l => l.Contains("404"));
            Assert.Single(r.Web.Asked); // never retried
            r.U.Check();
            Assert.Single(r.Web.Asked);
        }

        [Fact]
        public void OptOutMakesNoRequest()
        {
            var r = new Rig();
            r.Store.CheckOn = false;
            r.Web.Ok(Updater.LatestUrl, Latest());
            r.U.Begin();
            r.U.Check();
            r.U.Download();
            Assert.Empty(r.Web.Asked);
            Assert.False(r.U.View().Shown);
            r.U.SetCheckOn(true); // switched on in F8: the one check runs then
            Assert.Single(r.Web.Asked);
            Assert.Equal(UpdatePhase.Available, r.U.View().Phase);
        }

        [Fact]
        public void HostAllowList()
        {
            Assert.True(Updater.Allowed(Updater.LatestUrl));
            Assert.True(Updater.Allowed(AssetUrl));
            Assert.True(Updater.Allowed(CdnUrl));
            Assert.True(Updater.Allowed("https://objects.githubusercontent.com/x"));
            Assert.False(Updater.Allowed("http://github.com/x"));
            Assert.False(Updater.Allowed("https://github.com.evil.example/x"));
            Assert.False(Updater.Allowed("https://evil.example/github.com"));
            Assert.False(Updater.Allowed("https://github.com:8443/x"));
            Assert.False(Updater.Allowed("https://user@github.com/x"));
            Assert.False(Updater.Allowed("file:///C:/x.exe"));
        }

        [Fact]
        public void DownloadFollowsGitHubRedirectAndChecksDigest()
        {
            Rig r = Available();
            r.Web.Moved(AssetUrl, CdnUrl);
            r.Web.Ok(CdnUrl, SetupBytes);
            r.U.Download();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Ready, v.Phase);
            Assert.Equal("1.0.1 installs when you close the game", UpdateText.Line(v));
            Assert.Equal(SetupBytes, r.Files.Files[Path.Combine("T", "DD2-Couch-Co-op-Plus-1.0.1-Setup.exe")]);
            Assert.True(r.U.InstallOnQuit(@"C:\Games\Darkest Dungeon II\"));
            string run = Assert.Single(r.Starter.Started);
            Assert.Contains("/SILENT /SUPPRESSMSGBOXES /NORESTART /WAITGAME=1 /DIR=\"C:\\Games\\Darkest Dungeon II\"", run);
            Assert.False(r.U.InstallOnQuit(@"C:\Games")); // once only
        }

        [Fact]
        public void WrongHashIsThrownAwayAndNeverRun()
        {
            Rig r = Available();
            r.Web.Ok(AssetUrl, Encoding.ASCII.GetBytes("something else"));
            r.U.Download();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Failed, v.Phase);
            Assert.Contains("checksum", v.Problem);
            Assert.Empty(r.Files.Files);
            Assert.False(r.U.InstallOnQuit(@"C:\G"));
            Assert.Empty(r.Starter.Started);
        }

        [Fact]
        public void ACutOffDownloadSaysInterruptedNotChecksum()
        {
            Rig r = Available();
            // The server promised the whole file and the connection ended after half of it.
            r.Web.Answers[AssetUrl] = () => new WebAnswer { Status = 200, Length = SetupBytes.Length, Body = new MemoryStream(SetupBytes, 0, SetupBytes.Length / 2) };
            r.U.Download();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Failed, v.Phase);
            Assert.Equal(Updater.Interrupted, v.Problem);
            Assert.DoesNotContain("checksum", v.Problem);
            Assert.Empty(r.Files.Files);
        }

        private sealed class BrokenStream : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) { throw new IOException("the connection was reset"); }
        }

        [Fact]
        public void AFailedConnectionIsSaidInPlainWords()
        {
            Rig r = Available();
            r.Web.Answers[AssetUrl] = () => new WebAnswer { Status = 200, Length = SetupBytes.Length, Body = new BrokenStream() };
            r.U.Download();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Failed, v.Phase);
            Assert.Equal("Update failed: " + Updater.Interrupted, UpdateText.Line(v));
            Assert.DoesNotContain("Exception", v.Problem);
            Assert.Contains(r.Log, l => l.Contains("IOException"));   // the technical name is in the log
        }

        [Fact]
        public void DismissOnAFailedUpdateHidesItForThisSessionOnly()
        {
            Rig r = Available();
            r.Web.Ok(AssetUrl, Encoding.ASCII.GetBytes("something else"));
            r.U.Download();
            Assert.Equal(UpdatePhase.Failed, r.U.View().Phase);
            r.U.Dismiss();
            Assert.False(r.U.View().Shown);
            Assert.Equal("", r.Store.Dismissed);          // nothing saved: it is offered again next time
            r.U.Check();                                   // a second look in the same session does not bring it back
            Assert.False(r.U.View().Shown);

            var next = new Rig();                          // the game starts again with the same saved settings
            next.Store.Dismissed = r.Store.Dismissed;
            next.Web.Ok(Updater.LatestUrl, Latest());
            next.U.Begin();
            Assert.Equal(UpdatePhase.Available, next.U.View().Phase);
        }

        [Fact]
        public void FileChangedAfterCheckIsNotRun()
        {
            Rig r = Available();
            r.Web.Ok(AssetUrl, SetupBytes);
            r.U.Download();
            r.Files.Files[Path.Combine("T", "DD2-Couch-Co-op-Plus-1.0.1-Setup.exe")] = Encoding.ASCII.GetBytes("tampered");
            Assert.False(r.U.InstallOnQuit(@"C:\G"));
            Assert.Empty(r.Starter.Started);
        }

        [Fact]
        public void NoDigestRefuses()
        {
            Rig r = Available(Latest(digest: ""));
            r.U.Download();
            UpdateView v = r.U.View();
            Assert.Equal(UpdatePhase.Failed, v.Phase);
            Assert.Contains("no checksum", v.Problem);
            Assert.Single(r.Web.Asked); // nothing downloaded
        }

        [Fact]
        public void RedirectOffGitHubIsRefused()
        {
            Rig r = Available();
            r.Web.Moved(AssetUrl, "https://evil.example/setup.exe");
            r.U.Download();
            Assert.Equal(UpdatePhase.Failed, r.U.View().Phase);
            Assert.DoesNotContain("https://evil.example/setup.exe", r.Web.Asked);
        }

        [Fact]
        public void TooLargeIsRefused()
        {
            Rig r = Available();
            r.Web.Answers[AssetUrl] = () => new WebAnswer { Status = 200, Length = Updater.MaxBytes + 1, Body = new MemoryStream(SetupBytes) };
            r.U.Download();
            Assert.Contains("50 MB", r.U.View().Problem);
        }

        [Fact]
        public void CancelKeepsSetupFromRunning()
        {
            Rig r = Available();
            r.Web.Ok(AssetUrl, SetupBytes);
            r.U.Download();
            r.U.Cancel();
            Assert.Equal(UpdatePhase.Available, r.U.View().Phase);
            Assert.False(r.U.InstallOnQuit(@"C:\G"));
            Assert.Empty(r.Starter.Started);
        }

        [Fact]
        public void DismissHoldsUntilANewerVersion()
        {
            Rig r = Available();
            r.U.Dismiss();
            Assert.Equal("1.0.1", r.Store.Dismissed);
            Assert.False(r.U.View().Shown);

            var again = new Rig { };
            again.Store.Dismissed = "1.0.1";
            again.Web.Ok(Updater.LatestUrl, Latest());
            again.U.Begin();
            Assert.False(again.U.View().Shown);

            var newer = new Rig();
            newer.Store.Dismissed = "1.0.1";
            newer.Web.Ok(Updater.LatestUrl, Latest(tag: "v1.0.2").Replace("1.0.1-Setup", "1.0.2-Setup"));
            newer.U.Begin();
            Assert.Equal(UpdatePhase.Available, newer.U.View().Phase);
        }

        [Fact]
        public void UpdatedToShowsOnce()
        {
            var r = new Rig("1.0.1");
            r.Store.CheckOn = false;
            r.Store.LastRun = "1.0.0";
            r.Files.Files["T/old-Setup.exe"] = new byte[1];
            r.U.Begin();
            Assert.Equal("Updated to 1.0.1", UpdateText.Line(r.U.View()));
            Assert.Equal("1.0.1", r.Store.LastRun);
            Assert.Empty(r.Files.Files); // the old download is cleared
            r.U.Dismiss();
            Assert.False(r.U.View().Shown);

            var next = new Rig("1.0.1");
            next.Store.CheckOn = false;
            next.Store.LastRun = "1.0.1";
            next.U.Begin();
            Assert.False(next.U.View().Shown);

            var first = new Rig("1.0.1"); // a first install says nothing
            first.Store.CheckOn = false;
            first.U.Begin();
            Assert.False(first.U.View().Shown);
        }

        [Fact]
        public void UpToDateSaysNothing()
        {
            var r = new Rig("1.0.1");
            r.Web.Ok(Updater.LatestUrl, Latest());
            r.U.Begin();
            Assert.False(r.U.View().Shown);
        }
    }
}
