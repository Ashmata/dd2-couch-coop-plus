using System;
using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    /// <summary>One element. Names are local names (prefix stripped); lookups ignore case.</summary>
    public sealed class XmlNode
    {
        public string Name;
        public readonly List<XmlNode> Children = new List<XmlNode>();
        internal readonly StringBuilder TextB = new StringBuilder();
        public string Text { get { return TextB.ToString().Trim(); } }

        public XmlNode Find(string name)
        {
            foreach (var c in Children)
            {
                if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c;
                var r = c.Find(name);
                if (r != null) return r;
            }
            return null;
        }

        public void All(string name, List<XmlNode> into)
        {
            foreach (var c in Children)
            {
                if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) into.Add(c);
                c.All(name, into);
            }
        }

        public string ChildText(string name)
        {
            foreach (var c in Children)
                if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c.Text;
            return null;
        }
    }

    /// <summary>
    /// Small defensive XML reader for router replies. No DTDs, no entities beyond the five built-ins and
    /// numeric references, bounded depth and node count, attributes ignored. Returns null on anything odd.
    /// (Hand-rolled so the plugin does not depend on System.Xml being present and unstripped in the game.)
    /// </summary>
    public static class TinyXml
    {
        public const int MaxDepth = 64;
        public const int MaxNodes = 20000;

        public static XmlNode Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var root = new XmlNode { Name = "#document" };
            var stack = new List<XmlNode> { root };
            int i = 0, n = s.Length, count = 0;
            while (i < n)
            {
                var top = stack[stack.Count - 1];
                if (s[i] != '<')
                {
                    int j = s.IndexOf('<', i);
                    if (j < 0) j = n;
                    if (stack.Count > 1) top.TextB.Append(Decode(s.Substring(i, j - i)));
                    i = j;
                    continue;
                }
                if (At(s, i, "<!--"))
                {
                    int j = s.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    if (j < 0) return null;
                    i = j + 3;
                    continue;
                }
                if (At(s, i, "<![CDATA["))
                {
                    int j = s.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                    if (j < 0) return null;
                    if (stack.Count > 1) top.TextB.Append(s, i + 9, j - i - 9);
                    i = j + 3;
                    continue;
                }
                if (At(s, i, "<?"))
                {
                    int j = s.IndexOf("?>", i + 2, StringComparison.Ordinal);
                    if (j < 0) return null;
                    i = j + 2;
                    continue;
                }
                if (At(s, i, "<!")) return null; // DOCTYPE and friends are refused
                int end = TagEnd(s, i + 1);
                if (end < 0) return null;
                string inner = s.Substring(i + 1, end - i - 1);
                i = end + 1;
                if (inner.Length == 0) return null;
                if (inner[0] == '/')
                {
                    string cn = Local(inner.Substring(1).Trim());
                    if (stack.Count < 2 || !string.Equals(top.Name, cn, StringComparison.Ordinal)) return null;
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }
                bool self = inner[inner.Length - 1] == '/';
                if (self) inner = inner.Substring(0, inner.Length - 1);
                int k = 0;
                while (k < inner.Length && !char.IsWhiteSpace(inner[k])) k++;
                string name = Local(inner.Substring(0, k));
                if (name.Length == 0) return null;
                foreach (char ch in name)
                    if (!(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.')) return null;
                var node = new XmlNode { Name = name };
                top.Children.Add(node);
                if (++count > MaxNodes) return null;
                if (!self)
                {
                    if (stack.Count >= MaxDepth) return null;
                    stack.Add(node);
                }
            }
            if (stack.Count != 1 || root.Children.Count == 0) return null;
            return root;
        }

        private static bool At(string s, int i, string what)
        {
            return string.CompareOrdinal(s, i, what, 0, what.Length) == 0;
        }

        private static int TagEnd(string s, int i)
        {
            char quote = '\0';
            for (; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '"' || c == '\'') quote = c;
                else if (c == '>') return i;
                else if (c == '<') return -1;
            }
            return -1;
        }

        private static string Local(string qname)
        {
            int c = qname.IndexOf(':');
            return c >= 0 ? qname.Substring(c + 1) : qname;
        }

        private static string Decode(string t)
        {
            if (t.IndexOf('&') < 0) return t;
            var sb = new StringBuilder(t.Length);
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] != '&') { sb.Append(t[i]); continue; }
                int semi = t.IndexOf(';', i);
                if (semi < 0 || semi - i > 10) { sb.Append('&'); continue; }
                string e = t.Substring(i + 1, semi - i - 1);
                string rep = null;
                if (e == "amp") rep = "&";
                else if (e == "lt") rep = "<";
                else if (e == "gt") rep = ">";
                else if (e == "quot") rep = "\"";
                else if (e == "apos") rep = "'";
                else if (e.Length > 1 && e[0] == '#')
                {
                    int code;
                    bool ok = (e[1] == 'x' || e[1] == 'X')
                        ? int.TryParse(e.Substring(2), System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out code)
                        : int.TryParse(e.Substring(1), System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out code);
                    if (ok && code > 0 && code < 0xD800) rep = ((char)code).ToString();
                }
                if (rep == null) { sb.Append('&'); continue; }
                sb.Append(rep);
                i = semi;
            }
            return sb.ToString();
        }

        public static string Escape(string t)
        {
            if (t == null) return "";
            return t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}
