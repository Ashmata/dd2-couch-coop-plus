using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The newest ping ("Quinn: Careful!") as one small line above the banner on the Shared Screen, on the
    /// banner's dark plate in the panel's own typeface. Fades in and out (<see cref="PingFade"/>). Draws nothing else.
    /// </summary>
    public sealed class PingLine
    {
        public const float Height = 24f, PadX = 10f;
        private const int MaxChars = 90;

        private readonly PingFade _fade = new PingFade();
        private string _for;
        private GUIContent _content;
        private GUIStyle _style, _styleFrom;

        /// <summary>Layout pass only, so every pass of a frame shows the same line.</summary>
        public void Take(string line) { _fade.Take(line, Time.unscaledTime); }

        /// <summary>The themed panel's look.</summary>
        public void Draw(PanelTheme t, float screenWidth, float bottom, bool fight)
        {
            if (t == null || t.Small == null) return;
            if (!ReferenceEquals(_styleFrom, t.Small)) // the theme rebuilds its styles when the host changes font
            {
                _styleFrom = t.Small;
                _style = new GUIStyle(t.Small) { wordWrap = false, alignment = TextAnchor.MiddleLeft };
                _style.normal.textColor = PanelTheme.Col(T.Bone);
            }
            Draw(_style, t.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill), screenWidth, bottom, fight);
        }

        /// <summary>The plain panel's look: its own small style on its own dark texture.</summary>
        public void Draw(GUIStyle style, Texture2D plate, Color tint, float screenWidth, float bottom, bool fight)
        {
            float a = _fade.Opacity(Time.unscaledTime, PanelSettings.ReducedMotion);
            string text = _fade.Text;
            if (a <= 0f || text == null || style == null) return;
            if (text != _for)
            {
                _for = text;
                _content = new GUIContent(T.ElideEnd(text, MaxChars));
            }
            float width = style.CalcSize(_content).x + 2f * PadX;
            var r = new Rect(T.BannerX(screenWidth, width, fight), bottom - Height, width, Height);
            Color old = GUI.color;
            GUI.color = new Color(old.r, old.g, old.b, old.a * a);
            try
            {
                D.Tex(r, plate, tint);
                GUI.Label(new Rect(r.x + PadX, r.y, r.width - PadX, r.height), _content, style);
            }
            finally { GUI.color = old; }
        }
    }
}
