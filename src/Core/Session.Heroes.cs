using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    /// <summary>
    /// Who plays which hero, and how that changes: a player passes their own hero on or asks for someone else's, the
    /// host moves any hero at once, and a hero who joins a party goes to the player who lost one.
    /// A hero waiting for an order goes over at once, and the new player gives it; one that is acting goes over when that is done.
    /// </summary>
    public sealed partial class Session
    {
        /// <summary>After a No, or after taking the question back, the same player cannot ask for the same hero again for this long.</summary>
        public const long AskAgainMs = 30000;

        private sealed class HeroAsk { public int Id; public uint HeroId; public int From; }

        private readonly List<HeroAsk> _asks = new List<HeroAsk>();
        private readonly Dictionary<string, long> _lastAsks = new Dictionary<string, long>();      // "hero:seat" -> when it was refused or taken back
        private struct Move { public int Seat; public bool ByHost; }
        private readonly SortedDictionary<uint, Move> _moves = new SortedDictionary<uint, Move>(); // waiting for the end of a turn
        private readonly Dictionary<uint, uint> _madeUp = new Dictionary<uint, uint>();            // new hero -> the lost one whose place NoteParty gave them (0 = nobody's)
        private readonly Dictionary<uint, int> _before = new Dictionary<uint, int>();              // who had the hero before the last change
        private readonly HashSet<uint> _knownHeroes = new HashSet<uint>();
        private readonly HashSet<uint> _inParty = new HashSet<uint>();
        private readonly List<uint> _lost = new List<uint>();                                      // left the party, nobody took the place yet; oldest first
        private uint _onTurn;

        /// <summary>The hero's name for the short lines everyone sees. Set by the hub; null = "a hero".</summary>
        public System.Func<uint, string> HeroNames;

        private string HeroName(uint heroId)
        {
            string name = HeroNames == null ? null : HeroNames(heroId);
            return string.IsNullOrEmpty(name) ? "a hero" : name;
        }

        /// <summary>Seat that owns the hero. Unassigned heroes belong to the host.</summary>
        public int OwnerOf(uint heroId)
        {
            int seat;
            return _owners.TryGetValue(heroId, out seat) ? seat : HostSeat;
        }

        /// <summary>True if the seat owns the hero, or is the host with takeover of the owner's seat switched on.</summary>
        public bool CanAct(int seat, uint heroId)
        {
            if (GetSeat(seat) == null) return false;
            int owner = OwnerOf(heroId);
            if (owner == seat) return true;
            return seat == HostSeat && IsTakenOver(owner);
        }

        // ---------- changing hands ----------

        /// <summary>Host gives a hero to a seat at once. Refused while that hero is busy. For the hero pick and the host panel; the phones use <see cref="MoveHero"/>.</summary>
        public ActionResult AssignHero(int actingSeat, uint heroId, int seat)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can assign heroes.");
            if (GetSeat(seat) == null) return Fail(ResultCode.InvalidOption, "That seat does not exist.");
            if (_hero != null && _hero.HeroId == heroId && _hero.InFlight) return Fail(ResultCode.Busy, "That hero is acting. Try again in a moment.");
            if (HasManageFor(heroId)) return Fail(ResultCode.Busy, "That hero is being changed. Try again in a moment.");
            Give(heroId, seat, false);
            return Okay("Hero assigned to " + NameOf(seat) + ".");
        }

        /// <summary>
        /// A player passes their own hero to someone who is here; the host moves any hero to anyone. A hero who is
        /// acting or being changed goes over when that is finished; one still waiting for an order goes at once (play test 2026-12-24:
        /// a player gave the last living hero away on its turn, and the turn could not end for the change to happen). Moving a waiting hero to its present player takes the change back.
        /// </summary>
        public ActionResult MoveHero(int actingSeat, uint heroId, int toSeat)
        {
            var s = GetSeat(actingSeat);
            if (s == null) return Fail(ResultCode.NotYours, "You have no seat.");
            MarkPresent(s, toSeat == actingSeat); // giving a hero away is not coming back: "Play for Them" stays on
            if (!_inParty.Contains(heroId)) return Fail(ResultCode.InvalidOption, "That hero is not in the party.");
            int owner = OwnerOf(heroId);
            if (actingSeat != HostSeat && owner != actingSeat) return Fail(ResultCode.NotYours, "That hero belongs to " + NameOf(owner) + ".");
            if (GetSeat(toSeat) == null) return Fail(ResultCode.InvalidOption, "That player is not here any more.");
            if (actingSeat != HostSeat && !IsPresent(_seats[toSeat])) return Fail(ResultCode.InvalidOption, NameOf(toSeat) + " is away.");
            string name = HeroName(heroId);
            Move waiting;
            if (actingSeat != HostSeat && _moves.TryGetValue(heroId, out waiting) && waiting.ByHost)
                return Fail(ResultCode.NotYours, "The host is moving " + name + " to " + NameOf(waiting.Seat) + ".");
            if (toSeat == owner)
            {
                if (!_moves.Remove(heroId)) return Okay(NameOf(owner) + " already plays " + name + ".");
                Bump();
                return Okay(name + " stays with " + NameOf(owner) + ".");
            }
            return HandOver(heroId, toSeat, NameOf(actingSeat) + (actingSeat == owner ? " gave " + name + " to " + NameOf(toSeat) : " moved " + name + " to " + NameOf(toSeat)), actingSeat == HostSeat && owner != HostSeat);
        }

        /// <summary>Asks the player of a hero to hand it over. One question per player and hero.</summary>
        public ActionResult AskForHero(int seat, uint heroId)
        {
            var s = GetSeat(seat);
            if (s == null) return Fail(ResultCode.NotYours, "You have no seat.");
            MarkPresent(s, true);
            if (!_inParty.Contains(heroId)) return Fail(ResultCode.InvalidOption, "That hero is not in the party.");
            int owner = OwnerOf(heroId);
            if (owner == seat) return Fail(ResultCode.InvalidOption, "You already play that hero.");
            if (_asks.Exists(a => a.HeroId == heroId && a.From == seat)) return Okay("Already asked.");
            long at;
            if (_lastAsks.TryGetValue(AskKey(heroId, seat), out at) && _clock.NowMs - at < AskAgainMs)
                return Fail(ResultCode.Busy, "You asked for " + HeroName(heroId) + " a moment ago. Wait a little before you ask again.");
            _asks.Add(new HeroAsk { Id = _nextId++, HeroId = heroId, From = seat });
            AddNotice(s.Name + " asks " + NameOf(owner) + " for " + HeroName(heroId));
            return Okay("Asked " + NameOf(owner) + ".");
        }

        /// <summary>Yes or no to a question: from the hero's player, or from the host while that player is away or the host plays for them.</summary>
        public ActionResult AnswerAsk(int seat, int askId, bool yes)
        {
            var s = GetSeat(seat);
            var a = _asks.Find(x => x.Id == askId);
            if (s == null) return Fail(ResultCode.NotYours, "You have no seat.");
            MarkPresent(s, !yes); // a Yes gives a hero away: "Play for Them" stays on, as in MoveHero
            if (a == null) return Fail(ResultCode.InvalidOption, "That question is gone.");
            if (!MayAnswer(seat, a)) return Fail(ResultCode.NotYours, "That is for " + NameOf(OwnerOf(a.HeroId)) + " to say.");
            _asks.Remove(a);
            string name = HeroName(a.HeroId);
            if (!yes)
            {
                _lastAsks[AskKey(a.HeroId, a.From)] = _clock.NowMs;
                AddNotice(NameOf(a.From) + " does not get " + name);
                return Okay(name + " stays with " + NameOf(OwnerOf(a.HeroId)) + ".");
            }
            if (!IsPresent(GetSeat(a.From))) { Bump(); return Fail(ResultCode.InvalidOption, NameOf(a.From) + " is away now."); }
            return HandOver(a.HeroId, a.From, name + " goes to " + NameOf(a.From));
        }

        /// <summary>The asker takes the question back.</summary>
        public ActionResult WithdrawAsk(int seat, int askId)
        {
            var a = _asks.Find(x => x.Id == askId && x.From == seat);
            if (a != null)
            {
                _asks.Remove(a);
                _lastAsks[AskKey(a.HeroId, seat)] = _clock.NowMs;
                Bump();
            }
            return Okay("Taken back.");
        }

        /// <summary>Whose turn it is in the fight (0 = no hero's). A waiting change goes through once its hero is done.</summary>
        public void NoteTurn(uint heroId)
        {
            _onTurn = heroId;
            SettleMoves();
        }

        /// <summary>A new expedition is being put together: nothing from the last one counts any more.</summary>
        public void NewExpedition()
        {
            bool seen = _asks.Count + _moves.Count + _before.Count > 0;
            _asks.Clear();
            _moves.Clear();
            _before.Clear();
            _lastAsks.Clear();
            _madeUp.Clear();
            _lost.Clear();
            _inParty.Clear();
            if (seen) Bump();
        }

        private static string AskKey(uint heroId, int seat) { return heroId + ":" + seat; }

        private bool MayAnswer(int seat, HeroAsk a)
        {
            int owner = OwnerOf(a.HeroId);
            return owner == seat || seat == HostSeat && (IsTakenOver(owner) || !IsPresent(GetSeat(owner)));
        }

        private bool InTheMiddle(uint heroId)
        {
            if (HasManageFor(heroId)) return true;
            if (_hero != null && _hero.HeroId == heroId) return _hero.InFlight; // still waiting for an order: anyone may take it from here
            return _onTurn == heroId;
        }

        private ActionResult HandOver(uint heroId, int seat, string notice, bool byHost = false)
        {
            if (InTheMiddle(heroId))
            {
                // No line for everyone yet: that comes when it happens, so changing one's mind over and over floods nobody.
                Move was;
                if (!_moves.TryGetValue(heroId, out was) || was.Seat != seat || was.ByHost != byHost) Bump();
                _moves[heroId] = new Move { Seat = seat, ByHost = byHost };
                return Okay(HeroName(heroId) + " goes to " + NameOf(seat) + " after this action.");
            }
            Give(heroId, seat, true);
            AddNotice(notice);
            return Okay(HeroName(heroId) + " is with " + NameOf(seat) + " now.");
        }

        /// <param name="remember">Its present player may ask for it back later. Not while heroes are being dealt out.</param>
        private void Give(uint heroId, int seat, bool remember)
        {
            int owner = OwnerOf(heroId);
            if (remember && owner != seat) _before[heroId] = owner;
            _owners[heroId] = seat;
            _moves.Remove(heroId);
            _asks.RemoveAll(a => a.HeroId == heroId);   // the question was for the player who had it
            Bump();
        }

        private bool SettleMoves()
        {
            if (_moves.Count == 0) return false;
            bool any = false;
            foreach (var kv in new List<KeyValuePair<uint, Move>>(_moves))
            {
                if (InTheMiddle(kv.Key)) continue;
                Give(kv.Key, kv.Value.Seat, true);
                AddNotice(HeroName(kv.Key) + " is with " + NameOf(kv.Value.Seat) + " now");
                any = true;
            }
            return any;
        }

        /// <summary>A seat was removed: its questions, and changes on their way to it, are dropped. Its old heroes are the host's.</summary>
        private void ForgetHeroWishes(int seat)
        {
            _asks.RemoveAll(a => a.From == seat);
            foreach (string k in new List<string>(_lastAsks.Keys)) if (k.EndsWith(":" + seat, System.StringComparison.Ordinal)) _lastAsks.Remove(k);
            foreach (var kv in new List<KeyValuePair<uint, Move>>(_moves)) if (kv.Value.Seat == seat) _moves.Remove(kv.Key);
            foreach (var kv in new List<KeyValuePair<uint, int>>(_before)) if (kv.Value == seat) _before.Remove(kv.Key);
        }

        // ---------- the party ----------

        /// <summary>
        /// The seat for a hero nobody lost a place for: among the host and the connected guests, the one owning the fewest of
        /// <paramref name="partyHeroIds"/> (unassigned heroes count for the host). A tie goes to the host if the host
        /// is among the fewest, otherwise to the lowest seat number. Away guests are skipped, so a new hero never waits on someone who is gone.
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

        /// <summary>In <see cref="PickersFor"/>: this place is open to every player.</summary>
        public const int AnySeat = 0;

        /// <summary>
        /// Who picks for each of this many empty places: the players who lost a hero, oldest loss first; the host for someone
        /// who is away. A loss nobody saw (it happened before the game was last started) is open to everyone (<see cref="AnySeat"/>).
        /// </summary>
        public List<int> PickersFor(int places)
        {
            var list = new List<int>();
            for (int i = System.Math.Max(0, _lost.Count - places); i < _lost.Count; i++) list.Add(HereOrHost(OwnerOf(_lost[i])));
            while (list.Count < places) list.Add(AnySeat);
            return list;
        }

        /// <summary>
        /// This player chose the hero for a place they had to fill: it is theirs, or the host's if the player was removed
        /// meanwhile. <see cref="NoteParty"/> may have seen the hero first and given them out by its own rule; that is undone here, so one new hero makes up for one loss.
        /// </summary>
        /// <param name="places">How many places were empty before this hero came: more than the losses anyone saw means some are open to everyone.</param>
        /// <param name="by">Who chose, when that was the host for someone else; 0 = the player themselves.</param>
        public void PlaceNewHero(uint heroId, int seat, string name, int places = 0, int by = 0)
        {
            if (GetSeat(seat) == null) seat = HostSeat;
            string line = by != 0 && by != seat ? NameOf(by) + " chose " + name + " for " + NameOf(seat) : NameOf(seat) + " chose " + name;
            uint lost;
            bool seen = _madeUp.TryGetValue(heroId, out lost);
            if (seen && lost != 0) _lost.Insert(0, lost);
            _madeUp.Remove(heroId);
            if (seen && lost == 0) { Settle(heroId, -1, seat, line); return; }
            int i = _lost.FindIndex(h => HereOrHost(OwnerOf(h)) == seat);
            if (i < 0 && _lost.Count > 0 && places <= _lost.Count) i = 0;   // no open place left: this one makes up for the oldest loss
            Settle(heroId, i, seat, line);
        }

        /// <summary>
        /// Feed the heroes now in the party (living ones, any order; repeats change nothing). A hero not seen before
        /// that joins a party already known (a replacement hero, a Bounty Hunter) and has no owner yet goes to the player who
        /// lost a hero, the oldest loss first; with no loss to make up for, to <see cref="SeatWithFewestHeroes"/>.
        /// A party with no hero seen before (the first look, a new run) is only recorded: those heroes stay as they are
        /// (the host's, or placed at the hero pick). Returns the heroes given out.
        /// </summary>
        public List<uint> NoteParty(IEnumerable<uint> heroIds)
        {
            var given = new List<uint>();
            var now = new List<uint>();
            foreach (uint h in heroIds ?? new uint[0]) if (!now.Contains(h)) now.Add(h);
            if (now.Count == 0) return given;
            bool joinsKnown = now.Exists(h => _knownHeroes.Contains(h));
            _lost.RemoveAll(h => !joinsKnown || now.Contains(h));
            if (joinsKnown) foreach (uint h in _inParty) if (!now.Contains(h) && !_lost.Contains(h)) _lost.Add(h);
            var waiting = now.FindAll(h => !_knownHeroes.Contains(h) && !_owners.ContainsKey(h));
            foreach (uint h in now) _knownHeroes.Add(h);
            _inParty.Clear();
            _inParty.UnionWith(now);
            if (_asks.RemoveAll(a => !_inParty.Contains(a.HeroId)) > 0) Bump();
            foreach (uint h in new List<uint>(_moves.Keys)) if (!_inParty.Contains(h)) { _moves.Remove(h); Bump(); }
            if (!joinsKnown) return given;
            foreach (uint h in new List<uint>(waiting))
            {
                waiting.Remove(h);
                _madeUp[h] = _lost.Count > 0 ? _lost[0] : 0;
                if (_lost.Count > 0) Settle(h, 0, HereOrHost(OwnerOf(_lost[0])));
                else Settle(h, -1, SeatWithFewestHeroes(now.FindAll(x => !waiting.Contains(x) && x != h)));
                given.Add(h);
            }
            return given;
        }

        private int HereOrHost(int seat) { return IsPresent(GetSeat(seat)) ? seat : HostSeat; }

        /// <param name="loss">Which loss this makes up for, or -1. Someone who is away can ask for the new hero later: it counts as theirs before.</param>
        private void Settle(uint heroId, int loss, int seat, string notice = null)
        {
            _owners[heroId] = seat;
            _before.Remove(heroId);
            if (loss >= 0)
            {
                int owner = OwnerOf(_lost[loss]);
                if (owner != seat) _before[heroId] = owner;
                _lost.RemoveAt(loss);
            }
            string name = HeroNames == null ? null : HeroNames(heroId);
            AddNotice(notice ?? (string.IsNullOrEmpty(name) ? "A new hero" : name) + " joins " + NameOf(seat));
        }
    }
}
