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
    /// Drawing: OnGUI, the themed panel, Inn rooms, the dice and cart overlays, and the panel's button actions.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        // ---------------------------------------------------------------- drawing

        private void OnGUI()
        {
            if (_guiDead) return;
            try
            {
                var ev = Event.current;
                // Keys seen here only ask; the change itself happens in Update, never in the middle of a drawing pass.
                if (ev != null && ev.type == EventType.KeyDown)
                {
                    if (ev.keyCode == KeyCode.F8)
                    {
                        bool ctrl = ev.control, shift = ev.shift, alt = ev.alt;
                        _uiActions.Add(() => PanelKey(ctrl, shift, alt));
                    }
                    else if (ev.keyCode == KeyCode.F6 && Plugin.TestKeys)
                    {
                        if (ev.shift) _uiActions.Add(DiceSound.Test); else _uiActions.Add(ReportIcons);
                    }
                    else if (ev.keyCode == KeyCode.Escape && _showPanel)
                    {
                        // Esc is left alone while the panel is closed.
                        _uiActions.Add(ClosePanel);
                        ev.Use();
                    }
                }

                var hub = _hub;
                bool layout = ev != null && ev.type == EventType.Layout;
                if (layout || !_frameReady) GatherFrame(hub);
                if (_frameSkip) return; // the themed panel failed earlier in this frame; the plain one starts with the next

                float scale = Mathf.Max(0.5f, Screen.height / PanelTokens.ReferenceHeight);
                Matrix4x4 old = GUI.matrix;
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                try
                {
                    if (!_framePlain && DrawThemed(hub, layout, Screen.width / scale)) return;
                    if (!_framePlain) return; // themed drawing just failed: nothing more this frame
                    EnsureStyles();
                    if (_showPanel) DrawPanel(hub);
                    else if (hub != null) DrawBanner(PlainBannerText(_frame.Hub), new Vector2(Screen.width, Screen.height) / scale, hub.InFight);
                }
                finally
                {
                    GUI.matrix = old;
                }
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e)
            {
                // Never let a drawing problem spam the log or disturb the game.
                _guiDead = true;
                try { NativeInputGuard.SetUiShield(null); } catch { }
                Log("panel drawing failed and is now off (the bridge keeps running): " + e.GetType().Name + " " + e.Message);
            }
        }

        /// <summary>Collects what this frame shows. Runs on the layout pass, so every later pass of the frame sees the same thing.</summary>
        private void GatherFrame(CoopHub hub)
        {
            long now = _clock == null ? 0 : _clock.NowMs;
            HostPanelModel f = _frame;
            f.Hub = hub == null ? null : hub.Panel;
            f.ServerStatus = _status;
            f.Version = Plugin.Version;
            f.ReadyCheck = hub == null ? null : hub.HostReadyCheck();
            f.HomeOff = !_home;
            if (_urls.Count > 0 && _home)
            {
                int at = _homeList.Index;
                f.Url = _urls[at];
                f.UrlNote = _homeList.CurrentName;
                f.UrlIndex = at;
                f.UrlCount = _urls.Count;
                if (f.Aside == null || _asideFor != at)
                {
                    _asideFor = at;
                    f.Aside = PanelTokens.ElideEnd(f.UrlNote ?? "", 22) + (f.UrlCount > 1 ? " · " + (f.UrlIndex + 1) + " of " + f.UrlCount : "");
                }
            }
            else { f.Aside = null; f.Url = null; f.UrlNote = null; f.UrlIndex = 0; f.UrlCount = 0; }
            // One code at a time, made from the link the panel asked for (HostFlow.LinkFor), else whichever there is.
            f.RemoteUrl = hub == null ? null : _remoteUrl;
            f.WatchUrl = f.RemoteUrl == null || f.RemoteUrl.IndexOf("#k=", StringComparison.Ordinal) < 0 ? null : f.RemoteUrl + "&w=1";
            string coded = HostFlow.LinkFor(_qrPick, f.Url, f.RemoteUrl, f.WatchUrl) ?? f.WatchUrl ?? f.RemoteUrl ?? f.Url;
            if (HostQrFrame(hub, f)) coded = f.HostQrLink;      // the HOST CONTROLLER QR is the one code while its view is open
            f.ShowRemoteQr = coded != null && coded != f.Url;
            f.QrText = coded;
            f.Qr = coded == null ? null : _showPanel ? QrFor(coded) : _qrTex;
            f.QrNote = coded != null && _showPanel && f.Qr == null && _qrTooLong ? RemotePanelPresenter.QrTooLong : null;
            f.RemoteOn = hub != null && RemoteWanted && _sum != null && _sum.Phase == RemotePhase.On;
            f.PendingDetails = hub == null ? null : hub.GetPendingDetails();
            f.ManageGuardOn = NativeInputGuard.ManagementGuardEnabled;
            f.ShieldOn = NativeInputGuard.ShieldEnabled;
            f.Slots = hub == null || hub.Camp == null ? null : hub.Camp.PanelSlots();
            f.Shop = null;
            InnFeed.CartView cart = hub == null || hub.Inn == null ? null : hub.Inn.Cart();
            f.Cart = cart;
            if (cart != null && cart.Lines.Count > 0)
            {
                string kind;
                f.Shop = new List<ShopLine>();
                foreach (InnFeed.Line l in cart.Lines) f.Shop.Add(new ShopLine { Id = l.Offer.Id, Icon = l.Offer.ItemId == null ? null : IconStore.Key(CoopView.ItemIcon, l.Offer.ItemId), N = l.N, Text = hub.Inn.Label(l.Offer), Cost = l.N * l.Offer.Cost, Coin = InnFeed.Symbol(l.Offer.Currency, out kind) });
            }
            f.Drop = hub == null || hub.Dropping == null ? null : hub.Dropping.HostView();
            f.GuestsDrive = hub != null && hub.Pc != null && hub.Pc.GuestsMay;
            f.Share = hub == null ? null : hub.ShareState;     // docs/screen-share.md
            f.Viewers = hub == null ? null : hub.GetViewers();
            f.ShareWindowOpen = _shareBrowser != null && _shareBrowser.Running;
            f.ExclusiveFullScreen = ExclusiveFullScreen();
            f.GuestsSpend = hub != null && hub.Camp != null && hub.Camp.GuestsMaySpend;
            f.CopiedText = _copied != null && now < _copiedUntilMs ? _copied : null;
            f.Flash = _message != null && now < _messageUntilMs ? _message : null;
            f.Remote = RemoteModelFor(hub);
            f.Update = _updater == null ? null : _updater.View();
            _bubbles.Take(hub == null ? null : hub.Speeches());
            _ping.Take(CornerPing(hub));
            _framePlain = PanelSettings.PlainPanel;
            _frameSkip = false;
            _frameReady = true;
        }

        private readonly PingBubbles _bubbles = new PingBubbles();

        /// <summary>The newest ping as a line in the corner: only in a fight, and only when no speech bubble can show it (no living hero, or the plain panel).</summary>
        private static string CornerPing(CoopHub hub)
        {
            string line = hub == null || !hub.InFight ? null : hub.SignalLine;
            if (line == null || PanelSettings.PlainPanel) return line;
            Rect at;
            foreach (Speech s in hub.Speeches())
                if (line.StartsWith(hub.Session.NameOf(s.Seat), StringComparison.Ordinal) && s.Hero != 0 && Adapter.GameMarks.TryHero(s.Hero, out at)) return null;
            return line;
        }

        /// <summary>
        /// The themed panel or banner. True = drawn. False = theming is off or just failed; PanelSettings.PlainPanel is
        /// then set, and the plain panel takes over from the next frame (Shift+F8 tries the themed one again).
        /// </summary>
        private bool DrawThemed(CoopHub hub, bool layout, float screenWidth)
        {
            try
            {
                if (_panel == null) _panel = new HostPanel(LogRaw) { ManualText = _manualAddress };
                if (!_panel.Ready())
                {
                    PanelSettings.PlainPanel = true;
                    if (layout) { _framePlain = true; return false; } // nothing drawn yet: the plain panel can start right away
                    _frameSkip = true;
                    return false;
                }
                if (layout && _nextFontAsked)
                {
                    _nextFontAsked = false;
                    _panel.NextFont();
                }
                float corner = PanelTokens.CornerBottom(screenWidth * Screen.height / Mathf.Max(1, Screen.width), hub != null && hub.InFight); // the bottom right corner fills upwards from here
                if (_showPanel) _panel.Draw(_frame, PanelActions());
                else if (hub != null)
                {
                    corner = _panel.DrawBanner(_frame.Hub, new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width)), hub.InFight);
                    _ping.Draw(_panel.Theme, screenWidth, corner, hub.InFight);
                    corner -= PingLine.Height;
                }
                var picks = hub == null ? null : hub.RegionPicks();
                if (picks != null && picks.Count > 0)
                {
                    float unit = screenWidth / Mathf.Max(1, Screen.width);
                    var tops = new Dictionary<int, Vector2>();
                    List<Rect> tips = Adapter.GameMarks.Tooltips();
                    foreach (var kv in Adapter.Journey.GameJourneyApi.RegionCardTops())
                    {
                        Vector2 top = kv.Value * unit; // the name tags hang below the card's top: never over a game tooltip
                        if (!Touches(tips, new Rect(top.x - 180f, top.y, 360f, 200f), unit)) tops[kv.Key] = top;
                    }
                    _panel.DrawPicks(picks, tops, seat => hub.Session.NameOf(seat));
                }
                if (hub != null && Event.current != null && Event.current.type == EventType.Repaint) DrawRooms(hub, screenWidth, corner);
                if (hub != null && Event.current != null && Event.current.type == EventType.Repaint)
                {
                    // Player highlights never cover the game's tooltips. IMGUI always draws over the game's canvases, so
                    // no sorting order can put them underneath: a highlight that would touch an open tooltip is left out
                    // until the tooltip closes (the others stay).
                    List<Rect> tips = null;
                    foreach (var mark in hub.Pointers.All())
                    {
                        // The host sees their own mouse: their highlight only joins in when someone else points at the same thing.
                        Rect spot;
                        // A tap on Player 1's phone is drawn like anyone's (it used to be left out because seat 1 is also the PC).
                        if (mark.Value.Count == 1 && mark.Value[0] == Session.HostSeat && hub.HostMarkIsMouse || !Adapter.GameMarks.TryFind(mark.Key, out spot)) continue;
                        if (tips == null) tips = Adapter.GameMarks.Tooltips();
                        float k = screenWidth / Mathf.Max(1, Screen.width);
                        var at = new Rect(spot.x * k, spot.y * k, spot.width * k, spot.height * k);
                        if (Touches(tips, PanelHighlight.Bounds(at, mark.Value.Count), k)) continue;
                        _panel.DrawPointers(at, mark.Value);
                    }
                    if (!_showPanel)
                    {
                        float k = screenWidth / Mathf.Max(1, Screen.width);
                        _bubbles.Draw(_panel.Theme, new Vector2(screenWidth, Screen.height * k), id =>
                        {
                            Rect spot;
                            return Adapter.GameMarks.TryHero(id, out spot) ? new Rect(spot.x * k, spot.y * k, spot.width * k, spot.height * k) : (Rect?)null;
                        }, r => Touches(Adapter.GameMarks.Tooltips(), r, k));
                    }
                    if (!_showPanel && CtrlHeld()) _panel.DrawLegend(new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width)), 150f);
                }
                bool rolling = hub != null && hub.RollingDice() != null;
                Rect shelf = default(Rect);
                bool shop = _frame.Cart != null && Adapter.GameMarks.TryShelf(out shelf); // only searches while a shop is open
                float px = screenWidth / Mathf.Max(1, Screen.width);
                _panel.DrawCart(_cartPlate, _showPanel || rolling || hub == null ? null : _frame, shop ? new Rect(shelf.x * px, shelf.y * px, shelf.width * px, shelf.height * px) : (Rect?)null, PanelActions(), RoomIcon, new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width)));
                _panel.DrawDrop(_dropPlate, _showPanel || rolling || hub == null ? null : _frame, _cartPlate.Pressable, PanelActions(), RoomIcon, new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width)));
                DrawDice(hub, screenWidth);
                return true;
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e)
            {
                PanelSettings.PlainPanel = true;
                _frameSkip = true;
                GUI.color = Color.white;
                GUI.backgroundColor = Color.white;
                GUI.contentColor = Color.white;
                LogRaw(PanelPrefix + "themed panel failed (" + e.GetType().Name + " " + e.Message + "); the plain panel is used from now on. Shift+F8 tries the themed panel again");
                return false;
            }
        }

        /// <summary>True when <paramref name="mine"/> (panel units) overlaps one of the game's tooltips (pixels; <paramref name="k"/> = panel units per pixel), with a small margin.</summary>
        private static bool Touches(List<Rect> tips, Rect mine, float k)
        {
            if (tips == null) return false;
            foreach (Rect r in tips)
                if (new Rect(r.x * k - 6f, r.y * k - 6f, r.width * k + 12f, r.height * k + 12f).Overlaps(mine)) return true;
            return false;
        }

        /// <summary>The host holds Ctrl (the game's own key for explaining its icons), with the game window in front.</summary>
        private static bool s_ctrlDead;

        private static bool CtrlHeld()
        {
            if (s_ctrlDead) return false;
            try { return Application.isFocused && NewInputCtrl(); }
            catch (Exception) { s_ctrlDead = true; return false; } // no new input system: no legend, nothing else lost
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NewInputCtrl()
        {
            var keys = UnityEngine.InputSystem.Keyboard.current;
            return keys != null && (keys.leftCtrlKey.isPressed || keys.rightCtrlKey.isPressed);
        }

        private bool _hostHome;     // the host asked for the same-Wi-Fi link although remote play has one (relay first: no local-network prompt)
        private bool _plainHostQr;  // the plain panel shows the host code

        /// <summary>
        /// The host code (Coop/Hub/HostClaim.cs) for this frame. It lives only while the panel shows it: closed panel,
        /// another tab or Back, and it dies here. True = the code's link is the one to draw.
        /// </summary>
        private bool HostQrFrame(CoopHub hub, HostPanelModel f)
        {
            f.HostOnPhone = hub != null && hub.HostOnPhone;
            bool showing = _showPanel && hub != null && (PanelSettings.PlainPanel ? _plainHostQr : _panel != null && _panel.HostQrShowing);
            if (hub == null) { f.HostQrLink = null; f.HostQrPlan = null; f.HostQrState = HostQrState.Off; f.HostQrLeftMs = 0; return false; }
            if (!showing && hub.HostClaimIssued) hub.EndHostClaim();
            if (!_showPanel) _plainHostQr = false;
            // Relay first while remote play is on: its https page needs no "local network" permission on the phone (2026-12-11).
            f.HostQrPlan = HostFlow.Room(_home ? f.Url : null, !_home, f.RemoteUrl, _hostHome);
            f.HostQrLeftMs = hub.HostClaimLeftMs;
            f.HostQrLink = HostFlow.HostLink(f.HostQrPlan.Link, hub.HostClaimCode);
            f.HostQrState = HostFlow.HostQr(hub.HostClaimIssued, f.HostQrLeftMs, hub.HostClaimWaiting, hub.HostClaimUsed, f.HostOnPhone);
            return showing && f.HostQrLink != null;
        }

        private readonly Dictionary<string, Texture2D> _roomIcons = new Dictionary<string, Texture2D>();

        /// <summary>The "split screen": a guest's shop as a card. When the same thing is open on the PC, the coloured ring on it says it all and the card goes.</summary>
        private void DrawRooms(CoopHub hub, float screenWidth, float corner)
        {
            int cards = 0, lines = 0;
            string count = hub.Camp == null ? null : hub.Camp.AltarWaiting;
            if (count != null)
            {
                Rect button;
                float k = screenWidth / Mathf.Max(1, Screen.width);
                bool beside = Adapter.GameMarks.TryAltarEmbark(out button);
                if (!beside) lines++; // inside an area the button is gone: the count is the first thin line at the top
                _panel.DrawCount(count, beside ? new Rect(button.x * k, button.y * k, button.width * k, button.height * k) : default(Rect), new Vector2(screenWidth, Screen.height * k));
            }
            foreach (var room in hub.Pointers.Rooms)
            {
                if (room.Key == Session.HostSeat && !hub.HostOnPhone) continue;
                string at = hub.Pointers.At(room.Key), name = null, detail = null, icon = null;
                Rect spot;
                if (at != null && Adapter.GameMarks.TryFind(at, out spot)) continue;
                if (at != null && !(hub.Inn != null && hub.Inn.Describe(at, out name, out detail, out icon)) && hub.Camp != null) hub.Camp.Describe(at, out name, out detail, out icon);
                Texture2D tex = RoomIcon(icon);
                bool small = name == null || room.Value == "Altar of Hope"; // the Altar fills the whole screen: no card over it
                _panel.DrawRoom(small ? lines++ : cards++, small, room.Key, hub.Session.NameOf(room.Key) + ": " + room.Value, name, detail, tex, new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width)), corner);
            }
        }

        private DiceOverlay _dice;
        private bool _diceDead;

        private void LoadDice()
        {
            if (_dice != null || _diceDead) return;
            try { _dice = new DiceOverlay(); }
            catch (Exception e)
            {
                _diceDead = true;
                Log("dice pictures could not be read; rolls show on the phones only: " + e.GetType().Name + " " + e.Message);
            }
        }

        /// <summary>A problem here only costs the Shared Screen dice, never the panel or the vote.</summary>
        private void DrawDice(CoopHub hub, float screenWidth)
        {
            if (hub == null || _dice == null || _diceDead) return;
            try
            {
                if (_panel.DrawDice(_dice, hub.RollingDice(), _clock.NowMs, new Vector2(screenWidth, screenWidth * Screen.height / Mathf.Max(1, Screen.width))))
                    _uiActions.Add(() => hub.RollDice(Session.HostSeat, null));
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e)
            {
                _diceDead = true;
                Log("drawing the dice failed; rolls show on the phones only: " + e.GetType().Name + " " + e.Message);
            }
        }

        private readonly CartOverlay _cartPlate = new CartOverlay();
        private readonly DropOverlay _dropPlate = new DropOverlay();

        /// <summary>The cart and the "Drop from bag" vote above it, as one area.</summary>
        private Rect? Plates()
        {
            Rect? a = _cartPlate.Pressable, b = _dropPlate.Pressable;
            if (!a.HasValue || !b.HasValue) return a ?? b;
            return Rect.MinMaxRect(Mathf.Min(a.Value.x, b.Value.x), Mathf.Min(a.Value.y, b.Value.y), Mathf.Max(a.Value.xMax, b.Value.xMax), Mathf.Max(a.Value.yMax, b.Value.yMax));
        }

        /// <summary>A press on the drop vote, for whoever holds the mouse.</summary>
        private void Drop(Func<DropFeed, int, string> act)
        {
            var hub = _hub;
            if (hub == null || hub.Dropping == null) return;
            int seat = hub.Pc == null ? Session.HostSeat : hub.Pc.Clicker(_clock.NowMs);
            _uiActions.Add(() => { string problem = act(hub.Dropping, seat); if (problem != null) Flash(problem); });
        }

        /// <summary>A press on the cart counts for whoever holds the mouse: a guest can drive it from a phone.</summary>
        private void Cart(Func<InnFeed, int, string> act)
        {
            var hub = _hub;
            if (hub == null || hub.Inn == null) return;
            int seat = hub.Pc == null ? Session.HostSeat : hub.Pc.Clicker(_clock.NowMs);
            _uiActions.Add(() => { string problem = act(hub.Inn, seat); if (problem != null) Flash(problem); });
        }

        private Texture2D RoomIcon(string icon)
        {
            Texture2D tex = null;
            byte[] png;
            if (icon != null && !_roomIcons.TryGetValue(icon, out tex) && _icons.TryGet(icon, out png))
            {
                if (_roomIcons.Count > 80) { foreach (Texture2D old in _roomIcons.Values) Destroy(old); _roomIcons.Clear(); }
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                ImageConversion.LoadImage(tex, png, true);
                _roomIcons[icon] = tex;
            }
            return tex;
        }

        /// <summary>The panel's buttons. Each only queues; the work runs in Update.</summary>
        private HostPanelActions PanelActions()
        {
            if (_actions != null) return _actions;
            _actions = new HostPanelActions
            {
                Update = c => _uiActions.Add(() => RunUpdateChoice(c)),
                SetCheckUpdates = on => UpdateAction(u => u.SetCheckOn(on)),
                OpenSupport = () => _uiActions.Add(() => { try { Application.OpenURL("https://ko-fi.com/ashmatonia"); } catch (Exception e) { Debug.Log("support link did not open: " + e.Message); } }),
                Copy = text => _uiActions.Add(() => CopyToClipboard(text)),
                NextAddress = () => _uiActions.Add(NextAddress),
                Accept = id => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub == null) return;
                    var j = hub.ApprovePending(id);
                    if (j.Code != JoinCode.Seated) Flash(j.Message);
                }),
                ClaimHost = id => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub == null) return;
                    var j = hub.ClaimHost(id);
                    if (j.Code != JoinCode.Seated) Flash(j.Message);
                }),
                Refuse = id => _uiActions.Add(() => { var hub = _hub; if (hub != null) hub.RejectPending(id); }),
                HostQrStart = () => _uiActions.Add(() => { var hub = _hub; if (hub != null) hub.IssueHostClaim(); }),
                HostQrEnd = () => _uiActions.Add(() => { var hub = _hub; if (hub != null) hub.EndHostClaim(); }),
                HostQrSwap = () => _uiActions.Add(() => _hostHome = !_hostHome),
                ReadyYes = id => _uiActions.Add(() => { var hub = _hub; if (hub != null && hub.IsReadyCheck(id)) hub.ReadyAsHost(); }),
                ReadyNo = id => _uiActions.Add(() => { var hub = _hub; if (hub != null && hub.IsReadyCheck(id)) hub.DeclineAsHost(); }),
                SetTakeover = (seat, on) => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub == null) return;
                    var r = hub.SetTakeover(seat, on);
                    if (!r.Ok) Flash(r.Message);
                }),
                CycleOwner = heroId => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub == null) return;
                    var r = hub.CycleOwner(heroId);
                    if (!r.Ok) Flash(r.Message);
                }),
                CycleSlot = slot => _uiActions.Add(() => { var hub = _hub; if (hub != null && hub.Camp != null) hub.Camp.CycleSlot(slot); }),
                CartVote = stamp => Cart((inn, seat) => inn.Vote(seat, stamp)),
                CartWait = () => Cart((inn, seat) => { inn.KeepShopping(seat); return null; }),
                DropVote = stamp => Drop((d, seat) => d.Vote(seat, stamp)),
                DropWait = () => Drop((d, seat) => d.Keep(seat)),
                CartTake = id => Cart((inn, seat) => inn.Take(id)),
                SetGuestsDrive = on => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub != null && hub.Pc != null) hub.Pc.GuestsMay = on;
                    if (_cfgDrive != null) _cfgDrive.Value = on;
                }),
                SetGuestsSpend = on => _uiActions.Add(() =>
                {
                    var hub = _hub;
                    if (hub != null && hub.Camp != null) hub.Camp.GuestsMaySpend = on;
                    if (_cfgSpend != null) _cfgSpend.Value = on;
                }),
                SetGuard = on => _uiActions.Add(() => { var hub = _hub; if (hub != null) hub.GuardEnabled = on; if (_cfgWait != null) _cfgWait.Value = on; }),
                SetManageGuard = on => _uiActions.Add(() => SetManageGuard(on)),
                SetShield = on => _uiActions.Add(() => { NativeInputGuard.ShieldEnabled = on; if (_cfgShield != null) _cfgShield.Value = on; }),
                ShowQr = which => _uiActions.Add(() => _qrPick = which),
                RemoteStart = () => _uiActions.Add(() => { RememberAuto(true); StartRemote(); }),
                RemoteStop = () => _uiActions.Add(() => { RememberAuto(false); StopRemote(); }),
                RemoteNewLink = () => _uiActions.Add(NewLink),
                RemoteTypedCode = () => _uiActions.Add(NewTypedCode), // typed codes
                RemoteStepShown = n => _uiActions.Add(() => StepShownRoute(n)),
                RemoteToggleRoute = r => _uiActions.Add(() => ToggleRoute(r)),
                RemoteSetAddress = text => _uiActions.Add(() => SetManualAddress(text)),
                RemoteUseManual = text => _uiActions.Add(() => { RememberAuto(true); UseManualAddress(text); }), // remembered like the other ways
                RemoteApplyAddress = text => _uiActions.Add(() => ApplyManualAddress(text)),
                Remove = seat => _uiActions.Add(() => Remove(seat)),
                OpenShare = () => _uiActions.Add(OpenScreenShare),
                StopShare = () => _uiActions.Add(StopScreenShare),
                SetShareQuality = q => _uiActions.Add(() => { var h = _hub; if (h != null && !h.SetShareQuality(q)) Flash("The screen share is not running."); }),
                RemoveViewer = id => _uiActions.Add(() => { var h = _hub; if (h != null) h.RemoveViewer(id); }),
                Run = work => { if (work != null) _uiActions.Add(work); }
            };
            return _actions;
        }

        /// <summary>Unity's own display mode: a property read, cheap enough for every panel frame. Never throws.</summary>
        private static bool ExclusiveFullScreen()
        {
            try { return Screen.fullScreen && Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen; }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The host pressed Share My Screen or Restart (docs/screen-share.md). The mod's own Edge/Chrome window opens
        /// off screen, without taking the keyboard from the game, and shares the game window at once, without the browser's
        /// share box (<see cref="ShareBrowser"/>). Only ever the game: there is no other way to start a share any more
        /// (2026-12-11). Without the game window's handle, a usable title, or Edge/Chrome, nothing opens and F8
        /// says why. The address carries the share key in its #s= part, so it is never logged.
        /// </summary>
        private void OpenScreenShare()
        {
            _shareRetried = false;
            StartShareAttempt();
        }

        /// <summary>
        /// One try. Chromium picks the window by a loose title match, so the game window gets a unique title first
        /// (<see cref="ShareTitleLock"/>) and that exact title goes to the browser; <see cref="PumpShareTitle"/> puts the
        /// original back. If the title cannot be changed, nothing opens and F8 says so (never the browser's picker).
        /// </summary>
        private void StartShareAttempt()
        {
            var hub = _hub;
            var server = _server;
            if (hub == null || server == null) return;
            hub.ClearShareProblem();
            if (ExclusiveFullScreen()) Log("screen share: the game is in exclusive full screen; the share may show black (hint shown on the panel)");
            long handle;
            string title, why;
            if (!ShareBrowser.TryGameWindow(out handle, out title))
            {
                Log("screen share: the game window was not found; nothing opened");
                Flash("Screen share could not find the game window. Click the game once, then press Share My Screen again.");
                return;
            }
            hub.GameWindowId = "window:" + handle + ":0";
            if (_shareBrowser == null) _shareBrowser = new ShareBrowser(Log);
            if (_shareTitle == null) _shareTitle = new ShareTitleLock(new ShareBrowser.Win32Titles());
            _shareBrowser.Close();
            string unique = _shareTitle.Lock(handle, DateTime.UtcNow);
            if (unique == null)
            {
                Log("screen share: the game window's title could not be changed for the share; nothing opened");
                Flash("Screen share could not mark the game window, so nothing is shared. Press Share My Screen again; if it keeps happening, use Discord or a call for now.");
                return;
            }
            string profile = System.IO.Path.Combine(BepInEx.Paths.CachePath, "DD2CouchCoopPlus-share-browser");
            bool opened = false;
            try
            {
                opened = _shareBrowser.Open(hub.BuildShareUrl(server.Port) + "&auto=1", profile, unique, new IntPtr(handle), out why);
            }
            finally
            {
                if (!opened) _shareTitle.Restore();
            }
            if (opened)
            {
                Flash(ExclusiveFullScreen() ? CoopHub.ExclusiveFullScreenHint : "Screen share starting. Its window stays off screen: everything is on this panel.");
                return;
            }
            Log("screen share: the share window could not start (" + why + ")");
            Flash("Screen share could not start: " + why + ". Nothing is shared.");
        }

        /// <summary>
        /// Every frame while the share window exists: the game window's own title comes back once the capture is confirmed,
        /// refused, the window closed, or after <see cref="ShareTitleLock.MaxSeconds"/>. A capture of another window gets
        /// one automatic retry with a fresh title; then F8 says to close the look-alike windows.
        /// </summary>
        private void PumpShareTitle(CoopHub hub, ShareBrowser share)
        {
            var lk = _shareTitle;
            string problem = hub.ShareProblem;
            if (lk != null && lk.Active)
            {
                string why = hub.ShareState.On ? "capture confirmed" : problem != null ? "share refused or failed" : !share.Running ? "share window closed"
                           : lk.RestoreIfStale(DateTime.UtcNow) ? "timed out" : null;
                if (why != null) { lk.Restore(); Log("game window title restored (" + why + ")"); }
            }
            if (problem != CoopHub.NotTheGame) return;
            string src = hub.RefusedSource;
            string seen = ShareBrowser.TitleOfSource(src);
            Log("screen share picked another window: " + (seen != null ? "\"" + Clip(seen, 80) + "\"" : "title unknown") + " (" + (src ?? "no id") + ")");
            if (!_shareRetried)
            {
                _shareRetried = true;
                Log("screen share: trying once more with a fresh game window title");
                StartShareAttempt();
                return;
            }
            share.Close();
            hub.SetShareProblem(CoopHub.PickedOther);
            Flash(CoopHub.PickedOther);
        }

        private static string Clip(string s, int max)
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in s) { if (b.Length >= max) break; b.Append(c < ' ' ? ' ' : c); }
            return b.ToString();
        }

        /// <summary>Stop Screen Share: the share page stops, every watch ends, and the mod's own share window closes.</summary>
        private void StopScreenShare()
        {
            if (_hub != null) _hub.StopShare();             // the share page stops, every watch ends at once
            if (_shareBrowser != null) _shareBrowser.Close();
            if (_shareTitle != null && _shareTitle.Active) { _shareTitle.Restore(); Log("game window title restored (stopped)"); }
            Flash("Screen share stopped.");
        }

        private void SetManageGuard(bool on)
        {
            NativeInputGuard.ManagementGuardEnabled = on;
            if (_cfgOwn != null) _cfgOwn.Value = on;
            Log("\"Only change my own heroes\" switched " + (on ? "on" : "off"));
        }

        /// <summary>
        /// Removes a player, the same as Remove on the host's phone: the device is closed and forgotten, the seat is freed,
        /// its heroes go to the host, and group votes stop waiting for it. The player can join again as a new player.
        /// </summary>
        private void Remove(int seat)
        {
            var hub = _hub;
            if (hub != null && !hub.KickSeat(seat, forget: true)) Flash("That player could not be removed.");
        }

        private void NextAddress()
        {
            _homeList.Next();
        }

        /// <summary>Puts the full text on the system clipboard and shows "Copied" on its button for two seconds.</summary>
        private void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                GUIUtility.systemCopyBuffer = text;
                if (GUIUtility.systemCopyBuffer != text)
                {
                    Flash(HostFlow.CopyFailed(HostFlow.CopyWhat(text), null));
                    LogRaw(PanelPrefix + "copy failed: the clipboard did not keep the text");
                    return;
                }
                _copied = text;
                _copiedUntilMs = (_clock == null ? 0 : _clock.NowMs) + PanelTokens.CopiedMs;
                LogRaw(PanelPrefix + "copied to the clipboard"); // the link itself (with its key) is never logged
            }
            catch (Exception e)
            {
                Flash(HostFlow.CopyFailed(HostFlow.CopyWhat(text), e.GetType().Name));
                LogRaw(PanelPrefix + "copy failed: " + e.GetType().Name + " " + e.Message);
            }
        }
    }
}
