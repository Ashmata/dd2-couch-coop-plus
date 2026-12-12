using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Dd2CouchCoopPlus.Plugin.Coop.Update
{
    // The update check (docs/host-panel.md, "Updates"). Game-free: the network, the files, starting Setup and the
    // saved settings all come in through the small interfaces below, so tests/Bridge runs every rule without the game.

    /// <summary>One answer to one request; redirects are not followed here (the updater checks each hop itself).</summary>
    public sealed class WebAnswer : IDisposable
    {
        public int Status;
        public string Location;
        public long Length = -1;
        public Stream Body;
        public Action OnDispose;
        public void Dispose()
        {
            try { if (Body != null) Body.Dispose(); } catch { }
            try { if (OnDispose != null) OnDispose(); } catch { }
        }
    }

    public interface IUpdateWeb { WebAnswer Get(string url, int timeoutMs); }

    public interface IUpdateFiles
    {
        /// <summary>The mod's own temp folder; made on demand.</summary>
        string Folder { get; }
        Stream Create(string path);
        Stream OpenRead(string path);
        bool Exists(string path);
        void Move(string from, string to);
        void Delete(string path);
        IEnumerable<string> List();
    }

    public interface IUpdateStarter { bool Start(string exe, string args, string workDir); }

    /// <summary>The three saved settings ("Updates" in the mod's settings file).</summary>
    public interface IUpdateStore
    {
        bool CheckOn { get; set; }
        string Dismissed { get; set; }
        string LastRun { get; set; }
    }

    public enum UpdatePhase { Idle, Checking, Available, Downloading, Ready, Failed }

    /// <summary>What the F8 panel shows; a copy, safe to read on the main thread.</summary>
    public sealed class UpdateView
    {
        public UpdatePhase Phase;
        public string Version, Notes, Problem;
        /// <summary>0..100 while downloading; -1 = size unknown.</summary>
        public int Percent = -1;
        /// <summary>"Updated to 1.0.1" once after an update; null otherwise.</summary>
        public string UpdatedTo;
        public bool CheckOn;
        /// <summary>The update line is shown at all.</summary>
        public bool Shown { get { return UpdatedTo != null || Phase == UpdatePhase.Available || Phase == UpdatePhase.Downloading || Phase == UpdatePhase.Ready || Phase == UpdatePhase.Failed; } }
    }

    /// <summary>Major.minor.patch with an optional pre-release part; build metadata is ignored.</summary>
    public sealed class SemVer : IComparable<SemVer>
    {
        public int Major, Minor, Patch;
        public string Pre = "";
        private static readonly Regex Shape = new Regex(@"^[vV]?(\d{1,6})\.(\d{1,6})\.(\d{1,6})(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?$");

        public static SemVer Parse(string s)
        {
            if (s == null) return null;
            Match m = Shape.Match(s.Trim());
            if (!m.Success) return null;
            return new SemVer
            {
                Major = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                Minor = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                Patch = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                Pre = m.Groups[4].Success ? m.Groups[4].Value : ""
            };
        }

        public int CompareTo(SemVer o)
        {
            if (o == null) return 1;
            int c = Major.CompareTo(o.Major);
            if (c == 0) c = Minor.CompareTo(o.Minor);
            if (c == 0) c = Patch.CompareTo(o.Patch);
            if (c != 0) return c;
            if (Pre == o.Pre) return 0;
            if (Pre.Length == 0) return 1;   // a release is newer than its own pre-releases
            if (o.Pre.Length == 0) return -1;
            return string.CompareOrdinal(Pre, o.Pre);
        }

        /// <summary>True when b is newer than a (both must parse).</summary>
        public static bool Newer(string a, string b)
        {
            SemVer x = Parse(a), y = Parse(b);
            return x != null && y != null && y.CompareTo(x) > 0;
        }

        public override string ToString() { return Major + "." + Minor + "." + Patch + (Pre.Length > 0 ? "-" + Pre : ""); }
    }

    public sealed class ReleaseAsset { public string Name, Url, Digest; public long Size; }

    public sealed class ReleaseInfo
    {
        public string Tag, Body;
        public bool Draft, Prerelease;
        public SemVer Version;
        public readonly List<ReleaseAsset> Assets = new List<ReleaseAsset>();

        public static string SetupName(string version) { return "DD2-Couch-Co-op-Plus-" + version + "-Setup.exe"; }

        public ReleaseAsset Setup()
        {
            if (Version == null) return null;
            string want = SetupName(Version.ToString());
            foreach (ReleaseAsset a in Assets) if (a != null && string.Equals(a.Name, want, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        /// <summary>The fields of GitHub's releases/latest answer that matter; null when it is not that.</summary>
        public static ReleaseInfo Parse(string json)
        {
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) return null;
            var r = new ReleaseInfo
            {
                Tag = root.TryGetValue("tag_name", out object tag) ? tag as string : null,
                Body = root.TryGetValue("body", out object body) ? body as string : null,
                Draft = root.TryGetValue("draft", out object draft) && draft is bool d && d,
                Prerelease = root.TryGetValue("prerelease", out object pre) && pre is bool p && p,
            };
            if (r.Tag == null) return null;
            r.Version = SemVer.Parse(r.Tag);
            if (root.TryGetValue("assets", out object list) && list is List<object> assets)
                foreach (object o in assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    r.Assets.Add(new ReleaseAsset
                    {
                        Name = a.TryGetValue("name", out object n) ? n as string : null,
                        Url = a.TryGetValue("browser_download_url", out object u) ? u as string : null,
                        Digest = a.TryGetValue("digest", out object g) ? g as string : null,
                        Size = a.TryGetValue("size", out object s) && s is double z ? (long)z : -1
                    });
                }
            return r;
        }
    }

    /// <summary>
    /// Checks GitHub once, downloads the Setup program when asked, checks its SHA-256 and starts it as the game closes.
    /// Every step logs one line; nothing retries by itself.
    /// </summary>
    public sealed class Updater
    {
        /// <summary>The one address the check reads.</summary>
        public const string LatestUrl = "https://api.github.com/repos/Ashmata/dd2-couch-coop-plus/releases/latest";
        public const long MaxBytes = 50L * 1024 * 1024;
        public const int MaxJsonBytes = 1024 * 1024, NotesCap = 2000, TimeoutMs = 8000, MaxHops = 5;
        public static readonly string[] Hosts = { "api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

        private readonly string _current;
        private readonly IUpdateWeb _web;
        private readonly IUpdateFiles _files;
        private readonly IUpdateStarter _starter;
        private readonly IUpdateStore _store;
        private readonly Action<string> _log;
        private readonly Action<Action> _background;
        private readonly object _gate = new object();

        private UpdatePhase _phase;
        private ReleaseInfo _release;
        private string _notes, _problem, _updatedTo, _ready, _readyHash;
        private int _percent = -1;
        private bool _checked;
        private volatile bool _cancel;
        private int _gen;

        public Updater(string current, IUpdateWeb web, IUpdateFiles files, IUpdateStarter starter, IUpdateStore store, Action<string> log, Action<Action> background)
        {
            _current = current; _web = web; _files = files; _starter = starter; _store = store;
            _log = log ?? (_ => { });
            _background = background ?? (a => a());
        }

        private void Log(string s) { try { _log("[Dd2CouchCoopPlus][update] " + s); } catch { } }

        /// <summary>At game start: the "updated to" notice, old downloads cleared, and the one check (if switched on).</summary>
        public void Begin()
        {
            string last = _store.LastRun;
            if (!string.IsNullOrEmpty(last) && SemVer.Newer(last, _current)) { _updatedTo = _current; Log("updated from " + last + " to " + _current); }
            if (last != _current) _store.LastRun = _current;
            ClearOld();
            if (_store.CheckOn) Check();
            else Log("checking for updates is off; nothing asked");
        }

        private void ClearOld()
        {
            try
            {
                foreach (string f in _files.List())
                    if (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) _files.Delete(f);
            }
            catch (Exception e) { Log("old downloads not cleared: " + e.GetType().Name); }
        }

        /// <summary>One check per game session, in the background. Does nothing when switched off.</summary>
        public void Check()
        {
            lock (_gate)
            {
                if (_checked || !_store.CheckOn) return;
                _checked = true;
                _phase = UpdatePhase.Checking;
            }
            _background(CheckNow);
        }

        private void CheckNow()
        {
            try
            {
                string url;
                string json = Fetch(LatestUrl, out url);
                if (json == null) { Idle(); return; }
                ReleaseInfo r = ReleaseInfo.Parse(json);
                if (r == null || r.Version == null) { Log("the answer was not a release; ignored"); Idle(); return; }
                if (r.Draft || r.Prerelease || r.Version.Pre.Length > 0) { Log("latest is a draft or pre-release (" + r.Tag + "); ignored"); Idle(); return; }
                if (!SemVer.Newer(_current, r.Version.ToString())) { Log("up to date (" + _current + ", latest " + r.Version + ")"); Idle(); return; }
                lock (_gate)
                {
                    _release = r;
                    _notes = PlainNotes(r.Body);
                    bool dismissed = _store.Dismissed == r.Version.ToString() || _hiddenNow == r.Version.ToString();
                    if (_phase == UpdatePhase.Checking) _phase = dismissed ? UpdatePhase.Idle : UpdatePhase.Available;
                    Log("version " + r.Version + " is out" + (dismissed ? " (dismissed earlier; not shown)" : ""));
                }
            }
            catch (Exception e) { Log("check failed: " + e.GetType().Name + " " + e.Message); Idle(); }
        }

        private void Idle() { lock (_gate) if (_phase == UpdatePhase.Checking) _phase = UpdatePhase.Idle; }

        /// <summary>The address may be used: https, and one of GitHub's own hosts.</summary>
        public static bool Allowed(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https" || !u.IsDefaultPort || u.UserInfo.Length > 0) return false;
            foreach (string h in Hosts) if (string.Equals(u.Host, h, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>GET with the redirects followed by hand: every hop must pass <see cref="Allowed"/>. Null (logged) on any failure.</summary>
        private WebAnswer Open(string url, out string problem)
        {
            problem = null;
            for (int hop = 0; hop <= MaxHops; hop++)
            {
                if (!Allowed(url)) { problem = "the download went to a host that is not GitHub (" + HostOf(url) + ")"; return null; }
                WebAnswer a = _web.Get(url, TimeoutMs);
                if (a == null) { problem = "no answer"; return null; }
                if (a.Status >= 300 && a.Status < 400 && a.Status != 304)
                {
                    a.Dispose();
                    if (string.IsNullOrEmpty(a.Location)) { problem = "a redirect without an address"; return null; }
                    Uri next;
                    if (!Uri.TryCreate(new Uri(url), a.Location, out next)) { problem = "a bad redirect"; return null; }
                    url = next.AbsoluteUri;
                    continue;
                }
                if (a.Status != 200) { a.Dispose(); problem = a.Status == 404 ? "404" : "HTTP " + a.Status; return null; }
                return a;
            }
            problem = "too many redirects";
            return null;
        }

        private static string HostOf(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Host : "?"; }

        private string Fetch(string url, out string final)
        {
            final = url;
            string problem;
            using (WebAnswer a = Open(url, out problem))
            {
                if (a == null)
                {
                    Log(problem == "404" ? "no public release found (404); the repository may still be private" : "check failed: " + problem);
                    return null;
                }
                if (a.Length > MaxJsonBytes) { Log("check failed: answer too large"); return null; }
                var buf = new MemoryStream();
                var chunk = new byte[16384];
                int n;
                while ((n = a.Body.Read(chunk, 0, chunk.Length)) > 0)
                {
                    buf.Write(chunk, 0, n);
                    if (buf.Length > MaxJsonBytes) { Log("check failed: answer too large"); return null; }
                }
                return Encoding.UTF8.GetString(buf.ToArray());
            }
        }

        // ------------------------------------------------------------ the host's buttons

        /// <summary>"Update when I close the game": download and check the Setup program in the background.</summary>
        public void Download()
        {
            ReleaseInfo r;
            int gen;
            lock (_gate)
            {
                if (!_store.CheckOn || _release == null || !(_phase == UpdatePhase.Available || _phase == UpdatePhase.Failed)) return;
                r = _release;
                ReleaseAsset asset = r.Setup();
                string bad = asset == null ? "this release has no Setup program for Windows"
                    : asset.Size > MaxBytes ? "the Setup program is larger than 50 MB"
                    : HexDigest(asset.Digest) == null ? "GitHub publishes no checksum for this Setup program, so it is not downloaded"
                    : null;
                if (bad != null) { Fail(bad); return; }
                _phase = UpdatePhase.Downloading;
                _percent = 0;
                _problem = null;
                _cancel = false;
                gen = ++_gen;
            }
            _background(() => DownloadNow(r, gen));
        }

        /// <summary>What the panel says when a download stopped part way or the connection failed.</summary>
        public const string Interrupted = "the download was interrupted. Check the internet connection and try again";
        private string _hiddenNow; // a version whose failed update was dismissed: hidden for this session only, never saved

        private void Fail(string why)
        {
            _phase = UpdatePhase.Failed;
            _problem = why;
            Log("update failed: " + why);
        }

        private void DownloadNow(ReleaseInfo r, int gen)
        {
            ReleaseAsset asset = r.Setup();
            string want = HexDigest(asset.Digest);
            string final = Path.Combine(_files.Folder, asset.Name), part = final + ".part";
            string problem = null;
            try
            {
                Log("downloading " + asset.Name);
                using (WebAnswer a = Open(asset.Url, out problem))
                {
                    if (a == null) { Done(gen, null, null, problem == "404" ? "the download was not found (404)" : problem); return; }
                    if (a.Length > MaxBytes) { Done(gen, null, null, "the download is larger than 50 MB"); return; }
                    long total = a.Length > 0 ? a.Length : asset.Size, got = 0;
                    using (var sha = SHA256.Create())
                    using (Stream file = _files.Create(part))
                    {
                        var chunk = new byte[65536];
                        int n;
                        while ((n = a.Body.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            if (_cancel || gen != _gen) { file.Dispose(); SafeDelete(part); Log("download cancelled"); return; }
                            got += n;
                            if (got > MaxBytes) { file.Dispose(); SafeDelete(part); Done(gen, null, null, "the download is larger than 50 MB"); return; }
                            sha.TransformBlock(chunk, 0, n, null, 0);
                            file.Write(chunk, 0, n);
                            if (total > 0) lock (_gate) if (gen == _gen) _percent = (int)Math.Min(100, got * 100 / total);
                        }
                        // The connection ended before the whole file came: say so, not "checksum" (which sounds like tampering).
                        if (total > 0 && got < total) { file.Dispose(); SafeDelete(part); Done(gen, null, null, Interrupted); return; }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        string hash = Hex(sha.Hash);
                        if (hash != want) { file.Dispose(); SafeDelete(part); Done(gen, null, null, "the download did not match its published checksum; it was thrown away"); return; }
                    }
                    SafeDelete(final);
                    _files.Move(part, final);
                    Done(gen, final, want, null);
                }
            }
            catch (Exception e)
            {
                SafeDelete(part);
                // The panel gets plain words; the technical name goes to the log.
                Done(gen, null, null, Interrupted);
                Log("download error: " + e.GetType().Name + " " + e.Message);
            }
        }

        private void Done(int gen, string path, string hash, string problem)
        {
            lock (_gate)
            {
                if (gen != _gen || _phase != UpdatePhase.Downloading) return;
                if (problem != null) { Fail(problem); return; }
                _ready = path;
                _readyHash = hash;
                _phase = UpdatePhase.Ready;
                Log("ready: " + Path.GetFileName(path) + " checked (SHA-256 matches); it installs when the game closes");
            }
        }

        private void SafeDelete(string path) { try { if (_files.Exists(path)) _files.Delete(path); } catch { } }

        /// <summary>Cancel: stops a download, or keeps a ready Setup from running at quit.</summary>
        public void Cancel()
        {
            lock (_gate)
            {
                if (_phase != UpdatePhase.Downloading && _phase != UpdatePhase.Ready && _phase != UpdatePhase.Failed) return;
                _cancel = true;
                _gen++;
                if (_phase == UpdatePhase.Ready) SafeDelete(_ready);
                _ready = _readyHash = null;
                _problem = null;
                _phase = _release == null ? UpdatePhase.Idle : UpdatePhase.Available;
                Log("update cancelled");
            }
        }

        /// <summary>
        /// Hides this version's line until a newer one comes out; also hides "Updated to". On a FAILED update it hides
        /// the line for this session only: the update is offered again the next time the game starts.
        /// </summary>
        public void Dismiss()
        {
            lock (_gate)
            {
                _updatedTo = null;
                if (_release == null || _phase == UpdatePhase.Downloading || _phase == UpdatePhase.Ready) return;
                if (_phase == UpdatePhase.Failed)
                {
                    _hiddenNow = _release.Version.ToString();
                    _problem = null;
                    _phase = UpdatePhase.Idle;
                    Log("failed update of version " + _release.Version + " hidden until the game starts again");
                    return;
                }
                _store.Dismissed = _release.Version.ToString();
                _phase = UpdatePhase.Idle;
                Log("version " + _release.Version + " dismissed");
            }
        }

        public void SetCheckOn(bool on)
        {
            if (_store.CheckOn == on) return;
            _store.CheckOn = on;
            Log(on ? "checking for updates switched on" : "checking for updates switched off");
            if (on) { Check(); return; }
            lock (_gate)
            {
                _cancel = true;
                _gen++;
                _ready = _readyHash = null;
                _phase = UpdatePhase.Idle;
            }
        }

        public UpdateView View()
        {
            lock (_gate)
            {
                return new UpdateView
                {
                    Phase = _phase,
                    Version = _release == null ? null : _release.Version.ToString(),
                    Notes = _notes,
                    Problem = _problem,
                    Percent = _percent,
                    UpdatedTo = _updatedTo,
                    CheckOn = _store.CheckOn
                };
            }
        }

        /// <summary>
        /// As the game quits: start the checked Setup silently, into the game folder. Setup waits until the game is gone
        /// (its /WAITGAME switch). The file is hashed again first; anything that does not match is never run.
        /// </summary>
        public bool InstallOnQuit(string gameDir)
        {
            string path, hash;
            lock (_gate)
            {
                if (_phase != UpdatePhase.Ready || !_store.CheckOn) return false;
                path = _ready; hash = _readyHash;
                _phase = UpdatePhase.Idle; // once only
            }
            try
            {
                if (path == null || hash == null || !_files.Exists(path)) { Log("not installed: the Setup program is gone"); return false; }
                string now;
                using (Stream s = _files.OpenRead(path))
                using (var sha = SHA256.Create()) now = Hex(sha.ComputeHash(s));
                if (now != hash) { Log("not installed: the Setup program changed after it was checked"); SafeDelete(path); return false; }
                string dir = (gameDir ?? "").TrimEnd('\\', '/');
                if (dir.Length == 0 || dir.IndexOf('"') >= 0) { Log("not installed: no game folder"); return false; }
                string args = SetupArgs(dir, Path.Combine(_files.Folder, "setup.log"));
                bool ok = _starter.Start(path, args, _files.Folder);
                Log(ok ? "Setup started; it installs once the game has closed" : "Setup could not be started");
                return ok;
            }
            catch (Exception e) { Log("not installed: " + e.GetType().Name + " " + e.Message); return false; }
        }

        public static string SetupArgs(string gameDir, string logFile)
        {
            return "/SILENT /SUPPRESSMSGBOXES /NORESTART /WAITGAME=1 /DIR=\"" + gameDir + "\" /LOG=\"" + logFile + "\"";
        }

        // ------------------------------------------------------------ small helpers

        /// <summary>"sha256:ABC…" to 64 lower-case hex letters; null when it is anything else.</summary>
        public static string HexDigest(string digest)
        {
            if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
            string h = digest.Substring(7).Trim().ToLowerInvariant();
            if (h.Length != 64) return null;
            foreach (char c in h) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return null;
            return h;
        }

        public static string Hex(byte[] b)
        {
            var s = new StringBuilder(b.Length * 2);
            foreach (byte x in b) s.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return s.ToString();
        }

        private static readonly Regex Image = new Regex(@"!\[[^\]]*\]\([^)]*\)"), Link = new Regex(@"\[([^\]]*)\]\([^)]*\)"), Tag = new Regex(@"<[^>]*>"),
            Heading = new Regex(@"^\s{0,3}#{1,6}\s*"), Bullet = new Regex(@"^(\s*)[-*+]\s+"), Marks = new Regex(@"(\*\*|__|`+|~~)"), Blank = new Regex(@"\n{3,}");

        /// <summary>Release notes as plain text: no markdown, no HTML, no link targets, at most <see cref="NotesCap"/> letters.</summary>
        public static string PlainNotes(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return "";
            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var sb = new StringBuilder();
            foreach (string raw in lines)
            {
                string l = Image.Replace(raw, "");
                l = Link.Replace(l, "$1");
                l = Tag.Replace(l, "");
                l = Heading.Replace(l, "");
                l = Bullet.Replace(l, "$1• ");
                l = Marks.Replace(l, "");
                sb.Append(l.TrimEnd()).Append('\n');
            }
            string s = Blank.Replace(sb.ToString(), "\n\n").Trim();
            var clean = new StringBuilder(s.Length);
            foreach (char c in s) if (c == '\n' || !char.IsControl(c)) clean.Append(c);
            s = clean.ToString();
            return s.Length > NotesCap ? s.Substring(0, NotesCap).TrimEnd() + "…" : s;
        }
    }

    /// <summary>A small JSON reader (objects, arrays, strings, numbers as double, true/false/null). Null on bad input.</summary>
    public static class Json
    {
        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            try
            {
                object v = Value(s, ref i, 0);
                Space(s, ref i);
                return i == s.Length ? v : null;
            }
            catch (FormatException) { return null; }
            catch (ArgumentOutOfRangeException) { return null; }
            catch (IndexOutOfRangeException) { return null; }
        }

        private static void Space(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        private static object Value(string s, ref int i, int depth)
        {
            if (depth > 32) throw new FormatException();
            Space(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var o = new Dictionary<string, object>();
                i++; Space(s, ref i);
                if (s[i] == '}') { i++; return o; }
                while (true)
                {
                    Space(s, ref i);
                    if (s[i] != '"') throw new FormatException();
                    string k = Str(s, ref i);
                    Space(s, ref i);
                    if (s[i++] != ':') throw new FormatException();
                    o[k] = Value(s, ref i, depth + 1);
                    Space(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return o; }
                    throw new FormatException();
                }
            }
            if (c == '[')
            {
                var a = new List<object>();
                i++; Space(s, ref i);
                if (s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i, depth + 1));
                    Space(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return a; }
                    throw new FormatException();
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double d;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw new FormatException();
            return d;
        }

        private static string Str(string s, ref int i)
        {
            i++; // the opening quote
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)); i += 4; break;
                    default: throw new FormatException();
                }
            }
        }
    }
}
