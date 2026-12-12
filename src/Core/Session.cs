using System;
using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Core
{
    /// <summary>
    /// All co-op session state and rules. Single-threaded: every call must come from one thread.
    /// Decides who may do what and hands each game action to the caller exactly once; never touches the game itself.
    /// </summary>
    public sealed partial class Session
    {
        public const int HostSeat = 1;
        public const int MaxSeats = 4;
        public const int MaxNameLength = 24;
        public const int MaxActionIdLength = 64;
        public const int ActionLogSize = 64;
        public const int MaxNotices = 40;
        private const int MaxPending = 8;

        private sealed class SeatData
        {
            public int Number;
            public string Name;
            public string Token;
            public SeatState State;
            public long LastSeenMs;
            public bool Takeover;
            /// <summary>The controller's connection closed (MarkAway). A seat that only went quiet still has its line open.</summary>
            public bool LinkLost;
            public long LinkLostMs;
            public readonly Dictionary<string, ActionResult> Log = new Dictionary<string, ActionResult>();
            public readonly Queue<string> LogOrder = new Queue<string>();
        }

        private sealed class PendingData { public int Id; public string Name; public string Token; }

        private readonly IRandom _random;
        private readonly IClock _clock;
        private readonly SessionOptions _opt;
        private readonly SeatData[] _seats = new SeatData[MaxSeats + 1]; // index = seat number
        private readonly List<PendingData> _pending = new List<PendingData>();
        private readonly SortedDictionary<uint, int> _owners = new SortedDictionary<uint, int>();
        private readonly List<Notice> _notices = new List<Notice>();
        private int _nextId = 1;

        public Session(IRandom random, IClock clock, SessionOptions options = null)
        {
            _random = random ?? throw new ArgumentNullException(nameof(random));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _opt = options ?? new SessionOptions();
            SpendingMode = _opt.SpendingMode;
            SessionToken = NewToken();
            Version = 1;
        }

        /// <summary>Pairing secret for the QR code.</summary>
        public string SessionToken { get; private set; }
        /// <summary>Goes up on every change a controller could see.</summary>
        public ulong Version { get; private set; }
        public SpendingMode SpendingMode { get; private set; }

        // ---------- seats ----------

        /// <summary>Creates seat 1 with no approval step. Call once, from the host machine.</summary>
        public JoinResult CreateHostSeat(string name)
        {
            if (_seats[HostSeat] != null) return new JoinResult { Code = JoinCode.Rejected, Message = "The host seat already exists." };
            return Seated(AddSeat(HostSeat, name, NewToken()));
        }

        /// <summary>A new device asks to join. Wrong session token is rejected; otherwise it waits for the host.</summary>
        public JoinResult RequestJoin(string sessionToken, string name)
        {
            if (!TokenEquals(SessionToken, sessionToken)) return new JoinResult { Code = JoinCode.Rejected, Message = "Wrong pairing code." };
            if (FreeGuestSeat() == 0) return new JoinResult { Code = JoinCode.Full, Message = "All seats are taken. You can still watch: ask the host for the watch link." };
            if (_pending.Count >= MaxPending) return new JoinResult { Code = JoinCode.Full, Message = "Too many devices are waiting for the host." };
            var p = new PendingData { Id = _nextId++, Name = CleanName(name, null), Token = NewToken() };
            _pending.Add(p);
            Bump();
            return new JoinResult { Code = JoinCode.Pending, PendingId = p.Id, Token = p.Token, Message = "Waiting for the host to accept." };
        }

        public List<PendingJoin> PendingJoins()
        {
            var list = new List<PendingJoin>();
            foreach (var p in _pending) list.Add(new PendingJoin { PendingId = p.Id, Name = p.Name });
            return list;
        }

        /// <summary>Host accepts a waiting device. seatNumber 0 = lowest free guest seat.</summary>
        public JoinResult ApproveSeat(int actingSeat, int pendingId, int seatNumber = 0)
        {
            if (actingSeat != HostSeat) return new JoinResult { Code = JoinCode.Rejected, Message = "Only the host can accept players." };
            var p = _pending.Find(x => x.Id == pendingId);
            if (p == null) return new JoinResult { Code = JoinCode.Rejected, Message = "That join request is gone." };
            if (seatNumber == 0) seatNumber = FreeGuestSeat();
            if (seatNumber <= HostSeat || seatNumber > MaxSeats || _seats[seatNumber] != null)
                return new JoinResult { Code = JoinCode.Full, Message = "No free seat." };
            _pending.Remove(p);
            var s = AddSeat(seatNumber, p.Name, p.Token);
            AddNotice(s.Name + " joined as seat " + s.Number);
            return Seated(s);
        }

        /// <summary>Pressed on the PC: this waiting device is the host's own. It gets seat 1; a device that had it before no longer fits.</summary>
        public JoinResult ClaimHostSeat(int pendingId)
        {
            var p = _pending.Find(x => x.Id == pendingId);
            var s = _seats[HostSeat];
            if (p == null || s == null) return new JoinResult { Code = JoinCode.Rejected, Message = "That join request is gone." };
            _pending.Remove(p);
            s.Token = p.Token;
            _hostOnPhone = true;
            if (!string.IsNullOrEmpty(p.Name)) s.Name = p.Name;
            AddNotice(s.Name + " plays as host from a phone");
            return Seated(s);
        }

        public bool RejectPending(int actingSeat, int pendingId)
        {
            if (actingSeat != HostSeat || _pending.RemoveAll(x => x.Id == pendingId) == 0) return false;
            Bump();
            return true;
        }

        /// <summary>A device presents its stored token. Returns its seat, or Pending if the host has not accepted yet.</summary>
        public JoinResult Reconnect(string token)
        {
            SeatData found = null;
            PendingData waiting = null;
            // Check every entry so timing does not reveal which one matched.
            for (int i = 1; i <= MaxSeats; i++)
                if (_seats[i] != null && TokenEquals(_seats[i].Token, token)) found = _seats[i];
            foreach (var p in _pending)
                if (TokenEquals(p.Token, token)) waiting = p;
            if (found != null) { MarkPresent(found); return Seated(found); }
            if (waiting != null) return new JoinResult { Code = JoinCode.Pending, PendingId = waiting.Id, Token = waiting.Token, Message = "Waiting for the host to accept." };
            return new JoinResult { Code = JoinCode.Rejected, Message = "Unknown seat. Scan the code again." };
        }

        /// <summary>Call on every ping from the seat's controller.</summary>
        public bool Touch(int seat)
        {
            var s = GetSeat(seat);
            if (s == null) return false;
            MarkPresent(s);
            return true;
        }

        /// <summary>Call when a controller's connection drops, to show Away without waiting 15 s.</summary>
        public void MarkAway(int seat)
        {
            var s = GetSeat(seat);
            if (s != null && !IsPinnedHost(s) && !s.LinkLost) { s.LinkLost = true; s.LinkLostMs = _clock.NowMs; }
            if (s != null && s.State == SeatState.Connected && !IsPinnedHost(s)) SetAway(s);
        }

        /// <summary>Marks seats Away after 15 s without a ping. Returns true if anything changed.</summary>
        private string _voteSeats = "";

        public bool Tick()
        {
            bool changed = false;
            long now = _clock.NowMs;
            for (int i = 1; i <= MaxSeats; i++)
            {
                var s = _seats[i];
                if (s == null || s.State != SeatState.Connected || IsPinnedHost(s)) continue;
                if (now - s.LastSeenMs >= _opt.AwayAfterMs) { SetAway(s); changed = true; }
            }
            if (ExpireResolvedParty()) changed = true;
            // Who a vote waits for changed (a seat was added or removed): every view must hear.
            string voters = _party != null && _party.Result == null && _party.Kind == PartyKind.Vote ? string.Join(",", VoteSeats()) : "";
            if (voters != _voteSeats) { _voteSeats = voters; if (voters != "") { Bump(); changed = true; } }
            return changed;
        }

        public bool Rename(int seat, string name)
        {
            var s = GetSeat(seat);
            if (s == null) return false;
            s.Name = CleanName(name, "Seat " + s.Number);
            Bump();
            return true;
        }

        public bool SeatExists(int seat) { return GetSeat(seat) != null; }
        public SeatState? StateOf(int seat) { var s = GetSeat(seat); return s == null ? (SeatState?)null : s.State; }
        public string NameOf(int seat) { var s = GetSeat(seat); return s == null ? "Seat " + seat : s.Name; }

        // ---------- ownership ----------

        /// <summary>Seat that owns the hero. Unassigned heroes belong to the host.</summary>
        public int OwnerOf(uint heroId)
        {
            int seat;
            return _owners.TryGetValue(heroId, out seat) ? seat : HostSeat;
        }

        /// <summary>Host gives a hero to a seat. Refused while that hero has an open action decision or a waiting loadout change.</summary>
        public ActionResult AssignHero(int actingSeat, uint heroId, int seat)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can assign heroes.");
            if (GetSeat(seat) == null) return Fail(ResultCode.InvalidOption, "That seat does not exist.");
            if (_hero != null && _hero.HeroId == heroId) return Fail(ResultCode.Busy, "That hero is in the middle of a turn.");
            if (HasManageFor(heroId)) return Fail(ResultCode.Busy, "That hero is being changed. Try again in a moment.");
            _owners[heroId] = seat;
            Bump();
            return Okay("Hero assigned to " + NameOf(seat) + ".");
        }

        /// <summary>Forget heroes that left the party (dead, new run). Refused for a hero in the middle of a turn.</summary>
        public bool UnassignHero(uint heroId)
        {
            if (_hero != null && _hero.HeroId == heroId) return false;
            if (_owners.Remove(heroId)) Bump();
            return true;
        }

        /// <summary>
        /// The seat for a hero that just joined: among the host and the connected guests, the one owning the fewest of
        /// <paramref name="partyHeroIds"/> (unassigned heroes count for the host). A tie goes to the host if the host
        /// is among the fewest (the old rule: new heroes were the host's), otherwise to the lowest seat number.
        /// Away guests are skipped, so a new hero never waits on someone who is gone.
        /// </summary>
        public int SeatWithFewestHeroes(IEnumerable<uint> partyHeroIds)
        {
            var counts = new int[MaxSeats + 1];
            foreach (uint h in new HashSet<uint>(partyHeroIds ?? new uint[0])) counts[OwnerOf(h)]++;
            int best = HostSeat;
            for (int i = HostSeat + 1; i <= MaxSeats; i++)
                if (IsPresent(_seats[i]) && counts[i] < counts[best]) best = i;
            return best;
        }

        private readonly HashSet<uint> _knownHeroes = new HashSet<uint>();

        /// <summary>
        /// Feed the heroes now in the party (living ones, any order; repeats change nothing). A hero not seen before
        /// that joins a party already known (a replacement hero, a Bounty Hunter) and has no owner yet goes to
        /// <see cref="SeatWithFewestHeroes"/>, one at a time. A party with no hero seen before (the first look, a new
        /// run) is only recorded: those heroes stay as they are (the host's, or placed at the hero pick).
        /// Returns the heroes given out.
        /// </summary>
        public List<uint> NoteParty(IEnumerable<uint> heroIds)
        {
            var given = new List<uint>();
            var now = new List<uint>();
            foreach (uint h in heroIds ?? new uint[0]) if (!now.Contains(h)) now.Add(h);
            bool joinsKnown = now.Exists(h => _knownHeroes.Contains(h));
            var waiting = now.FindAll(h => !_knownHeroes.Contains(h) && !_owners.ContainsKey(h));
            foreach (uint h in now) _knownHeroes.Add(h);
            if (!joinsKnown) return given;
            foreach (uint h in new List<uint>(waiting))
            {
                waiting.Remove(h);
                int seat = SeatWithFewestHeroes(now.FindAll(x => !waiting.Contains(x) && x != h));
                _owners[h] = seat;
                given.Add(h);
                AddNotice("A new hero goes to " + NameOf(seat) + (seat == HostSeat ? "" : " (fewest heroes)"));
            }
            return given;
        }

        /// <summary>
        /// Host removes a guest seat for good (the device was removed and should not come back to it). The seat and
        /// its token are gone, so a device accepted later gets a clean seat, possibly with the same number. Its heroes
        /// go back to the host (the same rule as unassigned heroes). Its pick or ready in an open party decision is
        /// withdrawn (call ResolveIfComplete afterwards: the others may now be complete), and its waiting purse
        /// requests, suggestions and hero changes are dropped, as are its table extras (signals, dibs, wishlist). Anything already handed to the game stays until completed. Not for the host seat.
        /// </summary>
        public ActionResult FreeSeat(int actingSeat, int seat)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can remove players.");
            var s = GetSeat(seat);
            if (s == null || seat == HostSeat) return Fail(ResultCode.InvalidOption, "That seat cannot be removed.");

            var heroes = new List<uint>();
            foreach (var kv in _owners) if (kv.Value == seat) heroes.Add(kv.Key);
            foreach (uint h in heroes) _owners.Remove(h);

            var p = _party;
            if (p != null && p.Result == null) { p.Picks.Remove(seat); p.Ready.Remove(seat); }

            _purseQueue.RemoveAll(q => q.Seat == seat);
            _suggestions.RemoveAll(q => q.Seat == seat);
            var origins = new List<int>();
            foreach (var kv in _purseOrigins) if (kv.Value.Key == seat) origins.Add(kv.Key);
            foreach (int id in origins) _purseOrigins.Remove(id); // a later occupant of this number must not get these answers
            _manageQueue.RemoveAll(q => q.Seat == seat);
            if (_hero != null && _hero.InFlight && _hero.ActingSeat == seat) _hero.ActionId = null;
            ForgetSignals(seat);
            ForgetDibs(seat);
            ForgetWishlist(seat);

            _seats[seat] = null;
            AddNotice(s.Name + " was removed" + (heroes.Count == 0 ? "" : "; their heroes go to " + NameOf(HostSeat)));
            return Okay("Seat " + seat + " is free.");
        }

        /// <summary>Host switches takeover of a guest seat's heroes on or off. Switching it on withdraws that seat's pick or ready in an open party decision.</summary>
        public ActionResult SetTakeover(int actingSeat, int seat, bool on)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can play for another player.");
            var s = GetSeat(seat);
            if (s == null || seat == HostSeat) return Fail(ResultCode.InvalidOption, "You cannot play for that seat.");
            if (s.Takeover != on)
            {
                s.Takeover = on;
                // The host answers for this seat from now on: what the player picked before no longer counts, or the
                // host would roll dice against someone who is not there. Call ResolveIfComplete afterwards.
                var p = _party;
                if (on && p != null && p.Result == null) { p.Picks.Remove(seat); p.Ready.Remove(seat); }
                AddNotice(on ? "Host is playing for " + s.Name : s.Name + " is back in control");
            }
            return Okay(on ? "You play for them now." : "They have control again.");
        }

        public bool IsTakenOver(int seat) { var s = GetSeat(seat); return s != null && s.Takeover; }

        /// <summary>True if the seat owns the hero, or is the host with takeover of the owner's seat switched on.</summary>
        public bool CanAct(int seat, uint heroId)
        {
            if (GetSeat(seat) == null) return false;
            int owner = OwnerOf(heroId);
            if (owner == seat) return true;
            return seat == HostSeat && IsTakenOver(owner);
        }

        public ActionResult SetSpendingMode(int actingSeat, SpendingMode mode)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can change spending rules.");
            if (SpendingMode != mode)
            {
                SpendingMode = mode;
                AddNotice(mode == SpendingMode.HostOnly ? "Only the host can spend now" : "Everyone can spend now");
            }
            return Okay("Spending rule set.");
        }

        // ---------- notices ----------

        /// <summary>Adds a short line every controller sees (the adapter may use this too).</summary>
        public void AddNotice(string text)
        {
            Bump();
            _notices.Add(new Notice { Version = Version, Text = text });
            if (_notices.Count > MaxNotices) _notices.RemoveAt(0);
        }

        // ---------- helpers ----------

        private void Bump() { Version++; }

        private SeatData GetSeat(int seat) { return seat >= 1 && seat <= MaxSeats ? _seats[seat] : null; }

        /// <summary>The host plays from a phone: that phone can drop out like any other, and then nobody waits for it.</summary>
        private bool _hostOnPhone;
        private bool IsPinnedHost(SeatData s) { return s.Number == HostSeat && _opt.HostAlwaysPresent && !_hostOnPhone; }

        private bool IsPresent(SeatData s) { return s != null && s.State == SeatState.Connected; }

        private List<int> PresentSeats()
        {
            var list = new List<int>();
            for (int i = 1; i <= MaxSeats; i++) if (IsPresent(_seats[i])) list.Add(i);
            return list;
        }

        private int FreeGuestSeat()
        {
            for (int i = HostSeat + 1; i <= MaxSeats; i++) if (_seats[i] == null) return i;
            return 0;
        }

        private SeatData AddSeat(int number, string name, string token)
        {
            var s = new SeatData
            {
                Number = number, Name = CleanName(name, "Seat " + number), Token = token,
                State = SeatState.Connected, LastSeenMs = _clock.NowMs
            };
            _seats[number] = s;
            Bump();
            return s;
        }

        private static JoinResult Seated(SeatData s)
        {
            return new JoinResult { Code = JoinCode.Seated, Seat = s.Number, Token = s.Token, Message = "You are seat " + s.Number + "." };
        }

        /// <param name="acted">The player did something. A ping alone does not end "Play for them": a phone left on the table keeps pinging.</param>
        private void MarkPresent(SeatData s, bool acted = false)
        {
            s.LastSeenMs = _clock.NowMs;
            s.LinkLost = false;
            if (s.State == SeatState.Away)
            {
                acted = true;
                s.State = SeatState.Connected;
                AddNotice(s.Name + " is back");
            }
            if (acted && s.Takeover && _opt.AutoClearTakeoverOnReturn)
            {
                s.Takeover = false;
                AddNotice(s.Name + " is back in control");
            }
        }

        private void SetAway(SeatData s)
        {
            s.State = SeatState.Away;
            AddNotice(s.Name + " is away");
        }

        private string NewToken()
        {
            var bytes = new byte[16];
            _random.NextBytes(bytes);
            var sb = new StringBuilder(32);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>Compare without stopping at the first different character.</summary>
        private static bool TokenEquals(string expected, string given)
        {
            if (expected == null || given == null) return false;
            int diff = expected.Length ^ given.Length;
            for (int i = 0; i < expected.Length; i++)
                diff |= expected[i] ^ (given.Length == 0 ? '\0' : given[i % given.Length]);
            return diff == 0;
        }

        private static string CleanName(string name, string fallback)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "") sb.Append(char.IsControl(c) ? ' ' : c);
            string s = sb.ToString().Trim();
            if (s.Length > MaxNameLength) s = s.Substring(0, MaxNameLength).Trim();
            return s.Length == 0 ? (fallback ?? "New player") : s;
        }

        private static ActionResult Okay(string message, Instruction instruction = null)
        {
            return new ActionResult { Code = ResultCode.Ok, Message = message, Instruction = instruction };
        }

        private static ActionResult Fail(ResultCode code, string message)
        {
            return new ActionResult { Code = code, Message = message };
        }
    }
}
