using System.Collections.Concurrent;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Icons
{
    /// <summary>All the co-op hub needs to know about icons. No Unity, no game types.</summary>
    public interface IIconIndex
    {
        /// <summary>Key form: "skill/&lt;name&gt;", "hero/&lt;name&gt;", "enemy/&lt;name&gt;" (see <see cref="IconStore.Key"/>).</summary>
        bool Has(string key);
        /// <summary>Goes up by one each time an icon is stored. Never goes down.</summary>
        int Revision { get; }
    }

    /// <summary>
    /// In-memory PNG bytes made at run time from the running game's own loaded art.
    /// Nothing here is ever written to disk. Thread-safe: the Unity main thread stores,
    /// network threads read. No Unity types.
    /// </summary>
    public sealed class IconStore : IIconIndex
    {
        public const int MaxEntries = 400;
        public const int MaxEntryBytes = 256 * 1024;
        public const long MaxTotalBytes = 24L * 1024 * 1024;
        public const int MaxNameLength = 64;
        public const string UrlPrefix = "/icon/";

        public const string Skill = "skill";
        public const string Hero = "hero";
        public const string Enemy = "enemy";

        private readonly ConcurrentDictionary<string, byte[]> _icons = new ConcurrentDictionary<string, byte[]>();
        private readonly object _putGate = new object();
        private long _totalBytes;
        private int _revision;

        public int Revision { get { return Volatile.Read(ref _revision); } }
        public int Count { get { return _icons.Count; } }
        public long TotalBytes { get { return Interlocked.Read(ref _totalBytes); } }

        public bool Has(string key) { return key != null && _icons.ContainsKey(key); }

        public bool TryGet(string key, out byte[] png)
        {
            png = null;
            return key != null && _icons.TryGetValue(key, out png);
        }

        /// <summary>
        /// Stores an icon. The first icon stored for a key stays (browsers cache the address).
        /// Returns false, with the reason, when the key or bytes are unusable or a cap is reached.
        /// </summary>
        public bool Put(string key, byte[] png, out string refusal)
        {
            refusal = null;
            if (!IsKey(key)) { refusal = "bad key"; return false; }
            if (png == null || png.Length == 0) { refusal = "no bytes"; return false; }
            if (png.Length > MaxEntryBytes) { refusal = "image is " + png.Length + " bytes (limit " + MaxEntryBytes + ")"; return false; }
            lock (_putGate)
            {
                if (_icons.ContainsKey(key)) { refusal = "already stored"; return false; }
                if (_icons.Count >= MaxEntries) { refusal = "store is full (" + MaxEntries + " icons)"; return false; }
                if (_totalBytes + png.Length > MaxTotalBytes) { refusal = "store is full (" + MaxTotalBytes + " bytes)"; return false; }
                _icons[key] = png;
                Interlocked.Add(ref _totalBytes, png.Length);
                Interlocked.Increment(ref _revision);
                return true;
            }
        }

        public bool Put(string key, byte[] png)
        {
            string refusal;
            return Put(key, png, out refusal);
        }

        // ------------------------------------------------------------ names, keys, addresses

        /// <summary>True for exactly ^[a-z0-9_]{1,64}$.</summary>
        public static bool IsName(string s)
        {
            if (s == null || s.Length == 0 || s.Length > MaxNameLength) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
            }
            return true;
        }

        /// <summary>
        /// Turns a game id into a name that passes <see cref="IsName"/>: ASCII letters are lowercased,
        /// anything else outside a-z 0-9 _ becomes '_'. Null when the id is empty or too long.
        /// </summary>
        public static string SafeName(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxNameLength) return null;
            char[] buf = null;
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                char r = c >= 'A' && c <= 'Z' ? (char)(c + 32)
                       : (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' ? c : '_';
                if (r == c) continue;
                if (buf == null) buf = id.ToCharArray();
                buf[i] = r;
            }
            return buf == null ? id : new string(buf);
        }

        /// <summary>"skill/hwm_wicked_slice". Null when the id cannot be made into a name.</summary>
        public static string Key(string kind, string id)
        {
            string name = SafeName(id);
            return name == null || !IsName(kind) ? null : kind + "/" + name;
        }

        public static bool IsKey(string key)
        {
            if (key == null) return false;
            int slash = key.IndexOf('/');
            return slash > 0 && IsName(key.Substring(0, slash)) && IsName(key.Substring(slash + 1));
        }

        /// <summary>"/icon/skill/hwm_wicked_slice.png" for key "skill/hwm_wicked_slice".</summary>
        public static string Url(string key) { return UrlPrefix + key + ".png"; }

        /// <summary>The reverse of <see cref="Url"/>. Null unless the path is exactly /icon/&lt;name&gt;/&lt;name&gt;.png.</summary>
        public static string KeyFromPath(string path)
        {
            if (path == null || !path.StartsWith(UrlPrefix, System.StringComparison.Ordinal) ||
                !path.EndsWith(".png", System.StringComparison.Ordinal)) return null;
            string key = path.Substring(UrlPrefix.Length, path.Length - UrlPrefix.Length - 4);
            return IsKey(key) ? key : null;
        }
    }
}
