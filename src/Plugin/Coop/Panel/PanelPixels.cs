using System;
using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>One generated picture: RGBA bytes, rows top to bottom. No Unity types.</summary>
    public sealed class PixelImage
    {
        public readonly int W, H;
        public readonly byte[] Rgba;
        /// <summary>9-slice borders in pixels (0 = stretch the whole picture).</summary>
        public int Left, Right, Top, Bottom;
        /// <summary>Bilinear when true, point (crisp pixels) when false.</summary>
        public bool Smooth;
        /// <summary>Tiles when true.</summary>
        public bool Repeat;

        public PixelImage(int w, int h) { W = w; H = h; Rgba = new byte[w * h * 4]; }

        public PixelImage Slice(int all) { Left = Right = Top = Bottom = all; return this; }

        public void Set(int x, int y, uint rgba)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            int i = (y * W + x) * 4;
            Rgba[i] = (byte)(rgba >> 24); Rgba[i + 1] = (byte)(rgba >> 16); Rgba[i + 2] = (byte)(rgba >> 8); Rgba[i + 3] = (byte)rgba;
        }

        /// <summary>Paints over what is there ("over" blending that also works on see-through pixels).</summary>
        public void Blend(int x, int y, uint rgba, double strength = 1.0)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            double sa = (rgba & 255) / 255.0 * strength;
            if (sa <= 0) return;
            int i = (y * W + x) * 4;
            double da = Rgba[i + 3] / 255.0;
            double oa = sa + da * (1 - sa);
            for (int c = 0; c < 3; c++)
            {
                double s = (rgba >> (24 - 8 * c)) & 255, d = Rgba[i + c];
                Rgba[i + c] = Clamp((s * sa + d * da * (1 - sa)) / oa);
            }
            Rgba[i + 3] = Clamp(oa * 255.0);
        }

        public void Fill(int x0, int y0, int w, int h, uint rgba)
        {
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) Set(x, y, rgba);
        }

        public void Paint(int x0, int y0, int w, int h, uint rgba, double strength = 1.0)
        {
            for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) Blend(x, y, rgba, strength);
        }

        /// <summary>A one-pixel rectangle outline, inset from the picture's edge.</summary>
        public void Outline(int inset, uint rgba, double strength = 1.0)
        {
            int w = W - 2 * inset, h = H - 2 * inset;
            if (w <= 0 || h <= 0) return;
            Paint(inset, inset, w, 1, rgba, strength);
            Paint(inset, inset + h - 1, w, 1, rgba, strength);
            Paint(inset, inset + 1, 1, h - 2, rgba, strength);
            Paint(inset + w - 1, inset + 1, 1, h - 2, rgba, strength);
        }

        public static byte Clamp(double v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5)); }
    }

    /// <summary>
    /// Draws every picture the host panel uses with plain arithmetic: gradients, frames, grain, small ornaments.
    /// Nothing is loaded from anywhere; no game art is involved. Shared by PanelTheme (in the game) and
    /// tools/panel-preview (PNG files for looking at them without the game).
    /// </summary>
    public static class PanelPixels
    {
        public const string Frame = "frame", Vignette = "vignette", Grain = "grain",
            Button = "button", ButtonHover = "button-hover", ButtonPress = "button-press",
            Primary = "primary", PrimaryHover = "primary-hover", PrimaryPress = "primary-press",
            Field = "field", Plate = "plate", Badge = "badge", Dot = "dot", Ring = "ring",
            CheckOff = "check-off", CheckOn = "check-on", Diamond = "diamond", White = "white",
            ChevronRight = "chevron-right", ChevronLeft = "chevron-left", ChevronDown = "chevron-down", Banner = "banner", BannerAlert = "banner-alert", RowOn = "row-on", Help = "help", HelpOn = "help-on",
            HighlightGlow = "highlight-glow", HighlightBracket = "highlight-bracket", Bubble = "bubble", BubbleTail = "bubble-tail";

        public static Dictionary<string, PixelImage> All()
        {
            var d = new Dictionary<string, PixelImage>();
            d[Frame] = MakeFrame();
            d[Vignette] = MakeVignette();
            d[Grain] = MakeGrain();
            d[Button] = MakeButton(PanelTokens.ButtonTop, PanelTokens.ButtonBottom, PanelTokens.ButtonEdge, 0.10, 1);
            d[ButtonHover] = MakeButton(PanelTokens.ButtonHoverTop, PanelTokens.ButtonHoverBottom, PanelTokens.ButtonHoverEdge, 0.14, 2);
            d[ButtonPress] = MakeButton(PanelTokens.ButtonPressTop, PanelTokens.ButtonPressBottom, PanelTokens.ButtonPressEdge, 0.0, 3);
            d[Primary] = MakeButton(PanelTokens.BloodTop, PanelTokens.BloodBottom, PanelTokens.BloodEdge, 0.18, 4);
            d[PrimaryHover] = MakeButton(PanelTokens.BloodHoverTop, PanelTokens.BloodHoverBottom, PanelTokens.BloodHoverEdge, 0.22, 5);
            d[PrimaryPress] = MakeButton(PanelTokens.BloodPressTop, PanelTokens.BloodPressBottom, PanelTokens.BloodPressEdge, 0.0, 6);
            d[Field] = MakeField();
            d[Plate] = MakePlate();
            d[Badge] = MakeBadge();
            d[Dot] = MakeCircle(16, 6.5, 0);
            d[Ring] = MakeCircle(16, 6.5, 2.2);
            d[CheckOff] = MakeCheck(false);
            d[CheckOn] = MakeCheck(true);
            d[Diamond] = MakeDiamond();
            d[White] = MakeWhite();
            d[ChevronRight] = MakeChevron(false);
            d[ChevronDown] = MakeChevron(true);
            d[ChevronLeft] = MakeChevron(false, true);
            d[Banner] = MakeBanner(PanelTokens.GoldDim, PanelTokens.Gold);
            d[BannerAlert] = MakeBanner(PanelTokens.BannerAlertRule, PanelTokens.AlertText);
            d[RowOn] = MakeRowOn();
            d[Help] = MakeHelp(false);
            d[HelpOn] = MakeHelp(true);
            d[HighlightGlow] = MakeHighlightGlow();
            d[HighlightBracket] = MakeHighlightBracket();
            d[Bubble] = MakeBubble();
            d[BubbleTail] = MakeBubbleTail();
            return d;
        }

        /// <summary>Behind a player's row while the host plays for them: a faint gold wash with a solid bar at the left.</summary>
        private static PixelImage MakeRowOn()
        {
            const int n = 16;
            var p = new PixelImage(n, n) { Left = 5, Right = 3, Top = 3, Bottom = 3 };
            p.Fill(0, 0, n, n, PanelTokens.RowOnFill);
            p.Fill(0, 0, 3, n, PanelTokens.RowOnBar);
            p.Paint(3, 0, n - 3, 1, WithAlpha(PanelTokens.RowOnBar, 0.45));
            p.Paint(3, n - 1, n - 3, 1, WithAlpha(PanelTokens.RowOnBar, 0.45));
            return p;
        }

        /// <summary>The round "?" plate (the mark itself is text). Lit while the help is open.</summary>
        private static PixelImage MakeHelp(bool on)
        {
            const int n = 44; // drawn at half size: smooth edge
            var p = new PixelImage(n, n) { Smooth = true };
            double c = (n - 1) / 2.0;
            uint rim = on ? PanelTokens.Gold : PanelTokens.ButtonEdge;
            uint fill = on ? PanelTokens.ButtonHoverTop : PanelTokens.ButtonTop;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dist = Math.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    p.Set(x, y, WithAlpha(rim, Cover(dist - 20.5)));
                    p.Blend(x, y, fill, Cover(dist - 17.5));
                }
            return p;
        }

        /// <summary>
        /// A player's highlight, after the game's own mark on the chosen hero (a gold bracket with angular ends and warm
        /// light rising behind the hero), turned upside down: light falling from the top, strongest under the bracket,
        /// gone before the middle, soft at the sides. White: tinted with the player's colour when drawn. Stretched.
        /// </summary>
        private static PixelImage MakeHighlightGlow()
        {
            const int w = 64, h = 128;
            var p = new PixelImage(w, h) { Smooth = true };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double u = Math.Abs((x + 0.5) / w * 2 - 1), v = (y + 0.5) / h;
                    double side = u < 0.5 ? 1 : Math.Max(0, 1 - (u - 0.5) / 0.5);
                    side = side * side * (3 - 2 * side);
                    double fall = Math.Pow(Math.Max(0, 1 - v), 2.2);
                    double rim = Math.Exp(-v * 18) * 0.45;                   // brighter just under the bracket
                    double a = Math.Min(1, (fall * PanelTokens.HighlightGlowAlpha + rim) * side);
                    p.Set(x, y, WithAlpha(0xFFFFFFFF, a));
                }
            return p;
        }

        /// <summary>
        /// The bracket along the top: a fine line with angular ends that hook down (a chevron and a short fading hanger),
        /// on a soft dark edge so it reads on bright art too. 9-sliced across: only the line in the middle stretches.
        /// </summary>
        private static PixelImage MakeHighlightBracket()
        {
            const int w = 112, h = 44, cap = 42;
            var p = new PixelImage(w, h) { Smooth = true, Left = cap, Right = cap };
            const double line = PanelTokens.HighlightLineAt;
            Func<double, double, double> shape = (x, y) =>
            {
                double dx = Math.Min(x, w - 1 - x); // both ends alike
                double d = SegmentDistance(dx, y, 15, line, w / 2.0, line);          // the line itself
                d = Math.Min(d, SegmentDistance(dx, y, 15, line, 5, line + 10));      // the end turns down and out
                d = Math.Min(d, SegmentDistance(dx, y, 15, line, 8, line - 6));       // and flicks up: an angular end
                d = Math.Min(d, SegmentDistance(dx, y, 5, line + 10, 5, h - 3));      // a short hanger
                d = Math.Min(d, SegmentDistance(dx, y, 27, line, 17, line + 10));     // the inner prong of the chevron
                return d;
            };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double d = shape(x, y), dx = Math.Min(x, w - 1 - x);
                    double fade = dx < 9 && y > line + 10 ? Math.Max(0, 1 - (y - line - 10) / (h - line - 13.0)) : 1; // the hanger fades out downwards
                    p.Set(x, y, WithAlpha(PanelTokens.InkEdge, Cover(d - 3.4) * 0.6 * fade));
                    p.Blend(x, y, 0xFFFFFFFF, Cover(d - 1.9) * fade);
                }
            return p;
        }

        private const double BubbleInk = 3.0; // how thick the bubble's outline is

        /// <summary>A comic speech bubble: parchment with round corners and a dark ink outline.</summary>
        private static PixelImage MakeBubble()
        {
            const int n = 48;
            const double r = 17;
            var p = new PixelImage(n, n) { Smooth = true }.Slice(20);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = Math.Max(0, Math.Abs(x - (n - 1) / 2.0) - ((n - 1) / 2.0 - 1 - r)), dy = Math.Max(0, Math.Abs(y - (n - 1) / 2.0) - ((n - 1) / 2.0 - 1 - r));
                    double d = Math.Sqrt(dx * dx + dy * dy) - r; // below zero = inside
                    p.Set(x, y, WithAlpha(PanelTokens.QrDark, Cover(d)));
                    p.Blend(x, y, PanelTokens.BubbleFill, Cover(d + BubbleInk));
                }
            return p;
        }

        /// <summary>The bubble's tail, its tip down and a little to the left. The top is open: it covers the bubble's own outline there.</summary>
        private static PixelImage MakeBubbleTail()
        {
            const int w = 52, h = 48; // drawn at half size: smooth edge
            var p = new PixelImage(w, h) { Smooth = true };
            const double ax = 7, bx = 45, tx = 17, ty = 45;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double k = y / ty, left = ax + (tx - ax) * k, right = bx + (tx - bx) * k;
                    double lx = (tx - ax) / ty, rx = (tx - bx) / ty;
                    double d = Math.Max((left - x) / Math.Sqrt(1 + lx * lx), (x - right) / Math.Sqrt(1 + rx * rx));
                    p.Set(x, y, WithAlpha(PanelTokens.QrDark, Cover(d)));
                    p.Blend(x, y, PanelTokens.BubbleFill, Cover(d + 2 * BubbleInk));
                }
            return p;
        }

        // ------------------------------------------------------------ helpers

        /// <summary>Repeatable noise in [0,1): the same picture on every run.</summary>
        public static double Noise(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) ^ (uint)(y * 668265263) ^ (uint)(seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (double)0x1000000;
            }
        }

        public static uint Mix(uint a, uint b, double t)
        {
            if (t < 0) t = 0; else if (t > 1) t = 1;
            uint r = 0;
            for (int s = 24; s >= 0; s -= 8)
            {
                double x = (a >> s) & 255, y = (b >> s) & 255;
                r |= (uint)PixelImage.Clamp(x + (y - x) * t) << s;
            }
            return r;
        }

        public static uint WithAlpha(uint rgba, double alpha) { return (rgba & 0xFFFFFF00u) | PixelImage.Clamp(alpha * 255.0); }

        private static uint Shade(uint rgba, double add)
        {
            uint r = rgba & 255;
            for (int s = 24; s >= 8; s -= 8) r |= (uint)PixelImage.Clamp(((rgba >> s) & 255) + add) << s;
            return r;
        }

        private static double SegmentDistance(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
            double t = len <= 0 ? 0 : ((px - ax) * dx + (py - ay) * dy) / len;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double cx = ax + t * dx - px, cy = ay + t * dy - py;
            return Math.Sqrt(cx * cx + cy * cy);
        }

        private static double Cover(double distance) { return distance <= -0.5 ? 1 : distance >= 0.5 ? 0 : 0.5 - distance; }

        // ------------------------------------------------------------ pictures

        /// <summary>The drawer: near-black, a dark outer line, an iron line, a thin gold rule and gold corner brackets.</summary>
        private static PixelImage MakeFrame()
        {
            const int n = 64;
            var p = new PixelImage(n, n).Slice(22);
            p.Fill(0, 0, n, n, PanelTokens.Ink);
            p.Outline(0, PanelTokens.InkEdge);
            p.Outline(1, PanelTokens.Iron);
            p.Outline(2, PanelTokens.InkEdge, 0.6);
            p.Outline(6, PanelTokens.GoldDim, 0.85);
            // Corner accents: a bright bracket outside the rule and a small diamond stud where the rules meet.
            for (int corner = 0; corner < 4; corner++)
            {
                bool right = (corner & 1) != 0, low = (corner & 2) != 0;
                Func<int, int> X = v => right ? n - 1 - v : v;
                Func<int, int> Y = v => low ? n - 1 - v : v;
                for (int i = 4; i < 17; i++)
                {
                    double fade = i < 12 ? 1.0 : (17 - i) / 6.0;
                    p.Blend(X(i), Y(4), PanelTokens.Gold, fade);
                    p.Blend(X(4), Y(i), PanelTokens.Gold, fade);
                }
                for (int dy = -3; dy <= 3; dy++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int m = Math.Abs(dx) + Math.Abs(dy);
                        if (m <= 3) p.Set(X(9 + dx), Y(9 + dy), m == 3 ? PanelTokens.Gold : m == 2 ? PanelTokens.GoldDim : PanelTokens.Ink | 0xFF);
                    }
            }
            return p;
        }

        /// <summary>Laid over the drawer: a warm glow from the top that dies away, and darkness gathering at the foot.</summary>
        private static PixelImage MakeVignette()
        {
            const int w = 48, h = 96;
            var p = new PixelImage(w, h) { Smooth = true };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double u = (x + 0.5) / w - 0.5, v = (y + 0.5) / h;
                    double d = Math.Sqrt(u * u * 2.2 + v * v * 1.9);
                    double glow = Math.Max(0, 1 - d / 0.62);
                    glow = glow * glow * PanelTokens.VignetteWarmAlpha;
                    double side = Math.Pow(Math.Abs(u) * 2, 3.0) * 0.5;
                    double dark = Math.Min(1, Math.Max(0, (v - 0.45) / 0.55) * 0.8 + side) * PanelTokens.VignetteDarkAlpha;
                    p.Set(x, y, WithAlpha(0x000000FF, dark));
                    p.Blend(x, y, WithAlpha(PanelTokens.VignetteWarm, glow));
                }
            return p;
        }

        /// <summary>Fine weathering: specks of light and dark, with a few short scratches. Tiles.</summary>
        private static PixelImage MakeGrain()
        {
            const int n = 96;
            var p = new PixelImage(n, n) { Repeat = true };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double v = Noise(x, y, 11) - 0.5;
                    double coarse = Noise(x / 3, y / 3, 12) - 0.5;
                    double a = Math.Min(1, Math.Abs(v) * 2 * 0.7 + Math.Abs(coarse) * 2 * 0.5) * PanelTokens.GrainAlpha;
                    p.Set(x, y, WithAlpha(v + coarse * 0.6 > 0 ? PanelTokens.Bone : 0x000000FF, a));
                }
            for (int s = 0; s < 7; s++)
            {
                int x = (int)(Noise(s, 1, 13) * n), y = (int)(Noise(s, 2, 13) * n), len = 5 + (int)(Noise(s, 3, 13) * 12);
                bool down = Noise(s, 4, 13) > 0.5;
                for (int i = 0; i < len; i++)
                {
                    int px = (x + i) % n, py = (y + (down ? i / 3 : n - i / 4)) % n;
                    p.Blend(px, py, WithAlpha(PanelTokens.Bone, PanelTokens.GrainAlpha * 1.6));
                }
            }
            return p;
        }

        /// <summary>A forged plate: gradient, a hard edge, a faint top highlight, chipped corners, a little wear.</summary>
        private static PixelImage MakeButton(uint top, uint bottom, uint edge, double highlight, int seed)
        {
            const int n = 32;
            var p = new PixelImage(n, n).Slice(8);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    p.Set(x, y, Shade(Mix(top, bottom, y / (double)(n - 1)), (Noise(x, y, seed) - 0.5) * 5));
            p.Outline(0, PanelTokens.InkEdge);
            p.Outline(1, edge);
            if (highlight > 0) p.Paint(2, 2, n - 4, 1, WithAlpha(PanelTokens.Bone, highlight));
            p.Paint(2, n - 3, n - 4, 1, WithAlpha(0x000000FF, 0.35));
            // Chipped corners: knock out the outer corner pixel and darken the edge's corner.
            foreach (int cx in new[] { 0, n - 1 })
                foreach (int cy in new[] { 0, n - 1 })
                {
                    p.Set(cx, cy, 0x00000000);
                    p.Set(cx == 0 ? 1 : n - 2, cy == 0 ? 1 : n - 2, PanelTokens.InkEdge);
                    p.Set(cx == 0 ? 2 : n - 3, cy == 0 ? 2 : n - 3, edge);
                }
            return p;
        }

        /// <summary>A sunken box for the address.</summary>
        private static PixelImage MakeField()
        {
            const int n = 24;
            var p = new PixelImage(n, n).Slice(6);
            p.Fill(0, 0, n, n, PanelTokens.FieldFill);
            p.Outline(0, PanelTokens.FieldEdge, 0.9);
            p.Paint(1, 1, n - 2, 2, WithAlpha(0x000000FF, 0.55));
            p.Paint(1, n - 2, n - 2, 1, WithAlpha(PanelTokens.Bone, 0.05));
            return p;
        }

        /// <summary>Parchment for the QR code: pale centre (kept flat so stretching never smears), foxed edge, dark rim.</summary>
        private static PixelImage MakePlate()
        {
            const int n = 64, b = 14;
            var p = new PixelImage(n, n).Slice(b);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int edge = Math.Min(Math.Min(x, y), Math.Min(n - 1 - x, n - 1 - y));
                    double t = edge >= b ? 0 : 1 - edge / (double)b;
                    uint c = Mix(PanelTokens.PlateLight, PanelTokens.PlateShade, t * t);
                    if (edge < b) c = Shade(c, (Noise(x, y, 21) - 0.5) * 14 * t);
                    p.Set(x, y, c);
                }
            p.Outline(0, PanelTokens.InkEdge);
            p.Outline(1, PanelTokens.PlateEdge);
            p.Outline(2, PanelTokens.PlateEdge, 0.35);
            p.Outline(5, PanelTokens.PlateEdge, 0.30);
            foreach (int cx in new[] { 0, n - 1 }) foreach (int cy in new[] { 0, n - 1 }) p.Set(cx, cy, 0x00000000);
            return p;
        }

        /// <summary>White lozenge with clipped corners and a dark rim; tinted with the seat's colour when drawn.</summary>
        private static PixelImage MakeBadge()
        {
            const int n = 24, cut = 5;
            var p = new PixelImage(n, n).Slice(8);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int cx = Math.Min(x, n - 1 - x), cy = Math.Min(y, n - 1 - y);
                    int corner = cx + cy;
                    if (corner < cut) continue;
                    bool rim = cx == 0 || cy == 0 || corner == cut;
                    p.Set(x, y, rim ? 0x000000C0u : 0xFFFFFFFFu);
                    if (!rim && (cx == 1 || cy == 1 || corner == cut + 1)) p.Set(x, y, y < n / 2 ? 0xFFFFFFFFu : 0xD0D0D0FFu);
                }
            return p;
        }

        /// <summary>Filled circle (ring = 0) or hollow ring, white, soft edge. Filled = connected, hollow = away.</summary>
        private static PixelImage MakeCircle(int n, double radius, double ring)
        {
            var p = new PixelImage(n, n) { Smooth = true };
            double c = (n - 1) / 2.0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double d = Math.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    double a = Cover(d - radius);
                    if (ring > 0) a *= Cover(radius - ring - d);
                    p.Set(x, y, WithAlpha(0xFFFFFFFF, a));
                }
            return p;
        }

        /// <summary>Tick box. On = gold rim and a bone tick, so the state never depends on colour alone.</summary>
        private static PixelImage MakeCheck(bool on)
        {
            const int n = 36; // drawn at half size: smooth edges
            var p = new PixelImage(n, n) { Smooth = true };
            p.Fill(0, 0, n, n, PanelTokens.FieldFill | 0xFF);
            uint rim = on ? PanelTokens.Gold : PanelTokens.ButtonEdge;
            p.Outline(0, PanelTokens.InkEdge);
            p.Outline(1, rim); p.Outline(2, rim);
            p.Paint(3, 3, n - 6, 3, WithAlpha(0x000000FF, 0.5));
            if (on)
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        double d = Math.Min(SegmentDistance(x, y, 8, 18, 15, 26), SegmentDistance(x, y, 15, 26, 28, 9));
                        p.Blend(x, y, PanelTokens.Bone, Cover(d - 2.4));
                    }
            return p;
        }

        /// <summary>The small gold diamond that sits on rule lines.</summary>
        private static PixelImage MakeDiamond()
        {
            const int n = 22;
            var p = new PixelImage(n, n) { Smooth = true };
            double c = (n - 1) / 2.0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double m = Math.Abs(x - c) + Math.Abs(y - c);
                    p.Set(x, y, WithAlpha(PanelTokens.Gold, Cover(m - 9.5)));
                    p.Blend(x, y, PanelTokens.Ink | 0xFF, Cover(m - 5.0));
                    p.Blend(x, y, PanelTokens.Gold, Cover(m - 1.6));
                }
            return p;
        }

        private static PixelImage MakeWhite()
        {
            var p = new PixelImage(2, 2);
            p.Fill(0, 0, 2, 2, 0xFFFFFFFF);
            return p;
        }

        private static PixelImage MakeChevron(bool down, bool left = false)
        {
            const int n = 24;
            var p = new PixelImage(n, n) { Smooth = true };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double u = down ? y : left ? n - 1 - x : x, v = down ? x : y;
                    double d = Math.Min(SegmentDistance(u, v, 8, 4, 16, 11.5), SegmentDistance(u, v, 16, 11.5, 8, 19));
                    p.Set(x, y, WithAlpha(0xFFFFFFFF, Cover(d - 1.5)));
                }
            return p;
        }

        /// <summary>The fight banner's plate: rule lines above and below, a diamond at each end. Its height is the banner's height.</summary>
        private static PixelImage MakeBanner(uint rule, uint accent)
        {
            int h = (int)PanelTokens.BannerHeight;
            const int w = 96, side = 30;
            var p = new PixelImage(w, h) { Left = side, Right = side, Top = 0, Bottom = 0 };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // The plate thins out towards both ends.
                    int fromEnd = Math.Min(x, w - 1 - x);
                    double a = fromEnd >= side ? 1 : 0.35 + 0.65 * fromEnd / side;
                    p.Set(x, y, WithAlpha(PanelTokens.BannerFill, (PanelTokens.BannerFill & 255) / 255.0 * a));
                }
            for (int x = 0; x < w; x++)
            {
                int fromEnd = Math.Min(x, w - 1 - x);
                double a = fromEnd >= side ? 1 : fromEnd / (double)side;
                p.Blend(x, 0, PanelTokens.InkEdge, a);
                p.Blend(x, 3, rule, a);
                p.Blend(x, h - 4, rule, a);
                p.Blend(x, h - 1, PanelTokens.InkEdge, a);
            }
            double cy = (h - 1) / 2.0;
            foreach (double cx in new[] { 11.0, w - 12.0 })
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double m = Math.Abs(x - cx) + Math.Abs(y - cy);
                        p.Blend(x, y, accent, Cover(m - 4.5));
                        p.Blend(x, y, PanelTokens.Ink | 0xFF, Cover(m - 2.0));
                    }
            return p;
        }
    }
}
