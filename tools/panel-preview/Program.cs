using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Coop.Update;
using UnityEngine;
using Route = Dd2CouchCoopPlus.Plugin.Remote.RemoteRoute;

namespace PanelPreview
{
    /// <summary>
    /// The F8 panel in each of its states, as PNG files. Made-up players and link.
    /// Usage: PanelPreview [output folder] [folder with the game's fonts, else Georgia] [logo png]
    /// Prints every text that does not fit its place; the exit code is 1 if there is one.
    /// </summary>
    internal static class Program
    {
        private const string Home = "http://192.168.1.23:26953/#k=SAMPLE-SAMPLE-SAMPLE", Far = "https://play.ashmatonia.dev/g/samplesampleroom/#k=SAMPLE-SAMPLE-SAMPLE";
        private static string _dir;
        private static Texture2D _mark;

        [STAThread]
        private static int Main(string[] args)
        {
            _dir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "dd2-panel-preview");
            Directory.CreateDirectory(_dir);
            AddFont(args.Length > 1 ? args[1] : null, "NDDunkelD-Bold");
            AddFont(args.Length > 1 ? args[1] : null, "AlegreyaSans-Regular");
            string icon = args.Length > 2 ? args[2] : null;
            _mark = icon != null && File.Exists(icon) ? FromFile(icon) : Texture2D.whiteTexture;

            HostCodeByItself();
            // One picture per state of docs/host-panel-flow.md, each guide at each step. A null tab = the one the panel picks.
            JoinWay R = JoinWay.Room, A = JoinWay.Away;
            Panel("connect-00b-your-code", null, null, false, m => { Nobody(m); Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("connect-01-question", null, null, false, m => { Nobody(m); m.HostOnPhone = true; });
            Panel("connect-02-confirm", null, null, false, m => { Nobody(m); Host(m, HostQrState.Waiting, false); Claim(m); });
            Panel("connect-03-confirm-and-friend", null, null, false, m => { Nobody(m); On(m); Waiting(m, true); Host(m, HostQrState.Waiting, false); Claim(m); });
            Panel("connect-04-code-and-three-friends", null, null, false, m => { Nobody(m); On(m); Waiting(m, true); m.Hub.Pending.Add(new PanelPending { Id = 7, Name = "Dana" }); Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("room-01-scan-wifi", null, R, false, m => { Nobody(m); });
            Panel("room-02-scan-remote", null, R, false, m => { Nobody(m); On(m); });
            Panel("room-03-let-in", null, R, false, m => { Nobody(m); On(m); Waiting(m, false); });
            Panel("room-04-no-wifi-turn-on", null, R, false, m => { Nobody(m); m.HomeOff = true; m.Url = null; m.Qr = null; m.Remote.RelayHost = "play.ashmatonia.dev"; });
            Panel("room-05-more-options", null, R, true, m => { Nobody(m); On(m); m.UrlCount = 3; });
            Panel("room-06-someone-joined", PanelTab.Connect, R, false, m => { On(m); });
            Panel("away-01-turn-on", null, A, false, m => { Nobody(m); m.Remote.RelayHost = "play.ashmatonia.dev"; });
            Panel("away-02-starting", null, A, false, m => { Nobody(m); m.Remote.State = RemotePanelState.Working; m.Remote.Lines.Add("Connecting to the relay…"); });
            Panel("away-03-failed", null, A, false, m => { Nobody(m); m.Remote.State = RemotePanelState.Failed; m.Remote.Alert = "play.ashmatonia.dev did not answer. Check the PC's internet connection."; });
            Panel("away-04-send-invite", PanelTab.Connect, A, false, m => { Nobody(m); On(m); m.Share = new ShareStatus { PageOpen = true, On = true }; });
            Panel("away-04b-screen-qr", PanelTab.Connect, A, false, m => { Nobody(m); On(m); m.HostOnPhone = true; m.Share = new ShareStatus { PageOpen = true, On = true, Audio = true, AppAudio = true }; }, screenQr: true);
            Panel("away-05-wait-for-them", null, A, false, m => { Nobody(m); On(m); }, invited: true);
            Panel("away-06-let-in", null, A, false, m => { Nobody(m); On(m); Waiting(m, true); });
            Panel("away-07-share", PanelTab.Connect, A, false, m => { On(m); }, invited: true);
            Panel("away-08-all-done", PanelTab.Connect, A, false, m => { On(m); Sharing(m); }, invited: true);
            Panel("away-09-done-step-reopened", PanelTab.Connect, A, false, m => { On(m); Sharing(m); }, invited: true, open: StepKind.Invite);
            Panel("away-10-more-options", null, A, true, m =>
            {
                Nobody(m); On(m);
                m.Remote.TypedCode = "Friend can't scan? Make a short code they can type.";
                m.Remote.TypedCodeButton = "Code to Type";
            });
            Panel("players-01-table", null, null, false, On);
            Panel("players-02-sharing-vote", null, null, false, m =>
            {
                On(m);
                Sharing(m);
                m.ReadyCheck = new HostReadyCheck { Id = 1, Title = "Retreat from this fight?", Button = "Retreat", CanDecline = true };
            });
            Panel("players-03-failing", null, null, false, m => { m.Hub.Seats.RemoveAt(2); m.Hub.Party.RemoveAt(2); m.Remote.State = RemotePanelState.Failed; m.Remote.Alert = "The relay closed the connection."; });
            // "Remote Play: How It Connects": Auto Relay alone with "Advanced" closed (the default); "Advanced" open; closed while a direct way is on.
            Panel("players-04-settings", PanelTab.Players, null, false, m => { m.ManageGuardOn = m.ShieldOn = true; m.UrlCount = 2; m.UrlNote = "Wi-Fi"; }, scroll: 700f);
            Panel("players-05-settings-advanced-open", PanelTab.Players, null, false, m => { m.Flash = CoopHub.AutoPickFailed; /* the longest red message: the bottom line grows to hold it */ }, scroll: 1260f, advanced: true);
            Panel("players-07-settings-direct-on", PanelTab.Players, null, false, m => { On(m); Ways(m.Remote, new[] { true, true, false }, Route.Relay, true); }, scroll: 1110f);
            Panel("players-08-settings-advanced-open-direct-on", PanelTab.Players, null, false, m => { On(m); Ways(m.Remote, new[] { true, true, true }, Route.Router, true); m.Remote.MethodText = "Direct connection through your router"; }, scroll: 1260f, advanced: true);
            // Your own phone as the host controller (docs/host-panel-flow.md).
            Panel("host-01-qr-wifi", null, R, false, m => { Nobody(m); Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("host-02-qr-remote", null, A, false, m => { Nobody(m); On(m); m.Url = null; Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("host-03-covered-while-sharing", PanelTab.Connect, A, false, m => { Nobody(m); On(m); Sharing(m); Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("host-04-confirm", null, R, false, m => { Nobody(m); Host(m, HostQrState.Waiting, false); Claim(m); }, hostQr: true);
            Panel("host-05-done", null, R, false, m => { Nobody(m); Host(m, HostQrState.Done, true); }, hostQr: true);
            Panel("host-06-expired", null, R, false, m => { Nobody(m); Host(m, HostQrState.Dead, false); }, hostQr: true);
            Panel("host-07-no-link", null, R, false, m => { Nobody(m); m.HomeOff = true; m.Url = null; m.Remote.RelayHost = "play.ashmatonia.dev"; Host(m, HostQrState.Live, false); }, hostQr: true);
            Panel("host-08-confirm-panel-closed-elsewhere", PanelTab.Players, null, false, m => { On(m); Claim(m); });
            Panel("host-09-on-phone-local", PanelTab.Connect, R, false, m => { On(m); m.HostOnPhone = true; });
            Panel("players-06-host-on-phone", PanelTab.Players, null, false, m => { On(m); m.HostOnPhone = true; });
            // Screen share, all of it in F8 (docs/screen-share.md, 2026-12-11).
            Panel("share-01-controls", PanelTab.Connect, A, false, m => { On(m); Sharing(m); }, invited: true, open: StepKind.Share);
            Panel("share-02-auto-pick-failed", PanelTab.Connect, A, false, m => { On(m); m.Share = new ShareStatus { PageOpen = false, Problem = CoopHub.AutoPickFailed, Quality = "auto" }; }, open: StepKind.Share);
            Panel("share-03-not-the-game", PanelTab.Connect, A, false, m => { On(m); m.Share = new ShareStatus { PageOpen = true, Problem = CoopHub.NotTheGame, Quality = "sharp" }; m.ShareWindowOpen = true; }, open: StepKind.Share);
            Panel("share-04-starting", PanelTab.Connect, A, false, m => { On(m); m.Share = new ShareStatus { PageOpen = true, Quality = "auto" }; m.ShareWindowOpen = true; }, open: StepKind.Share);
            Panel("share-05-players-tab", PanelTab.Players, null, false, m => { On(m); Sharing(m); });
            Panel("joining-closed", null, null, false, m => m.Hub.Pending.Add(new PanelPending { Id = 4, Name = "Sam's old phone" }));
            // Updates (docs/host-panel.md, "Updates"): the line above the tabs in each state.
            Panel("update-01-available", null, R, false, m => { Nobody(m); Upd(m, UpdatePhase.Available); });
            Panel("update-02-whats-new", null, R, false, m => { Nobody(m); Upd(m, UpdatePhase.Available); }, notes: true);
            Panel("update-03-downloading", null, R, false, m => { Nobody(m); Upd(m, UpdatePhase.Downloading); });
            Panel("update-04-ready", PanelTab.Players, null, false, m => { On(m); Upd(m, UpdatePhase.Ready); });
            Panel("update-05-failed", null, R, false, m => { Nobody(m); Upd(m, UpdatePhase.Failed); m.Update.Problem = "GitHub publishes no checksum for this Setup program, so it is not downloaded"; });
            Panel("update-06-updated-to", null, R, false, m => { Nobody(m); Upd(m, UpdatePhase.Idle); m.Update.Version = null; m.Update.UpdatedTo = "1.0.1"; });
            Panel("update-07-with-sharing", PanelTab.Connect, A, false, m => { On(m); Sharing(m); Upd(m, UpdatePhase.Available); }, invited: true);
            Panel("update-08-settings-switch", PanelTab.Players, null, false, m => { Upd(m, UpdatePhase.Idle); m.Update.Version = null; }, scroll: 1600f);
            Highlights("highlight-01-heroes");
            Highlights("highlight-02-ctrl-legend", legend: true);
            Highlights("bubbles-01-fight", bubbles: true);
            Corner("corner-01-turn", true, m => m.Banner = "Quinn's turn: Vann");
            Corner("corner-02-away", true, m => m.Banner = "Waiting for Alexandria the Great (away): press F8 to play for them");
            Corner("corner-03-vote-join-ping", true, m => { m.Banner = "Retreat from this fight? You: not picked yet. Waiting for Quinn and Alexandria the Great."; m.Pending.Add(new PanelPending { Id = 4, Name = "Sam" }); }, "Quinn: Careful!");
            Corner("corner-04-elsewhere", false, m => m.Banner = "Which road? You: Left road. Waiting for Quinn.", null, true);
            DropScene("drop-01-vote", 2, 0);
            DropScene("drop-02-many", 7, 0);
            DropScene("drop-03-above-a-long-cart", 7, 14);
            DiceScenes();
            foreach (string s in Problems) Console.WriteLine("DOES NOT FIT: " + s);
            return Problems.Count == 0 ? 0 : 1;
        }

        private static void AddFont(string dir, string name)
        {
            var f = new Font { name = name, Family = new System.Windows.Media.FontFamily("Georgia") };
            if (dir != null)
                foreach (string file in Directory.GetFiles(dir, name + ".*"))
                    foreach (System.Windows.Media.FontFamily x in Fonts.GetFontFamilies(file)) f.Family = x;
            Resources.Fonts.Add(f);
        }

        private static Texture2D FromFile(string path)
        {
            var b = new FormatConvertedBitmap(new BitmapImage(new Uri(Path.GetFullPath(path))), PixelFormats.Bgra32, null, 0);
            int w = b.PixelWidth, h = b.PixelHeight;
            var raw = new byte[w * h * 4];
            b.CopyPixels(raw, w * 4, 0);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[(h - 1 - i / w) * w + i % w] = new Color32(raw[i * 4 + 2], raw[i * 4 + 1], raw[i * 4], raw[i * 4 + 3]);
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            return t;
        }

        private static HostPanelModel Sample()
        {
            var hub = new PanelModel { GuardEnabled = true, Status = "Quinn's turn: Vann" };
            hub.Seats.Add(new PanelSeat { Seat = 1, Name = "Host", IsHost = true, Connected = true });
            hub.Seats.Add(new PanelSeat { Seat = 2, Name = "Quinn", Connected = true });
            hub.Seats.Add(new PanelSeat { Seat = 3, Name = "Alexandria the Great", Connected = false });
            string[] names = { "Dismas", "Barristan", "Paracelsus", "Audrey" }, cls = { "Highwayman", "Man-at-Arms", "Plague Doctor", "Grave Robber" };
            for (int i = 0; i < 4; i++) hub.Party.Add(new PanelHero { Id = (uint)i, Name = names[i], Cls = cls[i], OwnerSeat = i % 3 + 1, OwnerName = hub.Seats[i % 3].Name });
            var r = new RemotePanelModel { Available = true, State = RemotePanelState.Off };
            Ways(r, new[] { true, false, false }, Route.Relay, false); // the defaults: Auto Relay on, both direct ways off
            r.InstructionSteps.Add("1. Open your router's settings page in a browser.");
            r.InstructionSteps.Add("2. Forward port 26953 (TCP) to this PC, 192.168.1.23.");
            return new HostPanelModel { Version = "1.0.1", Hub = hub, Url = Home, UrlCount = 1, UrlNote = "Wi-Fi", Qr = Code(Home), QrText = Home, Remote = r };
        }

        /// <summary>
        /// The connection ways as the presenter words them: the three switches (relay, router, own port forward), the way
        /// whose link the invite shows, and whether remote play is started (a switched-on way then reads "Connected").
        /// </summary>
        private static void Ways(RemotePanelModel r, bool[] on, Route shown, bool started)
        {
            var now = new Dd2CouchCoopPlus.Plugin.Remote.RemoteStatus[on.Length];
            for (int i = 0; i < on.Length; i++)
                now[i] = new Dd2CouchCoopPlus.Plugin.Remote.RemoteStatus { Phase = started && on[i] ? Dd2CouchCoopPlus.Plugin.Remote.RemotePhase.On : Dd2CouchCoopPlus.Plugin.Remote.RemotePhase.Off };
            RemotePanelModel b = RemotePanelPresenter.Build(new RemotePanelInput { Status = now[(int)shown], Wanted = started, Route = shown, Switches = on, Routes = now });
            r.Relay = b.Relay; r.Router = b.Router; r.OwnPort = b.OwnPort; r.DirectOn = b.DirectOn;
            r.ShownLabel = b.ShownLabel; r.ShownIndex = b.ShownIndex; r.ShownCount = b.ShownCount; r.ShownChoice = b.ShownChoice;
        }

        /// <summary>The host code view's state: its link (the remote play link first, as the bridge does), the code drawn, time left.</summary>
        private static void Host(HostPanelModel m, HostQrState state, bool onPhone)
        {
            m.HostQrPlan = HostFlow.Room(m.HomeOff ? null : m.Url, m.HomeOff, m.RemoteUrl, false);
            m.HostQrState = state;
            m.HostOnPhone = onPhone;
            m.HostQrLeftMs = state == HostQrState.Live ? 102000 : 0;
            m.HostQrLink = state == HostQrState.Live ? HostFlow.HostLink(m.HostQrPlan.Link, "SAMPLEhostCODEsample12") : null;
            if (m.HostQrLink == null) return;
            m.QrText = m.HostQrLink;
            m.Qr = Code(m.HostQrLink);
        }

        /// <summary>A phone that scanned the host code, waiting for "Yes, That's Me".</summary>
        private static void Claim(HostPanelModel m)
        {
            m.Hub.Pending.Add(new PanelPending { Id = 6, Name = "Ash" });
            if (m.PendingDetails == null) m.PendingDetails = new List<PendingDetail>();
            m.PendingDetails.Add(new PendingDetail { Id = 6, Name = "Ash", How = "home network", From = "192.168.1.60", HostClaim = true, Device = "Pixel 7" });
        }

        private static void Nobody(HostPanelModel m)
        {
            m.Hub.Seats.RemoveRange(1, 2);
            m.Hub.Party.Clear();
            m.Hub.Status = "";
        }

        /// <summary>Someone at the top waiting to be let in (and a watcher too, for the internet one).</summary>
        private static void Waiting(HostPanelModel m, bool far)
        {
            m.Hub.Pending.Add(new PanelPending { Id = 4, Name = "Quinn" });
            m.PendingDetails = new List<PendingDetail> { new PendingDetail { Id = 4, How = far ? "internet (relay)" : "home network", From = far ? "203.0.x.x" : "192.168.1.40" } };
            if (!far) return;
            m.Hub.Pending.Add(new PanelPending { Id = 5, Name = "Sam", Watch = true });
            m.PendingDetails.Add(new PendingDetail { Id = 5, How = "internet (relay)", From = "198.51.x.x" });
        }

        private static void Sharing(HostPanelModel m)
        {
            m.Share = new ShareStatus { PageOpen = true, On = true, Audio = true, AppAudio = true, Watching = 2, Quality = "auto", Upload = "Sending 9.4 Mbit/s in all (AV1, hardware)", Warn = "Riley's tablet: their line is the limit, sending 720p" };
            m.Share.Lines.Add(new ShareWatchLine { Name = "Sam", State = "connected", Stat = "1440p, 30 fps, 45 ms", Remote = true });
            m.Share.Lines.Add(new ShareWatchLine { Name = "Riley's tablet", State = "connected", Stat = "720p, 30 fps, 80 ms", Remote = true });
            m.ShareWindowOpen = true;
            m.Viewers = new List<ViewerDetail> { new ViewerDetail { Id = 7, Name = "Sam", Approved = true, Watching = true }, new ViewerDetail { Id = 8, Name = "Riley's tablet", Approved = true, Watching = true } };
        }

        private static void On(HostPanelModel m)
        {
            m.RemoteOn = true;
            m.RemoteUrl = Far;
            m.WatchUrl = Far + "&w=1";
            m.Remote.State = RemotePanelState.On;
            m.Remote.MethodText = "Auto Relay";
            m.Remote.Lines.Clear();
            if (m.Hub.Seats.Count > 1) m.Remote.Devices.Add(new RemotePanelDevice { Seat = 2, Name = "Quinn", Where = "internet (relay), 203.0.x.x" });
        }

        private static Texture2D Code(string text)
        {
            bool[,] on;
            Dd2CouchCoopPlus.Plugin.Qr.QrMatrix.TryEncode(text, out on);
            int n = on.GetLength(0), w = (n + 8) * 8;
            var px = new Color32[w * w];
            for (int i = 0; i < px.Length; i++)
            {
                int x = i % w / 8 - 4, y = i / w / 8 - 4;
                px[i] = x >= 0 && y >= 0 && x < n && y < n && on[n - 1 - y, x] ? new Color32(0x12, 0x0E, 0x0A, 255) : new Color32(0xF1, 0xE8, 0xD0, 255);
            }
            var t = new Texture2D(w, w, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            return t;
        }

        private static void Upd(HostPanelModel m, UpdatePhase phase)
        {
            m.Update = new UpdateView { Phase = phase, Version = "1.0.1", Percent = 42, CheckOn = true,
                Notes = Updater.PlainNotes("## What's new in 1.0.1\n\n- **Updates in F8**: the panel says when a new version is out, and can install it when you close the game.\n- Screen share now always picks the game window.\n\n[Full list](https://github.com/Ashmata/dd2-couch-coop-plus/releases)") };
        }

        /// <summary>
        /// The host's code comes up by itself when the panel first opens, once: not again every frame, not after it ran out,
        /// not while a phone waits for the host's yes, not behind What's New, not once the host has a phone.
        /// </summary>
        private static void HostCodeByItself()
        {
            var theme = new PanelTheme(null);
            if (!theme.EnsureBuilt()) throw new InvalidOperationException("theme");
            PanelDrawer drawer = null;
            int made = 0;
            HostPanelModel m = null;
            string pressed = "";
            var actions = new HostPanelActions { HostQrStart = () => { made++; Host(m, HostQrState.Live, false); }, Accept = id => pressed += "in" + id, ClaimHost = id => pressed += "host" + id };
            Action<int> frames = n =>
            {
                for (int i = 0; i < n; i++)
                {
                    Time.frameCount++;
                    foreach (EventType e in new[] { EventType.Layout, EventType.Repaint })
                    {
                        Event.current.type = e;
                        using (GUI.To = new DrawingVisual().RenderOpen()) drawer.Draw(theme, m, actions, _mark);
                    }
                    if (!drawer.HostQrShowing && m.HostQrState == HostQrState.Live) Host(m, HostQrState.Off, false); // the bridge ends a code nobody sees
                }
            };
            Action<float, float> click = (x, y) =>
            {
                Event.current.type = EventType.MouseDown;
                Event.current.mousePosition = new Vector2(x, y);
                using (GUI.To = new DrawingVisual().RenderOpen()) drawer.Draw(theme, m, actions, _mark);
                Event.current.mousePosition = new Vector2(-999f, -999f);
                frames(3);
            };
            Action<string, int, int> expect = (what, now, want) => { if (now != want) Problems.Add("host code, " + what + ": made " + now + " times, expected " + want); };
            Action fresh = () => { drawer = new PanelDrawer(null); made = 0; m = Sample(); Nobody(m); Host(m, HostQrState.Off, false); };

            fresh(); frames(60); expect("first opening", made, 1);
            if (!drawer.HostQrShowing) Problems.Add("host code, first opening: not on screen");
            Host(m, HostQrState.Dead, false); frames(60); expect("ran out", made, 1);
            Time.frameCount += 50; Host(m, HostQrState.Off, false); frames(60); expect("closed and opened again", made, 2);
            Host(m, HostQrState.Waiting, false); frames(60); expect("a phone waits", made, 2);
            Time.frameCount += 50; frames(60); expect("opened again while a phone waits", made, 2);
            Host(m, HostQrState.Done, true); frames(60); expect("the phone is in", made, 2);
            Time.frameCount += 50; Host(m, HostQrState.Off, false); frames(60); expect("the phone fell asleep", made, 2);

            fresh(); frames(3); Time.unscaledTime += 5f; frames(3); click(345f, 112f); frames(60); expect("the other tab", made, 1);
            if (drawer.HostQrShowing) Problems.Add("host code, the other tab: still alive");
            click(135f, 112f); frames(60); expect("back on Connect", made, 2);
            click(435f, 176f); frames(60); expect("Later", made, 2);
            if (drawer.HostQrShowing) Problems.Add("host code, Later: still alive");

            // The host's phone jumps to the top just as the host clicks on Let Them In for Quinn: that click counts for nobody.
            fresh(); Host(m, HostQrState.Off, true); Waiting(m, true); frames(3); Time.unscaledTime += 5f; frames(3);
            click(160f, 240f); if (pressed != "in4") Problems.Add("requests: Let Them In gave '" + pressed + "'");
            pressed = ""; Claim(m); frames(1); click(160f, 240f); if (pressed != "") Problems.Add("requests: a click on its way gave '" + pressed + "'");
            Time.unscaledTime += 1f; click(160f, 240f); if (pressed != "host6") Problems.Add("requests: Yes, That's Me gave '" + pressed + "'");

            fresh(); Host(m, HostQrState.Off, true); frames(60); expect("a phone is in already", made, 0);
            fresh(); Upd(m, UpdatePhase.Available); drawer.Show(null, null, false, notes: true); frames(60); expect("behind What's New", made, 0);
            GUI.Clipped.Clear();
        }

        private static void Panel(string name, PanelTab? tab, JoinWay? way, bool more, Action<HostPanelModel> change, bool invited = false, float scroll = -1f, StepKind? open = null, bool hostQr = false, bool notes = false, bool advanced = false, bool screenQr = false)
        {
            HostPanelModel m = Sample();
            change(m);
            var theme = new PanelTheme(null);
            if (!theme.EnsureBuilt()) throw new InvalidOperationException("theme");
            var drawer = new PanelDrawer(null);
            // The bridge's part: the one code is made from the link the panel asks for.
            var actions = new HostPanelActions { ShowQr = which => { string l = HostFlow.LinkFor(which, m.Url, m.RemoteUrl, m.WatchUrl); m.QrText = l; m.Qr = l == null ? null : Code(l); } };
            var v = new DrawingVisual();
            for (int pass = 0; pass < 3; pass++) // three times: the panel asks for its code, measures how tall the page is, then draws
            {
                Time.frameCount++;
                drawer.Show(tab, way, more, invited, scroll, open, hostQr, notes: notes, advanced: advanced, screenQr: screenQr);
                Event.current.type = EventType.Layout;
                drawer.Draw(theme, m, actions, _mark);
                Event.current.type = EventType.Repaint;
                if (pass == 2) GUI.Clipped.Clear();
                using (GUI.To = v.RenderOpen())
                {
                    GUI.To.DrawRectangle(new LinearGradientBrush(Colors.SlateGray, Colors.SaddleBrown, 60), null, new System.Windows.Rect(0, 0, 620, 1080));
                    if (name == "joining-closed") PanelBrush.Waiting(theme, m.Hub.Pending, 620f, 108f);
                    else drawer.Draw(theme, m, actions, _mark);
                }
            }
            foreach (string s in GUI.Clipped) Problems.Add(name + ": " + s);
            GUI.Clipped.Clear();
            var bmp = new RenderTargetBitmap(620, 1080, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(_dir, name + ".png"))) png.Save(f);
        }

        /// <summary>
        /// Player highlights over a fight (PanelHighlight), 1280x720: one player on a hero, two, four, and one on a small
        /// skill button. Over a screenshot of the game's own mark when one is found on this PC (the picture is not part of
        /// the repository), else over plain stand-ins.
        /// </summary>
        private static void Highlights(string name, bool legend = false, bool bubbles = false)
        {
            const int W = 1280, H = 720;
            var theme = new PanelTheme(null);
            if (!theme.EnsureBuilt()) throw new InvalidOperationException("theme");
            string shot = null;
            for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null && shot == null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "docs", "design", "reference", "game-hero-bracket.jpg");
                if (File.Exists(f)) shot = f;
            }
            var said = new PingBubbles();
            said.Take(new List<Speech> { new Speech { Seat = 1, Hero = 1, Words = "Careful!" }, new Speech { Seat = 2, Hero = 2, Words = "Vann, use Wicked Slice on Cultist!" }, new Speech { Seat = 3, Hero = 3, Words = "Nice!" } });
            Time.unscaledTime += 1f;
            var v = new DrawingVisual();
            Event.current.type = EventType.Repaint;
            using (GUI.To = v.RenderOpen())
            {
                GUI.To.DrawRectangle(new LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1C, 0x1A, 0x22), System.Windows.Media.Color.FromRgb(0x0B, 0x0A, 0x0C), 90), null, new System.Windows.Rect(0, 0, W, H));
                var heroes = new List<Rect>();
                if (shot != null)
                {
                    var img = new BitmapImage(new Uri(Path.GetFullPath(shot)));
                    double k = H / (double)img.PixelHeight;
                    GUI.To.DrawImage(img, new System.Windows.Rect(0, 0, img.PixelWidth * k, H));
                    heroes.Add(new Rect((float)(165 * k), (float)(60 * k), (float)(300 * k), (float)(560 * k))); // the hero the game itself marks
                }
                else heroes.Add(Figure(60f, 120f, 260f, 520f));
                heroes.Add(Figure(680f, 150f, 170f, 470f));
                heroes.Add(Figure(880f, 170f, 170f, 450f));
                heroes.Add(Figure(1080f, 190f, 170f, 430f));
                var skill = new Rect(700f, 650f, 56f, 56f);
                GUI.To.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3A, 0x30, 0x26)), new Pen(Brushes.Black, 2), new System.Windows.Rect(skill.x, skill.y, skill.width, skill.height));
                if (bubbles) said.Draw(theme, new Vector2(W, H), id => heroes[(int)id], null);
                else PanelHighlight.Draw(theme, heroes[0], new[] { 2 });
                PanelHighlight.Draw(theme, heroes[1], new[] { 1 });
                PanelHighlight.Draw(theme, heroes[2], new[] { 2, 3 });
                PanelHighlight.Draw(theme, heroes[3], new[] { 1, 2, 3, 4 });
                PanelHighlight.Draw(theme, skill, new[] { 3 });
                if (legend) PanelHighlight.Legend(theme, new Vector2(W, H), 150f);
            }
            foreach (string s in GUI.Clipped) Problems.Add(name + ": " + s);
            GUI.Clipped.Clear();
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(_dir, name + ".png"))) png.Save(f);
        }

        /// <summary>Our lines at the bottom of the Shared Screen (HostPanel.DrawBanner, PingLine), 1920x1080, over the parts of a fight the game uses: whose turn, who wants in, the newest ping, and a shop card above them.</summary>
        private static void Corner(string name, bool fight, Action<PanelModel> change, string ping = null, bool card = false)
        {
            const int W = 1920, H = 1080;
            PanelModel m = Sample().Hub;
            change(m);
            m.Corner = m.Banner;
            var panel = new HostPanel(null);
            if (!panel.Ready()) throw new InvalidOperationException("theme");
            var line = new PingLine();
            Event.current.type = EventType.Repaint;
            var v = new DrawingVisual();
            for (int pass = 0; pass < 2; pass++) // the second time the fade is over
            {
                using (GUI.To = v.RenderOpen())
                {
                    GUI.To.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1C, 0x1A, 0x22)), null, new System.Windows.Rect(0, 0, W, H));
                    if (fight) // the game's hero panel, skill buttons and enemy panel (measured on its Steam pictures; the enemy panel mirrors the hero panel)
                        foreach (var used in new[] { new System.Windows.Rect(0, 790, 590, 290), new System.Windows.Rect(610, 780, 710, 180), new System.Windows.Rect(1330, 790, 590, 290) })
                            GUI.To.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3A, 0x22, 0x22)), null, used);
                    float top = panel.DrawBanner(m, new Vector2(W, H), fight);
                    if (ping != null) { line.Take(ping); line.Draw(panel.Theme, W, top, fight); }
                    if (card) panel.DrawRoom(0, false, 2, "Quinn: Hoarder", "Bandages", "Stops bleeding.", null, new Vector2(W, H), top - PingLine.Height);
                }
                Time.unscaledTime += 5f;
            }
            foreach (string s in GUI.Clipped) Problems.Add(name + ": " + s);
            GUI.Clipped.Clear();
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(new CroppedBitmap(bmp, fight ? new System.Windows.Int32Rect(0, H - 420, W, 420) : new System.Windows.Int32Rect(W - 760, H - 420, 760, 420))));
            using (var f = File.Create(Path.Combine(_dir, name + ".png"))) png.Save(f);
        }

        /// <summary>The "Drop from bag" vote on the Shared Screen, alone and above a shopping cart with many lines.</summary>
        private static void DropScene(string name, int lines, int cart)
        {
            const int W = 1920, H = 1080;
            string[] names = { "Bandage", "Sharpening Stone", "Laudanum", "Wheel Spikes", "Whiskey", "Bell", "Clotting Powder" };
            var m = new HostPanelModel { Drop = new DropFeed.View { Stamp = 1, Status = "Quinn wants to drop this", Lines = new List<DropFeed.Line>() } };
            for (int i = 0; i < lines; i++) m.Drop.Lines.Add(new DropFeed.Line { ItemId = "x" + i, Name = names[i], N = i % 3 + 1, Have = 4, By = 2 });
            if (cart > 0)
            {
                m.Cart = new InnFeed.CartView { Stamp = 1, Status = null, Lines = new List<InnFeed.Line>(), Left = new List<InnFeed.Purse> { new InnFeed.Purse { Kind = "relic", N = 20 } } };
                m.Shop = new List<ShopLine>();
                for (int i = 0; i < cart; i++) { m.Shop.Add(new ShopLine { Id = "s" + i, Text = names[i % names.Length], N = 1, Cost = 4 }); m.Cart.Lines.Add(new InnFeed.Line { N = 1 }); }
            }
            var panel = new HostPanel(null);
            if (!panel.Ready()) throw new InvalidOperationException("theme");
            CartOverlay a = new CartOverlay();
            DropOverlay b = new DropOverlay();
            Event.current.type = EventType.Repaint;
            var v = new DrawingVisual();
            using (GUI.To = v.RenderOpen())
            {
                GUI.To.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3A, 0x36, 0x42)), null, new System.Windows.Rect(0, 0, W, H));
                panel.DrawCart(a, m, cart > 0 ? new Rect(620, 180, 900, 760) : (Rect?)null, new HostPanelActions(), k => null, new Vector2(W, H));
                panel.DrawDrop(b, m, a.Pressable, new HostPanelActions(), k => null, new Vector2(W, H));
            }
            if (a.Pressable.HasValue && a.Pressable.Value.Overlaps(b.Pressable.Value)) Problems.Add(name + ": the drop vote covers the cart");
            foreach (string s in GUI.Clipped) Problems.Add(name + ": " + s);
            GUI.Clipped.Clear();
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(new CroppedBitmap(bmp, new System.Windows.Int32Rect(0, 0, 640, H))));
            using (var f = File.Create(Path.Combine(_dir, name + ".png"))) png.Save(f);
        }

        /// <summary>
        /// The dice plate of the Shared Screen (DiceOverlay), 1920x1080, in each of its states. The keys and values are the
        /// ones tools/controller-mock/dice_shots.py uses for the phone, so the pictures can be laid side by side: the same
        /// die must lie the same way on both.
        /// </summary>
        private static void DiceScenes()
        {
            const long now = 1000000;
            Func<int, string, int, long, HostDice.Die> die = (seat, name, value, cast) => new HostDice.Die { Seat = seat, Name = name, Value = value, CastMs = cast };
            long old = now - 60000, air = now - 1100, done = now - HostDice.TumbleMs - 1500;
            Dice("dice-01-waiting-to-roll", now, new HostDice { Key = "d1", Title = "Which road?", Stepwise = true, Waiting = true, StartMs = old, HostPress = "Roll the dice",
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 9, 0), die(2, "Quinn", 17, 0) } } });
            Dice("dice-02-two-tumbling", now, new HostDice { Key = "d1", Title = "Which road?", Stepwise = true, Thrown = 1, StartMs = air,
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 9, air), die(2, "Quinn", 17, air) } } });
            Dice("dice-03-two-landed-winner", now, new HostDice { Key = "d1", Title = "Which road?", Stepwise = true, Thrown = 1, StartMs = done, WinnerSeat = 2, WinnerText = "Quinn wins the roll: Right road",
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 9, done), die(2, "Quinn", 17, done) } } });
            Dice("dice-04-four-tumbling", now, new HostDice { Key = "d2", Title = "Which road?", Stepwise = true, Thrown = 1, StartMs = air,
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 6, air), die(2, "Quinn", 20, air), die(3, "Dana", 9, air), die(4, "Bram", 13, air) } } });
            Dice("dice-05-four-landed-winner", now, new HostDice { Key = "d2", Title = "Which road?", Stepwise = true, Thrown = 1, StartMs = done, WinnerSeat = 2, WinnerText = "Quinn wins the roll: Right road",
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 6, done), die(2, "Quinn", 20, done), die(3, "Dana", 9, done), die(4, "Bram", 13, done) } } });
            Dice("dice-06-tie-waiting", now, new HostDice { Key = "d3", Title = "Which road?", Stepwise = true, Waiting = true, Thrown = 1, StartMs = old, HostPress = "Roll again",
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 15, old), die(2, "Quinn", 15, old), die(3, "Dana", 4, old) }, new List<HostDice.Die> { die(1, "Ash", 3, 0), die(2, "Quinn", 11, 0) } } });
            Dice("dice-07-tie-thrown-again", now, new HostDice { Key = "d3", Title = "Which road?", Stepwise = true, Thrown = 2, StartMs = air,
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 15, old), die(2, "Quinn", 15, old), die(3, "Dana", 4, old) }, new List<HostDice.Die> { die(1, "Ash", 3, air), die(2, "Quinn", 11, air) } } });
            Dice("dice-08-away-die-waiting", now, new HostDice { Key = "d4", Title = "Which road?", Stepwise = true, Waiting = true, StartMs = old, HostPress = "Roll for Quinn",
                Rounds = { new List<HostDice.Die> { die(1, "Ash", 12, old), die(2, "Quinn", 7, 0) } } });
        }

        private static void Dice(string name, long now, HostDice dice)
        {
            const int W = 1920, H = 1080;
            var theme = new PanelTheme(null);
            if (!theme.EnsureBuilt()) throw new InvalidOperationException("theme");
            var v = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            Event.current.type = EventType.Repaint;
            using (GUI.To = v.RenderOpen())
            {
                GUI.To.DrawRectangle(new LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x40, 0x3A), System.Windows.Media.Color.FromRgb(0x1A, 0x16, 0x14), 90), null, new System.Windows.Rect(0, 0, W, H));
                using (var overlay = new DiceOverlay()) overlay.Draw(theme, dice, now, new Vector2(W, H));
            }
            foreach (string s in GUI.Clipped) Problems.Add(name + ": " + s);
            GUI.Clipped.Clear();
            var bmp = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(_dir, name + ".png"))) png.Save(f);
        }

        /// <summary>A stand-in hero: a dark figure with a lighter head, so the light and the bracket can be judged against something.</summary>
        private static Rect Figure(float x, float y, float w, float h)
        {
            var body = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0x44, 0x48));
            GUI.To.DrawRoundedRectangle(body, new Pen(Brushes.Black, 3), new System.Windows.Rect(x + w * 0.18, y + h * 0.22, w * 0.64, h * 0.74), 18, 18);
            GUI.To.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x74, 0x66)), new Pen(Brushes.Black, 3), new System.Windows.Point(x + w / 2, y + h * 0.13), w * 0.2, h * 0.1);
            return new Rect(x, y, w, h);
        }

        private static readonly List<string> Problems = new List<string>();
    }
}

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The preview makes no sound.</summary>
    internal static class DiceSound
    {
        public static void Roll() { }
        public static void Reveal(bool tie) { }
        public static void Stop() { }
    }
}
