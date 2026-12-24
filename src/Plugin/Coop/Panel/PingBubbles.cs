using System;
using System.Collections.Generic;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// A ping as a comic speech bubble above the head of the sender's hero (Ashmata, 2026-12-23): parchment, dark ink
    /// outline, a tail pointing down at the hero, the player's number on the corner. One bubble per player, the newest
    /// one. Two that would overlap stack upwards. Fades like the ping line (<see cref="PingFade"/>). Nothing to press.
    /// </summary>
    public sealed class PingBubbles
    {
        public const float MaxText = 210f, PadX = 16f, PadY = 9f, TailWidth = 26f, TailHeight = 24f, TailOverlap = 4f, AboveHead = 20f;
        private const int MaxChars = 90;

        private sealed class Bubble
        {
            public readonly PingFade Fade = new PingFade();
            public uint Hero;
            public string For;
            public GUIContent Content;
        }

        private readonly SortedDictionary<int, Bubble> _bySeat = new SortedDictionary<int, Bubble>();
        private readonly List<Rect> _placed = new List<Rect>();

        /// <summary>Layout pass only: what the hub says is being said right now.</summary>
        public void Take(List<Speech> said)
        {
            if (said != null)
                foreach (Speech s in said)
                    if (s.Hero != 0 && !_bySeat.ContainsKey(s.Seat)) _bySeat[s.Seat] = new Bubble();
            foreach (var kv in _bySeat)
            {
                string words = null;
                if (said != null)
                    foreach (Speech s in said)
                        if (s.Seat == kv.Key && s.Hero != 0) { words = s.Words; kv.Value.Hero = s.Hero; }
                kv.Value.Fade.Take(words, Time.unscaledTime);
            }
        }

        /// <param name="find">Where a hero is, in panel units; null = not on the screen, then nothing is drawn.</param>
        /// <param name="covered">True = the game has a tooltip open there, so the bubble is left out.</param>
        public void Draw(PanelTheme t, Vector2 screen, Func<uint, Rect?> find, Func<Rect, bool> covered)
        {
            if (t == null || t.BubbleText == null || Event.current == null || Event.current.type != EventType.Repaint) return;
            _placed.Clear();
            foreach (var kv in _bySeat)
            {
                Bubble b = kv.Value;
                float a = b.Fade.Opacity(Time.unscaledTime, PanelSettings.ReducedMotion);
                if (a <= 0f || b.Fade.Text == null) continue;
                Rect? at = find(b.Hero);
                if (!at.HasValue) continue;
                if (b.For != b.Fade.Text) { b.For = b.Fade.Text; b.Content = new GUIContent(T.ElideEnd(b.For, MaxChars)); }
                Rect r = Place(t.BubbleText, b.Content, at.Value, screen);
                if (covered != null && covered(r)) continue;
                _placed.Add(r);
                Color old = GUI.color;
                GUI.color = new Color(old.r, old.g, old.b, old.a * a);
                try
                {
                    GUI.Box(r, GUIContent.none, t.Bubble);
                    float tail = Mathf.Clamp(at.Value.center.x - TailWidth / 2f, r.x + 18f, Mathf.Max(r.x + 18f, r.xMax - 18f - TailWidth));
                    D.Tex(new Rect(Mathf.Floor(tail), r.yMax - TailOverlap, TailWidth, TailHeight), t.Tex(PanelPixels.BubbleTail), Color.white);
                    GUI.Label(new Rect(r.x + PadX - 2f, r.y + PadY, r.width - 2f * PadX + 4f, r.height - 2f * PadY), b.Content, t.BubbleText);
                    D.Badge(t, new Rect(Mathf.Floor(r.x - T.BadgeSize * 0.6f), Mathf.Floor(r.y - T.BadgeSize * 0.45f), T.BadgeSize, T.BadgeSize), kv.Key);
                }
                finally { GUI.color = old; }
            }
        }

        private Rect Place(GUIStyle style, GUIContent words, Rect hero, Vector2 screen)
        {
            float text = Mathf.Min(style.CalcSize(words).x + 2f, MaxText);
            float w = Mathf.Max(64f, text + 2f * PadX), h = style.CalcHeight(words, w - 2f * PadX) + 2f * PadY;
            float x = Mathf.Clamp(hero.center.x - w / 2f, 12f, Mathf.Max(12f, screen.x - w - 12f));
            float y = hero.y - AboveHead - TailHeight + TailOverlap - h;
            var r = new Rect(Mathf.Floor(x), Mathf.Floor(Mathf.Max(12f, y)), w, h);
            foreach (Rect other in _placed)
                if (new Rect(other.x - 12f, other.y - 12f, other.width + 24f, other.height + 24f).Overlaps(r))
                    r = new Rect(r.x, Mathf.Floor(Mathf.Max(12f, other.y - h - 14f)), w, h);
            return r;
        }
    }
}
