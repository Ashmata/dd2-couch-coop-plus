using System;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The F8 panel (docs/host-panel-flow.md): on top, always, what needs the host now (join requests, a vote) and the
    /// status lines with Stop; then two tabs. Connect asks how the friends join and walks through that way as numbered
    /// steps; Players &amp; Settings holds who is here, the heroes and every setting. Every place is worked out here, no
    /// GUILayout, so tools/panel-preview can draw the same code to a picture.
    /// Parts: PanelDrawer.Invite.cs (Connect), PanelDrawer.Table.cs and PanelDrawer.Settings.cs (Players &amp; Settings).
    /// </summary>
    public sealed partial class PanelDrawer
    {
        private const float Side = 30f, Wide = T.DrawerWidth - 2f * Side, Foot = 74f, High = 42f, Qr = 250f, SlideSeconds = 0.18f, Indent = 44f;
        private static readonly string[] TabNames = { "Connect", "Players & Settings" };
        private static readonly GUIContent Content = new GUIContent();

        private readonly Action<string> _log;
        private PanelTab? _tab;      // the host's own pick this opening; null = HostFlow.Pick decides
        private JoinWay? _way;       // how the friends join: remembered for the whole session
        private StepKind? _open;     // a finished step the host opened again
        private bool _skipShare;     // the host skipped the Online guide's screen share step
        private string _inviteAsked, _inviteCopied; // the invite Copy Invite was pressed for; the one that really reached the clipboard
        private bool _inviteShown;   // preview pictures only: show the invite step as done
        private float _appliedAt = -10f; // when Apply (public address) was last pressed with a usable address
        private bool _more, _seeMore, _steps, _roomHome, _typeDead, _releaseFocus;
        private string _manual = "", _pasted;
        private Action _next; // a change of tab or of what is open: done before the next frame, never in the middle of one
        private Vector2 _scroll;
        private float _tall, _openedAt, _scrollTo = -1f;
        private int _lastFrame = -10;

        public PanelDrawer(Action<string> log) { _log = log; }

        public string ManualText { get { return _manual; } set { _manual = value ?? ""; } }
        /// <summary>The address box has the keyboard: the game must not read the keys too.</summary>
        public bool TextFocused { get; private set; }
        public void ReleaseFocus() { _releaseFocus = true; TextFocused = false; }

        /// <summary>For the preview pictures: the tab (null = picked by itself), the way, More options, Copy invite pressed, a scroll, a finished step opened again.</summary>
        public void Show(PanelTab? tab, JoinWay? way, bool more, bool invited = false, float scroll = -1f, StepKind? open = null, bool hostQr = false, bool anyway = false, bool notes = false)
        {
            _next = () => { _notes = notes; _tab = tab; _way = way; _more = _seeMore = more; _inviteShown = invited; _scrollTo = scroll; _open = open; _openedAt = -10f; _hostQr = hostQr; _hostAnyway = anyway; };
        }

        public void Draw(PanelTheme t, HostPanelModel m, HostPanelActions a, Texture2D mark)
        {
            Event ev = Event.current;
            if (ev == null) return;
            if (ev.type == EventType.Layout) Begin(m);
            float k = PanelSettings.ReducedMotion ? 1f : Mathf.Clamp01((Time.unscaledTime - _openedAt) / SlideSeconds);
            float left = Mathf.Floor(-T.DrawerWidth * (1f - k) * (1f - k));
            // A click anywhere off the panel gives the keyboard back to the game.
            if (ev.type == EventType.MouseDown && ev.mousePosition.x > T.DrawerWidth) GUIUtility.keyboardControl = 0;

            B.Shade(new Rect(left - 60f, -60f, T.DrawerWidth + 88f, T.ReferenceHeight + 120f));
            float x = left + Side, y = 22f;
            D.Tex(new Rect(x, y, 54f, 54f), mark, Color.white);
            GUI.Label(new Rect(x + 66f, y, Wide - 66f, 54f), "DD2 Couch Co-op+", t.ShopTitle);
            GUI.Label(new Rect(x, y, Wide, 54f), "F8 closes", t.FaintRight);
            y += 66f;

            PanelModel p = m.Hub;
            if (p == null)
            {
                // Before the mod runs, or for good when it could not start: the reason and what to do (HostFlow.StartFailed).
                Say(x, y, Wide, m.ServerStatus ?? HostFlow.GettingReady, t.PanelText);
                TextFocused = false;
                return;
            }
            PanelTab tab = HostFlow.Pick(_tab, HostFlow.AnyoneHere(p, m.Viewers));

            y = NeedsYou(t, p, m, a, x, y);
            y = StatusLines(t, m, a, x, y);
            y = UpdateLine(t, m, a, x, y);                                                         // PanelDrawer.Update.cs
            y = Tabs(t, x, y, tab) + 14f;
            y = HostLine(t, m, a, x, y - 6f) + (m.HostOnPhone || _hostQr || _hostAsk ? 6f : 8f);   // PanelDrawer.HostQr.cs

            float end = T.ReferenceHeight - FootFor(t, m, p);
            var box = new Rect(x, y, Wide + 16f, end - y);
            _scroll = GUI.BeginScrollView(box, _scroll, new Rect(0f, 0f, Wide, Mathf.Max(_tall, 10f)), false, false, GUIStyle.none, GUIStyle.none);
            float bottom = NotesOpen(m) ? Notes(t, m.Update) : tab == PanelTab.Connect ? Connect(t, p, m, a) : Settings(t, p, m, a, Table(t, p, m, a));
            GUI.EndScrollView();
            if (ev.type == EventType.Repaint)
            {
                _tall = bottom + 10f;
                if (_scrollTo >= 0f) { _scroll.y = Mathf.Min(_scrollTo, Mathf.Max(0f, _tall - box.height)); _scrollTo = -1f; }
            }
            if (_tall > box.height)
            {
                // A thin mark at the edge says there is more.
                float thumb = Mathf.Max(40f, box.height * box.height / _tall), at = Mathf.Clamp01(_scroll.y / (_tall - box.height)) * (box.height - thumb);
                D.Tex(new Rect(box.xMax - 3f, box.y + at, 3f, thumb), Texture2D.whiteTexture, B.Gold);
            }

            Footer(t, p, m, x, end);
            if (ev.type == EventType.Repaint) NoteTextFocus();
        }

        private void Begin(HostPanelModel m)
        {
            bool opened = Time.frameCount > _lastFrame + 1;
            _lastFrame = Time.frameCount;
            if (opened)
            {
                // Every opening starts from what matters now; the way the friends join stays as it was chosen.
                _openedAt = Time.unscaledTime;
                _scroll = Vector2.zero;
                _tab = null;
                _open = null;
                _more = _steps = _roomHome = _notes = false;
                _hostQr = _hostAsk = _hostAnyway = false; // the host code never outlives the panel
            }
            if (!m.RemoteOn) { _inviteShown = false; _inviteAsked = _inviteCopied = null; } // a new remote play session needs a new invite
            // "Invite copied" only once the clipboard really has it (the bridge says so through CopiedText).
            if (_inviteAsked != null && m.CopiedText == _inviteAsked) { _inviteCopied = _inviteAsked; _inviteAsked = null; }
            if (_releaseFocus) { _releaseFocus = false; GUIUtility.keyboardControl = 0; }
            if (_pasted != null) { _manual = _pasted; _pasted = null; }
            if (_next != null) { _next(); _next = null; }
        }

        /// <summary>Another tab (and, for Connect, a way), from the top, with More options closed.</summary>
        private void Go(PanelTab to, JoinWay? way = null)
        {
            _next = () =>
            {
                _tab = to;
                if (way.HasValue) _way = way;
                _more = false;
                _open = null;
                _hostQr = false;
                _notes = false;
                _scroll = Vector2.zero;
                GUIUtility.keyboardControl = 0;
            };
        }

        private float Tabs(PanelTheme t, float x, float y, PanelTab open)
        {
            float w = Wide / TabNames.Length;
            D.Tex(new Rect(x, y + 43f, Wide, 1f), Texture2D.whiteTexture, B.Rule);
            for (int i = 0; i < TabNames.Length; i++)
            {
                var tab = (PanelTab)i;
                if (B.Tab(t, new Rect(x + i * w, y, w, 46f), TabNames[i], open == tab)) Go(tab);
            }
            return y + 46f;
        }

        // ------------------------------------------------------------ needs you now

        private float NeedsYou(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            var c = m.ReadyCheck;
            if (c == null && p.Pending.Count == 0) return y;
            float top = y;
            y = Group(t, x, y + 8f, "Needs You Now");
            if (c != null)
            {
                y = Say(x, y, Wide, "The group is deciding: " + c.Title + (c.HostIsReady ? " You said yes. Waiting for the others." : ""), t.PanelName) + 8f;
                bool yes = !c.HostIsReady;
                if (yes || c.CanDecline)
                {
                    float w = yes && c.CanDecline ? (Wide - 12f) / 2f : Wide;
                    if (yes && B.Press(t, new Rect(x, y, w, High), c.Button, true, true) && a.ReadyYes != null) a.ReadyYes(c.Id);
                    if (c.CanDecline && B.Press(t, new Rect(x + Wide - w, y, w, High), "No, Keep Going", true, false) && a.ReadyNo != null) a.ReadyNo(c.Id);
                    y += High;
                }
                y += 12f;
            }
            y = Joining(t, p, m, a, x, y);
            B.Glow(new Rect(x - 12f, top, Wide + 24f, y + 4f - top));
            return y + 22f;
        }

        private static float Joining(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            string pin = m.Remote != null && m.Remote.State == RemotePanelState.On ? m.Remote.Pin : null;
            int shown = 0;
            foreach (PanelPending one in p.Pending)
            {
                if (one == null) continue;
                if (shown++ == 3) { y = Say(x, y, Wide, "and " + (p.Pending.Count - 3) + " more", t.PanelSmall); break; }
                PendingDetail d = m.PendingDetails == null ? null : m.PendingDetails.Find(q => q != null && q.Id == one.Id);
                if (d != null && d.HostClaim) { y = ClaimRequest(t, one, d, a, x, y); continue; } // the HOST CONTROLLER QR: one confirm
                GUI.Label(new Rect(x, y, Wide, 26f), T.ElideEnd(one.Name, 18) + (one.Watch ? " wants to watch" : " wants to join"), t.PanelName);
                y += 28f;
                // The PIN is the check; how and from where it came is a hint, not proof.
                string check = one.Watch ? null : HostFlow.PinCheck(pin);
                if (check != null) { GUI.Label(new Rect(x, y, Wide, 22f), check, t.PanelGold); y += 22f; }
                if (d != null) { GUI.Label(new Rect(x, y, Wide, 22f), "Came in over " + RemotePanelPresenter.WhereText(d.How, d.From), t.PanelSub); y += 22f; }
                y += 6f;
                float yes = Mathf.Floor(Wide * 0.62f);
                if (B.Press(t, new Rect(x, y, yes, High), "Let Them In", true, true) && a.Accept != null) a.Accept(one.Id);
                if (B.Press(t, new Rect(x + yes + 12f, y, Wide - yes - 12f, High), "No", true, false) && a.Refuse != null) a.Refuse(one.Id);
                y += High + 4f;
                if (!one.Watch && B.Link(t, new Rect(x, y, Wide, 26f), "This is my own phone: I play on it as the host") && a.ClaimHost != null) a.ClaimHost(one.Id);
                y += one.Watch ? 8f : 34f;
            }
            return y;
        }

        /// <summary>
        /// Above both tabs, always: what is switched on, each with one-click Stop, so stopping never needs a hunt.
        /// A remote play problem gets Fix instead, which opens the Somewhere else guide at its first step.
        /// </summary>
        private float StatusLines(PanelTheme t, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            const float w = 110f;
            string share = HostFlow.SharingLine(m.Share);
            if (share != null)
            {
                GUI.Label(new Rect(x, y + 8f, Wide - w - 12f, 26f), share, t.PanelGold);
                if (B.Press(t, new Rect(x + Wide - w, y, w, High), "Stop", true, false) && a.StopShare != null) a.StopShare();
                y += High + 6f;
            }
            bool bad;
            string net = HostFlow.InternetLine(m.Remote, out bad);
            if (net != null)
            {
                GUI.Label(new Rect(x, y + 8f, Wide - w - 12f, 26f), net, bad ? t.PanelBadLine : t.PanelGood);
                if (bad) { if (B.Press(t, new Rect(x + Wide - w, y, w, High), "Fix", true, true)) Go(PanelTab.Connect, JoinWay.Away); }
                else if (B.Press(t, new Rect(x + Wide - w, y, w, High), "Stop", true, false) && a.RemoteStop != null) a.RemoteStop();
                y += High + 6f;
            }
            return y + 4f;
        }

        // ------------------------------------------------------------ the bottom line, and small helpers

        /// <summary>The bottom line's height: the usual one, or as tall as a red message needs (never more than a third of the panel).</summary>
        private static float FootFor(PanelTheme t, HostPanelModel m, PanelModel p)
        {
            if (string.IsNullOrEmpty(m.Flash))
            {
                // A long status (the "Group votes are off for: ..." warning after a game update) gets the room it needs.
                float usual = m.RemoteOn ? 26f : 48f;
                float need = p == null || string.IsNullOrEmpty(p.Status) || p.Status.Length < 60 ? 0f : Height(t.PanelText, p.Status, Wide);
                return need <= usual ? Foot : Mathf.Min(Foot + need - usual, T.ReferenceHeight / 3f);
            }
            return Mathf.Clamp(Height(t.PanelBad, m.Flash, Wide) + 26f, Foot, T.ReferenceHeight / 3f);
        }

        private static void Footer(PanelTheme t, PanelModel p, HostPanelModel m, float x, float y)
        {
            D.Tex(new Rect(x, y + 4f, Wide, 1f), Texture2D.whiteTexture, B.Rule);
            bool bad = !string.IsNullOrEmpty(m.Flash);
            float foot = FootFor(t, m, p), more = bad ? 0f : foot - Foot;
            float room = bad ? foot - 14f : (m.RemoteOn ? 26f : 48f) + more;
            GUI.Label(new Rect(x, y + 12f, Wide, room), bad ? m.Flash : p.Status ?? "", bad ? t.PanelBad : t.PanelText);
            if (m.RemoteOn && !bad) D.MarkerAt(t, new Rect(x, y + 38f + more, Wide, 22f), RemotePanelPresenter.MarkerText, t.PanelGood);
        }

        private static float Group(PanelTheme t, float x, float y, string title)
        {
            GUI.Label(new Rect(x, y, Wide, 30f), title, t.PanelGroup);
            B.Stroke(x, y + 31f, Wide, B.Gold, 5f);
            return y + 46f;
        }

        private static float Thin(float y)
        {
            D.Tex(new Rect(0f, y, Wide, 1f), Texture2D.whiteTexture, B.Rule);
            return y + 8f;
        }

        private static float Height(GUIStyle style, string text, float w)
        {
            Content.text = text ?? "";
            return Mathf.Ceil(style.CalcHeight(Content, w));
        }

        private static float Say(float x, float y, float w, string text, GUIStyle style)
        {
            float h = Height(style, text, w);
            GUI.Label(new Rect(x, y, w, h), text ?? "", style);
            return y + h;
        }
    }
}
