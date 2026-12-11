using UnityEngine;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The host panel's widgets. Each one tolerates a missing texture (it just draws less).</summary>
    public static class PanelDraw
    {
        private static readonly string[] Numbers = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12" };
        public static string Number(int n) { return n >= 0 && n < Numbers.Length ? Numbers[n] : n.ToString(); }

        /// <summary>A stretched picture, multiplied by a colour (and by whatever GUI.color already is, so fades carry through).</summary>
        public static void Tex(Rect r, Texture2D tex, Color tint)
        {
            if (tex == null || Event.current == null || Event.current.type != EventType.Repaint) return;
            Color old = GUI.color;
            GUI.color = old * tint;
            GUI.DrawTexture(r, tex);
            GUI.color = old;
        }

        /// <summary>The seat's number on a lozenge in the seat's colour. The number is always there, so colour is never the only cue.</summary>
        public static void Badge(PanelTheme t, Rect r, int seat)
        {
            uint c = T.SeatColour(seat);
            Color oldBg = GUI.backgroundColor, oldText = GUI.contentColor;
            GUI.backgroundColor = PanelTheme.Col(c);
            GUI.Box(r, GUIContent.none, t.Badge);
            GUI.backgroundColor = oldBg;
            GUI.contentColor = PanelTheme.Col(T.IsLight(c) ? T.QrDark : T.Bone);
            GUI.Label(r, Number(seat), t.BadgeText);
            GUI.contentColor = oldText;
        }

        public static void MarkerAt(PanelTheme t, Rect r, string text, GUIStyle style)
        {
            Tex(new Rect(r.x, Mathf.Floor(r.y + (r.height - T.DotSize) / 2f), T.DotSize, T.DotSize), t.Tex(PanelPixels.Dot), PanelTheme.Col(T.GoodText));
            GUI.Label(new Rect(r.x + T.DotSize + 6f, r.y, Mathf.Max(0f, r.width - T.DotSize - 6f), r.height), text, style);
        }

    }
}
