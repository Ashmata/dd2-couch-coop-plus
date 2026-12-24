using System.Collections.Generic;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// "Connect Your Phone" (docs/host-panel-flow.md): the HOST CONTROLLER QR in its own view on the Connect tab, which F8
    /// opens on until a phone is connected, with a one-time code that lives while this view is on screen (at most 5 minutes). The phone that scans
    /// it asks for the host seat and waits for one "Yes, That's Me" at the top of the panel. Covered while screen share is on.
    /// </summary>
    public sealed partial class PanelDrawer
    {
        private const float HostQrSize = 300f;
        private bool _hostQr;      // the host code view is open
        private bool _hostAsk;     // pressed this frame: counts as open until the view opens on the next one
        private bool _hostAnyway;  // Show Anyway pressed while sharing

        /// <summary>The host code is on screen (or about to be): while false the bridge lets the code die.</summary>
        public bool HostQrShowing { get { return _hostQr || _hostAsk; } }

        private bool _hostReplace; // a phone was the host's already when the view opened
        private bool _screenQr;    // the screen share as a QR code: only when asked for (watching on a tablet)
        private bool _phoneSeen;   // a phone has been the host's this session: F8 no longer opens on this page
        private bool _askPhone;    // the host's page is on screen without a code (a phone waits for the host's yes)
        private bool _later;       // the host pressed Later: not again this session (the line under the tabs stays)
        private PanelTab _shown, _hostFrom; // the tab drawn now; the one the view was opened from
        private float _hostAskedAt = -10f;

        /// <summary>A new code, and the view that shows it, on the Connect tab.</summary>
        private void OpenHostQr(HostPanelModel m, HostPanelActions a)
        {
            if (!_hostQr) { _hostReplace = m.HostOnPhone; _hostFrom = _shown; }
            _hostAsk = true;
            _hostAskedAt = Time.unscaledTime;
            if (a.HostQrStart != null) a.HostQrStart();
            _next = () => { _tab = PanelTab.Connect; _hostQr = true; _hostAsk = false; _hostAnyway = false; _open = null; _more = _notes = false; _scroll = Vector2.zero; };
        }

        /// <summary>Back to the tab it was opened from; the code dies.</summary>
        private void CloseHostQr(HostPanelActions a)
        {
            if (a.HostQrEnd != null) a.HostQrEnd();
            PanelTab back = _hostFrom;
            _next = () => { _tab = back; _hostQr = _hostAsk = false; _open = null; _scroll = Vector2.zero; };
        }

        /// <summary>
        /// Under the tabs, on every tab, until a phone is the host controller (2026-12-11: always one click away).
        /// It stays put while the page under it scrolls. Not while the host code itself is on screen.
        /// </summary>
        private float HostLine(PanelTheme t, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            if (m.HostOnPhone || HostQrShowing || _askPhone) return y;
            D.Badge(t, new Rect(x, y + 3f, 26f, 26f), 1);
            if (B.GoldLink(t, new Rect(x + 36f, y, Wide - 36f, 32f), HostFlow.HostQrButton)) OpenHostQr(m, a);
            D.Tex(new Rect(x, y + 38f, Wide, 1f), Texture2D.whiteTexture, B.Rule);
            return y + 40f;
        }

        /// <summary>Near the top of both guides once a phone is the host controller: that line, with Replace. (Before that,
        /// the line under the tabs offers it.)</summary>
        private float HostEntry(PanelTheme t, HostPanelModel m, HostPanelActions a, float y)
        {
            if (!m.HostOnPhone) return y;
            D.Badge(t, new Rect(0f, y + 2f, 26f, 26f), 1);
            GUI.Label(new Rect(36f, y, Wide - 150f, 30f), HostFlow.HostOnPhoneLine, t.PanelGood);
            if (B.Link(t, new Rect(Wide - 110f, y + 2f, 110f, 26f), HostFlow.HostReplace, true)) OpenHostQr(m, a);
            return y + 40f;
        }

        /// <summary>HOST ONLY, big and bold: this code is not for the friends (2026-12-23).</summary>
        private static float HostTitle(PanelTheme t)
        {
            GUI.Label(new Rect(0f, 0f, Wide - 110f, 44f), HostFlow.QrTitle(QrLink.Host), t.PanelHostOnly);
            B.Stroke(0f, 47f, Wide, PanelTheme.Col(PanelTokens.SeatColour(1)), 6f);
            return 64f;
        }

        /// <summary>F8 was closed and opened again while the host's phone waits: no code, only what to press.</summary>
        private float FirstPage(PanelTheme t, HostPanelModel m, HostPanelActions a)
        {
            float y = HostTitle(t);
            if (B.Link(t, new Rect(Wide - 100f, 10f, 100f, 26f), HostFlow.HostLater, true)) _next = () => _later = true;
            return m.HostQrState == HostQrState.Waiting ? Say(0f, y, Wide, HostFlow.HostConfirm, t.PanelName) : y;
        }

        /// <summary>
        /// The host's own code: one code, one line above it, one below. A phone that scanned it shows at the top
        /// with Yes, That's Me; after that the panel goes on by itself.
        /// </summary>
        private float HostQrView(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a)
        {
            HostQrState state = m.HostQrState;
            RoomPlan plan = m.HostQrPlan;
            bool done = _hostQr && HostFlow.PhoneDone(state, m.HostOnPhone, _hostReplace);
            if (done && Event.current.type == EventType.Layout) CloseHostQr(a);
            bool first = !_hostReplace && !_phoneSeen && _way == null;

            float y = HostTitle(t);
            if (B.Link(t, new Rect(Wide - 100f, 10f, 100f, 26f), first ? HostFlow.HostLater : "Back", true))
            {
                if (first) _later = true;
                CloseHostQr(a);
            }
            if (done) return Say(0f, y, Wide, HostFlow.HostOnPhoneLine, t.PanelGood); // for one frame
            if (state == HostQrState.Waiting) return Say(0f, y, Wide, HostFlow.HostConfirm, t.PanelName);
            if (plan == null || plan.Problem != null) return TurnOn(t, m.Remote, a, plan == null ? y : Say(0f, y, Wide, plan.Problem, t.PanelText) + 10f, 0f);
            bool making = state == HostQrState.Off && Time.unscaledTime - _hostAskedAt < 1f;
            if (state == HostQrState.Live || making) return HostCode(t, m, a, y, plan);
            y = Say(0f, y, Wide, "This code no longer works.", t.PanelText) + 10f;
            if (B.Press(t, new Rect(0f, y, Wide, High + 6f), "Show a New Code", true, true)) OpenHostQr(m, a);
            return y + High + 6f;
        }

        /// <summary>The code in a frame of the host's colour (or its cover while sharing), what to do, the time left, the swap.</summary>
        private float HostCode(PanelTheme t, HostPanelModel m, HostPanelActions a, float y, RoomPlan plan)
        {
            y = Say(0f, y, Wide, HostFlow.HostScan, t.PanelName) + 14f;
            var box = new Rect(Mathf.Floor((Wide - HostQrSize) / 2f), y, HostQrSize, HostQrSize);
            bool right = m.HostQrLink != null && m.QrText == m.HostQrLink;
            if (HostFlow.CoverHostQr(m.Share, _hostAnyway))
            {
                // A screen share shows this panel to every watcher: the code stays covered until the host says otherwise.
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                Say(box.x + 16f, box.y + 70f, box.width - 32f, HostFlow.HiddenWhileSharing, t.PanelText);
                if (B.Press(t, new Rect(box.x + 30f, box.yMax - High - 30f, box.width - 60f, High), HostFlow.ShowAnyway, true, false)) _next = () => _hostAnyway = true;
            }
            else if (right && m.Qr != null)
            {
                D.Tex(new Rect(box.x - 4f, box.y - 4f, box.width + 8f, box.height + 8f), Texture2D.whiteTexture, PanelTheme.Col(PanelTokens.SeatColour(1))); // a frame in the host's colour
                GUI.DrawTexture(box, m.Qr, ScaleMode.ScaleToFit, false);
            }
            else
            {
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                if (right && m.QrNote != null) Say(box.x + 16f, box.center.y - 30f, box.width - 32f, m.QrNote, t.PanelText);
            }
            y = box.yMax + 14f;
            if (plan.Qr == QrLink.Home) y = CannotOpen(t, m.Remote, a, Say(0f, y, Wide, HostFlow.LocalNetworkTip, t.PanelGoldText), 0f) + 4f;
            else y = RelayDown(t, m.Remote, y, 0f) + 4f;
            y = Say(0f, y, Wide, HostFlow.QrAbout(QrLink.Host) + (m.HostQrLeftMs > 0 ? " " + HostFlow.HostLeft(m.HostQrLeftMs) + "." : ""), t.PanelSmall) + 8f;
            if (plan.Swap != null && B.Link(t, new Rect(0f, y, Wide, 26f), plan.Swap) && a.HostQrSwap != null) a.HostQrSwap();
            return plan.Swap != null ? y + 30f : y;
        }

        private static float ClaimHeight(PanelTheme t, PendingDetail d)
        {
            return Height(t.PanelName, HostFlow.ClaimAsk(d.Device), Wide) + 2f + Height(t.PanelSmall, ClaimFrom(d), Wide) + 8f + High;
        }

        private static string ClaimFrom(PendingDetail d) { return "Came in over " + RemotePanelPresenter.WhereText(d.How, d.From) + "."; }

        /// <summary>"Your phone (Pixel 7) wants to be the host controller": one confirm, the host is at the PC.</summary>
        private static void ClaimRequest(PanelTheme t, PanelPending one, PendingDetail d, HostPanelActions a, float x, float y)
        {
            y = Say(x, y, Wide, HostFlow.ClaimAsk(d.Device), t.PanelName) + 2f;
            y = Say(x, y, Wide, ClaimFrom(d), t.PanelSmall) + 8f;
            float yes = Mathf.Floor(Wide * 0.62f);
            if (B.Act(t, new Rect(x, y, yes, High), HostFlow.ClaimYes) && a.ClaimHost != null) a.ClaimHost(one.Id);
            if (B.Press(t, new Rect(x + yes + 12f, y, Wide - yes - 12f, High), "No", true, false) && a.Refuse != null) a.Refuse(one.Id);
        }
    }
}
