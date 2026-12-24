using System.Collections.Generic;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The Connect tab (docs/host-panel-flow.md): "How Would You Like to Connect?", then a numbered guide for that way only.
    /// Finished steps collapse to one ticked line (a click opens them again), the current one is open and marked in gold,
    /// the ones still to come are dim. Extras are under More options at the bottom.
    /// </summary>
    public sealed partial class PanelDrawer
    {
        private float Connect(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a)
        {
            float y = 4f;
            if (_askPhone) return FirstPage(t, m, a);
            if (HostQrShowing) return HostQrView(t, p, m, a);                // PanelDrawer.HostQr.cs
            if (_way == null)
            {
                y = Group(t, 0f, HostEntry(t, m, a, y), HostFlow.WayQuestion) + 14f;
                if (Choice(t, ref y, HostFlow.LocalName, HostFlow.LocalAbout)) Go(PanelTab.Connect, JoinWay.Room);
                y += 18f;
                if (Choice(t, ref y, HostFlow.OnlineName, HostFlow.OnlineAbout)) Go(PanelTab.Connect, JoinWay.Away);
                return y;
            }

            bool room = _way == JoinWay.Room;
            GUI.Label(new Rect(0f, y, Wide, 30f), room ? HostFlow.LocalName : HostFlow.OnlineName, t.PanelGroup);
            if (B.Link(t, new Rect(Wide - 200f, y + 2f, 200f, 26f), HostFlow.SwitchMode, true)) _next = () => { _way = null; _more = false; _open = null; _scroll = Vector2.zero; };
            B.Stroke(0f, y + 31f, Wide, B.Gold, 5f);
            y = HostEntry(t, m, a, y + 46f);
            return room ? RoomGuide(t, p, m, a, y) : AwayGuide(t, p, m, a, y);
        }

        /// <summary>A big choice with one line under it.</summary>
        private static bool Choice(PanelTheme t, ref float y, string label, string about)
        {
            bool pressed = B.Press(t, new Rect(0f, y, Wide, High + 16f), label, true, true);
            y = Say(0f, y + High + 22f, Wide, about, t.PanelSmall);
            return pressed;
        }

        // ------------------------------------------------------------ the guides

        private float RoomGuide(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float y)
        {
            RemotePanelModel r = m.Remote;
            RoomPlan plan = HostFlow.Room(m.HomeOff ? null : m.Url, m.HomeOff, m.RemoteUrl, _roomHome);
            bool waiting = Waiting(p);
            if (!waiting && HostFlow.AnyoneHere(p, null)) y = Say(0f, y, Wide, "Someone has joined. Anyone else scans the same code.", t.PanelGood) + 10f;
            List<GuideStep> steps = HostFlow.RoomGuide(plan, waiting);
            for (int i = 0; i < steps.Count; i++)
            {
                GuideStep s = steps[i];
                y = Step(t, y, i + 1, s, top =>
                {
                    switch (s.Kind)
                    {
                        case StepKind.TurnOn:
                            top = Say(Indent, top, Wide - Indent, plan.Problem, t.PanelText) + 10f;
                            // Remote play is on but the way whose link is shown gave none: say why, as the Online guide does.
                            if (r != null && r.Available && r.State == RemotePanelState.On) return Say(Indent, top, Wide - Indent, r.ShownNote ?? HostFlow.NoLinkYet, t.PanelText);
                            return TurnOn(t, r, a, top);
                        case StepKind.Scan:
                            if (plan.Link == null) return top;
                            top = Code(t, m, a, top, plan.Qr, plan.Link);
                            if (plan.Qr != QrLink.Home) return RelayDown(t, r, top, Indent);
                            top = Say(Indent, top, Wide - Indent, HostFlow.LocalNetworkTip, t.PanelGoldText);
                            return CannotOpen(t, r, a, top, Indent);
                        default: return top;
                    }
                });
            }

            y = MoreFold(t, y + 6f);
            if (!_more) return y;
            if (plan.Swap != null)
                y = Option(t, y, plan.Swap, plan.Qr == QrLink.Home
                    ? "Works on any network."
                    : "Straight to this PC, for when the internet is slow.", () => _next = () => _roomHome = !_roomHome);
            if (plan.Qr == QrLink.Home && plan.Link != null && m.UrlCount > 1)
                y = Option(t, y, "Try Another Address (" + (m.UrlIndex + 1) + " of " + m.UrlCount + ")",
                    "If the phone cannot open the page.", a.NextAddress);
            if (plan.Link != null)
            {
                string link = plan.Link;
                y = Option(t, y, m.CopiedText == link ? "Join Link Copied" : "Copy the Join Link", "To send it instead of scanning.", () => { if (a.Copy != null) a.Copy(link); });
            }
            if (plan.Link != null) y = NewLink(t, a, y);
            if (plan.Qr == QrLink.Home && plan.Link != null)
                y = Say(0f, y, Wide, "Page will not open? The phone must be on " + HostFlow.SameNetwork + ". " + HostFlow.FirewallTip + " Or turn on remote play.", t.PanelSmall);
            return y;
        }

        private float AwayGuide(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float y)
        {
            RemotePanelModel r = m.Remote;
            bool on = r != null && r.Available && r.State == RemotePanelState.On, waiting = Waiting(p);
            bool joined = r != null && r.Devices.Count > 0 || HasWatchers(m), sharing = m.Share != null && m.Share.On;
            string link = m.WatchUrl ?? m.RemoteUrl, invite = HostFlow.InviteText(link);
            List<GuideStep> steps = HostFlow.AwayGuide(on, _inviteShown || HostFlow.InviteCopied(_inviteCopied, invite), waiting, joined, sharing, _skipShare);
            if (!steps.Exists(x => x.Current)) y = Say(0f, y, Wide, "All set. The same link works for anyone else.", t.PanelGood) + 10f;
            for (int i = 0; i < steps.Count; i++)
            {
                GuideStep s = steps[i];
                y = Step(t, y, i + 1, s, top =>
                {
                    switch (s.Kind)
                    {
                        case StepKind.TurnOn: return TurnOn(t, r, a, top);
                        case StepKind.Invite:
                            if (!on) return top;
                            if (link == null) return Say(Indent, top, Wide - Indent, r.ShownNote ?? HostFlow.NoLinkYet, t.PanelText);
                            if (B.Press(t, new Rect(Indent, top, Wide - Indent, High + 6f), m.CopiedText == invite ? "Invite Copied" : "Copy Invite Link", true, true) && a.Copy != null)
                            {
                                a.Copy(invite);
                                _next = () => _inviteAsked = invite; // ticked once the clipboard has it (Begin)
                            }
                            top = Say(Indent, top + High + 14f, Wide - Indent, "They open it on a computer or TV.", t.PanelText) + 6f;
                            // QR codes are controllers; the screen is a link. Only for watching on a tablet, and it glows red.
                            if (B.Link(t, new Rect(Indent, top, Wide - Indent, 26f), _screenQr ? "Hide the Screen QR" : "Watching on a Tablet? Show a QR")) _next = () => _screenQr = !_screenQr;
                            return _screenQr ? Code(t, m, a, top + 34f, QrLink.Watch, link) + 10f : top + 30f;
                        case StepKind.LetIn: return top;
                        default:
                            top = Share(t, m, a, top, Indent);
                            if (sharing) return top;
                            if (B.Link(t, new Rect(Indent, top + 6f, Wide - Indent, 26f), _skipShare ? "Screen share skipped (click to undo)" : "Skip (we use Discord or a call)"))
                                _next = () => _skipShare = !_skipShare;
                            return top + 34f;
                    }
                });
            }
            if (on && !string.IsNullOrEmpty(r.Alert)) y = Say(0f, y, Wide, r.Alert, t.PanelBad) + 8f;
            if (on)
                foreach (string w in r.Warnings)
                    if (!string.IsNullOrEmpty(w)) y = Say(0f, y, Wide, w, r.LinkDown && w == Dd2CouchCoopPlus.Plugin.Remote.RemoteAccess.WarnRelayAway ? t.PanelBad : t.PanelSmall) + 8f;

            y = MoreFold(t, y + 6f);
            if (!_more) return y;
            if (m.RemoteUrl != null)
            {
                string player = m.RemoteUrl;
                y = Option(t, y, m.CopiedText == player ? "Player Link Copied" : "Copy Player Link Only", "The controller only, without the picture.", () => { if (a.Copy != null) a.Copy(player); });
            }
            if (on && !string.IsNullOrEmpty(r.TypedCode))
                y = Option(t, y, r.TypedCodeButton, "Typed code: " + r.TypedCode, a.RemoteTypedCode);
            if (on) y = NewLink(t, a, y);
            if (on) y = Option(t, y, "Stop Remote Play", "Your game disconnects from the relay.", a.RemoteStop);
            if (on && !string.IsNullOrEmpty(r.MethodText)) y = Say(0f, y, Wide, "Connected through: " + r.MethodText + ". The other ways are under Players & Settings.", t.PanelSmall);
            return y;
        }

        private static bool Waiting(PanelModel p)
        {
            foreach (PanelPending one in p.Pending)
                if (one != null) return true;
            return false;
        }

        /// <summary>
        /// One numbered step. Done: a ticked line that opens again on a click. Current (or opened again): gold number and
        /// bar, the title, then what <paramref name="body"/> draws. Still to come: dim number and title.
        /// </summary>
        private float Step(PanelTheme t, float y, int n, GuideStep s, System.Func<float, float> body)
        {
            bool open = s.Current || s.KeepOpen || s.Done && _open == s.Kind;
            if (s.Done && !open)
            {
                D.Tex(new Rect(10f, y + 4f, 22f, 22f), t.Tex(PanelPixels.CheckOn), Color.white);
                StepKind kind = s.Kind;
                if (B.Link(t, new Rect(Indent, y, Wide - Indent, 30f), n + ". " + s.DoneTitle)) _next = () => _open = kind;
                return Thin(y + 34f);
            }
            float top = y;
            GUI.Label(new Rect(12f, y, 30f, 34f), D.Number(n), open ? t.PanelGroup : t.PanelSub);
            float bottom = Say(Indent, y + 4f, Wide - Indent, s.Title, open ? t.PanelName : t.PanelSub);
            y = Mathf.Max(bottom + 8f, y + 38f);
            if (open)
            {
                y = body(y) + 10f;
                D.Tex(new Rect(0f, top, 3f, y - top), Texture2D.whiteTexture, B.Gold); // the bar beside the step being done now
            }
            return Thin(y);
        }

        /// <summary>Remote play is off, starting, or could not start: the one thing to press.</summary>
        private float TurnOn(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y, float x = Indent)
        {
            float w = Wide - x;
            if (r == null || !r.Available) return Say(x, y, w, "Remote play is not available right now.", t.PanelText);
            switch (r.State)
            {
                case RemotePanelState.Working:
                    y = Say(x, y, w, "Starting… " + (r.Lines.Count > 0 ? r.Lines[0] : ""), t.PanelText) + 12f;
                    if (B.Press(t, new Rect(x, y, w, High), "Cancel", true, false) && a.RemoteStop != null) a.RemoteStop();
                    return y + High;
                case RemotePanelState.Failed:
                    y = Say(x, y, w, "Could not start: " + (r.Alert ?? "no reason given."), t.PanelBad) + 12f;
                    float half = (w - 12f) / 2f;
                    if (B.Press(t, new Rect(x, y, half, High), "Try Again", true, true)) Begin(r, a);
                    if (B.Press(t, new Rect(x + w - half, y, half, High), "Turn Off", true, false) && a.RemoteStop != null) a.RemoteStop();
                    y += High + 8f;
                    return Say(x, y, w, "Other ways to connect are under Players & Settings.", t.PanelSmall);
                case RemotePanelState.On:
                    return y;
                default:
                    y = Say(x, y, w, HostFlow.AwayOffText(r.RelayHost), t.PanelText) + 12f;
                    if (B.Press(t, new Rect(x, y, w, High + 6f), "Turn On Remote Play", true, true)) Begin(r, a);
                    return Say(x, y + High + 14f, w, HostFlow.StaysOn, t.PanelSmall);
            }
        }

        /// <summary>
        /// Screen share, all of it in F8 (docs/screen-share.md): start, restart, stop, quality, the sound, and what reaches
        /// each watcher. The share runs in the mod's own browser window, which stays off screen and out of the way: the host
        /// never needs it. Only the game window can be shared; when the window cannot pick it by itself, the reason shows
        /// here in red and nothing is shared.
        /// </summary>
        private static float Share(PanelTheme t, HostPanelModel m, HostPanelActions a, float y, float x)
        {
            float w = Wide - x, half = (w - 12f) / 2f;
            ShareStatus s = m.Share;
            bool on = s != null && s.On, open = m.ShareWindowOpen || s != null && s.PageOpen;
            if (s != null && s.Problem != null) y = Say(x, y, w, s.Problem, t.PanelBad) + 8f;
            if (on)
            {
                y = Say(x, y, w, "Sharing the game window.", t.PanelText) + 2f;
                y = Say(x, y, w, HostFlow.ShareSound(s), s.AppAudio ? t.PanelGood : t.PanelBad) + 8f;
            }
            else if (open) y = Say(x, y, w, "Starting…", t.PanelText) + 8f;
            else y = Say(x, y, w, "Only the game window and its sound, only to people you let in.", t.PanelText) + 8f;
            if (on || open)
            {
                if (B.Press(t, new Rect(x, y, half, High), "Restart", true, false) && a.OpenShare != null) a.OpenShare();
                if (B.Press(t, new Rect(x + w - half, y, half, High), "Stop", true, false) && a.StopShare != null) a.StopShare();
            }
            else if (B.Press(t, new Rect(x, y, w, High), "Share My Screen", true, true) && a.OpenShare != null) a.OpenShare();
            y += High + 12f;
            if (s != null && s.PageOpen)
            {
                // Quality: the share page takes it at once and keeps it for next time.
                int i = System.Array.IndexOf(CoopHub.ShareQualities, s.Quality ?? "auto");
                if (i < 0) i = 0;
                int step = B.Choose(t, new Rect(x, y, w, High), "Quality: " + CoopHub.QualityWords(CoopHub.ShareQualities[i]), i, CoopHub.ShareQualities.Length);
                if (step != 0 && a.SetShareQuality != null)
                    a.SetShareQuality(CoopHub.ShareQualities[(i + step + CoopHub.ShareQualities.Length) % CoopHub.ShareQualities.Length]);
                y += High + 20f;
            }
            if (on)
            {
                if (s.Lines.Count == 0) y = Say(x, y, w, "Nobody is watching yet.", t.PanelSmall) + 6f;
                foreach (ShareWatchLine l in s.Lines) y = Say(x, y, w, HostFlow.ShareWatchText(l), t.PanelSmall) + 4f;
                if (!string.IsNullOrEmpty(s.Upload)) y = Say(x, y + 2f, w, s.Upload, t.PanelSmall) + 4f;
                if (!string.IsNullOrEmpty(s.Warn)) y = Say(x, y + 2f, w, s.Warn, t.PanelGold) + 4f;
            }
            string hint = CoopHub.ShareHint(s, m.ShareWindowOpen, m.ExclusiveFullScreen);
            if (hint != null) y = Say(x, y + 4f, w, hint, t.PanelGold);
            return y;
        }

        /// <summary>"More Options": opening it scrolls it to the top, so what it shows is in view.</summary>
        private float MoreFold(PanelTheme t, float y)
        {
            float at = y;
            if (B.Fold(t, new Rect(0f, y, Wide, 32f), "More Options", _more)) _next = () => { _more = !_more; _seeMore = _more; };
            if (_seeMore && Event.current.type == EventType.Repaint) { _seeMore = false; _scrollTo = Mathf.Max(0f, at - 8f); }
            return y + 40f;
        }

        /// <summary>One thing under More options: a button and one plain line about it.</summary>
        private bool _newLinkAsk;

        /// <summary>New Link drops every phone at once, so it asks first, like Remove.</summary>
        private float NewLink(PanelTheme t, HostPanelActions a, float y)
        {
            if (!_newLinkAsk) return Option(t, y, HostFlow.NewLink, HostFlow.NewLinkAbout, () => _next = () => _newLinkAsk = true);
            y = Say(0f, y, Wide, HostFlow.NewLinkAsk, t.PanelText) + 4f;
            if (B.Press(t, new Rect(0f, y, 260f, High), "Yes, New Link", true, false)) { _next = () => _newLinkAsk = false; if (a.RemoteNewLink != null) a.RemoteNewLink(); }
            if (B.Press(t, new Rect(276f, y, 160f, High), "Keep", true, false)) _next = () => _newLinkAsk = false;
            return y + High + 18f;
        }

        private static float Option(PanelTheme t, float y, string label, string about, System.Action run)
        {
            if (label != null && B.Press(t, new Rect(0f, y, Wide, High), label, true, false) && run != null) run();
            if (label != null) y += High + 2f;
            return Say(0f, y, Wide, about, t.PanelSmall) + 16f;
        }

        /// <summary>The one QR code on screen, inside a step. Asks the bridge for the right link's code when it shows another one.</summary>
        private static float Code(PanelTheme t, HostPanelModel m, HostPanelActions a, float y, QrLink which, string link)
        {
            bool right = m.QrText == link;
            if (!right && Event.current.type == EventType.Repaint && a.ShowQr != null) a.ShowQr(which);
            // A controller's code needs no label; the screen's says it is not one, in red, and glows red.
            bool screen = which == QrLink.Watch;
            if (screen) y = Say(Indent, y, Wide - Indent, HostFlow.QrTitle(which), t.PanelBad) + 18f;
            var box = new Rect(Indent + Mathf.Floor((Wide - Indent - Qr) / 2f), y, Qr, Qr);
            if (screen) B.RedGlow(box);
            if (right && m.Qr != null) GUI.DrawTexture(box, m.Qr, ScaleMode.ScaleToFit, false);
            else
            {
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                if (right && m.QrNote != null) Say(box.x + 16f, box.y + Qr / 2f - 30f, Qr - 32f, m.QrNote, t.PanelText);
            }
            return y + Qr + 10f;
        }

        /// <summary>Start and Try Again: while the host's own port forward is switched on, the address in the field counts.</summary>
        /// <summary>Under a same-Wi-Fi code: one click to remote play, for when the phone cannot reach this PC. Nothing once it is asked for.</summary>
        private float CannotOpen(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y, float x)
        {
            if (r == null || !r.Available) return y;
            float w = Wide - x;
            switch (r.State)
            {
                case RemotePanelState.Off:
                    if (B.Link(t, new Rect(x, y + 4f, w, 26f), HostFlow.CannotOpen)) Begin(r, a);
                    return y + 32f;
                case RemotePanelState.Working:
                    return Say(x, y + 4f, w, "Remote play is starting… " + (r.Lines.Count > 0 ? r.Lines[0] : ""), t.PanelSmall);
                case RemotePanelState.Failed:
                    return Say(x, y + 4f, w, "Remote play could not start: " + (r.Alert ?? "no reason given."), t.PanelBad);
                default: return y;
            }
        }

        /// <summary>Under a code that goes through the relay, while the game has lost its line to it.</summary>
        private static float RelayDown(PanelTheme t, RemotePanelModel r, float y, float x)
        {
            return r != null && r.LinkDown ? Say(x, y + 4f, Wide - x, HostFlow.RelayDownCode, t.PanelBad) : y;
        }

        private void Begin(RemotePanelModel r, HostPanelActions a)
        {
            if (r.OwnPort != null && r.OwnPort.On && a.RemoteUseManual != null) a.RemoteUseManual(_manual);
            else if (a.RemoteStart != null) a.RemoteStart();
        }
    }
}
