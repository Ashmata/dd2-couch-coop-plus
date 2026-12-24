using System;
using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// Every number of the host panel's look, in one place. No Unity types: the offline preview
    /// (tools/panel-preview) compiles this file too. Colours are 0xRRGGBBAA. Sizes are in pixels at 1080p;
    /// the panel is scaled by Screen.height / 1080. See docs/host-panel.md.
    /// </summary>
    public static class PanelTokens
    {
        // ---------------------------------------------------------------- colours
        public const uint Ink = 0x0B0A0CF0;          // drawer fill: near-black, slightly see-through
        public const uint InkEdge = 0x000000FF;      // outermost line of every frame
        public const uint Iron = 0x3A342CFF;         // second line of the drawer frame
        public const uint Gold = 0xB8934AFF;         // aged gold: corner accents, hover edges, headings
        public const uint GoldDim = 0x6E5A32FF;      // thin rule lines
        public const uint Bone = 0xE8DEC8FF;         // main text
        public const uint MutedText = 0xA29784FF;    // secondary text
        public const uint FaintText = 0x7A7164FF;    // "Not available", off states
        public const uint AlertText = 0xEA6A5CFF;    // red that is still readable on near-black
        public const uint GoodText = 0x9CC58AFF;     // "Connected"
        public const uint VignetteWarm = 0x7A3E18FF; // warm glow at the top of the drawer
        public const float VignetteWarmAlpha = 0.55f;
        public const float VignetteDarkAlpha = 0.45f; // darkening towards the lower edge
        public const float GrainAlpha = 0.055f;
        // A player's highlight on the Shared Screen (PanelHighlight): bracket on top, light falling from it.
        public const float HighlightGlowAlpha = 0.42f; // the light under the bracket at its strongest (one player)
        public const float HighlightGlowDepth = 0.62f; // how far down the thing it falls, as a share of its height
        public const float HighlightBracketHeight = 44f, HighlightStep = 9f, HighlightMinWidth = 92f, HighlightLineAt = 9f; // HighlightLineAt: where the line runs in the bracket picture

        public const uint ButtonTop = 0x2C2926FF, ButtonBottom = 0x1A1817FF, ButtonEdge = 0x5C5244FF;
        public const uint ButtonHoverTop = 0x3A342EFF, ButtonHoverBottom = 0x24201DFF, ButtonHoverEdge = 0xB8934AFF;
        public const uint ButtonPressTop = 0x131110FF, ButtonPressBottom = 0x1F1C1AFF, ButtonPressEdge = 0x6E5A32FF;

        public const uint BloodTop = 0x9A211BFF, BloodBottom = 0x64130FFF, BloodEdge = 0x2A0806FF;
        public const uint BloodHoverTop = 0xB52A22FF, BloodHoverBottom = 0x7A1813FF, BloodHoverEdge = 0xD9B36AFF;
        public const uint BloodPressTop = 0x4C0E0BFF, BloodPressBottom = 0x6C1511FF, BloodPressEdge = 0x2A0806FF;

        public const uint FieldFill = 0x050405F4, FieldEdge = 0x6E5A32FF;
        public const uint PlateLight = 0xF1E8D0FF;   // parchment; also the light colour of the QR code
        public const uint PlateShade = 0xC9B88EFF;   // parchment towards its edge
        public const uint PlateEdge = 0x5A4628FF;
        public const uint QrDark = 0x120E0AFF;       // dark colour of the QR code
        public const uint BubbleFill = 0xF1E8D0FF;   // a ping's speech bubble
        public const uint BannerFill = 0x0B0A0CE6;
        public const uint RowOnFill = 0xB8934A24;    // wash behind a player's row while the host plays for them
        public const uint RowOnBar = 0xB8934AFF;     // the bar at the left of that row
        public const uint BannerAlertRule = 0xB52A22FF;

        /// <summary>
        /// Seat accents (seat 1 first, then repeating): the Okabe-Ito set, chosen to stay apart for the common kinds
        /// of colour blindness. The seat number is always drawn too, so colour is never the only signal.
        /// </summary>
        public static readonly uint[] SeatColours =
        {
            0xE69F00FF, // 1 orange (host)
            0x56B4E9FF, // 2 sky blue
            0x009E73FF, // 3 bluish green
            0xCC79A7FF, // 4 reddish purple
            0xF0E442FF, // 5 yellow
            0x0072B2FF, // 6 blue
            0xD55E00FF, // 7 vermillion
            0xBBBBBBFF, // 8 grey
        };

        // ---------------------------------------------------------------- sizes (1080p pixels)
        public const float ReferenceHeight = 1080f;
        public const float DrawerWidth = 480f;
        public const float Margin = 0f;           // gap between the drawer and the screen edge
        public const float PadX = 22f, PadY = 18f; // inside the drawer frame
        public const float ControlHeight = 32f;   // minimum height of anything clickable
        public const float SectionGap = 12f;      // above a section heading
        public const float RowGap = 6f;
        public const float HeadingHeight = 18f;
        public const float RuleHeight = 11f;      // the rule line with its little diamond
        public const float QrPlate = 320f;        // parchment plate, square
        public const float QrInset = 4f;          // plate edge to QR picture (the picture has its own 4-module quiet zone)
        public const float BadgeSize = 28f;
        public const float DotSize = 12f;
        public const float CheckSize = 18f;
        public const float AcceptWidth = 96f, RefuseWidth = 88f;
        public const float CopyWidth = 130f, NextWidth = 130f;
        public const float PlayForWidth = 176f;   // "Play for <Name>" / "Give back control"
        public const float HelpSize = 22f;        // the "?" beside the Players heading (its pressable area is ControlHeight tall)
        public const float OwnerWidth = 164f;
        public const float KickWidth = 112f, ChoiceWidth = 186f, PasteWidth = 84f;
        public const float LineTop = 10f; // the thin lines at the top centre (who is in which shop, the Altar's ready count)
        public const float BannerHeight = 44f, BannerPadX = 26f, BannerMaxText = 480f, BannerMaxFight = 640f; // a longer line wraps; in a fight there is room for 640 between the hero panel and the enemy panel
        /// <summary>
        /// In a fight the banner sits at the bottom centre, in the empty strip under the game's skill buttons (they end about
        /// 120 px above the edge). The bottom right corner belongs to the game's enemy panel: name, health and resistances
        /// (play test 2026-12-23: the banner covered the numbers). Elsewhere it is at the bottom right, just above the money counters.
        /// </summary>
        public const float CornerRight = 16f, CornerFight = 16f, CornerElsewhere = 76f, CornerGap = 6f;
        public static float BannerX(float screenWidth, float width, bool fight) { return (float)Math.Floor(fight ? (screenWidth - width) / 2f : screenWidth - CornerRight - width); }
        public static float BannerMax(bool fight) { return fight ? BannerMaxFight : BannerMaxText; }
        /// <summary>Where the lowest of our lines ends. The others stack upwards from it.</summary>
        public static float CornerBottom(float screenHeight, bool fight) { return screenHeight - (fight ? CornerFight : CornerElsewhere); }

        // ---------------------------------------------------------------- text
        public const int FontTitle = 21, FontHeading = 12, FontBody = 15, FontSmall = 13, FontButton = 14, FontBanner = 19, FontBadge = 14, FontBubble = 18;
        public const int NameMaxChars = 22;
        /// <summary>
        /// The game's own faces, by exact name (case ignored), first one loaded wins. Display face: title, section headings,
        /// buttons, badges, banner. Text face: everything meant to be read. These names override the like/dislike lists below.
        /// </summary>
        public static readonly string[] DisplayFonts = { "NDDunkelD-Bold", "NDDunkelTest-Bold" };
        public static readonly string[] TextFonts = { "AlegreyaSans-Regular", "AlegreyaSans-Medium", "AlegreyaSans" };
        /// <summary>
        /// Size of display-face text relative to the sizes above (1 = unchanged). Lower it if headings or buttons look
        /// cramped or clip; fixed-width buttons also step down by <see cref="ButtonShrinkBy"/> on their own when their words do not fit.
        /// </summary>
        public static readonly float DisplayFaceScale = 1f;
        public const int ButtonShrinkBy = 2;
        /// <summary>Section headings as "P L A Y E R S" (true) or "PLAYERS" (false).</summary>
        public static readonly bool HeadingLetterSpacing = true;
        /// <summary>Preferred OS fonts when no game font is used, first installed one wins.</summary>
        public static readonly string[] OsSerifFonts = { "Georgia", "Palatino Linotype", "Book Antiqua", "Cambria", "Times New Roman", "DejaVu Serif", "Liberation Serif" };
        /// <summary>Name fragments (lower case) that make a font the game has loaded look like a serif or display face.</summary>
        public static readonly string[] FontLikes =
        {
            "serif", "garamond", "caslon", "goudy", "trajan", "cinzel", "crimson", "baskerville", "minion", "jenson", "bodoni",
            "didot", "playfair", "spectral", "cormorant", "alegreya", "merriweather", "georgia", "palatino", "times", "antiqua",
            "roman", "book", "gothic text", "fell", "bembo", "sabon", "display", "title", "header", "dwarven", "darkest"
        };
        /// <summary>Name fragments that rule a font out (icons, symbols, the stock UI faces, fallbacks for other scripts).</summary>
        public static readonly string[] FontDislikes =
        {
            "sans", "arial", "liberation", "legacy", "mono", "consol", "courier", "emoji", "symbol", "icon", "glyph", "fallback",
            "cjk", "noto", "sdf", "awesome", "debug", "pixel", "helvet", "roboto", "segoe", "tahoma", "verdana"
        };
        public const int MaxGameFontChoices = 8;
        /// <summary>A font that cannot grow or shrink must already hold every one of these to be used.</summary>
        public const string NeededGlyphs = "AaBbMmZz0189'.:/?=()-—·";

        // ---------------------------------------------------------------- timing
        public const long CopiedMs = 2000;
        public const float BannerFadeSeconds = 0.35f;
        public const float ActivityPulseSeconds = 1.2f; // the dot beside "Asking your router…"
        public const float FontRescanSeconds = 15f;
        public const float FontRescanUntilSeconds = 300f;

        /// <summary>The address stays selectable in a read-only text box. Set false to draw it as a plain label.</summary>
        public const bool SelectableLink = true;

        // ---------------------------------------------------------------- small pure helpers
        public static uint SeatColour(int seat)
        {
            int n = SeatColours.Length;
            return SeatColours[(((seat - 1) % n) + n) % n];
        }

        /// <summary>True when dark text reads better than light text on this colour.</summary>
        public static bool IsLight(uint rgba)
        {
            double r = (rgba >> 24) & 255, g = (rgba >> 16) & 255, b = (rgba >> 8) & 255;
            return (0.299 * r + 0.587 * g + 0.114 * b) > 140.0;
        }

        /// <summary>"Waiting to join" -> "W A I T I N G   T O   J O I N": the nearest IMGUI gets to letter-spaced small caps.</summary>
        public static string Spaced(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string up = text.ToUpperInvariant();
            if (!HeadingLetterSpacing) return up;
            var sb = new System.Text.StringBuilder(text.Length * 2);
            for (int i = 0; i < up.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(up[i] == ' ' ? ' ' : up[i]);
            }
            return sb.ToString();
        }

        /// <summary>Cuts the middle out of a long text: "http://192.168…f3a9".</summary>
        public static string ElideMiddle(string text, int maxChars)
        {
            if (text == null) return "";
            if (maxChars < 5 || text.Length <= maxChars) return text;
            int head = (maxChars - 1) * 2 / 3, tail = maxChars - 1 - head;
            return text.Substring(0, head) + "…" + text.Substring(text.Length - tail);
        }

        public static string ElideEnd(string text, int maxChars)
        {
            if (text == null) return "";
            return text.Length <= maxChars || maxChars < 2 ? text : text.Substring(0, maxChars - 1) + "…";
        }

        /// <summary>Position of a font name in one of the lists above, case ignored; -1 = not in it.</summary>
        public static int IndexIn(string[] names, string name)
        {
            for (int i = 0; i < names.Length; i++)
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Higher = more likely a serif or display face; below zero = never use.</summary>
        public static int FontScore(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (IndexIn(DisplayFonts, name) >= 0 || IndexIn(TextFonts, name) >= 0) return 10;
            string n = name.ToLowerInvariant();
            foreach (string bad in FontDislikes) if (n.Contains(bad)) return -1;
            int score = 0;
            foreach (string good in FontLikes) if (n.Contains(good)) score += 2;
            return score;
        }
    }

    /// <summary>
    /// The words for "the host plays for a guest" (the code calls it takeover; players never see that word). One place, so the themed panel, the
    /// plain panel and the banner say the same thing.
    /// </summary>
    public static class PlayForText
    {
        public const int ButtonNameChars = 12;

        public static readonly string[] Help =
        {
            "A seat is one player's place at the table. Seat 1 is you, on this screen. Each phone or laptop that joins gets the next seat.",
            "To give a hero to a player, press the badge beside that hero under Party. Each press hands the hero to the next seat.",
            "\"Play for …\" lets you control that player's heroes from this PC, for when they step away. \"Give Back\" returns them; it also ends by itself when an away player comes back.",
        };

        /// <summary>The button: what a press will do.</summary>
        public static string Button(string name, bool on)
        {
            return on ? "Give Back" : "Play for " + PanelTokens.ElideEnd(name, ButtonNameChars);
        }

        /// <summary>The line under a player's row; null = no line (not on, not away, not pointed at).</summary>
        public static string Caption(string name, bool on, bool away, bool pointedAt)
        {
            string n = PanelTokens.ElideEnd(name, PanelTokens.NameMaxChars);
            if (on) return "You are controlling " + n + "'s heroes. They can still watch." + (away ? " Ends automatically when they come back." : "");
            string lets = "Lets you control " + n + "'s heroes from this PC (for when they step away).";
            if (away) return n + " is away: Play for " + n + "?" + (pointedAt ? " " + lets : "");
            return pointedAt ? lets : null;
        }

        public static string Banner(string name) { return name + " is away: press F8 to play for them"; }
    }

    /// <summary>The fight banner's line, taken apart so it can be drawn with a seat badge. Pure text work.</summary>
    public sealed class BannerParts
    {
        public string Player, Hero;
        public bool Away;
        /// <summary>0 when the player's seat is not known.</summary>
        public int Seat;
        public string Text;

        private const string WaitHead = "Waiting for ", WaitTail = " (away)", TurnMid = "'s turn: ";

        /// <summary>
        /// Reads the two sentences CoopHub writes ("Quinn's turn: Vann", "Waiting for Quinn (away): press F8 to play for them").
        /// Anything else is passed through unchanged with no seat.
        /// </summary>
        public static BannerParts Parse(string banner, List<PanelSeat> seats)
        {
            if (string.IsNullOrEmpty(banner)) return null;
            var b = new BannerParts { Text = banner };
            int tail;
            if (banner.StartsWith(WaitHead, StringComparison.Ordinal) && (tail = banner.IndexOf(WaitTail, StringComparison.Ordinal)) > WaitHead.Length)
            {
                b.Away = true;
                b.Player = banner.Substring(WaitHead.Length, tail - WaitHead.Length);
                b.Text = PlayForText.Banner(b.Player);
            }
            else
            {
                int mid = banner.IndexOf(TurnMid, StringComparison.Ordinal);
                if (mid > 0)
                {
                    b.Player = banner.Substring(0, mid);
                    b.Hero = banner.Substring(mid + TurnMid.Length);
                    b.Text = b.Player + "'s turn: " + b.Hero;
                }
            }
            if (b.Player != null && seats != null)
                foreach (var s in seats)
                    if (s != null && s.Name == b.Player) { b.Seat = s.Seat; break; }
            return b;
        }
    }
}
