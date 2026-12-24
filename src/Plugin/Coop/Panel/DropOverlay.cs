using System;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// "Drop from bag" on the Shared Screen, in the cart's looks: only while players have voted and the host has not
    /// (the picture stays clean otherwise). Where the cart's vote shows; above the cart while that is up.
    /// </summary>
    public sealed class DropOverlay
    {
        private const float Left = 40f, Wide = 500f, Side = 18f, Head = 58f, Foot = 66f, Note = 28f, Row = 42f, Gap = 24f;
        private const int MaxRows = 5;

        /// <summary>Where the plate is, in panel units; null = not shown.</summary>
        public Rect? Pressable { get; private set; }

        /// <summary>How much room the cart leaves above itself for it.</summary>
        public static float Room(HostPanelModel m) { return m == null || m.Drop == null ? 0f : High(m.Drop.Lines.Count) + Gap; }

        private static int Shown(int lines) { return lines <= MaxRows ? lines : MaxRows - 1; }
        private static float High(int lines) { return Head + Note + Foot + 10f + Mathf.Min(lines, MaxRows) * Row; }

        /// <param name="cart">The cart's plate while it is up; this one then sits on top of it.</param>
        public void Draw(PanelTheme t, HostPanelModel m, Rect? cart, HostPanelActions a, Func<string, Texture2D> icon, Vector2 screen)
        {
            DropFeed.View v = m == null ? null : m.Drop;
            if (v == null) { Pressable = null; return; }
            Event ev = Event.current;
            int lines = v.Lines.Count, shown = Shown(lines);
            float high = High(lines), bottom = cart.HasValue ? cart.Value.y - Gap : screen.y - 98f;
            var r = new Rect(Left, Mathf.Floor(Mathf.Max(8f, bottom - high)), Wide, high);
            Pressable = r;

            B.Shade(new Rect(r.x - 14f, r.y - 14f, r.width + 28f, r.height + 28f));
            GUI.Label(new Rect(r.x + Side, r.y + 4f, Wide - 2f * Side, Head - 16f), "Drop from Bag", t.ShopTitle);
            float y = r.y + Head;
            for (int i = 0; i < shown; i++, y += Row)
            {
                DropFeed.Line l = v.Lines[i];
                Texture2D tex = icon(Icons.IconStore.Key(CoopView.ItemIcon, l.ItemId));
                D.Tex(new Rect(r.x + Side, y + Row - 1f, Wide - 2f * Side, 1f), Texture2D.whiteTexture, new Color32(0x1C, 0x1C, 0x1C, 255));
                if (tex != null) GUI.DrawTexture(new Rect(r.x + Side, y + 1f, Row - 4f, Row - 4f), tex, ScaleMode.ScaleToFit, true);
                float from = r.x + Side + Row + 6f, space = r.xMax - Side - from;
                GUI.Label(new Rect(from, y, space, Row), T.ElideEnd((l.N > 1 ? l.N + " x " : "") + TextClean.Plain(l.Name), Mathf.Max(8, (int)(space / 9f))), t.ShopItem);
            }
            if (shown < lines) { GUI.Label(new Rect(r.x + Side, y, Wide - 2f * Side, Row), "and " + (lines - shown) + " more", t.ShopNote); y += Row; }
            GUI.Label(new Rect(r.x + Side, y, Wide - 2f * Side, Note), T.ElideEnd(v.Status, 60), t.ShopNote);

            var foot = new Rect(r.x + Side, r.yMax - Foot + 6f, Wide - 2f * Side, 52f);
            float half = (foot.width - 10f) / 2f;
            if (B.Press(t, new Rect(foot.x, foot.y, half, foot.height), "Drop", true, true, t.ShopButton) && a.DropVote != null) a.DropVote(v.Stamp);
            if (B.Press(t, new Rect(foot.xMax - half, foot.y, half, foot.height), "Not Yet", true, false, t.ShopButton) && a.DropWait != null) a.DropWait();
            if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition)) ev.Use();
        }
    }
}
