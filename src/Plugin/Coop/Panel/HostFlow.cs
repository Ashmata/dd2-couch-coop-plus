using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The F8 panel's two tabs (docs/host-panel-flow.md).</summary>
    public enum PanelTab { Connect, Players }

    /// <summary>How the friends join: the host's answer on the Connect tab, remembered.</summary>
    public enum JoinWay { Room, Away }

    public enum StepKind { TurnOn, Scan, Invite, LetIn, Share }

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
        /// <summary>Stays open after it is done (the invite: its Copy button stays in view for the next player).</summary>
        public bool KeepOpen;
    }

    /// <summary>Which link the one code on screen is made from.</summary>
    public enum QrLink { Watch, Player, Home, Host }

    /// <summary>"Here in the room": the code, the steps beside it, or why there is none.</summary>
    public sealed class RoomPlan
    {
        public QrLink Qr;
        /// <summary>The link the code holds; null = no code (see <see cref="Problem"/>).</summary>
        public string Link;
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
        // Few words on purpose (2026-12-23: "super busy and more words than anyone is actually going to read"):
        // one thing to do per step, at most one short line under it. The rest is under More Options and in the manual.
        public const string InviteLead = "Join my Darkest Dungeon II co-op game! Open this link on a computer or TV to see it. To play, scan the controller QR code on that page with your phone or tablet, and I let you in.";

        public const string ScanTitle = "Friends scan this with their phones", LetInTitle = "Press Let Them In above";
        /// <summary>More Options, both guides: a new link key (the hub's RotateKey).</summary>
        public const string NewLinkAsk = "Make a new link? Every phone drops out now and needs the new link to come back.";
        public const string NewLink = "New Link", NewLinkAbout = "If the link got out. Old links and QR codes stop working at once and every phone drops out; with the new link your players are back in their seats without asking again.";
        public const string WayQuestion = "How Would You Like to Connect?";
        public const string LocalName = "LAN (Couch Co-op)", OnlineName = "WAN (Online Co-op)";
        public const string LocalAbout = "They scan a QR code with their phones.";
        public const string OnlineAbout = "You send them a link.";
        public const string SwitchMode = "Switch LAN / WAN";

        /// <summary>The settings file (BepInEx's own name for it: the plugin's id plus .cfg), as the host finds it from the game's folder.</summary>
        public const string SettingsFile = "BepInEx\\config\\ashmatonia.dd2couchcoopplus.cfg";
        /// <summary>Where the phone must be for a same-Wi-Fi link: one wording everywhere.</summary>
        public const string SameNetwork = "the same Wi-Fi (home network) as this PC";
        /// <summary>Beside "Page will not open?": the PC's own firewall is the usual cause (Setup's rule is for private networks only).</summary>
        public const string FirewallTip = "On this PC, Windows Firewall must allow Darkest Dungeon II (choose Allow if Windows asks).";
        public const string NoHomeNetwork = "No home network found yet: connect this PC to Wi-Fi or a network cable. This panel looks again every few seconds.";
        public const string HomeOffLine = "Switched off: phones join through remote play only. To switch it back on, set \"Same Wi-Fi\" to true in " + SettingsFile + " and restart the game.";

        public const string NoLinkYet = "Remote play is on, but there is no link yet.";
        /// <summary>Under Turn On Remote Play: it is remembered (settings file, "Start with the game").</summary>
        public const string StaysOn = "Stays on until you press Stop, and starts again with the game.";
        public const string ModName = "DD2 Couch Co-op+";
        /// <summary>Under the version on the main menu: where to begin.</summary>
        public const string MenuHint = "Press F8 to play together";

        /// <summary>"DD2 Couch Co-op+ 1.0.1": the one wording for the version, on the main menu and under About in F8.</summary>
        public static string VersionLine(string version)
        {
            return string.IsNullOrEmpty(version) ? ModName : ModName + " " + version;
        }

        // ------------------------------------------------------------ before the mod is running

        public const string GettingReady = "Getting ready…";
        public const string PageMissing = "The mod could not start: its controller page is missing from the plugin file. Run the mod's Setup again.";

        /// <summary>The reason a failed start is shown with: a network port problem in plain words, else the system's own message.</summary>
        public static string StartProblem(bool portTrouble, string message)
        {
            if (portTrouble) return "its network ports are already in use (often by another copy of the game) or blocked";
            string m = (message ?? "").Trim().TrimEnd('.', '!', ' ');
            return m.Length == 0 ? "an unexpected problem (see BepInEx\\LogOutput.log)" : m;
        }

        /// <summary>What F8 shows for good when the mod could not start: the reason and the next step.</summary>
        public static string StartFailed(string reason)
        {
            return "The mod could not start: " + reason + ". Close other copies of the game and restart it.";
        }

        /// <summary>
        /// Beside every same-Wi-Fi code (2026-12-11: Chrome asked on every guest phone). The remote play link is https through
        /// the relay and needs no such permission, which is why it is the code shown whenever remote play is on.
        /// </summary>
        public const string LocalNetworkTip = "Use this PC's Wi-Fi. If the phone asks about your local network, tap Allow.";

        /// <summary>The label above every QR code, so the two kinds are never confused (2026-12-10).</summary>
        public static string QrTitle(QrLink which)
        {
            switch (which)
            {
                case QrLink.Watch: return "SCREEN ONLY, NOT A CONTROLLER";
                case QrLink.Host: return "HOST ONLY";
                default: return "CONTROLLER";
            }
        }

        /// <summary>One line under the label: what opening that code does.</summary>
        public static string QrAbout(QrLink which)
        {
            switch (which)
            {
                case QrLink.Watch: return "For watching on a tablet.";
                case QrLink.Host: return "Only for you: never send it.";
                default: return "For a phone or tablet.";
            }
        }

        // ------------------------------------------------------------ your own phone as the host controller

        public const string HostQrButton = "Connect Your Phone";
        public const string HostLater = "Later";
        public const string HostScan = "Scan this with your phone or tablet", HostConfirm = "Now press Yes, That's Me above";
        public const string HostOnPhoneLine = "Your phone is connected", HostReplace = "Replace";
        public const string HiddenWhileSharing = "Hidden while you share your screen", ShowAnyway = "Show Anyway";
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

        /// <summary>
        /// F8 opens on the host's own code (2026-12-23: the host needs a mobile device): until a phone has been
        /// the host's once this session, the host pressed Later, or the way the friends join was chosen already.
        /// </summary>
        public static bool AskForPhone(PanelTab tab, bool wayChosen, bool phoneSeen, bool later)
        {
            return tab == PanelTab.Connect && !wayChosen && !phoneSeen && !later;
        }

        /// <summary>The phone page is finished: its code was used, or the first phone came in another way ("This is my own phone").</summary>
        public static bool PhoneDone(HostQrState state, bool hostOnPhone, bool replacing)
        {
            return state == HostQrState.Done || hostOnPhone && !replacing;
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
            return "Works once, for " + s / 60 + ":" + (s % 60).ToString("00");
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
        /// Here in the room. A phone waiting at the top has done the scan; letting them in is what is left.
        /// With no code to show at all (no Wi-Fi link, internet play off) turning internet play on comes first.
        /// </summary>
        public static List<GuideStep> RoomGuide(RoomPlan plan, bool waiting)
        {
            var g = new List<GuideStep>();
            if (plan.Problem != null) g.Add(new GuideStep { Kind = StepKind.TurnOn, Title = "Turn on remote play", DoneTitle = "Remote play is on" });
            g.Add(new GuideStep { Kind = StepKind.Scan, Title = ScanTitle, DoneTitle = "QR code scanned", Done = waiting });
            g.Add(new GuideStep { Kind = StepKind.LetIn, Title = LetInTitle, DoneTitle = "Player let in" });
            return Mark(g);
        }

        /// <summary>
        /// Online: remote play on, then screen share first (2026-12-10: the watchers' first sight is the game),
        /// then the invite (the watch link) copied, then them let in. Screen share can be skipped, which ticks it as skipped.
        /// </summary>
        public static List<GuideStep> AwayGuide(bool on, bool inviteSent, bool waiting, bool joined, bool sharing, bool shareSkipped = false)
        {
            var g = new List<GuideStep>
            {
                new GuideStep { Kind = StepKind.TurnOn, Title = "Turn on remote play", DoneTitle = "Remote play is on", Done = on },
                new GuideStep { Kind = StepKind.Share, Title = "Share your screen", DoneTitle = sharing ? "Screen share is on" : "Screen share skipped", Done = sharing || shareSkipped },
                new GuideStep { Kind = StepKind.Invite, Title = "Send your friends the link", DoneTitle = "Invite copied", Done = on && (inviteSent || waiting || joined), KeepOpen = on },
                new GuideStep { Kind = StepKind.LetIn, Title = LetInTitle, DoneTitle = "Player let in", Done = on && joined && !waiting },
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
        public static RoomPlan Room(string home, bool homeOff, string player, bool wantHome)
        {
            var r = new RoomPlan();
            if (player != null && (!wantHome || home == null))
            {
                r.Qr = QrLink.Player;
                r.Link = player;
                if (home != null) r.Swap = "Show the Same-Wi-Fi Link Instead";
            }
            else if (home != null)
            {
                r.Qr = QrLink.Home;
                r.Link = home;
                if (player != null) r.Swap = "Show the Remote Play Link Instead";
            }
            else
            {
                r.Problem = homeOff
                    ? "Same Wi-Fi is switched off in the settings file (" + SettingsFile + "), so phones join over remote play."
                    : "No Wi-Fi network found yet, so phones join over remote play.";
                return r;
            }
            r.Steps.Add(ScanTitle);
            r.Steps.Add(LetInTitle);
            return r;
        }

        /// <summary>Ready to paste anywhere: what to do with it, then the link.</summary>
        public static string InviteText(string link)
        {
            return string.IsNullOrEmpty(link) ? null : InviteLead + "\n" + link;
        }

        /// <summary>
        /// The Online guide's "Invite copied" tick: only for an invite that really reached the clipboard, and only while
        /// it is still the invite (New Link makes a new invite, which has not been copied yet).
        /// </summary>
        public static bool InviteCopied(string copiedInvite, string inviteNow)
        {
            return !string.IsNullOrEmpty(copiedInvite) && copiedInvite == inviteNow;
        }

        /// <summary>What a failed copy says: the thing that was being copied, not always "the link".</summary>
        public static string CopyFailed(string what, string errorName)
        {
            return "Could not copy " + (string.IsNullOrEmpty(what) ? "that" : what) + " to the clipboard" + (string.IsNullOrEmpty(errorName) ? "" : " (" + errorName + ")") + ". Try again.";
        }

        /// <summary>What is being copied, for the message when a copy fails: the invite is known by its opening words.</summary>
        public static string CopyWhat(string text)
        {
            if (text != null && text.StartsWith("Join my Darkest Dungeon II", System.StringComparison.Ordinal)) return "the invite";
            return text != null && text.IndexOf("://", System.StringComparison.Ordinal) >= 0 ? "the link" : "the text";
        }

        /// <summary>
        /// How long a red message at the bottom of F8 stays: <paramref name="baseMs"/> for a short one, more for a long
        /// one (about 60 ms a letter, a slow reader's pace), never over 20 seconds.
        /// </summary>
        public static long FlashMs(string message, long baseMs)
        {
            long byLength = message == null ? 0 : message.Length * 60L + 2000L;
            return System.Math.Min(20000L, System.Math.Max(baseMs, byLength));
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

        public const string RelayDownLine = "Remote play: the relay is not answering";
        /// <summary>Under a code or link that goes through the relay while the game has lost its line to it.</summary>
        public const string RelayDownCode = "The relay is not answering right now, so this will not open. It is trying again by itself.";
        /// <summary>Under every same-Wi-Fi code: the way out when the phone cannot reach this PC (a firewall, a guest Wi-Fi, a VPN).</summary>
        public const string CannotOpen = "Phone cannot open it? Turn On Remote Play";

        /// <summary>The remote play status line and whether it is a problem; null while internet play is off.</summary>
        public static string InternetLine(RemotePanelModel r, out bool bad)
        {
            bad = false;
            if (r == null || !r.Available) return null;
            switch (r.State)
            {
                case RemotePanelState.On:
                    if (r.LinkDown) { bad = true; return RelayDownLine; }
                    return "Remote play is on (internet play)";
                case RemotePanelState.Working: return "Remote play is starting…";
                case RemotePanelState.Failed: bad = true; return "Remote play is not working";
                default: return null;
            }
        }

        /// <summary>Somewhere else, before remote play is on: what it is and what it connects to.</summary>
        public static string AwayOffText(string relayHost)
        {
            return relayHost == null
                ? "Friends join over the internet."
                : "Friends join over the internet. The relay " + relayHost + " (a server) passes messages between your game and their phones.";
        }
    }
}
