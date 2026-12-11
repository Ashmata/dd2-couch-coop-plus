using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Dd2CouchCoopPlus.Plugin.Crypto
{
    /// <summary>
    /// The short code a guest can type instead of scanning (docs/typed-code.md): 8 characters, the first four chosen by
    /// the relay to find the room, the last four made here and never sent anywhere. Also the fixed CPace inputs and the
    /// two ends of one code run. Same rules as Dd2Code in Web/page-parts/typedcode.js.
    /// </summary>
    public static class TypedCode
    {
        /// <summary>32 characters, none of 0 O 1 I.</summary>
        public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        public const int Length = 8, HalfLength = 4;
        public static readonly byte[] GuestData = Encoding.ASCII.GetBytes("dd2 guest"), HostData = Encoding.ASCII.GetBytes("dd2 host");
        private static readonly byte[] CiLabel = Encoding.ASCII.GetBytes("dd2-typed-code-v1"), KeyLabel = Encoding.ASCII.GetBytes("dd2-typed-code-key");

        /// <summary>"k7mp 3qxd" or "K7MP-3QXD" to "K7MP3QXD"; null when it is not 8 characters of the alphabet.</summary>
        public static string Normalise(string text)
        {
            if (text == null || text.Length > 40) return null;
            var sb = new StringBuilder(Length);
            foreach (char ch in text)
            {
                if (ch == ' ' || ch == '-' || ch == '\t') continue;
                char c = ch >= 'a' && ch <= 'z' ? (char)(ch - 32) : ch;
                if (Alphabet.IndexOf(c) < 0 || sb.Length == Length) return null;
                sb.Append(c);
            }
            return sb.Length == Length ? sb.ToString() : null;
        }

        public static string Display(string code) { return code == null || code.Length != Length ? code : code.Substring(0, HalfLength) + "-" + code.Substring(HalfLength); }

        public static bool IsHalf(string text)
        {
            if (text == null || text.Length != HalfLength) return false;
            foreach (char c in text) if (Alphabet.IndexOf(c) < 0) return false;
            return true;
        }

        /// <summary>Four random characters (32 symbols, so 5 random bits each, no bias).</summary>
        public static string NewHalf()
        {
            var b = new byte[HalfLength];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            var sb = new StringBuilder(HalfLength);
            foreach (byte x in b) sb.Append(Alphabet[x & 31]);
            return sb.ToString();
        }

        /// <summary>CPace's CI: binds a run to this relay room.</summary>
        public static byte[] ChannelId(string room) { return CPace.LvCat(CiLabel, Encoding.ASCII.GetBytes(room ?? "")); }

        /// <summary>The 32-byte key for the sealed frames of a code run: SHA-512(lv_cat("dd2-typed-code-key", ISK)), first half.</summary>
        public static byte[] ChannelKey(byte[] isk)
        {
            byte[] h = CPace.Sha512(CPace.LvCat(KeyLabel, isk));
            var k = new byte[32];
            Buffer.BlockCopy(h, 0, k, 0, 32);
            return k;
        }

        internal static readonly Regex YaMessage = new Regex("^\\{\"type\":\"ya\",\"ya\":\"([A-Za-z0-9_-]{43})\"\\}\\z", RegexOptions.CultureInvariant);
        internal static readonly Regex HelloMessage = new Regex("^\\{\"type\":\"code\",\"v\":1,\"sid\":\"([A-Za-z0-9_-]{22})\"\\}\\z", RegexOptions.CultureInvariant);
        internal static readonly Regex YbMessage = new Regex("^\\{\"type\":\"yb\",\"yb\":\"([A-Za-z0-9_-]{43})\",\"box\":\"([A-Za-z0-9_-]{1,400})\"\\}\\z", RegexOptions.CultureInvariant);
        internal static readonly Regex LinkMessage = new Regex("^\\{\"k\":\"([A-Za-z0-9_-]{43})\"\\}\\z", RegexOptions.CultureInvariant);
        internal const string Confirmation = "{\"type\":\"ok\"}";

        internal static byte[] Decode(string b64u, int length)
        {
            byte[] b;
            return b64u != null && Base64Url.TryDecode(b64u, out b) && b.Length == length ? b : null;
        }
    }

    /// <summary>
    /// The game's end of one code run (CPace responder). Messages, in order: <see cref="Hello"/> out, the guest's Ya in,
    /// <see cref="Answer"/> out (Yb and the sealed link key), the guest's sealed confirmation in (<see cref="Confirm"/>).
    /// One object per run; not thread-safe.
    /// </summary>
    public sealed class CodeHostRun
    {
        private readonly byte[] _prs, _ci, _sid, _scalar;
        private SealedChannel _channel;

        public CodeHostRun(string code, string room) : this(code, room, SealedChannel.NewKey(), null) { }

        /// <summary>For tests: fixed scalar and session id.</summary>
        internal CodeHostRun(string code, string room, byte[] scalar, byte[] sid)
        {
            if (TypedCode.Normalise(code) != code) throw new ArgumentException("not a code", "code");
            _prs = Encoding.ASCII.GetBytes(code);
            _ci = TypedCode.ChannelId(room);
            _scalar = scalar;
            if (sid == null)
            {
                sid = new byte[16];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(sid);
            }
            _sid = sid;
        }

        public string Hello() { return "{\"type\":\"code\",\"v\":1,\"sid\":\"" + Base64Url.Encode(_sid) + "\"}"; }

        /// <summary>The reply to the guest's first message, carrying the link key sealed under the run's key; null = bad message (close).</summary>
        public string Answer(string guestMessage, string linkKeyText)
        {
            if (_channel != null || guestMessage == null || linkKeyText == null) return null;
            Match m = TypedCode.YaMessage.Match(guestMessage);
            byte[] ya = m.Success ? TypedCode.Decode(m.Groups[1].Value, 32) : null;
            if (ya == null) return null;
            byte[] g = CPace.Generator(_prs, _ci, _sid);
            byte[] yb = CPace.Share(_scalar, g);
            byte[] k = CPace.SecretPoint(_scalar, ya);
            if (k == null) return null; // a low-order point: abort
            byte[] isk = CPace.Isk(_sid, k, ya, TypedCode.GuestData, yb, TypedCode.HostData);
            _channel = SealedChannel.ForServer(TypedCode.ChannelKey(isk));
            Array.Clear(isk, 0, isk.Length);
            Array.Clear(k, 0, k.Length);
            return "{\"type\":\"yb\",\"yb\":\"" + Base64Url.Encode(yb) + "\",\"box\":\"" + _channel.Seal("{\"k\":\"" + linkKeyText + "\"}") + "\"}";
        }

        /// <summary>True only when the guest's confirmation opens: then the guest knew the code.</summary>
        public bool Confirm(string frame)
        {
            string text, error;
            return _channel != null && _channel.TryOpen(frame, out text, out error) && text == TypedCode.Confirmation;
        }
    }

    /// <summary>The guest's end of a code run (CPace initiator). The page does the same in JavaScript; this one is for tests.</summary>
    public sealed class CodeGuestRun
    {
        private readonly byte[] _prs, _ci, _scalar;
        private byte[] _sid, _ya;

        public CodeGuestRun(string code, string room) : this(code, room, SealedChannel.NewKey()) { }

        internal CodeGuestRun(string code, string room, byte[] scalar)
        {
            _prs = Encoding.ASCII.GetBytes(TypedCode.Normalise(code) ?? throw new ArgumentException("not a code", "code"));
            _ci = TypedCode.ChannelId(room);
            _scalar = scalar;
        }

        /// <summary>Answer to the game's hello: Ya. Null = not a hello.</summary>
        public string Start(string hello)
        {
            Match m = hello == null ? Match.Empty : TypedCode.HelloMessage.Match(hello);
            _sid = m.Success ? TypedCode.Decode(m.Groups[1].Value, 16) : null;
            if (_sid == null) return null;
            _ya = CPace.Share(_scalar, CPace.Generator(_prs, _ci, _sid));
            return "{\"type\":\"ya\",\"ya\":\"" + Base64Url.Encode(_ya) + "\"}";
        }

        /// <summary>The confirmation to send back, and the link key; null = wrong code (or a bad message).</summary>
        public string Finish(string answer, out string linkKeyText)
        {
            linkKeyText = null;
            Match m = answer == null || _ya == null ? Match.Empty : TypedCode.YbMessage.Match(answer);
            byte[] yb = m.Success ? TypedCode.Decode(m.Groups[1].Value, 32) : null;
            byte[] k = yb == null ? null : CPace.SecretPoint(_scalar, yb);
            if (k == null) return null;
            byte[] isk = CPace.Isk(_sid, k, _ya, TypedCode.GuestData, yb, TypedCode.HostData);
            var ch = SealedChannel.ForClient(TypedCode.ChannelKey(isk));
            string text, error;
            if (!ch.TryOpen(m.Groups[2].Value, out text, out error)) return null;
            Match l = TypedCode.LinkMessage.Match(text);
            if (!l.Success) return null;
            linkKeyText = l.Groups[1].Value;
            return ch.Seal(TypedCode.Confirmation);
        }
    }
}
