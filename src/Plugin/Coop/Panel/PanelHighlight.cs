using System.Collections.Generic;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// How the Shared Screen shows what a player points at: the game's own mark on the chosen hero (a gold bracket with
    /// angular ends, warm light rising behind the hero) turned upside down, in the player's colour. A bracket along the
    /// top, light falling softly from it, and the player's number on a badge set into the bracket, in the game's
    /// typeface. Up to four players on one thing: their brackets nest outwards, one badge each, side by side, and the
    /// light gets fainter per player so it never turns into a solid block. No hard edges and no box.
    /// IMGUI always draws over the game's own canvases, so the light is kept faint and the bracket sits above the
    /// thing; the bridge leaves out any highlight that would touch an open game tooltip (CoopBridge.DrawThemed).
    /// Used for every highlight (fight, encounters, the map, the Inn, region and hero picks) and by tools/panel-preview.
    /// </summary>
    public static class PanelHighlight
    {
        /// <summary><paramref name="at"/> is what is pointed at, in panel units; <paramref name="seats"/> who points, innermost first.</summary>
        public static void Draw(PanelTheme t, Rect at, IList<int> seats, float alpha = 1f)
        {
            if (t == null || seats == null || seats.Count == 0 || Event.current == null || Event.current.type != EventType.Repaint) return;
            int n = Mathf.Min(seats.Count, 8);
            float w = Mathf.Max(at.width, T.HighlightMinWidth), x = Mathf.Floor(at.center.x - w / 2f);
            float lineAt = T.HighlightLineAt;
            float top = Mathf.Max(T.BadgeSize / 2f + 2f + (n - 1) * T.HighlightStep, at.y); // the badges stay on screen
            Color old = GUI.color, oldBg = GUI.backgroundColor;
            try
            {
                // Light first, so the brackets and numbers stay crisp on top of it.
                Texture2D glow = t.Tex(PanelPixels.HighlightGlow);
                float share = alpha / Mathf.Sqrt(n);
                for (int i = n - 1; i >= 0; i--)
                {
                    Color c = PanelTheme.Col(T.SeatColour(seats[i]));
                    D.Tex(new Rect(x - 10f, top, w + 20f, Mathf.Max(40f, at.height * T.HighlightGlowDepth)), glow, new Color(c.r, c.g, c.b, share));
                }
                for (int i = n - 1; i >= 0; i--)
                {
                    float g = i * T.HighlightStep;
                    GUI.color = new Color(old.r, old.g, old.b, old.a * alpha);
                    GUI.backgroundColor = PanelTheme.Col(T.SeatColour(seats[i]));
                    GUI.Box(new Rect(x - g, Mathf.Floor(top - g - lineAt), w + 2f * g, T.HighlightBracketHeight), GUIContent.none, t.Bracket);
                }
                GUI.backgroundColor = oldBg;
                float row = n * T.BadgeSize + (n - 1) * 4f, y = Mathf.Floor(top - (n - 1) * T.HighlightStep - T.BadgeSize / 2f);
                for (int i = 0; i < n; i++) D.Badge(t, new Rect(Mathf.Floor(at.center.x - row / 2f + i * (T.BadgeSize + 4f)), y, T.BadgeSize, T.BadgeSize), seats[i]);
            }
            finally { GUI.color = old; GUI.backgroundColor = oldBg; }
        }

        /// <summary>The space a highlight takes around <paramref name="at"/> (for keeping it off the game's tooltips).</summary>
        public static Rect Bounds(Rect at, int seats)
        {
            float w = Mathf.Max(at.width, T.HighlightMinWidth) + 20f + 2f * seats * T.HighlightStep, up = T.BadgeSize / 2f + 2f + seats * T.HighlightStep;
            return new Rect(at.center.x - w / 2f, at.y - up, w, at.height + up);
        }

        public const string LegendTitle = "Couch Co-op+ marks";
        private static readonly string[] Rows =
        {
            "A player is pointing here: a bracket and soft light in their colour, with their number. One per player.",
            "Speech bubble: a ping or suggestion from that player, above their hero.",
            "Turn banner: whose turn it is, and the hero they play.",
        };
        public const float LegendWidth = 560f;

        /// <summary>
        /// While the host holds Ctrl (the game's own key for explaining its icons): what the mod's own marks mean, on a
        /// small plate at the top right. <paramref name="screen"/> in panel units.
        /// </summary>
        public static void Legend(PanelTheme t, Vector2 screen, float y)
        {
            if (t == null || Event.current == null || Event.current.type != EventType.Repaint) return;
            const float pad = 16f, rowH = 54f, sample = 96f;
            float h = pad + 26f + Rows.Length * rowH + pad - 6f;
            var box = new Rect(Mathf.Floor(screen.x - LegendWidth - 16f), y, LegendWidth, h);
            GUI.Box(box, GUIContent.none, t.Frame);
            GUI.Label(new Rect(box.x + pad, box.y + pad - 6f, box.width - 2f * pad, 28f), LegendTitle, t.PanelGroup ?? t.Heading);
            float textX = box.x + pad + sample + 14f, textW = box.xMax - pad - textX;
            for (int i = 0; i < Rows.Length; i++)
            {
                var cell = new Rect(box.x + pad, box.y + pad + 26f + i * rowH, sample, rowH - 8f);
                if (i == 0)
                {
                    var thing = new Rect(cell.x + 18f, cell.y + 18f, sample - 36f, cell.height - 18f);
                    D.Tex(thing, t.Tex(PanelPixels.White), PanelTheme.Col(0x2A2622FF));
                    Draw(t, thing, new[] { 2 });
                }
                else if (i == 1)
                {
                    var say = new Rect(cell.x + 8f, cell.y, sample - 16f, 34f);
                    GUI.Box(say, GUIContent.none, t.Bubble);
                    D.Tex(new Rect(say.center.x - 9f, say.yMax - 4f, 18f, 16f), t.Tex(PanelPixels.BubbleTail), Color.white);
                    GUI.Label(say, "Help!", t.BubbleText);
                }
                else
                {
                    var plate = new Rect(cell.x, cell.y + (cell.height - 22f) / 2f, sample, 22f);
                    D.Tex(plate, t.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill));
                    D.Badge(t, new Rect(plate.x + 4f, plate.y - 3f, T.BadgeSize, T.BadgeSize), 2);
                }
                GUI.Label(new Rect(textX, cell.y, textW, rowH - 4f), Rows[i], t.Small);
            }
        }
    }
}
