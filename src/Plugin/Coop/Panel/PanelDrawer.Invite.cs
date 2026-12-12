using System.Collections.Generic;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// The Connect tab (docs/host-panel-flow.md): "How are your friends joining?", then a numbered guide for that way only.
    /// Finished steps collapse to one ticked line (a click opens them again), the current one is open and marked in gold,
    /// the ones still to come are dim. Extras are under More options at the bottom.
    /// </summary>
    public sealed partial class PanelDrawer
    {
        private float Connect(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a)
        {
            float y = 4f;
            if (_hostQr) return HostQrView(t, p, m, a);                      // PanelDrawer.HostQr.cs
            if (_way == null)
            {
                y = Group(t, 0f, y, HostFlow.WayQuestion) + 22f;
                if (Choice(t, ref y, HostFlow.LocalName, HostFlow.LocalAbout)) Go(PanelTab.Connect, JoinWay.Room);
                y += 18f;
                if (Choice(t, ref y, HostFlow.OnlineName, HostFlow.OnlineAbout)) Go(PanelTab.Connect, JoinWay.Away);
                y = Thin(y + 18f) + 10f;
                return HostEntry(t, m, a, y);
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
            RoomPlan plan = HostFlow.Room(m.HomeOff ? null : m.Url, m.HomeOff, m.RemoteUrl, r == null ? null : r.Pin, _roomHome);
            bool waiting = Waiting(p);
            if (!waiting && HostFlow.AnyoneHere(p, null)) y = Say(0f, y, Wide, "Someone has joined. Anyone else follows the same steps.", t.PanelGood) + 10f;
            List<GuideStep> steps = HostFlow.RoomGuide(plan, waiting);
            for (int i = 0; i < steps.Count; i++)
            {
                GuideStep s = steps[i];
                string pin = s.Kind == StepKind.Pin ? plan.Pin ?? (r == null ? null : r.Pin) : null;
                y = Step(t, y, i + 1, s, pin, top =>
                {
                    switch (s.Kind)
                    {
                        case StepKind.TurnOn:
                            top = Say(Indent, top, Wide - Indent, plan.Problem, t.PanelText) + 10f;
                            // Remote play is on but the way in view gave no link: say why, as the Online guide does.
                            if (r != null && r.Available && r.State == RemotePanelState.On) return Say(Indent, top, Wide - Indent, r.ShownNote ?? HostFlow.NoLinkYet, t.PanelText);
                            return TurnOn(t, r, a, top);
                        case StepKind.Scan:
                            if (plan.Link == null) return top;
                            top = Code(t, m, a, top, plan.Qr, plan.Link);
                            if (plan.Qr == QrLink.Home)
                            {
                                top = Say(Indent, top, Wide - Indent, HostFlow.LocalNetworkTip, t.PanelGoldText) + 2f;
                                return Say(Indent, top, Wide - Indent, "This is the same-Wi-Fi join link: the phone must be on " + HostFlow.SameNetwork + "." +
                                    (plan.Swap != null ? " The remote play link needs no such permission: More Options." : " Remote play needs no such permission."), t.PanelSmall);
                            }
                            return Say(Indent, top, Wide - Indent, "This is the remote play join link: it works on any network, Wi-Fi or mobile data, and phones need no local-network permission.", t.PanelSmall);
                        case StepKind.Pin: return Say(Indent, top, Wide - Indent, "The PIN proves the phone was invited by you.", t.PanelSmall);
                        default: return Say(Indent, top, Wide - Indent, waiting ? "Their request is at the top of this panel now: check the name and the PIN, then press Let Them In." : "When they have typed the PIN, their request shows at the top of this panel with Let Them In.", t.PanelText);
                    }
                });
            }

            y = MoreFold(t, y + 6f);
            if (!_more) return y;
            if (plan.Swap != null)
                y = Option(t, y, plan.Swap, plan.Qr == QrLink.Home
                    ? "Remote play link: works whatever network the phone is on (through the relay or another way you set up)."
                    : "Same-Wi-Fi link: goes straight to this PC. For a phone on its Wi-Fi when the internet is slow.", () => _next = () => _roomHome = !_roomHome);
            if (plan.Qr == QrLink.Home && plan.Link != null && m.UrlCount > 1)
                y = Option(t, y, "Try Another Address (" + (m.UrlIndex + 1) + " of " + m.UrlCount + ")",
                    "This PC is on more than one network. Try the next one if the phone cannot open the page.", a.NextAddress);
            if (plan.Link != null)
            {
                string link = plan.Link;
                y = Option(t, y, m.CopiedText == link ? "Join Link Copied" : "Copy the Join Link", "To open it on a phone some other way.", () => { if (a.Copy != null) a.Copy(link); });
            }
            if (plan.Qr == QrLink.Home && plan.Link != null)
                y = Say(0f, y, Wide, "Page will not open? The phone must be on " + HostFlow.SameNetwork + ", and its browser must be allowed to find devices on the local network (the page says how). " + HostFlow.FirewallTip + " Or turn on remote play.", t.PanelSmall);
            return y;
        }

        private float AwayGuide(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float y)
        {
            RemotePanelModel r = m.Remote;
            bool on = r != null && r.Available && r.State == RemotePanelState.On, waiting = Waiting(p);
            bool joined = r != null && r.Devices.Count > 0 || HasWatchers(m), sharing = m.Share != null && m.Share.On;
            string link = m.WatchUrl ?? m.RemoteUrl, plain = r == null || r.Pin == null ? null : r.Pin.Replace(" ", "");
            string invite = HostFlow.InviteText(link, plain);
            List<GuideStep> steps = HostFlow.AwayGuide(on, _inviteShown || HostFlow.InviteCopied(_inviteCopied, invite), waiting, joined, sharing, _skipShare);
            if (!steps.Exists(x => x.Current)) y = Say(0f, y, Wide, "All done. For another player, send them the invite in step 3.", t.PanelGood) + 10f;
            for (int i = 0; i < steps.Count; i++)
            {
                GuideStep s = steps[i];
                y = Step(t, y, i + 1, s, null, top =>
                {
                    switch (s.Kind)
                    {
                        case StepKind.TurnOn: return TurnOn(t, r, a, top);
                        case StepKind.Invite:
                            if (!on) return top;
                            if (link == null) return Say(Indent, top, Wide - Indent, r.ShownNote ?? HostFlow.NoLinkYet, t.PanelText);
                            top = Code(t, m, a, top, QrLink.Watch, link);
                            if (r.Pin != null)
                            {
                                // The PIN sits right under the code it belongs to, never on its own.
                                GUI.Label(new Rect(Indent + 60f, top, 60f, 46f), "PIN", t.PanelName);
                                GUI.Label(new Rect(Indent + 130f, top, Wide - Indent - 130f, 46f), r.Pin, t.Pin);
                                top += 50f;
                            }
                            if (B.Press(t, new Rect(Indent, top, Wide - Indent, High + 6f), m.CopiedText == invite ? "Invite Copied" : "Copy Invite (Watch Link + PIN)", true, true) && a.Copy != null)
                            {
                                a.Copy(invite);
                                _next = () => _inviteAsked = invite; // ticked once the clipboard has it (Begin)
                            }
                            return Say(Indent, top + High + 14f, Wide - Indent, "Copy Invite puts the watch link and PIN on your clipboard for Discord or a text message. The watch link opens a page that shows your screen share and the player join code; joining asks for the PIN.", t.PanelSmall);
                        case StepKind.LetIn:
                            return Say(Indent, top, Wide - Indent, waiting ? "Their request is at the top of this panel now: check the name and the PIN, then press Let Them In."
                                : "When they open the watch link and type the PIN, their join request shows at the top of this panel.", t.PanelText);
                        default:
                            top = Share(t, m, a, top, Indent);
                            if (sharing) return top;
                            if (B.Link(t, new Rect(Indent, top + 6f, Wide - Indent, 26f), _skipShare ? "Screen share skipped (click to undo)" : "Skip screen share (they use Discord or a call instead)"))
                                _next = () => _skipShare = !_skipShare;
                            return top + 34f;
                    }
                });
            }
            if (on && !string.IsNullOrEmpty(r.Alert)) y = Say(0f, y, Wide, r.Alert, t.PanelBad) + 8f;
            if (on)
                foreach (string w in r.Warnings)
                    if (!string.IsNullOrEmpty(w)) y = Say(0f, y, Wide, w, t.PanelSmall) + 8f;

            y = MoreFold(t, y + 6f);
            if (!_more) return y;
            if (m.RemoteUrl != null)
            {
                string player = m.RemoteUrl;
                y = Option(t, y, m.CopiedText == player ? "Player Link Copied" : "Copy Player Link Only", "Player link: opens the phone controller straight away, without the watch page. They still need the PIN.", () => { if (a.Copy != null) a.Copy(player); });
            }
            if (on && !string.IsNullOrEmpty(r.TypedCode))
                y = Option(t, y, r.TypedCodeButton, "Typed code: " + r.TypedCode, a.RemoteTypedCode);
            if (on) y = Option(t, y, "New PIN", "Use it if the PIN got out. Anyone new then needs the new one.", a.RemoteNewPin);
            if (on) y = Option(t, y, "Stop Remote Play", "Turns internet play off: nobody new can join from outside, and your game disconnects from the relay.", a.RemoteStop);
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
        private float Step(PanelTheme t, float y, int n, GuideStep s, string pin, System.Func<float, float> body)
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
            float titleW = pin != null ? 220f : Wide - Indent;
            float bottom = Say(Indent, y + 4f, titleW, s.Title, open ? t.PanelName : t.PanelSub);
            if (pin != null) GUI.Label(new Rect(Indent + 230f, y - 6f, Wide - Indent - 230f, 46f), pin, t.Pin);
            y = Mathf.Max(bottom + 8f, y + 38f);
            if (open)
            {
                y = body(y) + 10f;
                D.Tex(new Rect(0f, top, 3f, y - top), Texture2D.whiteTexture, B.Gold); // the bar beside the step being done now
            }
            return Thin(y);
        }

        /// <summary>Remote play is off, starting, or could not start: the one thing to press.</summary>
        private float TurnOn(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y)
        {
            const float w = Wide - Indent;
            if (r == null || !r.Available) return Say(Indent, y, w, "Remote play is not available right now.", t.PanelText);
            switch (r.State)
            {
                case RemotePanelState.Working:
                    y = Say(Indent, y, w, "Getting remote play ready… " + (r.Lines.Count > 0 ? r.Lines[0] : ""), t.PanelText) + 12f;
                    if (B.Press(t, new Rect(Indent, y, w, High), "Cancel", true, false) && a.RemoteStop != null) a.RemoteStop();
                    return y + High;
                case RemotePanelState.Failed:
                    y = Say(Indent, y, w, "Could not start: " + (r.Alert ?? "no reason given."), t.PanelBad) + 12f;
                    float half = (w - 12f) / 2f;
                    if (B.Press(t, new Rect(Indent, y, half, High), "Try Again", true, true)) Begin(r, a);
                    if (B.Press(t, new Rect(Indent + w - half, y, half, High), "Turn Off", true, false) && a.RemoteStop != null) a.RemoteStop();
                    y += High + 8f;
                    return Say(Indent, y, w, "Other ways to connect (router, own port forward, tunnel) are under Players & Settings.", t.PanelSmall);
                case RemotePanelState.On:
                    return y;
                default:
                    y = Say(Indent, y, w, HostFlow.AwayOffText(r.RelayHost), t.PanelText) + 12f;
                    if (B.Press(t, new Rect(Indent, y, w, High + 6f), "Turn On Remote Play", true, true)) Begin(r, a);
                    return Say(Indent, y + High + 14f, w, HostFlow.StaysOn, t.PanelSmall);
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
                y = Say(x, y, w, "Sharing: the game window only, to watchers you let in.", t.PanelText) + 2f;
                y = Say(x, y, w, HostFlow.ShareSound(s), s.AppAudio ? t.PanelGood : t.PanelBad) + 8f;
            }
            else if (open) y = Say(x, y, w, "Starting the screen share. Its browser window stays off screen: everything is here.", t.PanelText) + 8f;
            else y = Say(x, y, w, "Screen share sends only the game window and its sound, only to watchers you let in. Its browser window stays off screen: everything is here.", t.PanelText) + 8f;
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
            // A label above every code: SCREEN SHARE (watch link) or CONTROLLER (player link).
            GUI.Label(new Rect(Indent, y, Wide - Indent, 26f), HostFlow.QrTitle(which), which == QrLink.Watch ? t.PanelGold : t.PanelGood);
            y = Say(Indent, y + 26f, Wide - Indent, HostFlow.QrAbout(which), t.PanelSmall) + 8f;
            var box = new Rect(Indent + Mathf.Floor((Wide - Indent - Qr) / 2f), y, Qr, Qr);
            if (right && m.Qr != null) GUI.DrawTexture(box, m.Qr, ScaleMode.ScaleToFit, false);
            else
            {
                D.Tex(box, Texture2D.whiteTexture, B.Rule);
                if (right && m.QrNote != null) Say(box.x + 16f, box.y + Qr / 2f - 30f, Qr - 32f, m.QrNote, t.PanelText);
            }
            return y + Qr + 10f;
        }

        /// <summary>Start and Try Again: with a port of the host's own, the address in the field counts.</summary>
        private void Begin(RemotePanelModel r, HostPanelActions a)
        {
            if (r.ModeManual && a.RemoteUseManual != null) a.RemoteUseManual(_manual);
            else if (a.RemoteStart != null) a.RemoteStart();
        }
    }
}
