using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// The HOST CONTROLLER QR (Coop/Hub/HostClaim.cs, docs/host-panel-flow.md): a one-time code in the link's fragment,
    /// sent inside the sealed hello. Live code = one confirm on the PC, then the host seat. Used, expired, closed or wrong = a
    /// normal join as a player (Let Them In) with a plain reason. The join rules for everyone else are unchanged.
    /// </summary>
    public class HostClaimTests
    {
        private const int Phone = 20, Other = 21;

        private static Rig Table()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true); // nobody on a phone yet: the Rig's host connection would count as one
            r.Net.Clear();
            return r;
        }

        /// <summary>A new phone says hello with the code; returns the hub's welcome.</summary>
        private static JsonElement Scan(Rig r, int conn, string code, string name = "", string device = "Pixel 7")
        {
            string sid = r.OpenSealed(conn, "192.168.1.60");
            r.Say(conn, new { type = "hello", token = "", name, peer = sid, claim = code, device });
            r.Hub.Pump();
            return r.Net.Last(conn, "welcome");
        }

        private static string Status(JsonElement w) { return w.GetProperty("status").GetString(); }

        /// <summary>The phone waits as an ordinary player: told why, in the list as "wants to join", never as the host's phone.</summary>
        private static void AssertPlayerJoin(Rig r, JsonElement w, int waiting)
        {
            Assert.Equal("pending", Status(w));
            Assert.False(w.TryGetProperty("hostClaim", out _));
            Assert.StartsWith(CoopHub.HostClaimStale, w.GetProperty("message").GetString());
            Assert.Equal(waiting, r.Hub.GetPendingDetails().Count);
            Assert.False(r.Hub.GetPendingDetails().Last().HostClaim);
            Assert.False(r.Hub.HostOnPhone);
        }

        [Fact]
        public void The_hosts_own_phone_gets_in_when_the_waiting_list_and_the_table_are_full()
        {
            var r = Table();
            for (int i = 0; i < CoopHub.MaxPendingJoins; i++) r.Connect(30 + i, "", "Guest " + i, "192.168.1." + (70 + i));
            string code = r.Hub.IssueHostClaim();
            Assert.Equal("pending", Status(Scan(r, Phone, code)));
            foreach (var p in r.S.PendingJoins()) if (!r.Hub.IsHostClaim(p.PendingId, out _)) r.Hub.ApprovePending(p.PendingId); // fills every guest seat
            r.Hub.NetClosed(Phone);
            Assert.Equal("pending", Status(Scan(r, Other, r.Hub.IssueHostClaim())));      // all four seats taken: the host's phone needs none
            int mine = r.S.PendingJoins().Last().PendingId;
            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(mine).Code);
        }

        [Fact]
        public void A_live_code_still_waits_for_one_confirm_on_the_pc_then_the_phone_has_the_host_seat()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            Assert.Equal(22, code.Length);
            Assert.Equal(HostQrState.Live, State(r));
            var w = Scan(r, Phone, code);
            Assert.Equal("pending", Status(w));
            Assert.True(w.GetProperty("hostClaim").GetBoolean());
            Assert.Equal(CoopHub.HostClaimWait, w.GetProperty("message").GetString());
            Assert.Equal(HostQrState.Waiting, State(r));
            var d = r.Hub.GetPendingDetails().Single();
            Assert.True(d.HostClaim);
            Assert.Equal("Pixel 7", d.Device);
            Assert.Equal("Ash", d.Name);                                   // no name typed: the host's own
            Assert.Equal("Your phone (Pixel 7) wants to be the host controller", HostFlow.ClaimAsk(d.Device));
            // The code alone gives nothing: no seat, no view, no host powers, however long it waits.
            Assert.False(r.Hub.HostOnPhone);
            Assert.Equal(0, w.GetProperty("seat").GetInt32());
            r.Show(Fight.Select(Fight.Vann));
            r.Say(Phone, new { type = "join", id = d.Id, ok = true });   // and it cannot press Yes for itself
            r.Say(Phone, new { type = "panel" });
            r.Step();
            Assert.Empty(r.Net.For(Phone, "view"));
            Assert.Equal("pending", Status(r.Net.Last(Phone, "welcome")));
            Assert.False(r.Hub.HostOnPhone);
            Assert.Single(r.Hub.GetPendingDetails());

            Assert.Equal(JoinCode.Seated, r.Hub.ClaimHost(d.Id).Code);    // "Yes, That's Me"
            var seated = r.Net.Last(Phone, "welcome");
            Assert.Equal("seated", Status(seated));
            Assert.Equal(Session.HostSeat, seated.GetProperty("seat").GetInt32());
            Assert.True(r.Hub.HostOnPhone);
            Assert.Empty(r.Hub.GetPendingDetails());
            Assert.Equal(HostQrState.Done, State(r));
            Assert.DoesNotContain(r.Log, l => l.Contains(code));          // the code is never logged
        }

        [Fact]
        public void Accept_from_anywhere_on_a_claim_gives_the_host_seat_not_a_guest_seat()
        {
            var r = Table();
            Scan(r, Phone, r.Hub.IssueHostClaim());
            int id = r.Hub.GetPendingDetails().Single().Id;
            Assert.Equal(Session.HostSeat, r.Hub.ApprovePending(id).Seat);
        }

        [Fact]
        public void The_code_works_once_and_a_second_phone_joins_as_a_player_with_a_plain_reason()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            Scan(r, Phone, code);
            AssertPlayerJoin(r, Scan(r, Other, code, "Quinn"), 2);
            Assert.True(r.Hub.GetPendingDetails()[0].HostClaim);          // only the first phone waits for "Yes, That's Me"
            int second = r.Hub.GetPendingDetails()[1].Id;
            Assert.Equal(2, r.Hub.ApprovePending(second).Seat);           // Let Them In on the second = a guest seat, never the host's
        }

        [Fact]
        public void The_code_runs_out_after_two_minutes()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            r.Clock.NowMs += CoopHub.HostClaimMs - 1000;
            Assert.Equal(1000, r.Hub.HostClaimLeftMs);
            Assert.Equal("Works once, for 0:01", HostFlow.HostLeft(r.Hub.HostClaimLeftMs));
            r.Clock.NowMs += 1000;
            Assert.Null(r.Hub.HostClaimCode);
            Assert.Equal(HostQrState.Dead, State(r));
            AssertPlayerJoin(r, Scan(r, Phone, code, "Quinn"), 1);
        }

        [Fact]
        public void Closing_the_panel_step_kills_the_code_and_a_new_code_kills_the_old_one()
        {
            var r = Table();
            string first = r.Hub.IssueHostClaim();
            string second = r.Hub.IssueHostClaim();
            Assert.NotEqual(first, second);
            AssertPlayerJoin(r, Scan(r, Phone, first, "Quinn"), 1);
            r.Hub.EndHostClaim();
            Assert.False(r.Hub.HostClaimIssued);
            Assert.Equal(HostQrState.Off, State(r));
            AssertPlayerJoin(r, Scan(r, Other, second, "Dana"), 2);
        }

        [Fact]
        public void A_wrong_code_does_not_use_up_the_live_one()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            AssertPlayerJoin(r, Scan(r, Other, "AAAAAAAAAAAAAAAAAAAAAA", "Quinn"), 1);
            var w = Scan(r, Phone, code);
            Assert.Equal("pending", Status(w));
            Assert.True(w.GetProperty("hostClaim").GetBoolean());
        }

        [Fact]
        public void No_on_the_pc_refuses_the_phone_and_the_code_is_spent()
        {
            var r = Table();
            Scan(r, Phone, r.Hub.IssueHostClaim());
            int id = r.Hub.GetPendingDetails().Single().Id;
            Assert.True(r.Hub.RejectPending(id));
            Assert.Equal("rejected", Status(r.Net.Last(Phone, "welcome")));
            Assert.False(r.Hub.HostOnPhone);
            Assert.False(r.Hub.HostClaimWaiting);
            Assert.Equal(HostQrState.Dead, State(r));
        }

        [Fact]
        public void Without_a_code_the_join_rules_are_unchanged_and_a_plain_link_ignores_a_code()
        {
            var r = Table();
            r.Hub.IssueHostClaim();
            var w = Scan(r, Phone, null, "Quinn");
            Assert.Equal("pending", Status(w));
            Assert.False(w.TryGetProperty("hostClaim", out _));
            Assert.DoesNotContain("host controller", w.GetProperty("message").GetString());
            Assert.False(r.Hub.GetPendingDetails().Single().HostClaim);
            Assert.NotNull(r.Hub.HostClaimCode);                             // the live code is untouched

            var plain = new Rig(seatEveryone: false, sealedLinks: false);
            string code = plain.Hub.IssueHostClaim();
            plain.Hub.NetConnected(Phone);
            plain.Say(Phone, new { type = "hello", token = "", name = "Ash", claim = code });
            plain.Hub.Pump();
            Assert.Equal("pending", Status(plain.Net.Last(Phone, "welcome")));   // only the sealed channel carries a code:
            Assert.False(plain.Hub.GetPendingDetails().Single().HostClaim);      // here it is an ordinary player waiting
            Assert.NotNull(plain.Hub.HostClaimCode);                             // and the code was not spent
        }

        [Fact]
        public void Reconnecting_while_waiting_keeps_the_confirm()
        {
            var r = Table();
            var w = Scan(r, Phone, r.Hub.IssueHostClaim());
            string token = w.GetProperty("token").GetString();
            string sid = r.OpenSealed(Other, "192.168.1.60");
            r.Say(Other, new { type = "hello", token, name = "", peer = sid });
            r.Hub.Pump();
            var again = r.Net.Last(Other, "welcome");
            Assert.Equal("pending", Status(again));
            Assert.True(again.GetProperty("hostClaim").GetBoolean());
        }

        private static HostQrState State(Rig r)
        {
            return HostFlow.HostQr(r.Hub.HostClaimIssued, r.Hub.HostClaimLeftMs, r.Hub.HostClaimWaiting, r.Hub.HostClaimUsed, r.Hub.HostOnPhone);
        }

        // ------------------------------------------------------------ the panel's rules

        [Fact]
        public void The_host_code_rides_in_the_fragment_after_the_key_and_only_on_a_sealed_link()
        {
            Assert.Equal("http://192.168.1.23:26953/#k=abc&h=CODE", HostFlow.HostLink("http://192.168.1.23:26953/#k=abc", "CODE"));
            Assert.Null(HostFlow.HostLink("http://192.168.1.23:26953/?t=old", "CODE"));
            Assert.Null(HostFlow.HostLink("http://192.168.1.23:26953/#k=abc", null));
            Assert.Null(HostFlow.HostLink(null, "CODE"));
        }

        [Fact]
        public void The_host_code_uses_the_wifi_link_first_and_the_remote_play_link_without_one()
        {
            const string home = "http://192.168.1.23:26953/#k=abc", far = "https://play.example/g/room/#k=abc";
            Assert.Equal(QrLink.Home, HostFlow.Room(home, false, far, true).Qr);
            Assert.Equal(QrLink.Player, HostFlow.Room(null, false, far, true).Qr);
            Assert.Equal("Show the Remote Play Link Instead", HostFlow.Room(home, false, far, true).Swap);
            Assert.NotNull(HostFlow.Room(null, true, null, true).Problem);
        }

        [Fact]
        public void The_host_qr_has_its_own_label()
        {
            Assert.Equal("HOST ONLY", HostFlow.QrTitle(QrLink.Host));
            Assert.NotEqual(HostFlow.QrTitle(QrLink.Player), HostFlow.QrTitle(QrLink.Host));
            Assert.NotEqual(HostFlow.QrTitle(QrLink.Watch), HostFlow.QrTitle(QrLink.Host));
            // "Works once" is said once, by the countdown under the code, not twice.
            Assert.DoesNotContain("Works once", HostFlow.QrAbout(QrLink.Host));
            Assert.Equal("Works once, for 5:00", HostFlow.HostLeft(CoopHub.HostClaimMs));
            Assert.Contains("never send it", HostFlow.QrAbout(QrLink.Host));
        }

        [Fact]
        public void The_host_code_is_covered_while_the_screen_is_shared_until_show_anyway()
        {
            Assert.False(HostFlow.CoverHostQr(null, false));
            Assert.False(HostFlow.CoverHostQr(new ShareStatus { PageOpen = true }, false));   // the share window alone shows nothing
            Assert.True(HostFlow.CoverHostQr(new ShareStatus { On = true }, false));
            Assert.False(HostFlow.CoverHostQr(new ShareStatus { On = true }, true));
        }

        [Fact]
        public void F8_opens_on_the_hosts_phone_until_one_was_connected_or_later_was_pressed()
        {
            Assert.True(HostFlow.AskForPhone(PanelTab.Connect, false, false, false));
            Assert.False(HostFlow.AskForPhone(PanelTab.Players, false, false, false)); // never in the way of who is here
            Assert.False(HostFlow.AskForPhone(PanelTab.Connect, true, false, false));  // the friends' way is chosen: past it
            Assert.False(HostFlow.AskForPhone(PanelTab.Connect, false, true, false));  // a phone that fell asleep does not bring it back
            Assert.False(HostFlow.AskForPhone(PanelTab.Connect, false, false, true));
        }

        [Fact]
        public void The_phone_page_goes_on_by_itself_once_the_phone_is_in()
        {
            Assert.True(HostFlow.PhoneDone(HostQrState.Done, true, true));
            Assert.True(HostFlow.PhoneDone(HostQrState.Live, true, false));  // came in as "This is my own phone"
            Assert.False(HostFlow.PhoneDone(HostQrState.Live, true, true));  // replacing: the old phone is still in
            Assert.False(HostFlow.PhoneDone(HostQrState.Waiting, false, false));
            Assert.False(HostFlow.PhoneDone(HostQrState.Dead, false, false));
        }

        [Fact]
        public void The_host_code_state_follows_the_hub()
        {
            Assert.Equal(HostQrState.Off, HostFlow.HostQr(false, 0, false, false, true));
            Assert.Equal(HostQrState.Dead, HostFlow.HostQr(true, 0, false, true, false));    // used and refused
            Assert.Equal(HostQrState.Dead, HostFlow.HostQr(true, 0, false, false, true));    // ran out, an older phone still in
        }
    }
}
