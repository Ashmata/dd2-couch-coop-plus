using System;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The shopping cart on the Shared Screen (2026-12-08): left of the shop, its bottom level with the shop's
    /// list, from the moment the shop opens. Title, what is left of each currency, one row per thing, Check out. It grows
    /// upwards and never covers the shop. While another screen is open only a vote shows, without the rows.
    /// </summary>
    public sealed class CartOverlay
    {
        private const float Left = 40f, Wide = 500f, Side = 18f, Top = 150f, Head = 58f, Purse = 68f, Foot = 66f, Note = 28f, Row = 42f, Least = 28f;

        private static readonly Color Teal = new Color32(0x1F, 0x42, 0x4B, 255), Violet = new Color32(0x48, 0x3C, 0x52, 255);

        /// <summary>Where the cart is, in panel units; null = not shown.</summary>
        public Rect? Pressable { get; private set; }

        public void Draw(PanelTheme t, HostPanelModel m, Rect? shelf, HostPanelActions a, Func<string, Texture2D> icon, Vector2 screen, float above = 0f)
        {
            Event ev = Event.current;
            InnFeed.CartView c = m == null ? null : m.Cart;
            if (c == null || !shelf.HasValue && !c.AnyVote && !c.Busy) { Pressable = null; return; }
            int lines = m.Shop == null || !shelf.HasValue ? 0 : m.Shop.Count;
            float bottom = shelf.HasValue ? Mathf.Min(shelf.Value.yMax, screen.y - 8f) : screen.y - 98f;
            float w = shelf.HasValue ? Mathf.Clamp(shelf.Value.x - 24f - Left, 300f, Wide) : Wide;
            string note = c.Short ?? c.Status ?? (m.Shop == null ? "Click something in the shop to add it" : null);
            float fixedPart = Head + Purse + (note == null ? 0f : Note) + Foot + 10f;
            // Very long carts: thinner rows first, then "and 3 more".
            float room = Mathf.Max(Least, bottom - Top - above - fixedPart), row = lines == 0 ? Row : Mathf.Clamp(room / lines, Least, Row);
            int shown = Mathf.Min(lines, Mathf.FloorToInt(room / row + 0.01f));
            if (shown < lines) shown = Mathf.Max(0, shown - 1);
            float high = fixedPart + (shown + (shown < lines ? 1 : 0)) * row;
            var r = new Rect(Left, Mathf.Floor(bottom - high), w, high);
            Pressable = r;

            B.Shade(new Rect(r.x - 14f, r.y - 14f, r.width + 28f, r.height + 28f));
            GUI.Label(new Rect(r.x + Side, r.y + 4f, w - 2f * Side, Head - 16f), "Shopping Cart", t.ShopTitle);
            Money(t, c, icon, new Rect(r.x + Side, r.y + Head, w - 2f * Side, Purse - 12f));
            float y = r.y + Head + Purse;
            for (int i = 0; i < shown; i++, y += row)
            {
                ShopLine s = m.Shop[i];
                float pic = row - 4f, x = r.xMax - Side - 34f;
                Texture2D tex = icon(s.Icon), coin = icon(s.Coin);
                D.Tex(new Rect(r.x + Side, y + row - 1f, w - 2f * Side, 1f), Texture2D.whiteTexture, new Color32(0x1C, 0x1C, 0x1C, 255)); // the shop's thin grey rule
                if (tex != null) GUI.DrawTexture(new Rect(r.x + Side, y + 1f, pic, pic), tex, ScaleMode.ScaleToFit, true);
                if (!c.Busy)
                {
                    // A drawn cross: take one out.
                    var hit = new Rect(x, y, 34f, row);
                    Color cross = hit.Contains(ev.mousePosition) ? new Color32(0xC0, 0x3A, 0x2C, 255) : new Color32(0x55, 0x55, 0x55, 255);
                    Cross(new Vector2(hit.xMax - 12f, hit.center.y), cross);
                    if (GUI.Button(hit, GUIContent.none, GUIStyle.none) && a.CartTake != null) a.CartTake(s.Id);
                }
                GUI.Label(new Rect(x - 52f, y, 42f, row), s.Cost == 0 ? "Free" : s.Cost.ToString(), t.ShopPrice); // pets cost nothing
                if (coin != null) GUI.DrawTexture(new Rect(x - 84f, y + (row - 22f) / 2f, 22f, 22f), coin, ScaleMode.ScaleToFit, true);
                float from = r.x + Side + pic + 10f, space = x - 92f - from;
                GUI.Label(new Rect(from, y, space, row), T.ElideEnd((s.N > 1 ? s.N + " x " : "") + s.Text, Mathf.Max(8, (int)(space / 9f))), t.ShopItem);
            }
            if (shown < lines) { GUI.Label(new Rect(r.x + Side, y, w - 2f * Side, row), "and " + (lines - shown) + " more", t.ShopNote); y += row; }
            if (note != null) { GUI.Label(new Rect(r.x + Side, y, w - 2f * Side, Note), T.ElideEnd(note, 60), c.Short != null ? t.ShopBad : t.ShopNote); y += Note; }

            bool can = !c.Busy && !c.HostVoted && c.Short == null && c.Lines.Count > 0, wait = !c.Busy && c.AnyVote;
            var foot = new Rect(r.x + Side, r.yMax - Foot + 6f, w - 2f * Side, 52f);
            float half = can && wait ? (foot.width - 10f) / 2f : foot.width;
            if (can && B.Press(t, new Rect(foot.x, foot.y, half, foot.height), "Check Out", true, true, t.ShopButton) && a.CartVote != null) a.CartVote(c.Stamp);
            if (wait && B.Press(t, new Rect(foot.xMax - half, foot.y, half, foot.height), "Not Yet", true, false, t.ShopButton) && a.CartWait != null) a.CartWait();
            if (!can && !wait) B.Press(t, foot, c.Busy ? "Checking Out" : "Check Out", false, true, t.ShopButton); // same place, so nothing jumps once it can be pressed
            if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition)) ev.Use();
        }

        private static void Cross(Vector2 at, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            for (int i = -6; i <= 6; i++)
            {
                D.Tex(new Rect(at.x + i - 1f, at.y + i - 1f, 3f, 3f), Texture2D.whiteTexture, c);
                D.Tex(new Rect(at.x + i - 1f, at.y - i - 1f, 3f, 3f), Texture2D.whiteTexture, c);
            }
        }

        /// <summary>Like the game's own row under the bag: the symbol and a number between two coloured lines.</summary>
        private static void Money(PanelTheme t, InnFeed.CartView c, Func<string, Texture2D> icon, Rect r)
        {
            if (c.Left == null || c.Left.Count == 0) return;
            float w = r.width / c.Left.Count;
            for (int i = 0; i < c.Left.Count; i++)
            {
                InnFeed.Purse p = c.Left[i];
                var box = new Rect(r.x + i * w, r.y, w - 8f, r.height);
                Color line = p.Kind == "mastery" ? Teal : p.Kind == "bauble" ? Violet : new Color32(0x55, 0x40, 0x2B, 255);
                B.Stroke(box.x, box.y, box.width, line);
                B.Stroke(box.x, box.yMax - 7f, box.width, line);
                GUIStyle style = p.N < 0 ? t.ShopNumberBad : t.ShopNumber;
                var n = new GUIContent(p.N.ToString());
                float num = style.CalcSize(n).x + 2f, x = box.center.x - (34f + num) / 2f;
                Texture2D tex = icon(p.Icon);
                if (tex != null) GUI.DrawTexture(new Rect(x, box.center.y - 15f, 30f, 30f), tex, ScaleMode.ScaleToFit, true);
                GUI.Label(new Rect(x + 36f, box.y, num, box.height), n, style);
            }
        }
    }
}
