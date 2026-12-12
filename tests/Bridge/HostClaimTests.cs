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
    /// sent inside the sealed hello. Live code = no PIN, then one confirm on the PC. Used, expired, closed or wrong = a
    /// normal join (PIN, Let Them In) with a plain reason. The join rules for everyone else are unchanged.
    /// </summary>
    public class HostClaimTests
    {
        private const string Pin = "482915";
        private const int Phone = 20, Other = 21;

        private static Rig Table()
        {
            var r = new Rig(seatEveryone: false, sealedLinks: true); // nobody on a phone yet: the Rig's host connection would count as one
            r.Hub.SetPin(Pin);
            r.Net.Clear();
            return r;
        }

        /// <summary>A new phone says hello with the code (and no PIN); returns the hub's welcome.</summary>
        private static JsonElement Scan(Rig r, int conn, string code, string name = "", string device = "Pixel 7")
        {
            string sid = r.OpenSealed(conn, "192.168.1.60");
            r.Say(conn, new { type = "hello", token = "", name, peer = sid, claim = code, device });
            r.Hub.Pump();
            return r.Net.Last(conn, "welcome");
        }

        private static string Status(JsonElement w) { return w.GetProperty("status").GetString(); }

        [Fact]
        public void A_live_code_skips_the_pin_and_waits_for_one_confirm_then_the_phone_has_the_host_seat()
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
            Assert.False(r.Hub.HostOnPhone);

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
        public void The_code_works_once_and_a_second_phone_gets_the_pin_with_a_plain_reason()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            Scan(r, Phone, code);
            var w = Scan(r, Other, code, "Quinn");
            Assert.Equal("pin", Status(w));
            Assert.StartsWith(CoopHub.HostClaimStale, w.GetProperty("message").GetString());
            Assert.Contains(CoopHub.PinPrompt, w.GetProperty("message").GetString());
            Assert.False(w.TryGetProperty("hostClaim", out _));
            Assert.Single(r.Hub.GetPendingDetails());                     // only the first phone waits
        }

        [Fact]
        public void The_code_runs_out_after_two_minutes()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            r.Clock.NowMs += CoopHub.HostClaimMs - 1000;
            Assert.Equal(1000, r.Hub.HostClaimLeftMs);
            Assert.Equal("Works once, for 0:01 more.", HostFlow.HostLeft(r.Hub.HostClaimLeftMs));
            r.Clock.NowMs += 1000;
            Assert.Null(r.Hub.HostClaimCode);
            Assert.Equal(HostQrState.Dead, State(r));
            Assert.Equal("pin", Status(Scan(r, Phone, code)));
            Assert.Empty(r.Hub.GetPendingDetails());
        }

        [Fact]
        public void Closing_the_panel_step_kills_the_code_and_a_new_code_kills_the_old_one()
        {
            var r = Table();
            string first = r.Hub.IssueHostClaim();
            string second = r.Hub.IssueHostClaim();
            Assert.NotEqual(first, second);
            Assert.Equal("pin", Status(Scan(r, Phone, first)));
            r.Hub.EndHostClaim();
            Assert.False(r.Hub.HostClaimIssued);
            Assert.Equal(HostQrState.Off, State(r));
            Assert.Equal("pin", Status(Scan(r, Other, second)));
        }

        [Fact]
        public void A_wrong_code_does_not_use_up_the_live_one()
        {
            var r = Table();
            string code = r.Hub.IssueHostClaim();
            Assert.Equal("pin", Status(Scan(r, Other, "AAAAAAAAAAAAAAAAAAAAAA")));
            Assert.Equal("pending", Status(Scan(r, Phone, code)));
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
            Assert.Equal("pin", Status(w));
            Assert.Equal(CoopHub.PinPrompt, w.GetProperty("message").GetString());

            var plain = new Rig(seatEveryone: false, sealedLinks: false);
            plain.Hub.SetPin(Pin);
            string code = plain.Hub.IssueHostClaim();
            plain.Hub.NetConnected(Phone);
            plain.Say(Phone, new { type = "hello", token = "", name = "Ash", claim = code });
            plain.Hub.Pump();
            Assert.Equal("pin", Status(plain.Net.Last(Phone, "welcome")));   // only the sealed channel carries a code
            Assert.NotNull(plain.Hub.HostClaimCode);                         // and it was not spent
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
            Assert.Equal(QrLink.Home, HostFlow.Room(home, false, far, null, true).Qr);
            Assert.Equal(QrLink.Player, HostFlow.Room(null, false, far, null, true).Qr);
            Assert.Equal("Show the Remote Play Link Instead", HostFlow.Room(home, false, far, null, true).Swap);
            Assert.NotNull(HostFlow.Room(null, true, null, null, true).Problem);
        }

        [Fact]
        public void The_host_qr_has_its_own_label()
        {
            Assert.Equal("HOST CONTROLLER QR (your phone)", HostFlow.QrTitle(QrLink.Host));
            Assert.NotEqual(HostFlow.QrTitle(QrLink.Player), HostFlow.QrTitle(QrLink.Host));
            Assert.NotEqual(HostFlow.QrTitle(QrLink.Watch), HostFlow.QrTitle(QrLink.Host));
            // "Works once" is said once, by the countdown under the code, not twice.
            Assert.DoesNotContain("Works once", HostFlow.QrAbout(QrLink.Host));
            Assert.StartsWith("Works once, for 5:00 more.", HostFlow.HostLeft(CoopHub.HostClaimMs));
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
        public void Host_guide_is_scan_then_confirm()
        {
            var g = HostFlow.HostGuide(HostQrState.Live);
            Assert.Equal(new[] { StepKind.HostScan, StepKind.HostConfirm }, g.ConvertAll(s => s.Kind));
            Assert.True(g[0].Current);
            g = HostFlow.HostGuide(HostQrState.Waiting);
            Assert.True(g[0].Done);
            Assert.True(g[1].Current);
            g = HostFlow.HostGuide(HostQrState.Done);
            Assert.True(g.TrueForAll(s => s.Done));
            Assert.Equal(HostQrState.Off, HostFlow.HostQr(false, 0, false, false, true));
            Assert.Equal(HostQrState.Dead, HostFlow.HostQr(true, 0, false, true, false));    // used and refused
            Assert.Equal(HostQrState.Dead, HostFlow.HostQr(true, 0, false, false, true));    // ran out, an older phone still in
        }
    }
}
