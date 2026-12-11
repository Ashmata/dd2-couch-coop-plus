using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The F8 panel's two tabs (docs/host-panel-flow.md).</summary>
    public enum PanelTab { Connect, Players }

    /// <summary>How the friends join: the host's answer on the Connect tab, remembered.</summary>
    public enum JoinWay { Room, Away }

    public enum StepKind { TurnOn, Scan, Pin, Invite, LetIn, Share, HostScan, HostConfirm }

    /// <summary>
    /// The HOST CONTROLLER QR (docs/host-panel-flow.md): Off = no code; Live = scannable; Waiting = a phone used it and
    /// waits for "Yes, That's Me"; Done = the phone is the host controller; Dead = ran out, or used and refused.
    /// </summary>
    public enum HostQrState { Off, Live, Waiting, Done, Dead }

    /// <summary>One numbered step of a guide: done ones collapse to a ticked line, the current one is open and highlighted.</summary>
    public sealed class GuideStep
    {
        public StepKind Kind;
        public string Title, DoneTitle;
        public bool Done, Current, Optional;
    }

    /// <summary>Which link the one code on screen is made from.</summary>
    public enum QrLink { Watch, Player, Home, Host }

    /// <summary>"Here in the room": the code, the steps beside it, or why there is none.</summary>
    public sealed class RoomPlan
    {
        public QrLink Qr;
        /// <summary>The link the code holds; null = no code (see <see cref="Problem"/>).</summary>
        public string Link;
        /// <summary>The PIN to type, spaced ("123 456"); null = no PIN needed.</summary>
        public string Pin;
        public readonly List<string> Steps = new List<string>();
        /// <summary>Why there is no code; null = there is one.</summary>
        public string Problem;
        /// <summary>The other code is possible: the words of the More options switch; null = none.</summary>
        public string Swap;
    }

    /// <summary>
    /// The guided F8 panel's choices, with no Unity types: which view shows, the room's code and steps, the invite text,
    /// the status lines. tests/Bridge/HostFlowTests.cs covers it; the wording here is what the host reads.
    /// </summary>
    public static class HostFlow
    {
        public const string InviteLead = "Join my Darkest Dungeon II co-op game (DD2 Couch Co-op+). Open this watch link on a computer or TV to see my game. To play, scan the player QR code on that page with your phone and enter the PIN. I accept you from my side.";

        public const string ScanTitle = "Scan this QR code with your phone's camera", PinTitle = "Type the PIN on the phone", LetInTitle = "Let them in at the top of this panel";
        public const string WayQuestion = "Choose the Co-op Mode";
        public const string LocalName = "Local (Couch Co-op)", OnlineName = "Online (Online Co-op)";
        public const string LocalAbout = "Everyone watches the Shared Screen (this PC's game). Each player scans a QR code with their phone and uses it as a controller. Phones join over this PC's Wi-Fi network, or through the relay while remote play is on.";
        public const string OnlineAbout = "Players are in another place. Remote play connects your game to the relay (play.ashmatonia.dev). You send each player the watch link and PIN: they watch your game through screen share and join as a player from that page.";
        public const string SwitchMode = "Switch Local / Online";
        /// <summary>
        /// Beside every same-Wi-Fi code (2026-12-11: Chrome asked on every guest phone). The remote play link is https through
        /// the relay and needs no such permission, which is why it is the code shown whenever remote play is on.
        /// </summary>
        public const string LocalNetworkTip = "Phones will ask to find devices on your local network: tap Allow.";

        /// <summary>The label above every QR code, so the two kinds are never confused (Ashmata, 2026-12-10).</summary>
        public static string QrTitle(QrLink which)
        {
            switch (which)
            {
                case QrLink.Watch: return "SCREEN SHARE QR (watch link)";
                case QrLink.Host: return "HOST CONTROLLER QR (your phone)";
                default: return "CONTROLLER QR (player link)";
            }
        }

        /// <summary>One line under the label: what opening that code does.</summary>
        public static string QrAbout(QrLink which)
        {
            switch (which)
            {
                case QrLink.Watch: return "Opens your screen share on a computer or TV. It is not a controller; the controller QR is on that page.";
                case QrLink.Host: return "Only for your own phone, never send it: it becomes your controller with your seat and heroes. Works once, for 2 minutes.";
                default: return "Turns the phone into a game controller for that player.";
            }
        }

        // ------------------------------------------------------------ your own phone as the host controller

        public const string HostQrButton = "Use My Phone as the Host Controller", HostQrTitle = "Your Phone as the Host Controller";
        public const string HostOnPhoneLine = "Your phone is the host controller", HostReplace = "Replace";
        public const string HiddenWhileSharing = "Hidden while you share your screen", ShowAnyway = "Show Anyway";
        public const string HostScanTitle = "Scan the host controller QR with your phone", HostConfirmTitle = "Press Yes, That's Me at the top of this panel";
        public const string ClaimYes = "Yes, That's Me";

        /// <summary>
        /// The HOST CONTROLLER QR's link: the room's link (the remote play link first, else same Wi-Fi; see <see cref="Room"/>
        /// with wantHome) plus the one-time code after the key, in the #fragment that no server sees. Null without a
        /// sealed link (#k=) or without a live code.
        /// </summary>
        public static string HostLink(string link, string code)
        {
            if (string.IsNullOrEmpty(link) || string.IsNullOrEmpty(code) || link.IndexOf("#k=", System.StringComparison.Ordinal) < 0) return null;
            return link + "&h=" + code;
        }

        /// <summary>Where the host code stands, from the hub's answers.</summary>
        public static HostQrState HostQr(bool issued, long leftMs, bool waiting, bool used, bool hostOnPhone)
        {
            if (waiting) return HostQrState.Waiting;
            if (!issued) return HostQrState.Off;
            if (leftMs > 0) return HostQrState.Live;
            return used && hostOnPhone ? HostQrState.Done : HostQrState.Dead;
        }

        /// <summary>Scan, then the one confirm on the PC. No PIN step: the code stands in for it.</summary>
        public static List<GuideStep> HostGuide(HostQrState state)
        {
            bool scanned = state == HostQrState.Waiting || state == HostQrState.Done;
            var g = new List<GuideStep>
            {
                new GuideStep { Kind = StepKind.HostScan, Title = HostScanTitle, DoneTitle = "Host controller QR scanned", Done = scanned },
                new GuideStep { Kind = StepKind.HostConfirm, Title = HostConfirmTitle, DoneTitle = "Your phone is the host controller", Done = state == HostQrState.Done },
            };
            return Mark(g);
        }

        /// <summary>
        /// The F8 panel is drawn inside the game window, so a screen share shows it to every watcher. While sharing, the
        /// host code is covered until the host presses Show Anyway (docs/host-panel-flow.md, "Screen share").
        /// </summary>
        public static bool CoverHostQr(ShareStatus share, bool showAnyway)
        {
            return share != null && share.On && !showAnyway;
        }

        /// <summary>"Works once, for 1:42 more."</summary>
        public static string HostLeft(long ms)
        {
            long s = (ms + 999) / 1000;
            return "Works once, for " + s / 60 + ":" + (s % 60).ToString("00") + " more.";
        }

        /// <summary>The confirm in "Needs You Now".</summary>
        public static string ClaimAsk(string device)
        {
            return "Your phone" + (string.IsNullOrEmpty(device) ? "" : " (" + device + ")") + " wants to be the host controller";
        }

        /// <summary>The host's own pick this opening wins; else Players &amp; Settings once someone is here, else Connect.</summary>
        public static PanelTab Pick(PanelTab? chosen, bool anyoneHere)
        {
            if (chosen.HasValue) return chosen.Value;
            return anyoneHere ? PanelTab.Players : PanelTab.Connect;
        }

        /// <summary>
        /// Here in the room. A phone waiting at the top has done the scan and the PIN; letting them in is what is left.
        /// With no code to show at all (no Wi-Fi link, internet play off) turning internet play on comes first.
        /// </summary>
        public static List<GuideStep> RoomGuide(RoomPlan plan, bool waiting)
        {
            var g = new List<GuideStep>();
            if (plan.Problem != null) g.Add(new GuideStep { Kind = StepKind.TurnOn, Title = "Turn on remote play (internet play)", DoneTitle = "Remote play is on" });
            g.Add(new GuideStep { Kind = StepKind.Scan, Title = ScanTitle, DoneTitle = "QR code scanned", Done = waiting });
            if (plan.Pin != null || plan.Problem != null) g.Add(new GuideStep { Kind = StepKind.Pin, Title = PinTitle, DoneTitle = "PIN typed", Done = waiting });
            g.Add(new GuideStep { Kind = StepKind.LetIn, Title = LetInTitle, DoneTitle = "Let in" });
            return Mark(g);
        }

        /// <summary>
        /// Online: remote play on, then screen share first (Ashmata, 2026-12-10: the watchers' first sight is the game),
        /// then the watch link and PIN sent, then them let in. Screen share can be skipped, which ticks it as skipped.
        /// </summary>
        public static List<GuideStep> AwayGuide(bool on, bool inviteSent, bool waiting, bool joined, bool sharing, bool shareSkipped = false)
        {
            var g = new List<GuideStep>
            {
                new GuideStep { Kind = StepKind.TurnOn, Title = "Turn on remote play (internet play)", DoneTitle = "Remote play is on", Done = on },
                new GuideStep { Kind = StepKind.Share, Title = "Start screen share of the game window", DoneTitle = sharing ? "Screen share is on" : "Screen share skipped", Done = sharing || shareSkipped },
                new GuideStep { Kind = StepKind.Invite, Title = "Send each player the watch link and PIN", DoneTitle = "Watch link and PIN sent", Done = on && (inviteSent || waiting || joined) },
                new GuideStep { Kind = StepKind.LetIn, Title = "Accept their join request at the top of this panel", DoneTitle = "Player accepted", Done = on && joined && !waiting },
            };
            return Mark(g);
        }

        /// <summary>The current step: the first one not done that is needed, else the first optional one not done.</summary>
        private static List<GuideStep> Mark(List<GuideStep> g)
        {
            GuideStep now = g.Find(x => !x.Done && !x.Optional) ?? g.Find(x => !x.Done);
            if (now != null) now.Current = true;
            return g;
        }

        /// <summary>A guest with a seat, or a watcher the host let in.</summary>
        public static bool AnyoneHere(PanelModel p, List<ViewerDetail> viewers)
        {
            if (p != null)
                foreach (PanelSeat s in p.Seats)
                    if (s != null && !s.IsHost) return true;
            if (viewers != null)
                foreach (ViewerDetail v in viewers)
                    if (v != null && v.Approved) return true;
            return false;
        }

        /// <summary>The link a code choice stands for (the watch link falls back to the join link).</summary>
        public static string LinkFor(QrLink which, string home, string player, string watch)
        {
            switch (which)
            {
                case QrLink.Home: return home;
                case QrLink.Player: return player;
                default: return watch ?? player;
            }
        }

        /// <summary>
        /// "Here in the room": while internet play has a link, its join link (it works whatever Wi-Fi the phone is on),
        /// unless the host asked for the same-Wi-Fi one; else the same-Wi-Fi link; else why not.
        /// </summary>
        public static RoomPlan Room(string home, bool homeOff, string player, string pin, bool wantHome)
        {
            var r = new RoomPlan();
            string spaced = RemotePanelPresenter.SpacedPin(pin != null ? pin.Replace(" ", "") : null);
            if (player != null && (!wantHome || home == null))
            {
                r.Qr = QrLink.Player;
                r.Link = player;
                r.Pin = spaced;
                if (home != null) r.Swap = "Show the Same-Wi-Fi Link Instead";
            }
            else if (home != null)
            {
                r.Qr = QrLink.Home;
                r.Link = home;
                r.Pin = player != null ? spaced : null; // while internet play is on, every new phone needs the PIN, at home too
                if (player != null) r.Swap = "Show the Remote Play Link Instead";
            }
            else
            {
                r.Problem = homeOff
                    ? "Same Wi-Fi joining is switched off in the settings file, so phones in the room join over remote play (internet play) too."
                    : "No Wi-Fi network found yet, so phones in the room join over remote play (internet play) instead.";
                return r;
            }
            r.Steps.Add(ScanTitle);
            if (r.Pin != null) r.Steps.Add(PinTitle);
            r.Steps.Add(LetInTitle);
            return r;
        }

        /// <summary>Ready to paste anywhere: one sentence, the link, the PIN.</summary>
        public static string InviteText(string link, string pin)
        {
            if (string.IsNullOrEmpty(link)) return null;
            string spaced = RemotePanelPresenter.SpacedPin(pin != null ? pin.Replace(" ", "") : null);
            if (spaced == null) return "Join my Darkest Dungeon II co-op game (DD2 Couch Co-op+). Open this watch link on a computer or TV to see my game; to play, scan the player QR code on that page with your phone.\n" + link;
            return InviteLead + "\n" + link + "\nPIN: " + spaced;
        }

        /// <summary>Under a name in "needs you now".</summary>
        public static string PinCheck(string pin)
        {
            return string.IsNullOrEmpty(pin) ? null : "They should have typed PIN " + pin;
        }

        /// <summary>The sound, in plain words, for the F8 panel's screen share block.</summary>
        public static string ShareSound(ShareStatus s)
        {
            if (s == null || !s.On) return null;
            if (!s.Audio) return "No sound: the game's sound did not come with the window. Press Restart.";
            return s.AppAudio ? "Game sound: on (the game's own sound only)." : "Sound: the whole PC (not wanted). Press Restart.";
        }

        /// <summary>One watcher: "Sam (internet): 1280×720 · 30 fps · 1.4 Mbit/s · H.264 · delay ≈ 80 ms", or how far they are.</summary>
        public static string ShareWatchText(ShareWatchLine w)
        {
            if (w == null) return null;
            string who = (string.IsNullOrEmpty(w.Name) ? "A guest" : w.Name) + (w.Remote ? " (internet)" : "");
            if (w.State == "failed") return who + ": could not connect (their network blocks direct video)";
            if (w.State != "connected") return who + ": connecting…";
            return who + ": " + (string.IsNullOrEmpty(w.Stat) ? "watching" : w.Stat);
        }

        /// <summary>"Sharing the game · 2 watching"; null while not sharing.</summary>
        public static string SharingLine(ShareStatus s)
        {
            if (s == null || !s.On) return null;
            return "Sharing the game" + (s.Watching > 0 ? " · " + s.Watching + " watching" : "");
        }

        /// <summary>The remote play status line and whether it is a problem; null while internet play is off.</summary>
        public static string InternetLine(RemotePanelModel r, out bool bad)
        {
            bad = false;
            if (r == null || !r.Available) return null;
            switch (r.State)
            {
                case RemotePanelState.On: return "Remote play is on (internet play)";
                case RemotePanelState.Working: return "Remote play is starting…";
                case RemotePanelState.Failed: bad = true; return "Remote play is not working";
                default: return null;
            }
        }

        /// <summary>Somewhere else, before remote play is on: what it is and what it connects to.</summary>
        public static string AwayOffText(string relayHost)
        {
            return relayHost == null
                ? "Remote play lets your friends join from anywhere over the internet. How it connects is under Players & Settings."
                : "Remote play lets your friends join from anywhere over the internet.\nWhile it is on, your game connects to the relay " + relayHost + ": a server that passes messages between your game and their phones.";
        }
    }
}
