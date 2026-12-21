using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// A paragraph of one of the game's tutorials, made readable on a phone. The game writes them for a mouse and
    /// keyboard: a mouse picture, then a key hint in square brackets, as in
    /// <c>&lt;sprite name="icon-mouse-left"&gt;&lt;color=#..&gt;[DRAG]&lt;/color&gt;</c> or
    /// <c>[SHIFT-&lt;sprite name="icon-mouse-left"&gt;]</c>. With only the markup taken out, a phone showed scraps such as
    /// "[SHIFT-]" and "[DOUBLE ]", and tried to draw "[DRAG]" as a picture (the page shows "[name]" as the game's
    /// picture of that name). Here the mouse pictures become words, a key hint becomes “quoted” words, and every other
    /// picture stays "[name]" for the page to draw. Pure text work, no game types.
    /// </summary>
    public static class TutorialText
    {
        private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        // The left mouse button's picture in front of a key hint only says "with the mouse": the hint has the verb ("[DRAG]").
        private static readonly Regex MouseBeforeHint = new Regex("<sprite[^<>]*?name=\"?icon-mouse-left\"?[^<>]*>(?=(?:\\s|<[^<>]*>)*\\[)", Opt);
        private static readonly Regex Mouse = new Regex("<sprite[^<>]*?name=\"?icon-mouse-(left|right|middle)\"?[^<>]*>", Opt);
        // A controller button: the game names its picture sheet first, <sprite="Xbox" name="buttonSouth">.
        private static readonly Regex PadButton = new Regex("<sprite=\"?[^\"<>\\s]*\"?[^<>]*?name=\"?([^\"<>\\s]+)\"?[^<>]*>", Opt);
        private static readonly Regex Picture = new Regex("<sprite[^<>]*?name=\"?([^\"<>\\s]+)\"?[^<>]*>", Opt);
        private static readonly Regex Tag = new Regex("<[^<>]*>", RegexOptions.CultureInvariant);
        // "@{Move:positive}" when the game has not filled in the key: the action's name.
        private static readonly Regex Action = new Regex("@\\{([A-Za-z0-9_]+)(?::[A-Za-z0-9_]+)?\\}", RegexOptions.CultureInvariant);
        private static readonly Regex Hint = new Regex("\\[([^\\[\\]]*)\\]", RegexOptions.CultureInvariant);
        private static readonly Regex Held = new Regex("\u0001([^\u0001\u0002]*)\u0002", RegexOptions.CultureInvariant);
        private static readonly Regex Spaces = new Regex("\\s+", RegexOptions.CultureInvariant);
        private static readonly Regex SpaceBeforeStop = new Regex(" ([.,;:!?])", RegexOptions.CultureInvariant);

        /// <param name="pictures">Gets the name of every picture left in the text, lower case, so the caller can ask the game for it.</param>
        public static string ForPhones(string part, List<string> pictures = null)
        {
            if (string.IsNullOrEmpty(part)) return "";
            string s = MouseBeforeHint.Replace(part, "");
            s = Mouse.Replace(s, m =>
            {
                string which = m.Groups[1].Value.ToLowerInvariant();
                return which == "left" ? "click" : which + "-click";
            });
            s = PadButton.Replace(s, m => "“" + m.Groups[1].Value + "”");
            // Pictures are set aside while the rest of the markup and the key hints' brackets go.
            s = Picture.Replace(s, m => "\u0001" + m.Groups[1].Value.ToLowerInvariant() + "\u0002");
            s = Tag.Replace(s, "");
            s = Action.Replace(s, m => m.Groups[1].Value);
            s = Hint.Replace(s, m =>
            {
                string words = Spaces.Replace(m.Groups[1].Value, " ").Trim();
                if (words.Length == 0) return "";
                return words[0] == '“' && words[words.Length - 1] == '”' ? words : "“" + words + "”";
            });
            s = Held.Replace(s, m =>
            {
                if (pictures != null && !pictures.Contains(m.Groups[1].Value)) pictures.Add(m.Groups[1].Value);
                return " [" + m.Groups[1].Value + "] ";
            });
            s = SpaceBeforeStop.Replace(Spaces.Replace(s, " ").Trim(), "$1");
            // A paragraph that began with the mouse picture now begins with "click".
            if (s.StartsWith("click", System.StringComparison.Ordinal) || s.StartsWith("right-click", System.StringComparison.Ordinal) || s.StartsWith("middle-click", System.StringComparison.Ordinal))
                s = char.ToUpperInvariant(s[0]) + s.Substring(1);
            return s;
        }
    }
}
