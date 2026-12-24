using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>Minimal JSON writer: commas are worked out from the previous character.</summary>
    public sealed class JsonOut
    {
        private readonly StringBuilder _sb = new StringBuilder(1024);

        private void Sep()
        {
            if (_sb.Length == 0) return;
            char c = _sb[_sb.Length - 1];
            if (c != '{' && c != '[' && c != ':') _sb.Append(',');
        }

        public JsonOut Key(string name) { Sep(); _sb.Append('"').Append(name).Append("\":"); return this; }
        public JsonOut Obj() { Sep(); _sb.Append('{'); return this; }
        public JsonOut EndObj() { _sb.Append('}'); return this; }
        public JsonOut Arr() { Sep(); _sb.Append('['); return this; }
        public JsonOut EndArr() { _sb.Append(']'); return this; }
        public JsonOut Val(string s) { Sep(); _sb.Append(MiniJson.Quote(s ?? "")); return this; }
        public JsonOut Val(bool b) { Sep(); _sb.Append(b ? "true" : "false"); return this; }
        public JsonOut Val(long n) { Sep(); _sb.Append(n.ToString(CultureInfo.InvariantCulture)); return this; }
        public JsonOut Val(ulong n) { Sep(); _sb.Append(n.ToString(CultureInfo.InvariantCulture)); return this; }

        public JsonOut Null() { Sep(); _sb.Append("null"); return this; }

        public JsonOut Str(string key, string v) { return Key(key).Val(v); }
        public JsonOut Bool(string key, bool v) { return Key(key).Val(v); }
        public JsonOut Num(string key, long v) { return Key(key).Val(v); }
        public JsonOut Num(string key, ulong v) { return Key(key).Val(v); }

        public override string ToString() { return _sb.ToString(); }
    }

    public static class TextClean
    {
        private static readonly Regex Tag = new Regex("<[^<>]*>", RegexOptions.CultureInvariant);
        private static readonly Regex Spaces = new Regex("\\s+", RegexOptions.CultureInvariant);

        /// <summary>Removes game markup such as &lt;color=...&gt; and &lt;sprite name="..."&gt;, collapses whitespace.</summary>
        public static string Plain(string s, string fallback = "")
        {
            if (string.IsNullOrEmpty(s)) return fallback ?? "";
            if (s.IndexOf('<') >= 0) s = Tag.Replace(s, "");
            s = Spaces.Replace(s, " ").Trim();
            return s.Length == 0 ? (fallback ?? "") : s;
        }

        /// <summary>Plain text for descriptions: markup stripped, at most <paramref name="max"/> characters.</summary>
        public static string Capped(string s, int max = 300)
        {
            s = Plain(s);
            if (s.Length <= max) return s;
            // Never cut a surrogate pair in half.
            int cut = char.IsHighSurrogate(s[max - 1]) ? max - 1 : max;
            // Nor a picture's name: half a "[token_block]" would show as odd wording.
            int open = s.LastIndexOf('[', cut - 1);
            if (open > 0 && s.IndexOf(']', open) >= cut) cut = open;
            return s.Substring(0, cut).TrimEnd();
        }

        /// <summary>In front of a description's "BLOCKED BY: ..." line, so the phone can colour it in any language of the game.</summary>
        public const string BlockedMark = "[!]";

        /// <summary>A game description with the game's own line breaks: each line plain, empty lines out, at most <paramref name="max"/> characters.</summary>
        public static string Lines(string s, int max = 300)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (string raw in s.Split('\n'))
            {
                string line = Plain(raw);
                if (line.Length == 0) continue;
                int room = max - sb.Length - (sb.Length > 0 ? 1 : 0);
                if (room < 1) break;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(Capped(line, room));
                if (line.Length > room) break;
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Puts <see cref="BlockedMark"/> in front of the line that starts with the game's own "BLOCKED BY:" label.</summary>
        public static string MarkBlocked(string lines, string label)
        {
            if (string.IsNullOrEmpty(lines) || string.IsNullOrEmpty(label)) return lines ?? "";
            string[] all = lines.Split('\n');
            for (int i = 0; i < all.Length; i++) if (all[i].StartsWith(label, System.StringComparison.OrdinalIgnoreCase)) all[i] = BlockedMark + all[i];
            return string.Join("\n", all);
        }

        /// <summary>For logs: never the whole token.</summary>
        public static string Tail(string token)
        {
            return string.IsNullOrEmpty(token) || token.Length < 8 ? "…" : "…" + token.Substring(token.Length - 4);
        }
    }
}
