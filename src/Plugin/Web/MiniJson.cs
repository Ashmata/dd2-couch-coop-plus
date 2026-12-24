using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// Just enough JSON for the experiment: one flat object whose values are strings, numbers,
    /// true, false or null. Nested objects and arrays are refused. No UnityEngine references.
    /// </summary>
    public static class MiniJson
    {
        /// <summary>Returns null if the text is not a flat JSON object. Numbers and literals are kept as raw text.</summary>
        public static Dictionary<string, string> ParseFlat(string s)
        {
            if (s == null) return null;
            var d = new Dictionary<string, string>();
            int i = 0;
            Ws(s, ref i);
            if (i >= s.Length || s[i] != '{') return null;
            i++;
            Ws(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return Tail(s, i) ? d : null; }
            while (true)
            {
                Ws(s, ref i);
                string key = Str(s, ref i);
                if (key == null) return null;
                Ws(s, ref i);
                if (i >= s.Length || s[i] != ':') return null;
                i++;
                Ws(s, ref i);
                if (i >= s.Length) return null;
                string val;
                if (s[i] == '"')
                {
                    val = Str(s, ref i);
                    if (val == null) return null;
                }
                else
                {
                    int st = i;
                    while (i < s.Length && s[i] != ',' && s[i] != '}' && !char.IsWhiteSpace(s[i])) i++;
                    val = s.Substring(st, i - st);
                    double num;
                    if (val != "true" && val != "false" && val != "null" &&
                        !double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) return null;
                }
                d[key] = val;
                Ws(s, ref i);
                if (i >= s.Length) return null;
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return Tail(s, i) ? d : null; }
                return null;
            }
        }

        private static bool Tail(string s, int i)
        {
            Ws(s, ref i);
            return i == s.Length;
        }

        private static void Ws(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        /// <summary>
        /// The text with every half surrogate pair (half an emoji) replaced by the replacement mark. Such a half cannot be
        /// written as UTF-8, so one of them would stop every message that carries it.
        /// </summary>
        public static string Whole(string s)
        {
            StringBuilder fixedUp = null;
            for (int i = 0; i < s.Length; i++)
            {
                if (!char.IsSurrogate(s[i])) continue;
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
                if (fixedUp == null) fixedUp = new StringBuilder(s);
                fixedUp[i] = '\uFFFD';
            }
            return fixedUp == null ? s : fixedUp.ToString();
        }

        private static string Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return Whole(sb.ToString());
                if (c < 0x20) return null;
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) return null;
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
                    case 'u':
                        int cp;
                        if (i + 4 > s.Length ||
                            !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out cp)) return null;
                        sb.Append((char)cp);
                        i += 4;
                        break;
                    default: return null;
                }
            }
            return null;
        }

        /// <summary>Quoted, escaped JSON string.</summary>
        public static string Quote(string s)
        {
            var sb = new StringBuilder((s == null ? 0 : s.Length) + 2);
            sb.Append('"');
            if (s != null)
            {
                foreach (char c in Whole(s)) // the second lock: whatever cut the text, the message still goes out
                {
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            // Also escape < > & and the JS line separators so the text is inert anywhere.
                            if (c < 0x20 || c == '<' || c == '>' || c == '&' || c == '\u2028' || c == '\u2029')
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
