using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Host panel actions (accept, reject, claim) and PIN, kick, who is connecting, takeover and owners.
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ host panel actions

        public const string NoLongerWaiting = "That device is no longer waiting.";

        /// <summary>Set by the bridge: the guard's sentence about group-vote controls it could not hook, or null (InputGuard/VoteGaps.cs).</summary>
        public Func<string> VoteGaps;

        public JoinResult ApprovePending(int pendingId)
        {
            if (IsViewerId(pendingId))                           // a watcher in the same Accept list: Hub/Viewers.cs
                return ApproveViewer(pendingId) ? new JoinResult { Code = JoinCode.Seated, Message = "" } : new JoinResult { Code = JoinCode.Rejected, Message = "That device is no longer waiting." };
            string device;
            if (IsHostClaim(pendingId, out device)) return ClaimHost(pendingId);   // it came with the host code: Yes = the host seat
            if (!IsPending(pendingId)) return new JoinResult { Code = JoinCode.Rejected, Message = NoLongerWaiting }; // expired or refused
            // The phone may be asleep right now (no connection): the seat is made all the same and is theirs when it
            // wakes (its token opens it). Until then it shows as Away and holds votes like any away player: the banner
            // and F8 tell the host to play for them or remove them.
            JoinResult j = _session.ApproveSeat(Session.HostSeat, pendingId);
            if (j.Code != JoinCode.Seated) return j;
            _log("host accepted " + _session.NameOf(j.Seat) + " as seat " + j.Seat);
            foreach (var c in new List<Conn>(_conns.Values))
                if (c.PendingId == pendingId) Seat(c, j);
            return j;
        }

        /// <summary>A waiting request with no connection (the phone is asleep, the tab closed) is dropped after this long.</summary>
        public const int PendingExpiresMs = 5 * 60 * 1000;
        /// <summary>Added to the name in the host's list while no connection holds the request.</summary>
        public const string PhoneAsleep = " (phone asleep)";

        /// <summary>Waiting request -> when its last connection closed. Not in here = a device is connected for it.</summary>
        private readonly Dictionary<int, long> _pendingAlone = new Dictionary<int, long>();

        private bool IsPending(int pendingId)
        {
            foreach (var p in _session.PendingJoins()) if (p.PendingId == pendingId) return true;
            return false;
        }

        private bool PendingHeld(int pendingId)
        {
            foreach (var c in _conns.Values) if (c.PendingId == pendingId && !c.Closed) return true;
            return false;
        }

        private string PendingName(PendingJoin p) { return _pendingAlone.ContainsKey(p.PendingId) ? p.Name + PhoneAsleep : p.Name; }

        /// <summary>
        /// Once a second: a waiting request survives its connection closing (screen lock, Wi-Fi blip; the phone's token
        /// resumes it, no PIN again) and shows as asleep in the host's list; after <see cref="PendingExpiresMs"/> without
        /// a connection it is dropped.
        /// </summary>
        private void TickPending(long now)
        {
            bool changed = false;
            var live = new HashSet<int>();
            foreach (var p in _session.PendingJoins())
            {
                live.Add(p.PendingId);
                long since;
                bool alone = _pendingAlone.TryGetValue(p.PendingId, out since);
                if (PendingHeld(p.PendingId)) { if (alone) { _pendingAlone.Remove(p.PendingId); changed = true; } }
                else if (!alone) { _pendingAlone[p.PendingId] = now; changed = true; }
                else if (now - since >= PendingExpiresMs) DropPending(p.PendingId, "no device connected for it for " + (PendingExpiresMs / 60000) + " minutes");
            }
            foreach (int id in new List<int>(_pendingAlone.Keys)) if (!live.Contains(id) || !IsPending(id)) { _pendingAlone.Remove(id); changed = true; }
            if (changed) { _viewerRev++; _pendingDetails = null; }
        }

        private void DropPending(int pendingId, string why)
        {
            if (!_session.RejectPending(Session.HostSeat, pendingId)) return;
            HostClaimDone(pendingId);
            _pendingDetails = null;
            _log("waiting device " + pendingId + " dropped: " + why);
        }

        /// <summary>The host plays from a phone right now.</summary>
        public bool HostOnPhone { get { foreach (var c in _conns.Values) if (c.Seat == Session.HostSeat && !c.Closed) return true; return false; } }

        /// <summary>The host pressed "This is me" beside a waiting device.</summary>
        public JoinResult ClaimHost(int pendingId)
        {
            if (IsViewerId(pendingId)) return new JoinResult { Code = JoinCode.Rejected, Message = "A watcher cannot be the host's phone." };
            if (!IsPending(pendingId)) return new JoinResult { Code = JoinCode.Rejected, Message = NoLongerWaiting }; // expired or refused
            JoinResult j = _session.ClaimHostSeat(pendingId);
            if (j.Code != JoinCode.Seated) return j;
            HostClaimDone(pendingId);
            _log("the host plays from a phone");
            foreach (var c in new List<Conn>(_conns.Values))
                if (c.PendingId == pendingId) Seat(c, j);
            return j;
        }

        public bool RejectPending(int pendingId)
        {
            if (IsViewerId(pendingId)) return RejectViewer(pendingId);
            if (!_session.RejectPending(Session.HostSeat, pendingId)) return false;
            HostClaimDone(pendingId);
            foreach (var c in _conns.Values)
            {
                if (c.PendingId != pendingId) continue;
                c.PendingId = 0;
                Remember(_refused, _refusedOrder, c.Token);
                SendWelcome(c, "rejected", c.Token, 0, "", "The host did not accept this device.");
            }
            return true;
        }

        // ------------------------------------------------------------ PIN, kick, who is connecting

        /// <summary>The PIN new devices must give, or null when none is required.</summary>
        public string Pin { get { return _pin; } }
        public bool PinRequired { get { return _pin != null; } }

        /// <summary>Whole seconds until new devices may try again after too many wrong PINs; 0 = not paused.</summary>
        public int JoinsPausedSeconds
        {
            get
            {
                long left = _joinsPausedUntilMs - _clock.NowMs;
                return _pin == null || left <= 0 ? 0 : (int)((left + 999) / 1000);
            }
        }

        /// <summary>
        /// Six digits = require that PIN from every new device; null or "" = no PIN. Anything else is refused
        /// (false, nothing changes). A changed PIN starts the wrong-PIN counting afresh. Devices already seated
        /// or waiting are not asked again.
        /// </summary>
        public bool SetPin(string sixDigitsOrNull)
        {
            string pin = string.IsNullOrEmpty(sixDigitsOrNull) ? null : sixDigitsOrNull;
            if (pin != null)
            {
                if (pin.Length != 6) return false;
                foreach (char ch in pin) if (ch < '0' || ch > '9') return false;
            }
            if (pin == _pin) return true;
            _pin = pin;
            _wrongPins.Clear();
            _joinsPausedUntilMs = long.MinValue / 2;
            _log(pin == null ? "PIN switched off" : "PIN switched on");
            return true;
        }

        /// <summary>Six digits, each PIN equally likely, leading zeros included. From the system's secure random source. Any thread.</summary>
        public static string GeneratePin()
        {
            var b = new byte[4];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                while (true)
                {
                    rng.GetBytes(b);
                    uint v = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
                    if (v >= 4294000000u) continue; // 4294 * 1 000 000: throw the uneven top away
                    return (v % 1000000u).ToString("D6", CultureInfo.InvariantCulture);
                }
            }
        }

        /// <summary>The game is closing: every phone is told, so it says so instead of trying to reconnect. Returns how many.</summary>
        public int SayGameOver()
        {
            int told = 0;
            foreach (var c in _conns.Values)
            {
                if (c.Closed || c.Seat == 0) continue;
                Send(c, new JsonOut().Obj().Str("type", "bye").Bool("over", true).Str("message", "The host closed the game. Next time, scan the new code on their screen or ask the host for a new link.").EndObj().ToString());
                told++;
            }
            return told;
        }

        /// <summary>
        /// Makes a new link key: old links and QR codes stop working at once and every sealed connection is closed
        /// (the page shows "ask the host for a new link"). Seats and device tokens are kept, so a player who opens
        /// the new link is back in their seat without a new Accept.
        /// </summary>
        public void RotateKey()
        {
            foreach (var c in _conns.Values)
            {
                if (c.Channel == null || c.Closed) continue;
                Send(c, new JsonOut().Obj().Str("type", "bye").Str("message", "The host made a new link. Ask the host for it.").EndObj().ToString());
                CloseConn(c, 1000, "new link");
            }
            _key = new KeyBox(SealedChannel.NewKey());
            _log("new link key " + _key.Id + "; earlier links no longer work");
        }

        /// <summary>
        /// Host removes a guest's device(s) from a seat: they get "bye" and are closed, and the seat shows Away.
        /// With <paramref name="forget"/> false the seat and its heroes stay and the device may simply come back
        /// (its token still opens the seat). With true the seat is freed (Session.FreeSeat: its heroes go to the
        /// host) and its token is no longer honoured: the device must join again (PIN, host Accept) and gets a
        /// clean seat. False for the host seat or a seat that does not exist.
        /// </summary>
        public bool KickSeat(int seat, bool forget = false)
        {
            if (seat == Session.HostSeat || !_session.SeatExists(seat)) return false;
            int closed = 0;
            foreach (var c in _conns.Values)
            {
                if (c.Seat != seat) continue;
                c.Seat = 0;
                Send(c, new JsonOut().Obj().Str("type", "bye").Str("message", Kicked).EndObj().ToString());
                CloseConn(c, 1000, "removed by the host");
                closed++;
            }
            _session.MarkAway(seat);
            string token;
            if (forget && _seatTokens.TryGetValue(seat, out token)) Remember(_forgotten, _forgottenOrder, token);
            _log("host removed seat " + seat + " (" + _session.NameOf(seat) + "): " + closed + " connection(s) closed" + (forget ? ", device forgotten" : ""));
            if (forget) _session.FreeSeat(Session.HostSeat, seat);
            if (forget && _director != null) _director.ForgetSeat(seat); // its "ready" and region wish at the Inn go with it
            return true;
        }

        private static List<uint> LivingHeroIds(PartySnapshot snap)
        {
            var ids = new List<uint>();
            foreach (HeroSheet h in snap.Heroes) if (h != null && h.Alive) ids.Add(h.Id);
            return ids;
        }

        /// <summary>
        /// The devices waiting for Accept, with how each one reached this PC. Same ids and order as
        /// <c>Panel.Pending</c>. The same list object is returned until something changes. Do not modify.
        /// </summary>
        public List<PendingDetail> GetPendingDetails()
        {
            ulong v = _session.Version + ((ulong)(uint)_viewerRev << 32);
            if (_pendingDetails != null && v == _pendingDetailsAt) return _pendingDetails;
            var list = new List<PendingDetail>();
            var live = new HashSet<int>();
            foreach (var j in _session.PendingJoins())
            {
                Where w;
                if (!_pendingWhere.TryGetValue(j.PendingId, out w)) w = new Where { How = UnknownHow, From = "" };
                string device;
                bool claim = IsHostClaim(j.PendingId, out device);
                list.Add(new PendingDetail { Id = j.PendingId, Name = PendingName(j), How = w.How, From = w.From, HostClaim = claim, Device = claim ? device : null });
                live.Add(j.PendingId);
            }
            foreach (var x in _viewers.Values)
                if (!x.Approved) list.Add(new PendingDetail { Id = x.Id, Name = x.Name, How = x.How, From = x.From, Watch = true });
            if (_pendingWhere.Count > live.Count)
                foreach (int id in new List<int>(_pendingWhere.Keys)) if (!live.Contains(id)) _pendingWhere.Remove(id);
            _pendingDetailsAt = v;
            return _pendingDetails = list;
        }

        /// <summary>
        /// Every seat with how its device last connected, for the "connected devices" list and its Kick buttons.
        /// The same list object is returned until something changes. Do not modify.
        /// </summary>
        public List<SeatDetail> GetSeatDetails()
        {
            ulong v = _session.Version + _whereRev;
            if (_seatDetails != null && v == _seatDetailsAt) return _seatDetails;
            var list = new List<SeatDetail>();
            for (int seat = 1; seat <= Session.MaxSeats; seat++)
            {
                if (!_session.SeatExists(seat)) continue;
                Where w;
                bool known = _seatWhere.TryGetValue(seat, out w);
                list.Add(new SeatDetail
                {
                    Seat = seat, Name = _session.NameOf(seat), IsHost = seat == Session.HostSeat,
                    Connected = _session.StateOf(seat) == SeatState.Connected,
                    How = known ? w.How : seat == Session.HostSeat ? "this PC" : UnknownHow, From = known ? w.From : "",
                    CanKick = seat != Session.HostSeat
                });
            }
            _seatDetailsAt = v;
            return _seatDetails = list;
        }

        public const string UnknownHow = "unknown";
        private List<PendingDetail> _pendingDetails;
        private ulong _pendingDetailsAt;
        private int _derivedViewerRev;
        private List<SeatDetail> _seatDetails;
        private ulong _seatDetailsAt;
        private ulong _whereRev;

        /// <summary>
        /// Words for the Accept prompt. "this PC", "home network" (shown in full), "internet (direct)" and
        /// "internet (tunnel)" (shown as the first half only, e.g. "203.0.x.x"). The tunnel's address is what the
        /// tunnel reported, which is not proof. Public so tests and the panel can use the same words.
        /// </summary>
        public static void DescribeAddress(string peerAddress, bool viaProxy, string displayRemote, out string how, out string from)
        {
            Where w = Describe(peerAddress, viaProxy, displayRemote);
            how = w.How;
            from = w.From;
        }

        private static Where Describe(string peerAddress, bool viaProxy, string displayRemote)
        {
            System.Net.IPAddress ip;
            if (viaProxy)
            {
                bool parsed = System.Net.IPAddress.TryParse(displayRemote ?? "", out ip);
                return new Where { How = HowTunnel, From = parsed ? Shorten(ip) : "address not reported" };
            }
            if (string.IsNullOrEmpty(peerAddress) || !System.Net.IPAddress.TryParse(peerAddress, out ip)) return new Where { How = UnknownHow, From = "" };
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (System.Net.IPAddress.IsLoopback(ip)) return new Where { How = "this PC", From = "this PC" };
            if (IsHomeRange(ip)) return new Where { How = "home network", From = ip.ToString() };
            return new Where { How = HowDirect, From = Shorten(ip) };
        }

        private static bool IsHomeRange(System.Net.IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
            return b.Length == 16 && ((b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)); // fc00::/7, fe80::/10
        }

        /// <summary>Enough to recognise a friend's provider, not enough to find their house: "203.0.x.x", "2001:db8:x:x".</summary>
        private static string Shorten(System.Net.IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (System.Net.IPAddress.IsLoopback(ip) || IsHomeRange(ip)) return ip.ToString();
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4) return b[0] + "." + b[1] + ".x.x";
            return ((b[0] << 8) | b[1]).ToString("x", CultureInfo.InvariantCulture) + ":" + ((b[2] << 8) | b[3]).ToString("x", CultureInfo.InvariantCulture) + ":x:x";
        }

        /// <summary>Compares without stopping at the first difference, so timing says nothing about how much was right.</summary>
        private static bool TextEquals(string given, string expected)
        {
            if (given == null || expected == null || expected.Length == 0) return false;
            int diff = given.Length ^ expected.Length;
            for (int i = 0; i < expected.Length; i++) diff |= (i < given.Length ? given[i] : '\0') ^ expected[i];
            return diff == 0;
        }

        public ActionResult SetTakeover(int seat, bool on) { return _session.SetTakeover(Session.HostSeat, seat, on); }

        /// <summary>Gives the hero to the next existing seat after its current owner.</summary>
        public ActionResult CycleOwner(uint heroId)
        {
            int owner = _session.OwnerOf(heroId);
            int next = owner;
            for (int i = 1; i <= Session.MaxSeats; i++)
            {
                int s = (owner - 1 + i) % Session.MaxSeats + 1;
                if (_session.SeatExists(s)) { next = s; break; }
            }
            return _session.AssignHero(Session.HostSeat, heroId, next);
        }

        /// <summary>The "view" message this seat would get right now.</summary>
        public string BuildViewJson(int seat) { return BuildView(seat, Stamp); }

        /// <summary>
        /// What the icon harvester should look for. In a fight: the fight itself. Outside one: one party hero at
        /// a time (changing every few seconds) dressed up as "this hero is choosing", listing every skill on the
        /// sheet, because the harvester only takes fight pictures. The same object is returned until it changes.
        /// </summary>
        public CombatSnapshot IconFeed()
        {
            CombatSnapshot real = _tracker.Snapshot;
            PartySnapshot p = _partySnap;
            IIconIndex icons = Icons;
            CombatSnapshot camp = real.InCombat || icons == null || Camp == null ? null : Camp.IconFeed(icons);
            if (camp != null) { _iconFeedKey = null; _iconFeedAt = -1; return _iconFeed = camp; }
            if (real.InCombat || p == null || icons == null) { _iconFeedKey = null; _iconFeedAt = -1; return _iconFeed = real; }

            // Worked out again only when a picture arrived, the sheets changed, or it is the next hero's turn.
            long slot = _clock.NowMs / IconFeedRotateMs;
            long at = unchecked(slot * 1000003L + (long)_partyRev * 1009L + icons.Revision);
            if (at == _iconFeedAt && _iconFeedKey != null && _iconFeed != null) return _iconFeed;
            if (at == _iconFeedAt && _iconFeedKey == null) return _iconFeed = real;
            _iconFeedAt = at;

            var need = new List<HeroSheet>();
            foreach (HeroSheet h in p.Heroes)
            {
                if (h == null) continue;
                foreach (SheetSkill k in h.Skills)
                {
                    string key = k == null ? null : IconStore.Key(IconStore.Skill, k.Id);
                    if (key != null && !icons.Has(key)) { need.Add(h); break; }
                }
            }
            if (need.Count == 0) { _iconFeedKey = null; return _iconFeed = real; }

            HeroSheet pick = need[(int)(slot % need.Count)];
            string feedKey = pick.Id.ToString(CultureInfo.InvariantCulture) + "@" + _partyRev.ToString(CultureInfo.InvariantCulture);
            if (feedKey == _iconFeedKey && _iconFeed != null) return _iconFeed;
            var s = new CombatSnapshot { InCombat = true, IsSelectState = true, CurrentActorIsPlayerControlled = true, CurrentActorId = pick.Id, BattleState = "ICON_FEED" };
            foreach (HeroSheet h in p.Heroes)
                if (h != null)
                    s.Actors.Add(new ActorSnapshot { Id = h.Id, DataId = h.DataId, Name = h.Name, ClassName = h.ClassName, Team = 0, Alive = h.Alive, InParty = true, Controller = "INPUT" });
            foreach (SheetSkill k in pick.Skills)
                if (k != null && !string.IsNullOrEmpty(k.Id)) s.Skills.Add(new SkillSnapshot { SkillId = k.Id, DisplayName = k.Name });
            _iconFeedKey = feedKey;
            return _iconFeed = s;
        }
    }
}
