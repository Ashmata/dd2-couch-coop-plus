using System.Collections.Generic;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The look of the game's shop, shared by the shopping cart and the F8 panel: dry brush strokes, black that fades at its
    /// edges, and controls that light up under the mouse. Drawn by arithmetic; no game art.
    /// </summary>
    public static class PanelBrush
    {
        public static readonly Color Gold = new Color32(0x6F, 0x59, 0x2F, 255), Rule = new Color32(0x2A, 0x28, 0x25, 255);
        private static readonly Color Grey = new Color32(0x2A, 0x2A, 0x2A, 255), Plain = new Color32(0x48, 0x43, 0x3C, 255), Lit = new Color32(0xA7, 0x8B, 0x59, 255),
            TextLit = new Color32(0xE2, 0xC8, 0x8E, 255), TextGold = new Color32(0xC8, 0xA8, 0x6A, 255), TextPlain = new Color32(0xA8, 0xA1, 0x95, 255), TextOff = new Color32(0x45, 0x45, 0x45, 255);
        private static Texture2D s_stroke;
        private static GUIStyle s_dark, s_glow;

        private static void Paint()
        {
            if (s_stroke != null) return;
            const int w = 512, h = 12, n = 64, soft = 22;
            var rnd = new System.Random(7);
            var px = new Color32[w * h];
            float top = 1f, low = 1f;
            for (int x = 0; x < w; x++)
            {
                if (rnd.Next(5) == 0) top = (float)rnd.NextDouble() * 2.2f;
                if (rnd.Next(5) == 0) low = (float)rnd.NextDouble() * 2.2f;
                float thin = Mathf.Max(0f, (x - 440f) / 72f) * 5f; // the tip
                for (int y = 0; y < h; y++)
                {
                    bool ink = y >= 1f + low + thin && y <= h - 2f - top - thin;
                    byte v = (byte)(175 + rnd.Next(80));
                    px[y * w + x] = new Color32(v, v, v, (byte)(ink ? 255 : 0));
                }
            }
            var stroke = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            stroke.SetPixels32(px);
            stroke.Apply(false, true);
            px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(i % n, n - 1 - i % n), Mathf.Min(i / n, n - 1 - i / n)) / (float)soft);
                px[i] = new Color32(0, 0, 0, (byte)(245f * Mathf.SmoothStep(0f, 1f, edge)));
            }
            var dark = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            dark.SetPixels32(px);
            dark.Apply(false, true);
            s_dark = new GUIStyle { border = new RectOffset(soft + 2, soft + 2, soft + 2, soft + 2) };
            s_dark.normal.background = dark;
            // A bright line with light falling off it, mostly outwards.
            var light = new Color32[n * n];
            for (int i = 0; i < light.Length; i++)
            {
                float d = Mathf.Min(Mathf.Min(i % n, n - 1 - i % n), Mathf.Min(i / n, n - 1 - i / n)) - GlowOut;
                float a = d >= 0f && d < 2f ? 1f : d < 0f ? Mathf.Clamp01((d + GlowOut) / GlowOut) : Mathf.Clamp01(1f - (d - 1f) / 9f);
                light[i] = new Color32(255, 255, 255, (byte)(d >= 0f && d < 2f ? 255f : (d < 0f ? 170f : 80f) * a * a));
            }
            var glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            glow.SetPixels32(light);
            glow.Apply(false, true);
            s_glow = new GUIStyle { border = new RectOffset(26, 26, 26, 26) };
            s_glow.normal.background = glow;
            s_stroke = stroke;
        }

        private const int GlowOut = 14;

        /// <summary>A glowing gold border around something that waits for the host. It breathes slowly; steady with ReducedMotion.</summary>
        public static void Glow(Rect r) { Glow(r, new Color(1f, 0.78f, 0.38f)); }

        /// <summary>Around every QR code that opens the screen share and is not a controller (2026-12-23).</summary>
        public static readonly Color ScreenRed = new Color32(0xFF, 0x2A, 0x1E, 255);

        public static void RedGlow(Rect code)
        {
            for (int ring = 0; ring < 3; ring++) // wide and strong: seen from across the room
                Glow(new Rect(code.x - 6f - 3f * ring, code.y - 6f - 3f * ring, code.width + 12f + 6f * ring, code.height + 12f + 6f * ring), ScreenRed);
            D.Tex(new Rect(code.x - 6f, code.y - 6f, code.width + 12f, code.height + 12f), Texture2D.whiteTexture, ScreenRed);
        }

        /// <summary>A lit box behind something the host must answer: warm fill, bright edge, and the glow. Draw it first.</summary>
        public static void Card(Rect r)
        {
            Glow(r);
            D.Tex(r, Texture2D.whiteTexture, new Color32(0xE2, 0xB3, 0x55, 255));
            D.Tex(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), Texture2D.whiteTexture, new Color32(0x33, 0x25, 0x0D, 255));
        }

        public static void Glow(Rect r, Color c)
        {
            Paint();
            float k = PanelSettings.ReducedMotion ? 1f : 0.7f + 0.3f * (float)System.Math.Sin(Time.unscaledTime * 4.0);
            Color old = GUI.color;
            GUI.color = old * new Color(c.r, c.g, c.b, k);
            GUI.Box(new Rect(r.x - GlowOut, r.y - GlowOut, r.width + 2f * GlowOut, r.height + 2f * GlowOut), GUIContent.none, s_glow);
            GUI.color = old;
        }

        /// <summary>While the panel is closed: someone wants to join, in a glowing plate at the bottom right, above the banner. Nothing to press on it. Gives back its top, or <paramref name="bottom"/> when nobody waits.</summary>
        public static float Waiting(PanelTheme t, List<PanelPending> who, float screenWidth, float bottom, bool fight = false)
        {
            if (who == null || who.Count == 0 || who[0] == null) return bottom;
            string text = (who.Count == 1 ? PanelTokens.ElideEnd(who[0].Name, 18) + " wants to join" : who.Count + " players want to join") + ". Press F8.";
            float w = t.PanelButton.CalcSize(new GUIContent(text)).x + 48f;
            var r = new Rect(PanelTokens.BannerX(screenWidth, w, fight), bottom - 42f - GlowOut, w, 42f);
            D.Tex(r, Texture2D.whiteTexture, new Color32(0x08, 0x07, 0x06, 235));
            Glow(r);
            Word(r, text, t.PanelButton, TextLit);
            return r.y - GlowOut;
        }

        /// <summary>Black with soft edges.</summary>
        public static void Shade(Rect r) { Paint(); GUI.Box(r, GUIContent.none, s_dark); }

        public static void Stroke(float x, float y, float w, Color c, float high = 7f) { Paint(); D.Tex(new Rect(x, y, w, high), s_stroke, c); }

        private static bool Over(Rect r) { return r.Contains(Event.current.mousePosition); }

        private static void Word(Rect r, string text, GUIStyle style, Color c)
        {
            Color old = GUI.contentColor;
            GUI.contentColor = c;
            GUI.Label(r, text, style);
            GUI.contentColor = old;
        }

        /// <summary>A button: a word between two strokes. <paramref name="main"/> = gold, the press being suggested.</summary>
        public static bool Press(PanelTheme t, Rect r, string text, bool on, bool main, GUIStyle style = null)
        {
            bool hover = on && Over(r);
            Color line = !on ? Grey : hover ? Lit : main ? Gold : Plain;
            Stroke(r.x, r.y, r.width, line);
            Stroke(r.x, r.yMax - 7f, r.width, line);
            Word(r, text, style ?? t.PanelButton, !on ? TextOff : hover ? TextLit : main ? TextGold : TextPlain);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && on;
        }

        /// <summary>The press a lit box waits for: solid gold with a dark word.</summary>
        public static bool Act(PanelTheme t, Rect r, string text)
        {
            D.Tex(r, Texture2D.whiteTexture, Over(r) ? new Color32(0xFF, 0xD8, 0x86, 255) : new Color32(0xE2, 0xB3, 0x55, 255));
            Word(r, text, t.PanelButton, new Color32(0x1A, 0x12, 0x05, 255));
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>One of the pages: the open one is gold over a stroke.</summary>
        public static bool Tab(PanelTheme t, Rect r, string text, bool open)
        {
            if (open) Stroke(r.x + 8f, r.yMax - 8f, r.width - 16f, Lit, 8f);
            Word(new Rect(r.x, r.y, r.width, r.height - 6f), text, t.PanelTab, open || Over(r) ? TextLit : TextPlain);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && !open;
        }

        /// <summary>One of two choices side by side: the chosen one has a gold wash.</summary>
        public static bool Pick(PanelTheme t, Rect r, string text, bool chosen)
        {
            if (chosen) D.Tex(new Rect(r.x, r.y + 4f, r.width, r.height - 8f), Texture2D.whiteTexture, new Color32(0x6F, 0x59, 0x2F, 70));
            return Press(t, r, text, true, chosen) && !chosen;
        }

        /// <summary>One of several choices, with an arrow at each side and a dot for every choice. -1 or 1 when an arrow is pressed; a press on the words is the next one.</summary>
        public static int Choose(PanelTheme t, Rect r, string text, int index, int count)
        {
            const float arrow = 48f;
            Rect left = new Rect(r.x, r.y, arrow, r.height), right = new Rect(r.xMax - arrow, r.y, arrow, r.height);
            bool onLeft = Over(left), onAny = Over(r);
            Stroke(r.x, r.y, r.width, onAny ? Lit : Plain);
            Stroke(r.x, r.yMax - 7f, r.width, onAny ? Lit : Plain);
            float mid = Mathf.Floor(r.center.y) - 9f;
            D.Tex(new Rect(left.center.x - 9f, mid, 18f, 18f), t.Tex(PanelPixels.ChevronLeft), onLeft ? TextLit : Lit);
            D.Tex(new Rect(right.center.x - 9f, mid, 18f, 18f), t.Tex(PanelPixels.ChevronRight), onAny && !onLeft ? TextLit : Lit);
            Word(new Rect(left.xMax, r.y, r.width - 2f * arrow, r.height), text, t.PanelButton, TextGold);
            for (int i = 0; i < count; i++)
                D.Tex(new Rect(Mathf.Floor(r.center.x - count * 8f) + i * 16f + 5f, r.yMax + 6f, 6f, 6f), Texture2D.whiteTexture, i == index ? TextGold : Plain);
            if (GUI.Button(left, GUIContent.none, GUIStyle.none)) return -1;
            return GUI.Button(new Rect(left.xMax, r.y, r.width - arrow, r.height), GUIContent.none, GUIStyle.none) ? 1 : 0;
        }

        /// <summary>A quiet choice that is only words.</summary>
        /// <summary>A gold link with an arrow at its right end: for one action that should always be in reach.</summary>
        public static bool GoldLink(PanelTheme t, Rect r, string text)
        {
            bool hover = Over(r);
            Word(new Rect(r.x, r.y, r.width - 24f, r.height), text, t.PanelGold, hover ? TextLit : TextGold);
            D.Tex(new Rect(r.xMax - 16f, Mathf.Floor(r.center.y) - 6f, 12f, 12f), t.Tex(PanelPixels.ChevronRight), hover ? TextLit : Lit);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        public static bool Link(PanelTheme t, Rect r, string text, bool right = false)
        {
            Word(r, text, right ? t.PanelFaintRight : t.PanelSmallLine, Over(r) ? TextLit : TextPlain);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>Opens and closes what is under it.</summary>
        public static bool Fold(PanelTheme t, Rect r, string text, bool open, string now = null)
        {
            bool hover = Over(r);
            D.Tex(new Rect(r.x, Mathf.Floor(r.center.y) - 6f, 12f, 12f), t.Tex(open ? PanelPixels.ChevronDown : PanelPixels.ChevronRight), hover ? TextLit : Lit);
            Word(new Rect(r.x + 22f, r.y, r.width - 22f, r.height), text, t.PanelChoice, hover ? TextLit : TextPlain); if (now != null && !open) Word(r, now, t.PanelFaintRight, hover ? TextLit : TextPlain);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>Tick box and label; the whole of <paramref name="r"/> can be pressed (the line under the label too).</summary>
        public static bool Check(PanelTheme t, Rect r, bool on, string label)
        {
            D.Tex(new Rect(r.x, r.y + 1f, 24f, 24f), t.Tex(on ? PanelPixels.CheckOn : PanelPixels.CheckOff), Color.white);
            Word(new Rect(r.x + 40f, r.y, r.width - 90f, 26f), label, t.PanelChoice, Over(r) ? TextLit : (Color)new Color32(0xE8, 0xDE, 0xC8, 255));
            Word(new Rect(r.xMax - 50f, r.y, 50f, 26f), on ? "On" : "Off", t.PanelFaintRight, on ? TextGold : TextPlain);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>Whose hero it is; a press passes the hero on.</summary>
        public static bool Owner(PanelTheme t, Rect r, int seat, string name)
        {
            bool hover = Over(r);
            Stroke(r.x, r.y, r.width, hover ? Lit : Plain);
            Stroke(r.x, r.yMax - 7f, r.width, hover ? Lit : Plain);
            D.Badge(t, new Rect(r.x + 8f, r.y + (r.height - 24f) / 2f, 24f, 24f), seat);
            Word(new Rect(r.x + 42f, r.y, r.width - 66f, r.height), T.ElideEnd(name, 14), t.PanelChoice, hover ? TextLit : TextPlain);
            D.Tex(new Rect(r.xMax - 20f, Mathf.Floor(r.center.y) - 6f, 12f, 12f), t.Tex(PanelPixels.ChevronRight), hover ? TextLit : Lit);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
