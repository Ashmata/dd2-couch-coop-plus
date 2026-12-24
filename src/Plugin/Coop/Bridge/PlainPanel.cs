using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using Dd2CouchCoopPlus.Plugin.Qr;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The plain panel (fallback, Shift+F8).
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        // ---------------------------------------------------------------- the plain panel (fallback, Shift+F8)

        private void EnsureStyles()
        {
            if (_panelStyle != null) return;
            _bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            _bgTex.SetPixel(0, 0, new Color(0.04f, 0.04f, 0.05f, 0.84f));
            _bgTex.Apply();

            _label = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, richText = false };
            _label.normal.textColor = new Color(0.93f, 0.9f, 0.84f);
            _small = new GUIStyle(_label) { fontSize = 13 };
            _small.normal.textColor = new Color(0.72f, 0.7f, 0.66f);
            _title = new GUIStyle(_label) { fontSize = 17, wordWrap = false }; // no bold/alignment: those types live in a Unity module the project does not reference
            _title.normal.textColor = new Color(0.86f, 0.3f, 0.25f);
            _button = new GUIStyle(GUI.skin.button) { fontSize = 14, richText = false };       // buttons carry player names
            _toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 15, richText = false };
            _toggle.normal.textColor = _label.normal.textColor;
            _toggle.onNormal.textColor = _label.normal.textColor;
            _panelStyle = new GUIStyle { padding = new RectOffset(12, 12, 10, 12) };
            _panelStyle.normal.background = _bgTex;
            _banner = new GUIStyle(_label) { fontSize = 20, wordWrap = false };
            _banner.normal.background = _bgTex;
            _banner.padding = new RectOffset(14, 14, 5, 6);
            _tag = new GUIStyle(_small) { wordWrap = false };
            _tag.normal.textColor = new Color(0.61f, 0.77f, 0.54f);
            _tag.normal.background = _bgTex;
            _tag.padding = new RectOffset(10, 10, 3, 4);
        }

        private int _plainRemoveAsk;

        /// <summary>The banner line in the panel's own words ("Quinn is away: press F8 to play for them").</summary>
        private string PlainBannerText(PanelModel p)
        {
            if (p == null || string.IsNullOrEmpty(p.Corner)) return null;
            if (p.Corner != _plainBannerFor)
            {
                _plainBannerFor = p.Corner;
                BannerParts b = BannerParts.Parse(p.Corner, null);
                _plainBannerText = b == null ? p.Corner : b.Text;
            }
            return _plainBannerText;
        }

        private void DrawBanner(string text, Vector2 screen, bool fight)
        {
            float bottom = PanelTokens.CornerBottom(screen.y, fight);
            if (!string.IsNullOrEmpty(text))
            {
                var line = new GUIContent(text);
                _banner.wordWrap = false;
                Vector2 size = _banner.CalcSize(line);
                if (size.x > PanelTokens.BannerMax(fight))
                {
                    _banner.wordWrap = true;
                    size = new Vector2(PanelTokens.BannerMax(fight), _banner.CalcHeight(line, PanelTokens.BannerMax(fight)));
                }
                bottom -= size.y;
                GUI.Label(new Rect(PanelTokens.BannerX(screen.x, size.x, fight), bottom, size.x, size.y), line, _banner);
                bottom -= PanelTokens.CornerGap;
            }
            _ping.Draw(_tag, _bgTex, Color.white, screen.x, bottom, fight);
        }

        private JoinWay? _plainWay; // the plain panel's answer to "How Would You Like to Connect?"

        /// <summary>Remote play (internet play) in plain controls, as the themed guide's steps (docs/host-panel-flow.md).</summary>
        private void DrawPlainAway(RemotePanelModel r, PanelModel p)
        {
            if (r == null || !r.Available) { GUILayout.Label("Remote play is not available right now.", _small); return; }
            bool on = r.State == RemotePanelState.On;
            bool joined = r.Devices.Count > 0, sharing = _frame.Share != null && _frame.Share.On;
            var steps = HostFlow.AwayGuide(on, false, p.Pending.Count > 0, joined, sharing);
            PlainStep(1, steps[0]);
            switch (r.State)
            {
                case RemotePanelState.Working:
                    GUILayout.Label("Getting remote play ready… " + (r.Lines.Count > 0 ? r.Lines[0] : ""), _label);
                    if (GUILayout.Button("Cancel", _button)) _uiActions.Add(() => { RememberAuto(false); StopRemote(); });
                    break;
                case RemotePanelState.Failed:
                    GUILayout.Label("Remote play could not start. " + (r.Alert ?? ""), _label);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Try again", _button)) _uiActions.Add(() => { RememberAuto(true); StartRemote(); });
                    if (GUILayout.Button("Turn off", _button)) _uiActions.Add(() => { RememberAuto(false); StopRemote(); });
                    GUILayout.EndHorizontal();
                    break;
                case RemotePanelState.On:
                    break;
                default:
                    GUILayout.Label(HostFlow.AwayOffText(r.RelayHost), _small);
                    if (GUILayout.Button("Turn on remote play", _button)) _uiActions.Add(() => { RememberAuto(true); StartRemote(); });
                    break;
            }
            PlainStep(2, steps[1]);
            if (!sharing && !_frame.ShareWindowOpen && GUILayout.Button("Share my screen (screen share, the game window only)", _button)) _uiActions.Add(OpenScreenShare);
            PlainStep(3, steps[2]);
            if (on)
            {
                string link = _frame.WatchUrl ?? _frame.RemoteUrl, invite = HostFlow.InviteText(link);
                if (invite != null && GUILayout.Button(_frame.CopiedText == invite ? "Invite copied" : "Copy invite link", _button))
                    _uiActions.Add(() => CopyToClipboard(invite));
                if (!string.IsNullOrEmpty(r.ShownNote)) GUILayout.Label(r.ShownNote, _small);
                if (!string.IsNullOrEmpty(r.Alert)) GUILayout.Label(r.Alert, _title);
                foreach (string w in r.Warnings) GUILayout.Label(w, _small);
            }
            PlainStep(4, steps[3]);
            if (on)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("New link", _button, GUILayout.Width(90f))) _uiActions.Add(NewLink);
                if (GUILayout.Button("Stop remote play", _button, GUILayout.Width(150f))) _uiActions.Add(() => { RememberAuto(false); StopRemote(); });
                GUILayout.EndHorizontal();
                GUILayout.Label("New link: " + HostFlow.NewLinkAbout, _small);
            }
        }

        /// <summary>"Connect your phone" in plain controls: the code, covered while sharing, and Close.</summary>
        private void DrawPlainHostQr(CoopHub hub)
        {
            if (!_plainHostQr)
            {
                if (!_plainHostAsked && Event.current.type == EventType.Layout)
                {
                    _plainHostAsked = true; // once by itself, as in the themed panel
                    if (!_frame.HostOnPhone && _frame.HostQrState != HostQrState.Waiting) _uiActions.Add(() => { _plainHostReplace = false; _plainHostQr = true; _plainHostAnyway = false; hub.IssueHostClaim(); });
                }
                GUILayout.BeginHorizontal();
                if (_frame.HostOnPhone) GUILayout.Label(HostFlow.HostOnPhoneLine, _label);
                if (GUILayout.Button(_frame.HostOnPhone ? "Replace (use another phone)" : "Connect your phone (you need one to host)", _button))
                    _uiActions.Add(() => { _plainHostReplace = _frame.HostOnPhone; _plainHostQr = true; _plainHostAnyway = false; hub.IssueHostClaim(); });
                GUILayout.EndHorizontal();
                return;
            }
            if (_frame.HostOnPhone && !_plainHostReplace && Event.current.type == EventType.Layout) ClosePlainHostQr(hub); // the phone is in: no code left behind
            GUILayout.Label(HostFlow.QrTitle(QrLink.Host), _title);
            GUILayout.Label(HostFlow.QrAbout(QrLink.Host), _small);
            RoomPlan plan = _frame.HostQrPlan;
            switch (_frame.HostQrState)
            {
                case HostQrState.Live:
                    if (_frame.HostQrLink == null) GUILayout.Label(plan != null && plan.Problem != null ? plan.Problem : "No link to make a code from yet.", _small);
                    else if (HostFlow.CoverHostQr(_frame.Share, _plainHostAnyway))
                    {
                        GUILayout.Label(HostFlow.HiddenWhileSharing, _label);
                        if (GUILayout.Button(HostFlow.ShowAnyway, _button)) _uiActions.Add(() => _plainHostAnyway = true);
                    }
                    else if (_frame.QrText == _frame.HostQrLink && _frame.Qr != null)
                    {
                        Rect r = GUILayoutUtility.GetRect(QrSize, QrSize, GUILayout.Width(QrSize), GUILayout.Height(QrSize));
                        GUI.DrawTexture(r, _frame.Qr, ScaleMode.ScaleToFit, false);
                    }
                    else GUILayout.Label(_frame.QrNote ?? "Making the code…", _small);
                    GUILayout.Label(HostFlow.HostLeft(_frame.HostQrLeftMs) + ". " + (plan != null && plan.Qr == QrLink.Home ? HostFlow.LocalNetworkTip : "Remote play link."), _small);
                    if (plan != null && plan.Swap != null && GUILayout.Button(plan.Swap, _button)) _uiActions.Add(() => _hostHome = !_hostHome);
                    break;
                case HostQrState.Waiting: GUILayout.Label("Your phone is waiting at the top: press " + HostFlow.ClaimYes + ".", _label); break;
                case HostQrState.Done: GUILayout.Label(HostFlow.HostOnPhoneLine + ".", _label); break;
                default:
                    GUILayout.Label(plan != null && plan.Problem != null ? plan.Problem : "This code is no longer valid: it works once, for 5 minutes.", _small);
                    if (plan != null && plan.Problem == null && GUILayout.Button("Show a new code", _button)) _uiActions.Add(() => { _plainHostAnyway = false; hub.IssueHostClaim(); });
                    break;
            }
            if (GUILayout.Button("Close (the code stops working)", _button)) ClosePlainHostQr(hub);
        }

        private void ClosePlainHostQr(CoopHub hub) { _uiActions.Add(() => { _plainHostQr = false; hub.EndHostClaim(); }); }

        private bool _plainHostAnyway, _plainHostAsked, _plainHostReplace;

        /// <summary>"3. Send your friends the link", with "(done)" or "(now)" after it.</summary>
        private void PlainStep(int n, GuideStep s)
        {
            GUILayout.Label(n + ". " + (s.Done ? s.DoneTitle + "  (done)" : s.Title + (s.Current ? "  (now)" : "")), s.Current ? _title : _label);
        }

        /// <summary>Closes the plain panel and notes how tall it came out, so the shield covers what is drawn and no more.</summary>
        private void EndPlainPanel()
        {
            GUILayout.EndVertical();
            if (Event.current != null && Event.current.type == EventType.Repaint) _plainHeight = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndArea();
        }

        private void DrawPanel(CoopHub hub)
        {
            GUILayout.BeginArea(new Rect(12f, 12f, PanelWidth, 1056f));
            GUILayout.BeginVertical(_panelStyle);
            GUILayout.Label("DD2 Couch Co-op+  (F8 or Esc hides this)", _title);

            if (hub == null)
            {
                GUILayout.Label(_status, _label);
                EndPlainPanel();
                return;
            }
            PanelModel p = _frame.Hub;
            if (p == null)
            {
                EndPlainPanel();
                return;
            }

            // ---- needs you now: the vote, then who is waiting ----
            var check = _frame.ReadyCheck;
            if (check != null)
            {
                int id = check.Id;
                GUILayout.Label("The group is deciding: " + check.Title, _label);
                GUILayout.BeginHorizontal();
                if (!check.HostIsReady && GUILayout.Button(check.Button, _button)) _uiActions.Add(() => { if (hub.IsReadyCheck(id)) hub.ReadyAsHost(); });
                if (check.CanDecline && GUILayout.Button("No, keep going", _button)) _uiActions.Add(() => { if (hub.IsReadyCheck(id)) hub.DeclineAsHost(); });
                GUILayout.EndHorizontal();
            }
            RemotePanelModel remote = _frame.Remote;
            foreach (var pending in p.Pending)
            {
                int id = pending.Id;
                PendingDetail where = null;
                if (_frame.PendingDetails != null)
                    foreach (var d in _frame.PendingDetails)
                        if (d != null && d.Id == id) { where = d; break; }
                if (where != null && where.HostClaim)
                {
                    // The HOST CONTROLLER QR (Coop/Hub/HostClaim.cs): one confirm.
                    GUILayout.Label(HostFlow.ClaimAsk(where.Device), _title);
                    GUILayout.Label("It scanned the host controller QR. Came in over " + RemotePanelPresenter.WhereText(where.How, where.From), _small);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(HostFlow.ClaimYes, _button))
                        _uiActions.Add(() => { var j = hub.ClaimHost(id); if (j.Code != JoinCode.Seated) Flash(j.Message); });
                    if (GUILayout.Button("No", _button, GUILayout.Width(80f))) _uiActions.Add(() => hub.RejectPending(id));
                    GUILayout.EndHorizontal();
                    continue;
                }
                GUILayout.Label(pending.Name + (pending.Watch ? " wants to watch" : " wants to join"), _title);
                if (where != null) GUILayout.Label("Came in over " + RemotePanelPresenter.WhereText(where.How, where.From), _small);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Let Them In", _button))
                    _uiActions.Add(() => { var j = hub.ApprovePending(id); if (j.Code != JoinCode.Seated) Flash(j.Message); });
                if (GUILayout.Button("No", _button, GUILayout.Width(80f)))
                    _uiActions.Add(() => hub.RejectPending(id));
                GUILayout.EndHorizontal();
                if (!pending.Watch && GUILayout.Button("This is my own phone: I play on it as the host", _button))
                    _uiActions.Add(() => { var j = hub.ClaimHost(id); if (j.Code != JoinCode.Seated) Flash(j.Message); });
            }

            // ---- status lines, each with Stop ----
            string sharing = HostFlow.SharingLine(_frame.Share);
            ShareStatus sh = _frame.Share;
            if (sh != null && sh.Problem != null) GUILayout.Label(sh.Problem, _title);
            if (sharing != null || _frame.ShareWindowOpen)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(sharing ?? "Screen share is starting (its window stays off screen).", _label);
                if (GUILayout.Button("Restart", _button, GUILayout.Width(80f))) _uiActions.Add(OpenScreenShare);
                if (GUILayout.Button("Stop", _button, GUILayout.Width(60f))) _uiActions.Add(StopScreenShare);
                GUILayout.EndHorizontal();
                if (sh != null && sh.On) GUILayout.Label(HostFlow.ShareSound(sh), _small);
                if (sh != null && sh.PageOpen)
                {
                    int qi = Math.Max(0, Array.IndexOf(CoopHub.ShareQualities, sh.Quality ?? "auto"));
                    string next = CoopHub.ShareQualities[(qi + 1) % CoopHub.ShareQualities.Length];
                    if (GUILayout.Button("Quality: " + CoopHub.QualityWords(CoopHub.ShareQualities[qi]) + " (click for " + CoopHub.QualityWords(next) + ")", _button))
                        _uiActions.Add(() => { var h = _hub; if (h != null) h.SetShareQuality(next); });
                }
                if (sh != null && sh.On)
                {
                    foreach (ShareWatchLine l in sh.Lines) GUILayout.Label(HostFlow.ShareWatchText(l), _small);
                    if (!string.IsNullOrEmpty(sh.Upload)) GUILayout.Label(sh.Upload, _small);
                    if (!string.IsNullOrEmpty(sh.Warn)) GUILayout.Label(sh.Warn, _small);
                }
            }
            DrawPlainUpdate();
            bool netBad;
            string net = HostFlow.InternetLine(remote, out netBad);
            if (net != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(net, netBad ? _title : _label);
                if (!netBad && GUILayout.Button("Stop", _button, GUILayout.Width(60f))) _uiActions.Add(() => { RememberAuto(false); StopRemote(); });
                GUILayout.EndHorizontal();
            }

            // ---- Connect: how are your friends joining? then that way's steps ----
            DrawPlainHostQr(hub); // the host's own phone first (2026-12-23)
            GUILayout.Label("Connect: " + HostFlow.WayQuestion, _title);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((_plainWay == JoinWay.Room ? "> " : "") + HostFlow.LocalName, _button)) { if (_plainHostQr) ClosePlainHostQr(hub); _uiActions.Add(() => _plainWay = JoinWay.Room); } // one code at a time: the friends' now
            if (GUILayout.Button((_plainWay == JoinWay.Away ? "> " : "") + HostFlow.OnlineName, _button)) { if (_plainHostQr) ClosePlainHostQr(hub); _uiActions.Add(() => _plainWay = JoinWay.Away); }
            GUILayout.EndHorizontal();
            if (_plainWay == JoinWay.Away) DrawPlainAway(remote, p);
            else if (_plainWay == JoinWay.Room)
            {
                RoomPlan room = HostFlow.Room(_home ? _frame.Url : null, !_home, _frame.RemoteUrl, false);
                if (room.Problem != null)
                {
                    GUILayout.Label(room.Problem, _small);
                    DrawPlainAway(remote, p);
                }
                else
                {
                    if (_qrPick != room.Qr) _uiActions.Add(() => _qrPick = room.Qr);
                    Texture2D qr = _frame.QrText == room.Link ? _frame.Qr : null;
                    if (qr != null)
                    {
                        Rect r = GUILayoutUtility.GetRect(QrSize, QrSize, GUILayout.Width(QrSize), GUILayout.Height(QrSize));
                        GUI.DrawTexture(r, qr, ScaleMode.ScaleToFit, false);
                    }
                    else GUILayout.Label(_frame.QrNote ?? room.Link, _small);
                    if (room.Qr == QrLink.Home) GUILayout.Label(HostFlow.LocalNetworkTip, _label);
                    var guide = HostFlow.RoomGuide(room, p.Pending.Count > 0);
                    for (int i = 0; i < guide.Count; i++) PlainStep(i + 1, guide[i]);
                    GUILayout.BeginHorizontal();
                    string url = room.Link;
                    if (GUILayout.Button(_frame.CopiedText == url ? "Copied" : "Copy the join link", _button)) _uiActions.Add(() => CopyToClipboard(url));
                    if (room.Qr == QrLink.Home && _frame.UrlCount > 1 && GUILayout.Button("Try another address", _button)) _uiActions.Add(NextAddress);
                    if (GUILayout.Button("New link", _button)) _uiActions.Add(NewLink);
                    GUILayout.EndHorizontal();
                    GUILayout.Label("New link: " + HostFlow.NewLinkAbout, _small);
                }
            }

            // ---- who's here and heroes ----
            GUILayout.Label("Players & Settings: who's here", _title);
            foreach (var s in p.Seats)
            {
                int seat = s.Seat;
                bool on = s.Takeover;
                GUILayout.BeginHorizontal();
                GUILayout.Label(s.Seat + "  " + s.Name + (s.IsHost ? "  (this PC)" : s.Connected ? "  connected" : "  AWAY"), _label);
                if (!s.IsHost && GUILayout.Button(PlayForText.Button(s.Name, on), _button, GUILayout.Width(170f)))
                    _uiActions.Add(() => { var r = hub.SetTakeover(seat, !on); if (!r.Ok) Flash(r.Message); });
                if (!s.IsHost && GUILayout.Button(_plainRemoveAsk == seat ? "Yes, Remove" : "Remove", _button, GUILayout.Width(110f)))
                {
                    if (_plainRemoveAsk != seat) _plainRemoveAsk = seat; // one more press removes: the seat is freed and the heroes go to the host
                    else { _plainRemoveAsk = 0; _uiActions.Add(() => Remove(seat)); }
                }
                GUILayout.EndHorizontal();
                // Same words as the themed panel; shown when it matters (on, or the player is away).
                if (!s.IsHost && (on || !s.Connected)) GUILayout.Label("    " + PlayForText.Caption(s.Name, on, !s.Connected, true), _small);
            }
            if (_frame.Viewers != null)
                foreach (var v in _frame.Viewers)
                {
                    if (!v.Approved) continue;
                    int id = v.Id;
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("    watching: " + v.Name + (v.Watching ? "" : " (connecting)"), _small);
                    if (GUILayout.Button("Remove", _button, GUILayout.Width(80f))) _uiActions.Add(() => { var h = _hub; if (h != null) h.RemoveViewer(id); });
                    GUILayout.EndHorizontal();
                }
            GUILayout.Label(p.Party.Count == 0 ? "Heroes: shown once an expedition is running" : "Heroes (press to pass to the next player)", _small);
            foreach (var h in p.Party)
            {
                uint heroId = h.Id;
                GUILayout.BeginHorizontal();
                GUILayout.Label(h.Name + (string.IsNullOrEmpty(h.Cls) || h.Cls == h.Name ? "" : "  (" + h.Cls + ")"), _label);
                if (GUILayout.Button(h.OwnerSeat + "  " + h.OwnerName, _button, GUILayout.Width(150f)))
                    _uiActions.Add(() => { var r = hub.CycleOwner(heroId); if (!r.Ok) Flash(r.Message); });
                GUILayout.EndHorizontal();
                if (!string.IsNullOrEmpty(h.Detail)) GUILayout.Label("    " + h.Detail, _small);
            }
            if (p.ManageLine != null) GUILayout.Label(p.ManageLine, _small);

            // ---- settings ----
            GUILayout.Label("Settings", _title);
            bool guard = GUILayout.Toggle(p.GuardEnabled, " Wait on guests' turns", _toggle);
            if (guard != p.GuardEnabled) _uiActions.Add(() => hub.GuardEnabled = guard);
            bool mine = GUILayout.Toggle(_frame.ManageGuardOn, " Only change my own heroes", _toggle);
            if (mine != _frame.ManageGuardOn) _uiActions.Add(() => SetManageGuard(mine));
            bool shield = GUILayout.Toggle(_frame.ShieldOn, " Keep clicks on this panel", _toggle);
            if (shield != _frame.ShieldOn) _uiActions.Add(() => NativeInputGuard.ShieldEnabled = shield);
            if (_frame.Update != null)
            {
                bool upd = GUILayout.Toggle(_frame.Update.CheckOn, " Check for updates", _toggle);
                if (upd != _frame.Update.CheckOn) UpdateAction(u => u.SetCheckOn(upd));
            }
            if (remote != null && remote.Available)
            {
                // Emergencies only: how remote play connects (the themed panel explains each way under Players & Settings).
                // Auto Relay has its switch here. A direct way (router, own port forward) is turned on only on the themed
                // panel, under "Advanced", or in the settings file; one that is on is named here and can be turned off.
                PlainWay(remote.Relay, RemoteRoute.Relay, true);
                PlainWay(remote.Router, RemoteRoute.Router, false);
                PlainWay(remote.OwnPort, RemoteRoute.OwnPort, false);
                if (remote.ShownChoice && GUILayout.Button(RemotePanelPresenter.ShownTitle + ": " + remote.ShownLabel, _button)) _uiActions.Add(() => StepShownRoute(1));
            }
            if (_frame.RemoteOn) GUILayout.Label(RemotePanelPresenter.MarkerText, _tag);
            GUILayout.Label(p.Status ?? "", _label);
            if (_frame.Flash != null) GUILayout.Label(_frame.Flash, _title);

            EndPlainPanel();
        }

        /// <summary>One connection way on the plain panel: its state and its switch. <paramref name="mayTurnOn"/> false = shown only while it is on.</summary>
        private void PlainWay(RemotePanelWay w, RemoteRoute route, bool mayTurnOn)
        {
            if (w == null || !w.On && !mayTurnOn) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(w.Label + ": " + w.State, _small);
            if (GUILayout.Button(w.On ? "Turn off" : "Turn on", _button, GUILayout.Width(90f))) _uiActions.Add(() => ToggleRoute(route));
            GUILayout.EndHorizontal();
        }

        private void Flash(string message)
        {
            _message = message;
            _messageUntilMs = (_clock == null ? 0 : _clock.NowMs) + HostFlow.FlashMs(message, MessageMs);
        }

        /// <summary>Paints the code once per address: one pixel per module plus a 4-module white margin, shown unfiltered.</summary>
        private Texture2D QrFor(string url)
        {
            if (_qrFor == url) return _qrTex;
            _qrFor = url;
            _qrTooLong = false;
            if (_qrTex != null) { Destroy(_qrTex); _qrTex = null; }
            try
            {
                // A code holds QrMatrix.MaxBytes (213) bytes. Home links are about 70 and a relay link about 100
                // (see tests/Bridge/RemotePanelTests.cs).
                // Only a very long typed name of the host's own can be too much: the panel then says so and Copy link still works.
                bool[,] modules;
                if (!QrMatrix.TryEncode(url, out modules) || modules == null)
                {
                    _qrTooLong = true;
                    LogRaw(PanelPrefix + "the join link is too long for a code (" + url.Length + " characters); Copy link still works");
                    return null;
                }
                int n = modules.GetLength(0);
                if (n == 0 || modules.GetLength(1) != n) return null;
                const int quiet = 4;
                // Every square is drawn 8 pixels wide and scaled smoothly. One pixel a square, stretched without smoothing, came
                // out with squares of different widths, which phone cameras struggle with (worse in a small game window).
                const int fat = 8;
                int size = (n + 2 * quiet) * fat;
                var px = new Color32[size * size];
                var white = new Color32(255, 255, 255, 255);
                var black = new Color32(0, 0, 0, 255);
                for (int i = 0; i < px.Length; i++) px[i] = white;
                for (int y = 0; y < n * fat; y++)
                    for (int x = 0; x < n * fat; x++)
                        if (modules[y / fat, x / fat]) px[(size - 1 - (y + quiet * fat)) * size + x + quiet * fat] = black; // texture rows run bottom-up
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                tex.SetPixels32(px);
                tex.Apply(false, false);
                _qrTex = tex;
            }
            catch (Exception e)
            {
                Log("QR code could not be drawn: " + e.GetType().Name + " " + e.Message);
            }
            return _qrTex;
        }
    }
}
