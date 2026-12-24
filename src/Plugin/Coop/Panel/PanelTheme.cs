using System;
using System.Collections.Generic;
using UnityEngine;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>Live switches of the host panel. Kept in memory only; every change is logged.</summary>
    public static class PanelSettings
    {
        /// <summary>Shift+F8: draw the old plain panel instead of the themed one. Also set when theming fails.</summary>
        public static bool PlainPanel;
        /// <summary>
        /// Ctrl+F8 steps through the font pairs (heading face + text face: the game's own, single game fonts, an OS serif,
        /// the default); -1 = pick automatically.
        /// </summary>
        public static int UseGameFont = -1;
        /// <summary>No fade on the fight banner.</summary>
        public static bool ReducedMotion;
    }

    /// <summary>
    /// Colours, textures, fonts and GUIStyles of the themed host panel. Everything is made at run time from
    /// <see cref="PanelPixels"/>; nothing is read from or written to disk. Must be built inside OnGUI.
    /// Any failure leaves a usable (if plainer) style behind, or reports false so the caller can fall back.
    /// </summary>
    public sealed class PanelTheme
    {
        private const string Prefix = "[Dd2CouchCoopPlus][panel] ";

        /// <summary>One choice of Ctrl+F8: a face for headings and buttons, and a face for text to read.</summary>
        private sealed class FontPair
        {
            public string Label;
            public Font Head, Body;       // null = the default GUI font
            public bool HeadFromGame, BodyFromGame;
            public bool HeadIsBold;       // the face is bold by design: do not thicken it again
            public bool Auto;             // may be chosen without the owner asking
        }

        private sealed class GameFont
        {
            public string Name;
            public Font Font;
            public int Score;
        }

        private sealed class StyleEntry
        {
            public GUIStyle Style;
            public bool Display;          // heading/button face (true) or text face (false)
            public int Size;
            public FontStyle Weight;
        }

        private readonly Action<string> _log;
        private readonly Dictionary<string, Texture2D> _tex = new Dictionary<string, Texture2D>();
        private readonly List<StyleEntry> _textStyles = new List<StyleEntry>();
        private readonly List<FontPair> _fonts = new List<FontPair>();
        private Font _osFont;
        private Font _skinFont; // the stock GUI font, noted while inside OnGUI; never offered as a "game font"
        private string _osFontName;
        private string _seenFontNames;
        private string _currentFontLabel;
        private float _nextFontScan, _scanUntil;
        private FontPair _current;
        private Dictionary<string, PixelImage> _images;
        private bool _built;

        public GUIStyle Frame, Title, Heading, HeadingMuted, Body, BodyRow, BodyRight, Small, SmallRight, Faint, FaintRight, Alert, Good, AlertSmall,
            Button, Primary, ButtonCompact, PrimaryCompact, RowOn, RowOff, HelpMark, Field, Plate, Badge, BadgeText, ButtonText, ButtonWord, BannerPlate, BannerAlertPlate, BannerText, BannerAlertText, GoodHead, Tag,
            ShopTitle, ShopNumber, ShopNumberBad, ShopItem, ShopPrice, ShopNote, ShopBad, ShopButton,
            PanelGroup, PanelHostOnly, PanelTab, PanelButton, PanelChoice, PanelName, PanelText, PanelSmall, PanelSub, PanelSmallLine, PanelFaintRight, PanelCentre, PanelGold, PanelGoldText, PanelGood, PanelHost, PanelBad, PanelBadLine,
            Bracket, Bubble, BubbleText;

        public PanelTheme(Action<string> log) { _log = log; }

        public bool Built { get { return _built; } }
        public int TextureCount { get { return _tex.Count; } }
        public string FontLabel { get { return _currentFontLabel ?? "default"; } }

        private void Log(string line)
        {
            try { if (_log != null) _log(Prefix + line); } catch { }
        }

        public static Color Col(uint rgba)
        {
            return new Color(((rgba >> 24) & 255) / 255f, ((rgba >> 16) & 255) / 255f, ((rgba >> 8) & 255) / 255f, (rgba & 255) / 255f);
        }

        public Texture2D Tex(string name)
        {
            Texture2D t;
            return _tex.TryGetValue(name, out t) ? t : null;
        }

        // ------------------------------------------------------------ build

        /// <summary>Creates textures and styles once. False = theming is not usable; draw the plain panel.</summary>
        public bool EnsureBuilt()
        {
            if (_built) return true;
            try
            {
                BuildTextures();
                BuildStyles();
                _built = true;
            }
            catch (Exception e)
            {
                Log("theme could not be built (" + e.GetType().Name + " " + e.Message + "); the plain panel is used instead");
                return false;
            }
            try { _skinFont = GUI.skin != null ? GUI.skin.font : null; } catch { }
            try { ScanFonts(true); }
            catch (Exception e) { Log("font search failed (" + e.GetType().Name + " " + e.Message + "); using the default font"); }
            Log("theme ready: fonts " + FontLabel + ", " + _tex.Count + " textures made in memory");
            return true;
        }

        private void BuildTextures()
        {
            DestroyTextures(); // a second attempt (Shift+F8 after a failure) starts clean
            _images = PanelPixels.All();
            foreach (var kv in _images)
            {
                try
                {
                    PixelImage p = kv.Value;
                    var px = new Color32[p.W * p.H];
                    for (int y = 0; y < p.H; y++)
                    {
                        int row = (p.H - 1 - y) * p.W; // texture rows run bottom-up
                        for (int x = 0; x < p.W; x++)
                        {
                            int i = (y * p.W + x) * 4;
                            px[row + x] = new Color32(p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2], p.Rgba[i + 3]);
                        }
                    }
                    var tex = new Texture2D(p.W, p.H, TextureFormat.RGBA32, false)
                    {
                        filterMode = p.Smooth ? FilterMode.Bilinear : FilterMode.Point,
                        wrapMode = p.Repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave,
                        name = "Dd2CouchCoopPlus.panel." + kv.Key
                    };
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    _tex[kv.Key] = tex;
                }
                catch (Exception e)
                {
                    Log("texture '" + kv.Key + "' could not be made (" + e.GetType().Name + "); drawn without it");
                }
            }
            // Without the basic plates the themed look is not worth showing.
            if (Tex(PanelPixels.Frame) == null || Tex(PanelPixels.Button) == null || Tex(PanelPixels.White) == null)
                throw new InvalidOperationException("basic textures missing");
        }

        /// <param name="display">true = heading/button face, false = text face (see <see cref="FontPair"/>).</param>
        private GUIStyle Text(int size, uint colour, bool wrap, TextAnchor anchor, FontStyle weight = FontStyle.Normal, bool display = false)
        {
            var s = new GUIStyle
            {
                fontSize = size, wordWrap = wrap, richText = false, alignment = anchor, fontStyle = weight,
                clipping = TextClipping.Clip, stretchWidth = wrap, stretchHeight = false, margin = new RectOffset(0, 0, 1, 1), padding = new RectOffset(0, 0, 1, 1)
            };
            SetTextColour(s, Col(colour));
            _textStyles.Add(new StyleEntry { Style = s, Display = display, Size = size, Weight = weight });
            return s;
        }

        private static void SetTextColour(GUIStyle s, Color c)
        {
            s.normal.textColor = c; s.hover.textColor = c; s.active.textColor = c; s.focused.textColor = c;
            s.onNormal.textColor = c; s.onHover.textColor = c; s.onActive.textColor = c; s.onFocused.textColor = c;
        }

        private GUIStyle Plated(string normal, string hover, string press, int size, uint colour, RectOffset padding, bool display = false, FontStyle weight = FontStyle.Normal)
        {
            Texture2D n = Tex(normal), h = Tex(hover) ?? n, a = Tex(press) ?? n;
            var s = Text(size, colour, false, TextAnchor.MiddleCenter, weight, display);
            PixelImage src;
            int l = 0, r = 0, t = 0, b = 0;
            if (_images != null && _images.TryGetValue(normal, out src)) { l = src.Left; r = src.Right; t = src.Top; b = src.Bottom; }
            s.border = new RectOffset(l, r, t, b);
            s.padding = padding;
            s.margin = new RectOffset(0, 0, 2, 2);
            s.normal.background = n; s.hover.background = h; s.active.background = a; s.focused.background = n;
            s.onNormal.background = n; s.onHover.background = h; s.onActive.background = a; s.onFocused.background = n;
            return s;
        }

        private void BuildStyles()
        {
            _textStyles.Clear();
            const bool display = true;
            Title = Text(T.FontTitle, T.Bone, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            Heading = Text(T.FontHeading, T.Gold, false, TextAnchor.MiddleLeft, FontStyle.Bold, display);
            HeadingMuted = Text(T.FontHeading, T.FaintText, false, TextAnchor.MiddleLeft, FontStyle.Bold, display);
            Body = Text(T.FontBody, T.Bone, true, TextAnchor.UpperLeft);
            BodyRow = Text(T.FontBody, T.Bone, true, TextAnchor.UpperLeft);
            BodyRow.padding = new RectOffset(0, 0, 6, 1); // sits level with the 32-pixel buttons beside it
            BodyRight = Text(T.FontBody, T.Bone, false, TextAnchor.MiddleRight);
            Small = Text(T.FontSmall, T.MutedText, true, TextAnchor.UpperLeft);
            SmallRight = Text(T.FontSmall, T.MutedText, false, TextAnchor.MiddleRight);
            Faint = Text(T.FontSmall, T.FaintText, true, TextAnchor.UpperLeft);
            FaintRight = Text(T.FontSmall, T.FaintText, false, TextAnchor.MiddleRight);
            Alert = Text(T.FontBody, T.AlertText, true, TextAnchor.UpperLeft);
            AlertSmall = Text(T.FontSmall, T.AlertText, false, TextAnchor.MiddleLeft);
            Good = Text(T.FontSmall, T.GoodText, false, TextAnchor.MiddleLeft);
            ButtonText = Text(T.FontButton, T.Bone, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ButtonWord = Text(T.FontButton, T.Bone, false, TextAnchor.MiddleRight, FontStyle.Bold, display);
            BadgeText = Text(T.FontBadge, 0xFFFFFFFF, false, TextAnchor.MiddleCenter, FontStyle.Bold, display);
            BadgeText.padding = new RectOffset(0, 0, 0, 0);
            HelpMark = Text(T.FontButton, T.Bone, false, TextAnchor.MiddleCenter, FontStyle.Bold, display);
            HelpMark.padding = new RectOffset(0, 0, 0, 0);
            BannerText = Text(T.FontBanner, T.Bone, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            BannerAlertText = Text(T.FontBanner, T.AlertText, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            GoodHead = Text(T.FontBody, T.GoodText, false, TextAnchor.MiddleLeft, FontStyle.Bold);
            Tag = Text(T.FontSmall, T.GoodText, false, TextAnchor.MiddleLeft, FontStyle.Bold);

            // The shopping cart stands inside the game's own shop: these are that screen's colours, measured from it.
            ShopTitle = Text(30, 0xA78B59FF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopNumber = Text(28, 0x6A6A6AFF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopNumberBad = Text(28, 0x9A3026FF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopItem = Text(18, 0x98928AFF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopPrice = Text(19, 0x8C7040FF, false, TextAnchor.MiddleRight);
            ShopNote = Text(17, 0x7C6F58FF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopBad = Text(17, 0xA8382CFF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            ShopButton = Text(22, 0xFFFFFFFF, false, TextAnchor.MiddleCenter, FontStyle.Normal, display);

            // The F8 panel: the same family, a little lighter because it is read rather than glanced at.
            PanelGroup = Text(21, 0xB8985EFF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            PanelHostOnly = Text(36, 0xFFFFFFFF, false, TextAnchor.MiddleLeft, FontStyle.Bold, display);
            PanelTab = Text(22, 0xFFFFFFFF, false, TextAnchor.MiddleCenter, FontStyle.Normal, display);
            PanelButton = Text(18, 0xFFFFFFFF, false, TextAnchor.MiddleCenter, FontStyle.Normal, display);
            PanelChoice = Text(18, 0xFFFFFFFF, false, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            PanelName = Text(19, T.Bone, true, TextAnchor.MiddleLeft, FontStyle.Normal, display);
            PanelText = Text(18, 0xCFC6B4FF, true, TextAnchor.UpperLeft);
            PanelSmall = Text(16, 0xA39B8DFF, true, TextAnchor.UpperLeft);
            PanelSub = Text(16, 0xA39B8DFF, false, TextAnchor.MiddleLeft);
            PanelSmallLine = Text(16, 0xFFFFFFFF, false, TextAnchor.MiddleLeft);
            PanelFaintRight = Text(16, 0xFFFFFFFF, false, TextAnchor.MiddleRight);
            PanelCentre = Text(17, 0xCFC6B4FF, false, TextAnchor.MiddleCenter);
            PanelGold = Text(16, 0xC8A86AFF, false, TextAnchor.MiddleLeft);
            PanelGoldText = Text(16, 0xC8A86AFF, true, TextAnchor.UpperLeft);   // gold that wraps: a tip beside a code
            PanelGood = Text(16, T.GoodText, false, TextAnchor.MiddleLeft);
            PanelHost = Text(16, T.SeatColour(1), false, TextAnchor.MiddleLeft); // the host's seat colour: the HOST CONTROLLER QR's label
            PanelBad = Text(18, T.AlertText, true, TextAnchor.UpperLeft);
            PanelBadLine = Text(16, T.AlertText, false, TextAnchor.MiddleLeft);

            Button = Plated(PanelPixels.Button, PanelPixels.ButtonHover, PanelPixels.ButtonPress, T.FontButton, T.Bone, new RectOffset(12, 12, 5, 6), display);
            Primary = Plated(PanelPixels.Primary, PanelPixels.PrimaryHover, PanelPixels.PrimaryPress, T.FontButton, T.Bone, new RectOffset(12, 12, 5, 6), display, FontStyle.Bold);
            // For a fixed-width button whose words do not fit at the usual size (a wide face, a long name).
            ButtonCompact = Plated(PanelPixels.Button, PanelPixels.ButtonHover, PanelPixels.ButtonPress, T.FontButton - T.ButtonShrinkBy, T.Bone, new RectOffset(6, 6, 5, 6), display);
            PrimaryCompact = Plated(PanelPixels.Primary, PanelPixels.PrimaryHover, PanelPixels.PrimaryPress, T.FontButton - T.ButtonShrinkBy, T.Bone, new RectOffset(6, 6, 5, 6), display, FontStyle.Bold);
            Field = Plated(PanelPixels.Field, PanelPixels.Field, PanelPixels.Field, T.FontSmall, T.Bone, new RectOffset(10, 10, 7, 8));
            Field.alignment = TextAnchor.UpperLeft;
            Field.wordWrap = true;
            Frame = Plated(PanelPixels.Frame, PanelPixels.Frame, PanelPixels.Frame, T.FontBody, T.Bone, new RectOffset(0, 0, 0, 0));
            Plate = Plated(PanelPixels.Plate, PanelPixels.Plate, PanelPixels.Plate, T.FontBody, T.Bone, new RectOffset(0, 0, 0, 0));
            Badge = Plated(PanelPixels.Badge, PanelPixels.Badge, PanelPixels.Badge, T.FontBadge, 0xFFFFFFFF, new RectOffset(0, 0, 0, 0));
            Bracket = Plated(PanelPixels.HighlightBracket, PanelPixels.HighlightBracket, PanelPixels.HighlightBracket, T.FontBadge, 0xFFFFFFFF, new RectOffset(0, 0, 0, 0)); // a player's highlight (PanelHighlight)
            Bubble = Plated(PanelPixels.Bubble, PanelPixels.Bubble, PanelPixels.Bubble, T.FontBadge, T.QrDark, new RectOffset(0, 0, 0, 0)); // a ping (PingBubbles)
            BubbleText = Text(T.FontBubble, T.QrDark, true, TextAnchor.MiddleCenter, FontStyle.Normal, display);
            BannerPlate = Plated(PanelPixels.Banner, PanelPixels.Banner, PanelPixels.Banner, T.FontBanner, T.Bone, new RectOffset(0, 0, 0, 0));
            BannerAlertPlate = Plated(PanelPixels.BannerAlert, PanelPixels.BannerAlert, PanelPixels.BannerAlert, T.FontBanner, T.Bone, new RectOffset(0, 0, 0, 0));
            foreach (var s in new[] { Frame, Plate, Badge, BannerPlate, BannerAlertPlate }) s.margin = new RectOffset(0, 0, 0, 0);

            // A player's row: the same padding whether or not it is lit, so nothing moves when it lights up.
            var rowPad = new RectOffset(8, 4, 3, 3);
            RowOn = Plated(PanelPixels.RowOn, PanelPixels.RowOn, PanelPixels.RowOn, T.FontBody, T.Bone, rowPad);
            RowOn.margin = new RectOffset(0, 0, 0, 0);
            RowOn.stretchWidth = true;
            RowOff = new GUIStyle { padding = rowPad, margin = new RectOffset(0, 0, 0, 0), stretchWidth = true };
        }

        // ------------------------------------------------------------ fonts

        /// <summary>Looks again for fonts the game has loaded (they arrive with its screens). Cheap enough every few seconds.</summary>
        public void Tick(float now)
        {
            if (!_built) return;
            if (_scanUntil <= 0f) _scanUntil = now + T.FontRescanUntilSeconds;
            // A game font can be unloaded with the screen that brought it: notice and choose again.
            bool lost = _current != null && ((_current.HeadFromGame && _current.Head == null) || (_current.BodyFromGame && _current.Body == null));
            if (lost) _seenFontNames = null;
            else if (now < _nextFontScan || now > _scanUntil) return;
            _nextFontScan = now + T.FontRescanSeconds;
            try { ScanFonts(false); }
            catch (Exception e)
            {
                _nextFontScan = float.MaxValue;
                Log("font search failed (" + e.GetType().Name + " " + e.Message + "); keeping " + FontLabel);
            }
        }

        private void ScanFonts(bool first)
        {
            var found = Resources.FindObjectsOfTypeAll<Font>();
            var names = new List<string>();
            var game = new List<GameFont>();
            Font skinFont = _skinFont;
            foreach (Font f in found)
            {
                if (f == null || ReferenceEquals(f, _osFont)) continue;
                string name = f.name ?? "";
                bool dyn = false;
                try { dyn = f.dynamic; } catch { }
                int score = T.FontScore(name);
                bool isDisplay = T.IndexIn(T.DisplayFonts, name) >= 0, isText = T.IndexIn(T.TextFonts, name) >= 0;
                names.Add(name + (dyn ? " (dynamic" : " (fixed") + (isDisplay ? ", heading face)" : isText ? ", text face)" : score > 0 ? ", liked)" : score < 0 ? ", skipped)" : ")"));
                if (score < 0 || f == skinFont || !Usable(f, dyn)) continue;
                if (game.Exists(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
                game.Add(new GameFont { Name = name, Font = f, Score = score * 2 + (dyn ? 1 : 0) });
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            string joined = string.Join(", ", names.ToArray());
            if (joined == _seenFontNames) return;
            _seenFontNames = joined;
            Log("fonts the game has loaded (" + names.Count + "): " + (names.Count == 0 ? "none yet" : joined));
            LogTmpFonts();
            EnsureOsFont();

            GameFont head = FirstOf(game, T.DisplayFonts), text = FirstOf(game, T.TextFonts);
            var pairs = new List<FontPair>();
            // The game's own pairing first; then each half with a stand-in; then single faces to try by hand.
            if (head != null && text != null) pairs.Add(Pair(head, text, true));
            if (head != null && _osFont != null) pairs.Add(Pair(head, null, text == null));
            if (head != null) pairs.Add(Pair(head, head, text == null && _osFont == null));
            if (text != null) pairs.Add(Pair(text, text, head == null));
            game.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : string.CompareOrdinal(a.Name, b.Name));
            int others = 0;
            foreach (GameFont g in game)
            {
                if (g == head || g == text || others >= T.MaxGameFontChoices) continue;
                others++;
                pairs.Add(Pair(g, g, head == null && text == null && g.Score >= 4)); // a name that looks like a serif or display face
            }
            if (_osFont != null) pairs.Add(new FontPair { Label = "OS font '" + _osFontName + "'", Head = _osFont, Body = _osFont, Auto = true });
            pairs.Add(new FontPair { Label = "default GUI font", Auto = true });

            // Keep what the owner picked by hand, if it is still there; otherwise choose again.
            string keep = PanelSettings.UseGameFont >= 0 ? _currentFontLabel : null;
            _fonts.Clear();
            _fonts.AddRange(pairs);
            int index = -1;
            if (keep != null) index = _fonts.FindIndex(c => c.Label == keep);
            if (index < 0)
            {
                PanelSettings.UseGameFont = -1;
                index = _fonts.FindIndex(c => c.Auto);
            }
            else PanelSettings.UseGameFont = index;
            Apply(index, first ? null : "fonts are now ");
        }

        private static GameFont FirstOf(List<GameFont> game, string[] wanted)
        {
            foreach (string w in wanted)
            {
                GameFont g = game.Find(x => string.Equals(x.Name, w, StringComparison.OrdinalIgnoreCase));
                if (g != null) return g;
            }
            return null;
        }

        /// <summary><paramref name="body"/> null = the OS serif stands in for the text face.</summary>
        private FontPair Pair(GameFont head, GameFont body, bool auto)
        {
            string hn = head.Name.ToLowerInvariant();
            return new FontPair
            {
                Label = body == null ? "headings '" + head.Name + "' + text OS font '" + _osFontName + "'"
                    : ReferenceEquals(head, body) ? "game font '" + head.Name + "' for everything"
                    : "headings '" + head.Name + "' + text '" + body.Name + "'",
                Head = head.Font, Body = body == null ? _osFont : body.Font,
                HeadFromGame = true, BodyFromGame = body != null,
                HeadIsBold = hn.Contains("bold") || hn.Contains("black") || hn.Contains("heavy"),
                Auto = auto
            };
        }

        /// <summary>Names only, for the log: TextMeshPro font assets tell which faces the game's own screens use.</summary>
        private void LogTmpFonts()
        {
            try
            {
                Type t = Type.GetType("TMPro.TMP_FontAsset, Unity.TextMeshPro", false);
                if (t == null) return;
                var assets = Resources.FindObjectsOfTypeAll(t);
                var names = new List<string>();
                foreach (var a in assets) if (a != null && !names.Contains(a.name)) names.Add(a.name);
                names.Sort(StringComparer.OrdinalIgnoreCase);
                if (names.Count > 0) Log("TextMeshPro font assets loaded (" + names.Count + "): " + string.Join(", ", names.ToArray()));
            }
            catch { }
        }

        private static bool Usable(Font f, bool dynamic)
        {
            try
            {
                if (dynamic) return true;
                foreach (char c in T.NeededGlyphs) if (!f.HasCharacter(c)) return false;
                return true;
            }
            catch { return false; }
        }

        private void EnsureOsFont()
        {
            if (_osFont != null || _osFontName != null) return;
            _osFontName = "";
            try
            {
                string[] installed = Font.GetOSInstalledFontNames() ?? new string[0];
                foreach (string want in T.OsSerifFonts)
                {
                    if (Array.FindIndex(installed, n => string.Equals(n, want, StringComparison.OrdinalIgnoreCase)) < 0) continue;
                    var f = Font.CreateDynamicFontFromOSFont(want, T.FontBody);
                    if (f == null) continue;
                    f.hideFlags = HideFlags.HideAndDontSave;
                    _osFont = f;
                    _osFontName = want;
                    return;
                }
                Log("none of the preferred OS fonts is installed (" + string.Join(", ", T.OsSerifFonts) + ")");
            }
            catch (Exception e)
            {
                Log("OS font could not be opened (" + e.GetType().Name + " " + e.Message + ")");
            }
        }

        private void Apply(int index, string logLead)
        {
            if (index < 0 || index >= _fonts.Count) index = _fonts.Count - 1;
            FontPair c = index >= 0 ? _fonts[index] : null;
            string label = c != null ? c.Label : "default GUI font";
            bool scaled = c != null && c.HeadFromGame && T.DisplayFaceScale != 1f;
            foreach (StyleEntry e in _textStyles)
            {
                try
                {
                    bool head = e.Display;
                    e.Style.font = c == null ? null : head ? c.Head : c.Body;
                    // A face that is bold by design is not thickened again.
                    e.Style.fontStyle = head && c != null && c.HeadIsBold && e.Style != PanelHostOnly ? FontStyle.Normal : e.Weight; // HOST ONLY is bolder than every heading
                    e.Style.fontSize = head && scaled ? Mathf.Max(8, Mathf.RoundToInt(e.Size * T.DisplayFaceScale)) : e.Size;
                }
                catch { }
            }
            bool changed = label != _currentFontLabel;
            _currentFontLabel = label;
            _current = c;
            if (changed && logLead != null) Log(logLead + label);
        }

        /// <summary>Ctrl+F8: the next pair in the list, named in the log.</summary>
        public void NextFont()
        {
            if (!_built) return;
            try
            {
                _seenFontNames = null; // look again: the game may have loaded more fonts since
                ScanFonts(false);
                if (_fonts.Count == 0) return;
                int now = _fonts.FindIndex(c => c.Label == _currentFontLabel);
                int next = (now + 1) % _fonts.Count;
                PanelSettings.UseGameFont = next;
                Apply(next, null);
                Log("fonts " + (next + 1) + " of " + _fonts.Count + ": " + FontLabel + " (Ctrl+F8 for the next)");
            }
            catch (Exception e)
            {
                Log("font could not be changed (" + e.GetType().Name + " " + e.Message + ")");
            }
        }

        // ------------------------------------------------------------ teardown

        private void DestroyTextures()
        {
            foreach (var t in _tex.Values)
            {
                try { if (t != null) UnityEngine.Object.Destroy(t); } catch { }
            }
            _tex.Clear();
        }

        public void Dispose()
        {
            DestroyTextures();
            // Only the font this class opened itself; fonts that belong to the game are left alone.
            try { if (_osFont != null) UnityEngine.Object.Destroy(_osFont); } catch { }
            _osFont = null;
            _images = null;
            _current = null;
            _fonts.Clear();
            _built = false;
        }
    }
}
