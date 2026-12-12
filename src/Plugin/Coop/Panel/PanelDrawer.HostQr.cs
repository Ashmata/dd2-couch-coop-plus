using System.Collections.Generic;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// "Use My Phone as the Host Controller" (docs/host-panel-flow.md): the HOST CONTROLLER QR in its own view on the
    /// Connect tab, with a one-time code that lives while this view is on screen (at most 5 minutes). The phone that scans
    /// it skips the PIN and waits for one "Yes, That's Me" at the top of the panel. Covered while screen share is on.
    /// </summary>
    public sealed partial class PanelDrawer
    {
        private bool _hostQr;      // the host code view is open
        private bool _hostAsk;     // pressed this frame: counts as open until the view opens on the next one
        private bool _hostAnyway;  // Show Anyway pressed while sharing

        /// <summary>The host code is on screen (or about to be): while false the bridge lets the code die.</summary>
        public bool HostQrShowing { get { return _hostQr || _hostAsk; } }

        /// <summary>A new code, and the view that shows it, on the Connect tab.</summary>
        private void OpenHostQr(HostPanelActions a)
        {
            _hostAsk = true;
            if (a.HostQrStart != null) a.HostQrStart();
            _next = () => { _tab = PanelTab.Connect; _hostQr = true; _hostAsk = false; _hostAnyway = false; _open = null; _more = false; _scroll = Vector2.zero; };
        }

        private void CloseHostQr(HostPanelActions a)
        {
            if (a.HostQrEnd != null) a.HostQrEnd();
            _next = () => { _hostQr = false; _hostAsk = false; _open = null; _scroll = Vector2.zero; };
        }

        /// <summary>
        /// Under the tabs, on every tab, until a phone is the host controller (Ashmata, 2026-12-11: always one click away).
        /// It stays put while the page under it scrolls. Not while the host code itself is on screen.
        /// </summary>
        private float HostLine(PanelTheme t, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            if (m.HostOnPhone || _hostQr || _hostAsk) return y;
            D.Badge(t, new Rect(x, y + 3f, 26f, 26f), 1);
            if (B.GoldLink(t, new Rect(x + 36f, y, Wide - 36f, 32f), HostFlow.HostQrButton)) OpenHostQr(a);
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
            if (B.Link(t, new Rect(Wide - 110f, y + 2f, 110f, 26f), HostFlow.HostReplace, true)) OpenHostQr(a);
            return y + 40f;
        }

        private float HostQrView(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a)
        {
            float y = 4f;
            GUI.Label(new Rect(0f, y, Wide - 90f, 30f), HostFlow.HostQrTitle, t.PanelGroup);
            if (B.Link(t, new Rect(Wide - 80f, y + 2f, 80f, 26f), "Back", true)) CloseHostQr(a);
            B.Stroke(0f, y + 31f, Wide, B.Gold, 5f);
            y += 46f;

            HostQrState state = m.HostQrState;
            RoomPlan plan = m.HostQrPlan;
            if (state == HostQrState.Done)
            {
                GUI.Label(new Rect(0f, y, Wide, 26f), "Done: your phone is the host controller.", t.PanelGood);
                y = Say(0f, y + 28f, Wide, "It has your seat and heroes; this PC keeps working too.", t.PanelSmall) + 12f;
            }
            List<GuideStep> steps = HostFlow.HostGuide(state);
            for (int i = 0; i < steps.Count; i++)
            {
                GuideStep s = steps[i];
                y = Step(t, y, i + 1, s, null, top =>
                {
                    if (s.Kind == StepKind.HostConfirm)
                        return Say(Indent, top, Wide - Indent, state == HostQrState.Waiting
                            ? "Your phone is waiting at the top of this panel. Check it is yours, then press Yes, That's Me."
                            : "No PIN needed: the code takes your phone straight to this one question on the PC.", t.PanelText);
                    if (plan == null || plan.Problem != null)
                    {
                        RemotePanelModel r = m.Remote;
                        return TurnOn(t, r, a, Say(Indent, top, Wide - Indent, plan == null ? "No link to make a code from yet." : plan.Problem, t.PanelText) + 10f);
                    }
                    if (state == HostQrState.Dead || state == HostQrState.Off)
                    {
                        top = Say(Indent, top, Wide - Indent, state == HostQrState.Dead
                            ? "This code is no longer valid: it works once, for 5 minutes. You can ask for a new one any time, mid-run too."
                            : "Press for a code that works once, for 5 minutes.", t.PanelText) + 10f;
                        if (B.Press(t, new Rect(Indent, top, Wide - Indent, High), "Show a New Code", true, true)) OpenHostQr(a);
                        return top + High;
                    }
                    return HostCode(t, m, a, top, plan);
                });
            }
            bool live = state == HostQrState.Live;
            if (state != HostQrState.Waiting && state != HostQrState.Done)
                y = Say(0f, y + 6f, Wide, "Phone already waiting as a player? Its request at the top has \"This is my own phone\".", t.PanelSmall) + 8f;
            if (B.Press(t, new Rect(0f, y + 6f, Wide, High), live ? "Close (the code stops working)" : "Close", true, false)) CloseHostQr(a);
            y += 6f;
            return y + High;
        }

        /// <summary>The label in the host's colour, the code (or its cover while sharing), which link, the time left, the swap.</summary>
        private float HostCode(PanelTheme t, HostPanelModel m, HostPanelActions a, float y, RoomPlan plan)
        {
            const float w = Wide - Indent;
            D.Badge(t, new Rect(Indent, y, 26f, 26f), 1);
            GUI.Label(new Rect(Indent + 34f, y, w - 34f, 26f), HostFlow.QrTitle(QrLink.Host), t.PanelHost);
            y = Say(Indent, y + 28f, w, HostFlow.QrAbout(QrLink.Host), t.PanelSmall) + 8f;
            var box = new Rect(Indent + Mathf.Floor((w - Qr) / 2f), y, Qr, Qr);
            bool right = m.HostQrLink != null && m.QrText == m.HostQrLink;
            if (HostFlow.CoverHostQr(m.Share, _hostAnyway))
            {
                // A screen share shows this panel to every watcher: the code stays covered until the host says otherwise.
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                Say(box.x + 16f, box.y + 70f, Qr - 32f, HostFlow.HiddenWhileSharing, t.PanelText);
                if (B.Press(t, new Rect(box.x + 30f, box.y + Qr - High - 30f, Qr - 60f, High), HostFlow.ShowAnyway, true, false)) _next = () => _hostAnyway = true;
            }
            else if (right && m.Qr != null)
            {
                D.Tex(new Rect(box.x - 4f, box.y - 4f, Qr + 8f, Qr + 8f), Texture2D.whiteTexture, PanelTheme.Col(PanelTokens.SeatColour(1))); // a frame in the host's colour
                GUI.DrawTexture(box, m.Qr, ScaleMode.ScaleToFit, false);
            }
            else
            {
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                if (right && m.QrNote != null) Say(box.x + 16f, box.y + Qr / 2f - 30f, Qr - 32f, m.QrNote, t.PanelText);
            }
            y += Qr + 12f;
            GUI.Label(new Rect(Indent, y, w, 24f), HostFlow.HostLeft(m.HostQrLeftMs), t.PanelGold);
            if (plan.Qr == QrLink.Home) y = Say(Indent, y + 26f, w, HostFlow.LocalNetworkTip, t.PanelGoldText) - 26f;
            y = Say(Indent, y + 26f, w, plan.Qr == QrLink.Home
                ? "Same-Wi-Fi link: your phone must be on " + HostFlow.SameNetwork + "."
                : "Remote play link: works on any network, Wi-Fi or mobile data.", t.PanelSmall);
            if (plan.Swap != null && B.Link(t, new Rect(Indent, y + 4f, w, 26f), plan.Swap) && a.HostQrSwap != null) a.HostQrSwap();
            return plan.Swap != null ? y + 32f : y;
        }

        /// <summary>"Your phone (Pixel 7) wants to be the host controller": one confirm, the host is at the PC.</summary>
        private static float ClaimRequest(PanelTheme t, PanelPending one, PendingDetail d, HostPanelActions a, float x, float y)
        {
            y = Say(x, y, Wide, HostFlow.ClaimAsk(d.Device), t.PanelName) + 2f;
            y = Say(x, y, Wide, "It scanned the host controller QR. Came in over " + RemotePanelPresenter.WhereText(d.How, d.From) + ".", t.PanelSmall) + 8f;
            float yes = Mathf.Floor(Wide * 0.62f);
            if (B.Press(t, new Rect(x, y, yes, High), HostFlow.ClaimYes, true, true) && a.ClaimHost != null) a.ClaimHost(one.Id);
            if (B.Press(t, new Rect(x + yes + 12f, y, Wide - yes - 12f, High), "No", true, false) && a.Refuse != null) a.Refuse(one.Id);
            return y + High + 12f;
        }
    }
}
