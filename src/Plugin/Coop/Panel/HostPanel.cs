using System;
using System.Collections.Generic;
using UnityEngine;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// Everything the mod draws over the game: the F8 panel (PanelDrawer), the fight banner, rings, cards and tags.
    /// Looks live in PanelTheme and PanelBrush, widgets in PanelDraw.
    /// </summary>
    public sealed class HostPanel
    {
        private readonly PanelTheme _theme;
        private readonly PanelDrawer _drawer;
        private GUIContent _tagContent;

        private PanelModel _bannerModel;
        private BannerParts _banner;
        private string _bannerKey;
        private float _bannerSince;
        private GUIContent _bannerContent;

        private static Texture2D _mark;
        private static bool _markTried;

        /// <summary>The logo in the panel's corner; null (nothing drawn) when it cannot be read.</summary>
        private static Texture2D Mark()
        {
            if (_mark != null || _markTried) return _mark;
            _markTried = true;
            try
            {
                var asm = typeof(HostPanel).Assembly;
                string name = Array.Find(asm.GetManifestResourceNames(), x => x.EndsWith("assets.brand-icon.png", StringComparison.Ordinal));
                using (var st = asm.GetManifestResourceStream(name))
                using (var ms = new System.IO.MemoryStream())
                {
                    st.CopyTo(ms);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                    if (ImageConversion.LoadImage(tex, ms.ToArray(), true)) _mark = tex;
                }
            }
            catch (Exception) { }
            return _mark;
        }

        public HostPanel(Action<string> log)
        {
            _theme = new PanelTheme(log);
            _drawer = new PanelDrawer(log);
        }

        public PanelTheme Theme { get { return _theme; } }

        /// <summary>What is in the "public address" field under "Remote Play: How It Connects" (Players &amp; Settings) (the bridge puts the remembered one in).</summary>
        public string ManualText { get { return _drawer.ManualText; } set { _drawer.ManualText = value; } }

        /// <summary>Call inside OnGUI before drawing. False = the theme could not be made; use the plain panel.</summary>
        public bool Ready() { return _theme.EnsureBuilt(); }

        /// <summary>
        /// True while one of the panel's text boxes has the keyboard (as of the last drawn frame). The bridge passes it to
        /// the input guard, so typing there is not also read by the game.
        /// </summary>
        public bool TextFocused { get { return _drawer.TextFocused; } }

        /// <summary>The HOST CONTROLLER QR's view is open (as of the last drawn frame): while false the bridge lets its one-time code die.</summary>
        public bool HostQrShowing { get { return _drawer.HostQrShowing; } }

        /// <summary>Take the keyboard away from the panel's text boxes (the panel was hidden). Done on the next draw.</summary>
        public void ReleaseFocus() { _drawer.ReleaseFocus(); }

        public void Tick(float now) { _theme.Tick(now); }
        public bool DrawDice(DiceOverlay overlay, Decisions.HostDice dice, long now, Vector2 screen) { return overlay.Draw(_theme, dice, now, screen); }
        /// <summary>One card per player who is in a shop or at the trainer on their phone: where they are and what they are looking at.</summary>
        public void DrawRoom(int row, bool small, int seat, string title, string name, string detail, Texture2D icon, Vector2 screen)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (small)
            {
                // One thin line under the "Remote play on" marker, clear of the game's lists and tabs. Here row counts lines, not cards.
                var line = new GUIContent(T.ElideEnd(name == null ? title : title + " \u00B7 " + name + (string.IsNullOrEmpty(detail) ? "" : ", " + detail), 70));
                float wide = _theme.Tag.CalcSize(line).x + T.BadgeSize + 18f;
                var tag = new Rect(Mathf.Floor((screen.x - wide) / 2f), T.BannerTop + T.TagHeight + 4f + row * (T.BadgeSize + 2f), wide, T.BadgeSize);
                D.Tex(tag, _theme.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill));
                D.Badge(_theme, new Rect(tag.x, tag.y, T.BadgeSize, T.BadgeSize), seat);
                GUI.Label(new Rect(tag.x + T.BadgeSize + 8f, tag.y, wide - T.BadgeSize - 8f, tag.height), line, _theme.Tag);
                return;
            }
            const float w = 420f, h = 128f;
            var box = new Rect(screen.x - w - 16f, screen.y - 150f - (row + 1) * (h + 10f), w, h);
            GUI.Box(box, GUIContent.none, _theme.Frame);
            D.Badge(_theme, new Rect(box.x + 14f, box.y + 12f, T.BadgeSize, T.BadgeSize), seat);
            GUI.Label(new Rect(box.x + T.BadgeSize + 24f, box.y + 12f, w - 60f, T.BadgeSize), title, _theme.BannerText);
            if (icon != null) GUI.DrawTexture(new Rect(box.x + 14f, box.y + 48f, 66f, 66f), icon, ScaleMode.ScaleToFit, true);
            GUI.Label(new Rect(box.x + 92f, box.y + 46f, w - 106f, 24f), T.ElideEnd(name, 40), _theme.BodyRow);
            GUI.Label(new Rect(box.x + 92f, box.y + 70f, w - 106f, 48f), detail ?? "", _theme.Small);
        }

        /// <summary>The shopping cart over the game; m null = hidden.</summary>
        public void DrawCart(CartOverlay cart, HostPanelModel m, Rect? shelf, HostPanelActions a, Func<string, Texture2D> icon, Vector2 screen) { cart.Draw(_theme, m, shelf, a, icon, screen); }

        /// <summary>"1 of 3 Ready to Embark", above the game's Embark button; without one, at the top of the screen. In panel units.</summary>
        public void DrawCount(string text, Rect button, Vector2 screen)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            bool beside = button.width > 0f;
            var line = new GUIContent(T.ElideEnd(text, 80));
            GUIStyle style = beside ? _theme.BannerText : _theme.Tag;
            float wide = style.CalcSize(line).x + 28f, high = beside ? 36f : T.BadgeSize;
            float x = beside ? Mathf.Clamp(button.center.x - wide / 2f, 12f, Mathf.Max(12f, screen.x - wide - 12f)) : (screen.x - wide) / 2f;
            float y = !beside ? T.BannerTop + T.TagHeight + 4f : button.y - high - 10f > 0f ? button.y - high - 10f : button.yMax + 10f;
            var box = new Rect(Mathf.Floor(x), Mathf.Floor(y), wide, high);
            D.Tex(box, _theme.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill));
            GUI.Label(new Rect(box.x + 14f, box.y, wide - 14f, high), line, style);
        }

        /// <summary>What players point at: a bracket and soft light per player, numbers on top (PanelHighlight). <paramref name="at"/> is in panel units.</summary>
        public void DrawPointers(Rect at, List<int> seats) { PanelHighlight.Draw(_theme, at, seats); }

        /// <summary>While the host holds Ctrl: what the mod's own marks mean (PanelHighlight.Legend).</summary>
        public void DrawLegend(Vector2 screen, float y) { PanelHighlight.Legend(_theme, screen, y); }

        /// <summary>Who picked which region: name tags on the game's own cards. <paramref name="tops"/> is in panel units.</summary>
        public void DrawPicks(List<KeyValuePair<int, int>> picks, Dictionary<int, Vector2> tops, Func<int, string> nameOf)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var used = new Dictionary<int, int>();
            foreach (var pick in picks)
            {
                Vector2 at;
                if (!tops.TryGetValue(pick.Key, out at)) continue;
                int row;
                used.TryGetValue(pick.Key, out row);
                used[pick.Key] = row + 1;
                var text = new GUIContent(T.ElideEnd(nameOf(pick.Value), T.NameMaxChars) + " picked this");
                float w = _theme.BannerText.CalcSize(text).x + T.BadgeSize + 34f;
                var box = new Rect(Mathf.Floor(at.x - w / 2f), Mathf.Max(8f, at.y + 8f) + row * 48f, w, 40f);
                // The same look as every highlight: a dark plate under the player's bracket, their number set into it.
                D.Tex(box, _theme.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill));
                Color oldBg = GUI.backgroundColor;
                GUI.backgroundColor = PanelTheme.Col(T.SeatColour(pick.Value));
                GUI.Box(new Rect(box.x, box.y - T.HighlightLineAt, box.width, T.HighlightBracketHeight), GUIContent.none, _theme.Bracket);
                GUI.backgroundColor = oldBg;
                D.Badge(_theme, new Rect(box.x + 12f, box.y + (40f - T.BadgeSize) / 2f, T.BadgeSize, T.BadgeSize), pick.Value);
                GUI.Label(new Rect(box.x + T.BadgeSize + 20f, box.y + (40f - T.BadgeSize) / 2f, w, T.BadgeSize), text, _theme.BannerText);
            }
        }

        public void NextFont() { _theme.NextFont(); }
        public void Dispose() { _theme.Dispose(); }

        public void Draw(HostPanelModel m, HostPanelActions a) { _drawer.Draw(_theme, m, a, Mark()); }

        // ------------------------------------------------------------ the fight banner

        /// <summary>Top centre (top left in a fight), while the drawer is hidden: seat badge and "Quinn's turn: Vann", or the away line in red.</summary>
        public void DrawBanner(PanelModel p, float screenWidth, bool remoteOn = false, bool fight = false)
        {
            if (p != null) PanelBrush.Waiting(_theme, p.Pending, screenWidth, T.BannerTop + (string.IsNullOrEmpty(p.Banner) ? 0f : T.BannerHeight + 4f) + (remoteOn ? T.TagHeight : 0f) + 18f, fight);
            if (p == null || string.IsNullOrEmpty(p.Banner))
            {
                _bannerModel = null; _banner = null; _bannerKey = null;
                if (remoteOn) RemoteTag(screenWidth, T.BannerTop, fight); // no fight banner: the marker stands alone
                return;
            }
            if (remoteOn) RemoteTag(screenWidth, T.BannerTop + T.BannerHeight + 4f, fight);
            if (!ReferenceEquals(p, _bannerModel) || _banner == null)
            {
                _bannerModel = p;
                _banner = BannerParts.Parse(p.Banner, p.Seats);
                _bannerContent = new GUIContent(_banner.Text);
                string key = _banner.Player + "\n" + _banner.Hero + "\n" + (_banner.Away ? "away" : "");
                if (key != _bannerKey)
                {
                    _bannerKey = key;
                    _bannerSince = Time.unscaledTime;
                }
            }
            PanelTheme t = _theme;
            BannerParts b = _banner;
            float alpha = 1f;
            if (!PanelSettings.ReducedMotion && T.BannerFadeSeconds > 0f)
            {
                float k = Mathf.Clamp01((Time.unscaledTime - _bannerSince) / T.BannerFadeSeconds);
                alpha = k * k * (3f - 2f * k);
            }
            GUIStyle text = b.Away ? t.BannerAlertText : t.BannerText;
            float textWidth = text.CalcSize(_bannerContent).x;
            float badge = b.Seat > 0 ? T.BadgeSize + 10f : 0f;
            float width = Mathf.Max(T.BannerMinWidth, textWidth + badge + 2f * T.BannerPadX);
            var r = new Rect(T.BannerX(screenWidth, width, fight), T.BannerTop, width, T.BannerHeight);

            Color old = GUI.color;
            GUI.color = new Color(old.r, old.g, old.b, old.a * alpha);
            try
            {
                GUI.Box(r, GUIContent.none, b.Away ? t.BannerAlertPlate : t.BannerPlate);
                float x = Mathf.Floor(r.x + (r.width - textWidth - badge) / 2f);
                if (b.Seat > 0) D.Badge(t, new Rect(x, Mathf.Floor(r.y + (r.height - T.BadgeSize) / 2f), T.BadgeSize, T.BadgeSize), b.Seat);
                GUI.Label(new Rect(x + badge, r.y, textWidth + 2f, r.height), b.Text, text);
            }
            finally { GUI.color = old; }
        }

        /// <summary>A small, always visible "Remote play on" plate with the banner, so the host never forgets it.</summary>
        private void RemoteTag(float screenWidth, float y, bool fight)
        {
            PanelTheme t = _theme;
            if (_tagContent == null) _tagContent = new GUIContent(RemotePanelPresenter.MarkerText);
            float textWidth = t.Tag.CalcSize(_tagContent).x;
            float width = textWidth + T.DotSize + 6f + 2f * T.TagPadX;
            var r = new Rect(T.BannerX(screenWidth, width, fight), y, width, T.TagHeight);
            D.Tex(r, t.Tex(PanelPixels.White), PanelTheme.Col(T.BannerFill));
            D.MarkerAt(t, new Rect(r.x + T.TagPadX, r.y, r.width - 2f * T.TagPadX + 2f, r.height), RemotePanelPresenter.MarkerText, t.Tag);
        }
    }
}
