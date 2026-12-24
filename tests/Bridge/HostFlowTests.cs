using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>The guided F8 panel's choices (docs/host-panel-flow.md): which view, the room's code and steps, the invite.</summary>
    public class HostFlowTests
    {
        private const string Home = "http://192.168.1.23:26953/#k=abc", Far = "https://play.example/r/xyz#k=abc", Watch = Far + "&w=1";

        private static PanelModel Hub(bool guest)
        {
            var p = new PanelModel();
            p.Seats.Add(new PanelSeat { Seat = 1, Name = "Host", IsHost = true, Connected = true });
            if (guest) p.Seats.Add(new PanelSeat { Seat = 2, Name = "Quinn", Connected = true });
            return p;
        }

        [Fact]
        public void Opens_on_Connect_while_nobody_is_here_and_on_Players_once_someone_is()
        {
            Assert.Equal(PanelTab.Connect, HostFlow.Pick(null, HostFlow.AnyoneHere(Hub(false), null)));
            Assert.Equal(PanelTab.Players, HostFlow.Pick(null, HostFlow.AnyoneHere(Hub(true), null)));
        }

        [Fact]
        public void The_hosts_own_tab_wins()
        {
            Assert.Equal(PanelTab.Connect, HostFlow.Pick(PanelTab.Connect, true));
            Assert.Equal(PanelTab.Players, HostFlow.Pick(PanelTab.Players, false));
        }

        private static string Now(List<GuideStep> g) { return g.Find(s => s.Current)?.Kind.ToString(); }
        private static string Done(List<GuideStep> g) { return string.Join(",", g.FindAll(s => s.Done).ConvertAll(s => s.Kind.ToString())); }

        [Fact]
        public void Room_guide_scan_first_then_let_in_once_a_phone_is_waiting()
        {
            RoomPlan plan = HostFlow.Room(Home, false, Far, false);
            List<GuideStep> g = HostFlow.RoomGuide(plan, false);
            Assert.Equal(new[] { StepKind.Scan, StepKind.LetIn }, g.ConvertAll(s => s.Kind));
            Assert.Equal("Scan", Now(g));
            Assert.Equal("", Done(g));
            g = HostFlow.RoomGuide(plan, true);
            Assert.Equal("LetIn", Now(g));
            Assert.Equal("Scan", Done(g));
        }

        [Fact]
        public void Room_guide_is_the_same_two_steps_at_home_and_without_any_link_starts_with_turning_on_remote_play()
        {
            Assert.Equal(new[] { StepKind.Scan, StepKind.LetIn }, HostFlow.RoomGuide(HostFlow.Room(Home, false, null, false), false).ConvertAll(s => s.Kind));
            List<GuideStep> g = HostFlow.RoomGuide(HostFlow.Room(null, true, null, false), false);
            Assert.Equal(new[] { StepKind.TurnOn, StepKind.Scan, StepKind.LetIn }, g.ConvertAll(s => s.Kind));
            Assert.Equal(StepKind.TurnOn, g[0].Kind);
            Assert.Equal("TurnOn", Now(g));
            Assert.Contains("remote play", g[0].Title);
        }

        [Fact]
        public void Away_guide_walks_turn_on_screen_share_invite_then_let_in()
        {
            Assert.Equal("TurnOn", Now(HostFlow.AwayGuide(false, false, false, false, false)));
            Assert.Equal("Share", Now(HostFlow.AwayGuide(true, false, false, false, false)));
            Assert.Equal("Invite", Now(HostFlow.AwayGuide(true, false, false, false, true)));
            Assert.Equal("Invite", Now(HostFlow.AwayGuide(true, false, false, false, false, true))); // skipped
            Assert.Equal("Screen share skipped", HostFlow.AwayGuide(true, false, false, false, false, true)[1].DoneTitle);
            Assert.Equal("LetIn", Now(HostFlow.AwayGuide(true, true, false, false, true)));
            List<GuideStep> waiting = HostFlow.AwayGuide(true, false, true, false, true);
            Assert.Equal("LetIn", Now(waiting)); // a request at the top means the invite reached them
            Assert.Equal("TurnOn,Share,Invite", Done(waiting));
            List<GuideStep> all = HostFlow.AwayGuide(true, true, false, true, true);
            Assert.Null(Now(all));
            Assert.Equal("TurnOn,Share,Invite,LetIn", Done(all));
        }

        [Fact]
        public void A_screen_qr_says_it_is_no_controller()
        {
            Assert.Equal("SCREEN ONLY, NOT A CONTROLLER", HostFlow.QrTitle(QrLink.Watch));
            Assert.StartsWith("CONTROLLER", HostFlow.QrTitle(QrLink.Player));
            Assert.StartsWith("CONTROLLER", HostFlow.QrTitle(QrLink.Home));
        }

        [Fact]
        public void Away_guide_starts_over_when_remote_play_goes_off()
        {
            List<GuideStep> g = HostFlow.AwayGuide(false, true, false, true, true);
            Assert.Equal("TurnOn", Now(g));
            Assert.Equal("Share", Done(g)); // the screen share is separate from remote play
        }

        [Fact]
        public void A_watcher_the_host_let_in_counts_as_someone_here_and_one_still_waiting_does_not()
        {
            var waiting = new List<ViewerDetail> { new ViewerDetail { Id = 1, Name = "Sam", Approved = false } };
            Assert.False(HostFlow.AnyoneHere(Hub(false), waiting));
            waiting[0].Approved = true;
            Assert.True(HostFlow.AnyoneHere(Hub(false), waiting));
        }

        [Fact]
        public void In_the_room_without_internet_play_the_code_is_the_wifi_link()
        {
            RoomPlan r = HostFlow.Room(Home, false, null, false);
            Assert.Equal(QrLink.Home, r.Qr);
            Assert.Equal(Home, r.Link);
            Assert.Null(r.Swap);
            Assert.Equal(new[] { HostFlow.ScanTitle, HostFlow.LetInTitle }, r.Steps);
        }

        [Fact]
        public void In_the_room_with_internet_play_on_the_code_is_the_join_link_and_the_steps_are_scan_then_let_in()
        {
            RoomPlan r = HostFlow.Room(Home, false, Far, false);
            Assert.Equal(QrLink.Player, r.Qr);
            Assert.Equal(Far, r.Link);
            Assert.Equal(new[] { HostFlow.ScanTitle, HostFlow.LetInTitle }, r.Steps);
            Assert.Equal("Show the Same-Wi-Fi Link Instead", r.Swap);
        }

        [Fact]
        public void The_wifi_code_asked_for_under_more_options_is_shown_while_internet_play_is_on()
        {
            RoomPlan r = HostFlow.Room(Home, false, Far, true);
            Assert.Equal(QrLink.Home, r.Qr);
            Assert.Equal(Home, r.Link);
            Assert.Equal(new[] { HostFlow.ScanTitle, HostFlow.LetInTitle }, r.Steps);
            Assert.Equal("Show the Remote Play Link Instead", r.Swap);
        }

        [Fact]
        public void In_the_room_with_no_wifi_link_and_internet_play_off_it_says_why_and_shows_no_code()
        {
            RoomPlan off = HostFlow.Room(null, true, null, false);
            Assert.Null(off.Link);
            Assert.Contains("switched off in the settings file", off.Problem);
            Assert.Contains("remote play", off.Problem);
            Assert.Empty(off.Steps);
            Assert.Contains("No Wi-Fi network found", HostFlow.Room(null, false, null, false).Problem);
            Assert.Equal(QrLink.Player, HostFlow.Room(null, true, Far, true).Qr); // nothing else to show
        }

        [Fact]
        public void A_failed_start_says_the_reason_in_plain_words_and_what_to_do()
        {
            string ports = HostFlow.StartFailed(HostFlow.StartProblem(true, "Only one usage of each socket address is normally permitted"));
            Assert.StartsWith("The mod could not start: its network ports are already in use", ports);
            Assert.EndsWith("Close other copies of the game and restart it.", ports);
            Assert.DoesNotContain("SocketException", ports);
            Assert.Equal("The mod could not start: Disk full. Close other copies of the game and restart it.", HostFlow.StartFailed(HostFlow.StartProblem(false, "Disk full.")));
            Assert.Contains("LogOutput.log", HostFlow.StartProblem(false, ""));
        }

        [Fact]
        public void The_invite_step_is_ticked_only_for_an_invite_that_was_really_copied_and_is_still_the_invite()
        {
            string invite = HostFlow.InviteText(Watch), afterNewLink = HostFlow.InviteText(Watch.Replace("#k=abc", "#k=xyz"));
            Assert.False(HostFlow.InviteCopied(null, invite));                 // Copy pressed, the clipboard refused
            Assert.True(HostFlow.InviteCopied(invite, invite));
            Assert.NotEqual(invite, afterNewLink);
            Assert.False(HostFlow.InviteCopied(invite, afterNewLink));         // New Link: the new invite has not been copied
            Assert.Equal("Send your friends the link", HostFlow.AwayGuide(true, false, false, false, true)[2].Title);
            var steps = HostFlow.AwayGuide(true, false, false, false, true);
            Assert.Equal("Invite copied", steps[2].DoneTitle);
            Assert.Equal(HostFlow.LetInTitle, steps[3].Title);
            Assert.Equal("Press Let Them In above", HostFlow.LetInTitle);
            Assert.Equal("Player let in", steps[3].DoneTitle);
        }

        [Fact]
        public void A_failed_copy_names_what_was_being_copied()
        {
            Assert.Equal("Could not copy the invite to the clipboard. Try again.", HostFlow.CopyFailed(HostFlow.CopyWhat(HostFlow.InviteText(Watch)), null));
            Assert.Equal("Could not copy the link to the clipboard (ExternalException). Try again.", HostFlow.CopyFailed(HostFlow.CopyWhat(Far), "ExternalException"));
            Assert.Equal("the text", HostFlow.CopyWhat("K7MP-3QXD"));
        }

        [Fact]
        public void A_red_message_stays_about_eight_seconds_and_longer_when_it_is_long()
        {
            Assert.Equal(8000, HostFlow.FlashMs("Screen share stopped.", 8000));
            Assert.Equal(2000 + 200 * 60, HostFlow.FlashMs(new string('a', 200), 8000));
            Assert.Equal(20000, HostFlow.FlashMs(new string('a', 2000), 8000));
            Assert.Equal(8000, HostFlow.FlashMs(null, 8000));
        }

        [Fact]
        public void The_wording_names_the_settings_file_the_version_and_one_word_for_each_thing()
        {
            Assert.Equal("BepInEx\\config\\ashmatonia.dd2couchcoopplus.cfg", HostFlow.SettingsFile);
            Assert.Contains(HostFlow.SettingsFile, HostFlow.HomeOffLine);
            Assert.Contains("restart the game", HostFlow.HomeOffLine);
            Assert.Contains(HostFlow.SettingsFile, HostFlow.Room(null, true, null, false).Problem);
            Assert.Equal("DD2 Couch Co-op+ 1.0.1", HostFlow.VersionLine("1.0.1"));
            Assert.Equal("DD2 Couch Co-op+", HostFlow.VersionLine(null));
            Assert.Contains("scan the controller QR code on that page", HostFlow.InviteLead);
            Assert.Contains("I let you in", HostFlow.InviteLead);
            Assert.DoesNotContain("accept", HostFlow.InviteLead);
            Assert.Contains("starts again with the game", HostFlow.StaysOn);
            Assert.Contains("6 devices are watching", CoopHub.ShareFull);
            Assert.Contains("1 device is watching", CoopHub.WatchFull(1));
        }

        [Fact]
        public void The_invite_holds_what_to_do_and_the_link_and_nothing_else()
        {
            Assert.Equal(HostFlow.InviteLead + "\n" + Watch, HostFlow.InviteText(Watch));
            Assert.Equal(2, HostFlow.InviteText(Watch).Split('\n').Length);
            Assert.Null(HostFlow.InviteText(null));
            Assert.Null(HostFlow.InviteText(""));
        }

        [Fact]
        public void New_link_says_what_stops_and_what_the_host_does_next()
        {
            Assert.Equal("New Link", HostFlow.NewLink);
            Assert.StartsWith("If the link got out.", HostFlow.NewLinkAbout);
            Assert.Contains("Old links and QR codes stop working at once", HostFlow.NewLinkAbout);
            Assert.Contains("every phone drops out", HostFlow.NewLinkAbout);
            Assert.Contains("back in their seats without asking again", HostFlow.NewLinkAbout);   // the page keeps its device token at the same address (start.js, adoptKey)
            Assert.Contains("only need the link", RemotePanelPresenter.OffLine);
        }

        [Fact]
        public void The_code_choice_maps_to_its_link_and_the_watch_link_falls_back_to_the_join_link()
        {
            Assert.Equal(Home, HostFlow.LinkFor(QrLink.Home, Home, Far, Watch));
            Assert.Equal(Far, HostFlow.LinkFor(QrLink.Player, Home, Far, Watch));
            Assert.Equal(Watch, HostFlow.LinkFor(QrLink.Watch, Home, Far, Watch));
            Assert.Equal(Far, HostFlow.LinkFor(QrLink.Watch, Home, Far, null));
        }

        [Fact]
        public void Status_lines_use_plain_words()
        {
            bool bad;
            Assert.Null(HostFlow.InternetLine(new RemotePanelModel { Available = true, State = RemotePanelState.Off }, out bad));
            Assert.Equal("Remote play is on (internet play)", HostFlow.InternetLine(new RemotePanelModel { Available = true, State = RemotePanelState.On }, out bad));
            Assert.False(bad);
            // On, but the game lost its line to the relay: red, so the host does not send a link that opens nothing.
            Assert.Equal("Remote play: the relay is not answering", HostFlow.InternetLine(new RemotePanelModel { Available = true, State = RemotePanelState.On, LinkDown = true }, out bad));
            Assert.True(bad);
            Assert.Equal("Remote play is not working", HostFlow.InternetLine(new RemotePanelModel { Available = true, State = RemotePanelState.Failed }, out bad));
            Assert.True(bad);
            Assert.Null(HostFlow.SharingLine(new ShareStatus { PageOpen = true }));
            Assert.Equal("Sharing the game", HostFlow.SharingLine(new ShareStatus { On = true }));
            Assert.Equal("Sharing the game · 2 watching", HostFlow.SharingLine(new ShareStatus { On = true, Watching = 2 }));
        }

        [Fact]
        public void Remote_play_off_text_names_the_relay_and_says_what_it_does()
        {
            string said = HostFlow.AwayOffText("play.ashmatonia.dev");
            Assert.Contains("relay play.ashmatonia.dev", said);
            Assert.Contains("server", said);
            Assert.Contains("passes messages", said);
            Assert.DoesNotContain("relay", HostFlow.AwayOffText(null));
        }
    }
}
