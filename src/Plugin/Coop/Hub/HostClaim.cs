using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The host's own phone as the host controller (docs/host-panel-flow.md, "Your phone as the host controller").
    /// The F8 panel asks for a one-time host claim code; the HOST CONTROLLER QR carries it after the link key, in the
    /// link's #fragment (<c>#k=KEY&amp;h=CODE</c>), so no server sees it, and the phone sends it only inside the sealed
    /// channel, in its hello (<c>claim</c>). The code: 128 random bits, one at a time (a new one replaces the old),
    /// single use, dead after <see cref="HostClaimMs"/> or as soon as the panel stops showing it (<see cref="EndHostClaim"/>).
    /// A phone with the live code asks for the host seat, and still waits in "Needs You Now" for one confirm on the PC
    /// ("Yes, That's Me" = <see cref="ClaimHost"/>, "No" = <see cref="RejectPending"/>). A wrong, used or expired code
    /// changes nothing: the phone joins like any new player (Let Them In) and is told why in plain words.
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs). Main thread only (Pump and the panel's queued actions).
    /// </summary>
    public sealed partial class CoopHub
    {
        public const long HostClaimMs = 300000;
        public const string HostClaimStale = "That host controller QR code has expired or was already used, so this phone joins like a player. Ask for a new host code on the PC (F8, Use My Phone as the Host Controller).";
        public const string HostClaimWait = "Confirm on the PC: press \"Yes, That's Me\" at the top of the F8 panel.";

        private string _claim;          // the live code; null = none
        private long _claimUntilMs;
        private bool _claimIssued;      // a code was made and the panel has not closed it yet (expired or used ones too)
        private bool _claimUsed;        // that code was used by a phone
        private readonly Dictionary<int, string> _claimWaiting = new Dictionary<int, string>(); // pending id -> what the phone says it is

        /// <summary>A new one-time code (22 base64url characters); the old one stops working. For the HOST CONTROLLER QR only.</summary>
        public string IssueHostClaim()
        {
            var b = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(b);
            _claim = Base64Url.Encode(b);
            _claimUntilMs = _clock.NowMs + HostClaimMs;
            _claimIssued = true;
            _claimUsed = false;
            _log("host controller code made (single use, " + HostClaimMs / 1000 + " s)");   // never the code itself
            return _claim;
        }

        /// <summary>The panel stopped showing the code (closed, Back, another tab): it dies now.</summary>
        public void EndHostClaim()
        {
            if (!_claimIssued) return;
            if (_claim != null) _log("host controller code closed unused");
            _claim = null;
            _claimIssued = false;
            _claimUsed = false;
        }

        /// <summary>The live code, or null (none, used, or out of time).</summary>
        public string HostClaimCode { get { return HostClaimLeftMs > 0 ? _claim : null; } }

        /// <summary>Milliseconds the live code has left; 0 = none.</summary>
        public long HostClaimLeftMs
        {
            get
            {
                if (_claim == null) return 0;
                long left = _claimUntilMs - _clock.NowMs;
                return left > 0 ? left : 0;
            }
        }

        /// <summary>A code was made and not closed by the panel (it may have run out or been used since).</summary>
        public bool HostClaimIssued { get { return _claimIssued; } }

        /// <summary>The code made last was used by a phone (it may have been refused since).</summary>
        public bool HostClaimUsed { get { return _claimUsed; } }

        /// <summary>A phone used the code and waits for "Yes, That's Me".</summary>
        public bool HostClaimWaiting { get { return _claimWaiting.Count > 0; } }

        /// <summary>This waiting device came with the host code; <paramref name="device"/> is what its page says it is ("Pixel 7"), a hint only.</summary>
        public bool IsHostClaim(int pendingId, out string device) { return _claimWaiting.TryGetValue(pendingId, out device); }

        /// <summary>True once, for the live code; it is used up either way it matches.</summary>
        private bool TakeHostClaim(string given)
        {
            string live = HostClaimCode;
            if (live == null) { _claim = null; return false; }
            if (!TextEquals(given, live)) return false;
            _claim = null;
            _claimUsed = true;
            return true;
        }

        /// <summary>
        /// The hello carried a claim. True = handled here (the phone now waits for the confirm, or was told why not).
        /// False = not a good code: <paramref name="note"/> says why, and the hello goes on as a normal join.
        /// </summary>
        private bool HostClaimHello(Conn c, Dictionary<string, string> m, string name, out string note)
        {
            note = null;
            string claim;
            if (c.Channel == null || !m.TryGetValue("claim", out claim) || string.IsNullOrEmpty(claim) || claim == "null") return false;
            if (claim.Length > 64 || !TakeHostClaim(claim))
            {
                _log("conn " + c.Id + " brought a host controller code that is not live; normal join");
                note = HostClaimStale;
                return false;
            }
            if (_session.PendingJoins().Count >= MaxPendingJoins) { SendWelcome(c, "rejected", "", 0, "", PendingFull); return true; }
            JoinResult j = _session.RequestJoin(_session.SessionToken, string.IsNullOrEmpty(name) ? _session.NameOf(Session.HostSeat) : name);
            if (j.Code != JoinCode.Pending) { SendWelcome(c, "rejected", "", 0, "", j.Message); return true; }
            string device;
            m.TryGetValue("device", out device);
            device = TextClean.Plain(device ?? "", "");
            if (device.Length > 24) device = device.Substring(0, 24);
            _claimWaiting[j.PendingId] = device;
            _log("conn " + c.Id + " used the host controller code (" + c.How + "); waiting for the host's confirm");
            Wait(c, j, HostClaimWait, true);
            return true;
        }

        /// <summary>The waiting place is gone (accepted, refused, claimed): forget that it came with the code.</summary>
        private void HostClaimDone(int pendingId)
        {
            if (_claimWaiting.Remove(pendingId)) _pendingDetails = null;
        }
    }
}
