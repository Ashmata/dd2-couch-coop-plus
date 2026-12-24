using System;
using System.Collections.Generic;
using System.Linq;

namespace Dd2CouchCoopPlus.Core
{
    public sealed partial class Session
    {
        private const int MaxPurseQueue = 16;
        private const int MaxSuggestions = 16;

        private sealed class HeroDecision
        {
            public int Id;
            public ulong OpenedAt;
            public uint HeroId;
            public bool CanPass;
            public bool InFlight;
            public int ActingSeat;      // who sent the action now in flight
            public string ActionId;
            public List<HeroOption> Options;
        }

        private sealed class PartyDecision
        {
            public int Id;
            public ulong OpenedAt;
            public PartyKind Kind;
            public string Title;
            public List<VoteOption> Options = new List<VoteOption>();
            public int Sides;
            public string UnlessAll;    // needs everyone: this option stands when the picks differ (no majority, no dice)
            public bool DeclineCancels;
            public readonly SortedDictionary<int, string> Picks = new SortedDictionary<int, string>();
            public readonly SortedSet<int> Ready = new SortedSet<int>();
            public PartyResult Result; // non-null = resolved
            public long ResolvedAtMs;
        }

        private HeroDecision _hero;
        private PartyDecision _party;
        private bool _purseOpen;
        private string _purseContext;
        private ulong _purseOpenedAt;
        private PurseRequest _purseInFlight;
        private readonly List<PurseRequest> _purseQueue = new List<PurseRequest>();
        private readonly List<PurseRequest> _suggestions = new List<PurseRequest>();
        /// <summary>Who sent each waiting purse request or suggestion (by request id), so a refusal can reach their action log.</summary>
        private readonly Dictionary<int, KeyValuePair<int, string>> _purseOrigins = new Dictionary<int, KeyValuePair<int, string>>();

        // ---------- the one entry point for controller requests ----------

        /// <summary>
        /// Handles one controller request. A repeated actionId from the same seat gets the original
        /// answer back (Duplicate = true, no Instruction) and nothing runs twice.
        /// </summary>
        public ActionResult Submit(ActionRequest r)
        {
            if (r == null || string.IsNullOrEmpty(r.ActionId) || r.ActionId.Length > MaxActionIdLength)
                return Fail(ResultCode.BadRequest, "Malformed request.");
            if (r.Kind == ActionKind.HeroManage && !ManageShapeOk(r))
                return Fail(ResultCode.BadRequest, "Malformed request.");
            var seat = GetSeat(r.Seat);
            if (seat == null) return Fail(ResultCode.NotYours, "You are not seated.");

            ActionResult original;
            if (seat.Log.TryGetValue(r.ActionId, out original))
                return new ActionResult { Code = original.Code, Message = original.Message, Duplicate = true };

            MarkPresent(seat, true); // a request proves the player is there
            ActionResult result;
            switch (r.Kind)
            {
                case ActionKind.HeroSkill:
                case ActionKind.HeroPass: result = DoHero(r); break;
                case ActionKind.VotePick: result = DoVotePick(r); break;
                case ActionKind.ConfirmReady:
                case ActionKind.ConfirmUnready:
                case ActionKind.ConfirmDecline: result = DoConfirm(r); break;
                case ActionKind.ConfirmPropose: result = DoPropose(r); break;
                case ActionKind.PurseRequest: result = DoPurse(r); break;
                case ActionKind.HeroManage: result = DoManage(r); break;
                default: result = Fail(ResultCode.BadRequest, "Unknown action."); break;
            }

            seat.Log[r.ActionId] = result;
            seat.LogOrder.Enqueue(r.ActionId);
            if (seat.LogOrder.Count > ActionLogSize) seat.Log.Remove(seat.LogOrder.Dequeue());
            return result;
        }

        /// <summary>
        /// Replaces the stored answer for an action the seat already sent, so a repeated actionId reports the
        /// final outcome instead of the first "Ok". Returns false if that id is not (or no longer) remembered.
        /// The Complete* calls do this themselves on failure; call it directly only for outcomes they cannot see.
        /// </summary>
        public bool AmendResult(int seat, string actionId, ResultCode code, string message)
        {
            var s = GetSeat(seat);
            if (s == null || actionId == null || !s.Log.ContainsKey(actionId)) return false;
            s.Log[actionId] = Fail(code, message);
            return true;
        }

        /// <summary>
        /// For requests the adapter answers itself (it never reaches Submit): the stored answer to this seat's
        /// actionId, marked Duplicate, or null if the id is new. Pair with <see cref="Remember"/>.
        /// </summary>
        public ActionResult Recall(int seat, string actionId)
        {
            var s = GetSeat(seat);
            ActionResult original;
            if (s == null || actionId == null || !s.Log.TryGetValue(actionId, out original)) return null;
            return new ActionResult { Code = original.Code, Message = original.Message, Duplicate = true };
        }

        /// <summary>Stores the adapter's own answer in the seat's action log, so a re-sent actionId gets it back and nothing runs twice.</summary>
        public ActionResult Remember(int seat, string actionId, ResultCode code, string message)
        {
            var result = Fail(code, message);
            var s = GetSeat(seat);
            if (s == null || string.IsNullOrEmpty(actionId) || actionId.Length > MaxActionIdLength || s.Log.ContainsKey(actionId)) return result;
            s.Log[actionId] = result;
            s.LogOrder.Enqueue(actionId);
            if (s.LogOrder.Count > ActionLogSize) s.Log.Remove(s.LogOrder.Dequeue());
            return result;
        }

        /// <summary>True when at least one seat other than the host's is connected right now.</summary>
        public bool AnyGuestPresent
        {
            get
            {
                for (int i = HostSeat + 1; i <= MaxSeats; i++) if (IsPresent(_seats[i])) return true;
                return false;
            }
        }

        /// <summary>
        /// True when anyone but the host has a seat, connected or not: the party decides together. A vote waits for
        /// every seated player UNTIL THE HOST ACTS (Ashmata, 2026-12-11): someone can step away in real life while the
        /// others vote, and a host who needs to move on presses Play for Them or Remove. Nothing drops a seat from a
        /// vote by itself: not going quiet, not a closed line, not time.
        /// </summary>
        public bool AnyGuestCounted
        {
            get
            {
                for (int i = HostSeat + 1; i <= MaxSeats; i++) if (_seats[i] != null) return true;
                return false;
            }
        }

        /// <summary>Every seat there is. THE one place that says who a vote waits for (a played-for seat is taken out in WaitingOn).</summary>
        private List<int> VoteSeats()
        {
            var list = new List<int>();
            for (int i = 1; i <= MaxSeats; i++) if (_seats[i] != null) list.Add(i);
            return list;
        }

        /// <summary>
        /// A ready check waits for this seat: it is connected, or its connection closed less than
        /// <see cref="SessionOptions.ReadyGraceMs"/> ago. Not for a seat that does not exist or is played for.
        /// </summary>
        public bool HoldsReadyCheck(int seat)
        {
            var s = GetSeat(seat);
            return s != null && !s.Takeover && HoldsReady(s);
        }

        private bool HoldsReady(SeatData s)
        {
            return IsPresent(s) || s != null && s.State == SeatState.Away && s.LinkLost && _clock.NowMs - s.LinkLostMs < _opt.ReadyGraceMs;
        }

        private List<int> ReadySeats()
        {
            var list = new List<int>();
            for (int i = 1; i <= MaxSeats; i++) if (HoldsReady(_seats[i])) list.Add(i);
            return list;
        }

        private bool IsStale(ActionRequest r, ulong openedAt) { return r.BasedOnVersion < openedAt || r.BasedOnVersion > Version; }

        // ---------- hero action ----------

        /// <summary>The game wants an action from this hero. Replaces any earlier hero decision. Returns the decision id.</summary>
        public int OpenHeroAction(uint heroId, IEnumerable<HeroOption> options, bool canPass = true)
        {
            var copy = new List<HeroOption>();
            foreach (var o in options ?? throw new ArgumentNullException(nameof(options)))
                copy.Add(new HeroOption { SkillId = o.SkillId, TargetIds = new List<uint>(o.TargetIds ?? new List<uint>()) });
            Bump();
            _hero = new HeroDecision { Id = _nextId++, OpenedAt = Version, HeroId = heroId, CanPass = canPass, Options = copy };
            return _hero.Id;
        }

        /// <summary>The turn ended some other way (native input, hero died, combat over).</summary>
        public void CloseHeroAction()
        {
            if (_hero == null) return;
            _hero = null;
            Bump();
        }

        /// <summary>
        /// Report how the Execute instruction went. Success closes the decision (open a new one for the next
        /// turn or free action). Failure re-opens the same decision so the player can choose again.
        /// </summary>
        public void CompleteHeroAction(bool success, string message = null)
        {
            if (_hero == null || !_hero.InFlight) return;
            if (!success) AmendResult(_hero.ActingSeat, _hero.ActionId, ResultCode.Failed, string.IsNullOrEmpty(message) ? "That action did not go through" : message);
            if (success) _hero = null; else _hero.InFlight = false;
            if (!success || !string.IsNullOrEmpty(message)) AddNotice(string.IsNullOrEmpty(message) ? "That action did not go through" : message);
            else Bump();
        }

        private ActionResult DoHero(ActionRequest r)
        {
            var d = _hero;
            if (d == null) return Fail(ResultCode.NothingToDecide, "No hero is waiting for an order.");
            if (IsStale(r, d.OpenedAt)) return Fail(ResultCode.Stale, "Too late, the turn has moved on.");
            if (r.HeroId != d.HeroId) return Fail(ResultCode.NothingToDecide, "It is not that hero's turn.");
            if (!CanAct(r.Seat, d.HeroId)) return Fail(ResultCode.NotYours, "That hero belongs to " + NameOf(OwnerOf(d.HeroId)) + ".");
            if (d.InFlight) return Fail(ResultCode.Busy, "An action is already under way.");

            var ins = new Instruction { Kind = InstructionKind.ExecuteHeroAction, DecisionId = d.Id, ActingSeat = r.Seat, HeroId = d.HeroId };
            if (r.Kind == ActionKind.HeroPass)
            {
                if (!d.CanPass) return Fail(ResultCode.InvalidOption, "This hero cannot pass right now.");
                ins.Pass = true;
            }
            else
            {
                var opt = d.Options.Find(o => o.SkillId == r.SkillId);
                if (opt == null) return Fail(ResultCode.InvalidOption, "That skill cannot be used right now.");
                if (opt.TargetIds.Count == 0 ? r.TargetId.HasValue : !(r.TargetId.HasValue && opt.TargetIds.Contains(r.TargetId.Value)))
                    return Fail(ResultCode.InvalidOption, "That target is not legal for this skill.");
                ins.SkillId = opt.SkillId;
                ins.TargetId = r.TargetId;
            }
            d.InFlight = true;
            d.ActingSeat = r.Seat;
            d.ActionId = r.ActionId;
            Bump();
            return Okay("Done.", ins);
        }

        // ---------- party decision (one slot: a vote or a both-confirm) ----------

        /// <summary>
        /// Opens a vote; replaces any earlier party decision. sides 0 = default die (d20). The option with the most picks
        /// wins; the dice only settle a tie at the top (Ashmata, 2026-12-23). With <paramref name="unlessAll"/> the
        /// question needs everyone: if the picks differ, that option stands (abandon the run: "no").
        /// </summary>
        public int OpenVote(string title, IEnumerable<VoteOption> options, int sides = 0, string unlessAll = null)
        {
            var p = new PartyDecision { Kind = PartyKind.Vote, Title = title, Sides = sides > 0 ? sides : _opt.DiceSides, UnlessAll = unlessAll };
            foreach (var o in options ?? throw new ArgumentNullException(nameof(options)))
                p.Options.Add(new VoteOption(o.Id, o.Label));
            if (p.Options.Count == 0) throw new ArgumentException("A vote needs at least one option.", nameof(options));
            return OpenParty(p);
        }

        /// <summary>Opens an everyone-presses-ready decision (Embark, retreat). declineCancels lets any seat say no.</summary>
        public int OpenConfirm(string title, bool declineCancels = false)
        {
            return OpenParty(new PartyDecision { Kind = PartyKind.BothConfirm, Title = title, DeclineCancels = declineCancels });
        }

        /// <summary>
        /// The moment went away before the party settled it (the game moved on, a fight started). The decision
        /// stays in the views as cancelled, with <paramref name="reason"/> as a notice, for the retention time.
        /// False if nothing was open.
        /// </summary>
        public bool CancelParty(string reason)
        {
            var p = _party;
            if (p == null || p.Result != null) return false;
            var res = new PartyResult { Kind = p.Kind, Outcome = PartyOutcome.Cancelled, Reason = reason };
            foreach (var kv in p.Picks) res.Picks.Add(new SeatPick { Seat = kv.Key, OptionId = kv.Value });
            Settle(p, res);
            if (string.IsNullOrEmpty(reason)) Bump(); else AddNotice(reason);
            return true;
        }

        /// <summary>False = a roll adds no notices by itself: the caller shows the dice first, then calls <see cref="TellDice"/>.</summary>
        public bool DiceNotices = true;

        /// <summary>Says what was rolled and who won.</summary>
        public void TellDice(PartyResult res, string label)
        {
            foreach (var round in res.Rounds) AddNotice("Dice: " + string.Join(", ", round.Rolls.Select(x => NameOf(x.Seat) + " " + x.Value)));
            AddNotice(NameOf(res.WinningSeat) + " wins the roll: " + label);
        }

        private int _keepPartyId;
        private long _keepPartyUntilMs;

        /// <summary>Keeps the party decision now in the views at least until then (dice still rolling on the screens).</summary>
        public void KeepParty(long untilMs) { _keepPartyId = PartyDecisionId; _keepPartyUntilMs = untilMs; }

        /// <summary>
        /// Drops a settled or cancelled party decision once it has been shown for SessionOptions.PartyRetainMs.
        /// Tick does this too; call it directly for a finer step. True if it went.
        /// </summary>
        public bool ExpireResolvedParty()
        {
            var p = _party;
            if (p == null || p.Result == null || _opt.PartyRetainMs <= 0 || _clock.NowMs - p.ResolvedAtMs < _opt.PartyRetainMs || (p.Id == _keepPartyId && _clock.NowMs < _keepPartyUntilMs)) return false;
            _party = null;
            Bump();
            return true;
        }

        /// <summary>True while a party decision is open and not yet settled.</summary>
        public bool PartyOpen { get { return _party != null && _party.Result == null; } }

        /// <summary>Id of the party decision in the views (open or settled), or 0.</summary>
        public int PartyDecisionId { get { return _party == null ? 0 : _party.Id; } }

        private void Settle(PartyDecision p, PartyResult res)
        {
            p.Result = res;
            p.ResolvedAtMs = _clock.NowMs;
        }

        /// <summary>Removes the party decision (the screen went away, or the result has been shown long enough).</summary>
        public void CloseParty()
        {
            if (_party == null) return;
            _party = null;
            Bump();
        }

        /// <summary>
        /// Time is up (e.g. the coach reached the fork). The picks that exist decide: the most picks win, a tie
        /// goes to the dice. Nobody picked -> NoPick and the caller falls back to the host.
        /// </summary>
        public ActionResult ResolveVoteNow()
        {
            if (_party == null || _party.Result != null || _party.Kind != PartyKind.Vote)
                return Fail(ResultCode.NothingToDecide, "No vote is open.");
            return ResolveVote(_party, 0);
        }

        /// <summary>
        /// Resolves the open party decision only if everyone still present has answered (useful after Tick or
        /// MarkAway, when the seat being waited on left). Otherwise returns Waiting and changes nothing.
        /// </summary>
        public ActionResult ResolveIfComplete()
        {
            var p = _party;
            if (p == null || p.Result != null) return Fail(ResultCode.NothingToDecide, "Nothing is open.");
            if (p.Kind == PartyKind.Vote)
                return p.Picks.Count > 0 && WaitingOn(p).Count == 0 ? ResolveVote(p, 0) : Fail(ResultCode.Waiting, "Still waiting for picks.");
            return ConfirmComplete(p) ? FinishConfirm(p, PartyOutcome.Confirmed, 0) : Fail(ResultCode.Waiting, "Still waiting for ready.");
        }

        /// <summary>Settles an open vote with the picks that are in (for a moment with one option, where the first press is enough).</summary>
        public ActionResult ResolveVoteNow(int actingSeat)
        {
            var p = _party;
            if (p == null || p.Result != null || p.Kind != PartyKind.Vote || p.Picks.Count == 0) return Fail(ResultCode.NothingToDecide, "Nothing is open.");
            return ResolveVote(p, actingSeat);
        }

        /// <summary>
        /// A seat that was removed while the dice of a settled vote were still being thrown: its pick is withdrawn and the
        /// vote is settled again from the picks that are left (the most picks win, a tie = a new roll). Returns the new
        /// instruction, with the same decision id; null when no dice vote is in the views or that seat had no pick in it.
        /// The caller must not have carried the first instruction out.
        /// </summary>
        public Instruction RerollWithout(int seat)
        {
            var p = _party;
            if (p == null || p.Result == null || p.Kind != PartyKind.Vote || p.Result.Outcome != PartyOutcome.Dice || !p.Picks.ContainsKey(seat) || p.Picks.Count < 2) return null;
            p.Picks.Remove(seat);
            p.Result = null;
            return ResolveVote(p, 0).Instruction;
        }

        private int OpenParty(PartyDecision p)
        {
            Bump();
            p.Id = _nextId++;
            p.OpenedAt = Version;
            _party = p;
            return p.Id;
        }

        /// <summary>Present seats that have not answered yet.</summary>
        private List<int> WaitingOn(PartyDecision p)
        {
            // A seat the host plays for is not waited for. A vote waits for every other seat, away or not, until the host
            // acts; a ready check for the seats that are here, and ten seconds for one whose line just closed.
            return (p.Kind == PartyKind.Vote ? VoteSeats() : ReadySeats()).Where(s => !_seats[s].Takeover).Where(s => p.Kind == PartyKind.Vote ? !p.Picks.ContainsKey(s) : !p.Ready.Contains(s)).ToList();
        }

        private PartyDecision OpenPartyFor(ActionRequest r, PartyKind kind, out ActionResult error)
        {
            var p = _party;
            error = null;
            if (p != null && p.Result != null && p.Kind == kind && r.DecisionId == p.Id)
                error = Fail(ResultCode.Stale, "That decision is already settled.");
            else if (p == null || p.Result != null || p.Kind != kind)
                error = (r.DecisionId != 0 && (p == null || r.DecisionId != p.Id))
                    ? Fail(ResultCode.Stale, "Too late, that choice has moved on.")
                    : Fail(ResultCode.NothingToDecide, kind == PartyKind.Vote ? "No vote is open." : "Nothing to confirm right now.");
            else if (IsStale(r, p.OpenedAt) || (r.DecisionId != 0 && r.DecisionId != p.Id))
                error = Fail(ResultCode.Stale, "Too late, that choice has moved on.");
            return error == null ? p : null;
        }

        private ActionResult DoVotePick(ActionRequest r)
        {
            ActionResult error;
            var p = OpenPartyFor(r, PartyKind.Vote, out error);
            if (p == null) return error;
            if (!p.Options.Exists(o => o.Id == r.OptionId)) return Fail(ResultCode.InvalidOption, "That is not one of the choices.");
            p.Picks[r.Seat] = r.OptionId;
            Bump();
            if (WaitingOn(p).Count > 0) return Okay("Pick noted. Waiting for the others.");
            return ResolveVote(p, r.Seat);
        }

        private ActionResult ResolveVote(PartyDecision p, int actingSeat)
        {
            var res = new PartyResult { Kind = PartyKind.Vote };
            foreach (var kv in p.Picks) res.Picks.Add(new SeatPick { Seat = kv.Key, OptionId = kv.Value });
            Settle(p, res);

            if (p.Picks.Count == 0)
            {
                res.Outcome = PartyOutcome.NoPick;
                AddNotice("Nobody picked, so the host decides");
                return Fail(ResultCode.NoPick, "Nobody picked.");
            }

            if (p.Picks.Values.Distinct().Count() == 1)
            {
                res.Outcome = p.Picks.Count == 1 ? PartyOutcome.SinglePick : PartyOutcome.Unanimous;
                res.WinningSeat = p.Picks.Count == 1 ? p.Picks.Keys.First() : 0;
                res.OptionId = p.Picks.Values.First();
                AddNotice((res.Outcome == PartyOutcome.Unanimous ? "Agreed: " : NameOf(res.WinningSeat) + " chose: ") + LabelOf(p, res.OptionId));
            }
            else if (p.UnlessAll != null)
            {
                res.Outcome = PartyOutcome.NotAgreed;
                res.OptionId = p.UnlessAll;
                AddNotice("Not everyone agreed: " + LabelOf(p, res.OptionId));
            }
            else
            {
                var count = p.Picks.Values.GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count());
                int most = count.Values.Max();
                var top = count.Where(kv => kv.Value == most).Select(kv => kv.Key).ToList();
                if (top.Count == 1)
                {
                    res.Outcome = PartyOutcome.Majority;
                    res.OptionId = top[0];
                    AddNotice("Most votes: " + LabelOf(p, res.OptionId) + " (" + most + " of " + p.Picks.Count + ")");
                    return Okay(LabelOf(p, res.OptionId), new Instruction { Kind = InstructionKind.ApplyVote, DecisionId = p.Id, ActingSeat = actingSeat, Party = res });
                }
                // A tie at the top: only the players behind the level options roll.
                res.Outcome = PartyOutcome.Dice;
                res.WinningSeat = RollOff(p.Picks.Where(kv => count[kv.Value] == most).Select(kv => kv.Key).ToList(), p.Sides, res.Rounds);
                res.OptionId = p.Picks[res.WinningSeat];
                if (DiceNotices) TellDice(res, LabelOf(p, res.OptionId)); else Bump();
            }
            return Okay(LabelOf(p, res.OptionId), new Instruction { Kind = InstructionKind.ApplyVote, DecisionId = p.Id, ActingSeat = actingSeat, Party = res });
        }

        /// <summary>Each seat rolls; highest wins; tied seats roll again; after MaxRerolls the lowest seat number wins.</summary>
        private int RollOff(List<int> contenders, int sides, List<DiceRound> rounds)
        {
            for (int rerolls = 0; ; rerolls++)
            {
                var round = new DiceRound();
                foreach (int seat in contenders)
                    round.Rolls.Add(new DiceRoll { Seat = seat, Value = Math.Max(1, Math.Min(sides, _random.Roll(sides))) });
                rounds.Add(round);

                int best = round.Rolls.Max(x => x.Value);
                contenders = round.Rolls.Where(x => x.Value == best).Select(x => x.Seat).ToList();
                if (contenders.Count == 1 || rerolls >= _opt.MaxRerolls) return contenders.Min();
            }
        }

        private static string LabelOf(PartyDecision p, string optionId)
        {
            var o = p.Options.Find(x => x.Id == optionId);
            return o == null || string.IsNullOrEmpty(o.Label) ? optionId : o.Label;
        }

        private ActionResult DoConfirm(ActionRequest r)
        {
            ActionResult error;
            var p = OpenPartyFor(r, PartyKind.BothConfirm, out error);
            if (p == null) return error;

            if (r.Kind == ActionKind.ConfirmDecline)
            {
                if (!p.DeclineCancels) return Fail(ResultCode.InvalidOption, "This cannot be declined.");
                return FinishConfirm(p, PartyOutcome.Declined, r.Seat);
            }
            if (r.Kind == ActionKind.ConfirmUnready)
            {
                if (p.Ready.Remove(r.Seat)) Bump();
                return Okay("Not ready.");
            }
            if (p.Ready.Add(r.Seat)) Bump();
            if (!ConfirmComplete(p)) return Okay("Ready. Waiting for the others.");
            return FinishConfirm(p, PartyOutcome.Confirmed, r.Seat);
        }

        /// <summary>A seat starts a ready check and is ready itself. Busy while another party decision is open.</summary>
        private ActionResult DoPropose(ActionRequest r)
        {
            if (string.IsNullOrEmpty(r.Title) || r.Title.Length > 80) return Fail(ResultCode.InvalidOption, "That cannot be proposed.");
            if (PartyOpen) return Fail(ResultCode.Busy, "The party is already deciding something: " + _party.Title);
            OpenConfirm(r.Title, r.DeclineCancels);
            var p = _party;
            p.Ready.Add(r.Seat);
            AddNotice(NameOf(r.Seat) + " asks: " + r.Title);
            if (!ConfirmComplete(p)) return Okay("Asked. Waiting for the others.");
            return FinishConfirm(p, PartyOutcome.Confirmed, r.Seat);
        }

        /// <summary>Everyone present is ready, and the host is one of them. An Away seat is not waited for.</summary>
        private bool ConfirmComplete(PartyDecision p)
        {
            if (p.Ready.Count == 0 || WaitingOn(p).Count > 0) return false;
            return !IsPresent(GetSeat(HostSeat)) || p.Ready.Contains(HostSeat);
        }

        private ActionResult FinishConfirm(PartyDecision p, PartyOutcome outcome, int seat)
        {
            var res = new PartyResult { Kind = PartyKind.BothConfirm, Outcome = outcome };
            Settle(p, res);
            bool confirmed = outcome == PartyOutcome.Confirmed;
            if (!confirmed) res.WinningSeat = seat;
            AddNotice(confirmed ? "Confirmed: " + p.Title : NameOf(seat) + " said no: " + p.Title);
            return Okay(confirmed ? "Confirmed." : "Cancelled.", new Instruction
            {
                Kind = confirmed ? InstructionKind.ConfirmCompleted : InstructionKind.ConfirmCancelled,
                DecisionId = p.Id, ActingSeat = seat, Party = res
            });
        }

        // ---------- purse: strictly one request at a time, in arrival order ----------

        /// <summary>A spending screen (shop, loot, hospital) is up; purse requests are accepted from now on.</summary>
        public void OpenPurse(string context)
        {
            Bump();
            _purseOpen = true;
            _purseContext = context;
            _purseOpenedAt = Version;
            DropWaitingPurse();
        }

        /// <summary>The spending screen closed. Waiting requests and suggestions are dropped; one already handed out stays until completed.</summary>
        public void ClosePurse()
        {
            if (!_purseOpen) return;
            _purseOpen = false;
            if (_purseQueue.Count > 0) AddNotice("Shop closed; " + _purseQueue.Count + " waiting request(s) dropped");
            DropWaitingPurse();
            Bump();
        }

        /// <summary>Forgets waiting requests and suggestions; a dropped request's sender learns it on a repeat.</summary>
        private void DropWaitingPurse()
        {
            foreach (var q in _purseQueue) AmendPurse(q, "The shop closed before that was done.");
            foreach (var s in _suggestions) _purseOrigins.Remove(s.Id);
            _purseQueue.Clear();
            _suggestions.Clear();
        }

        private void AmendPurse(PurseRequest q, string message)
        {
            KeyValuePair<int, string> from;
            if (_purseOrigins.TryGetValue(q.Id, out from)) AmendResult(from.Key, from.Value, ResultCode.Failed, message);
            _purseOrigins.Remove(q.Id);
        }

        /// <summary>
        /// Hands out the next request to execute, or null if none is waiting or one is still in flight.
        /// Call CompletePurse before asking again.
        /// </summary>
        public PurseRequest NextPurseRequest()
        {
            if (_purseInFlight != null || _purseQueue.Count == 0) return null;
            _purseInFlight = _purseQueue[0];
            _purseQueue.RemoveAt(0);
            Bump();
            return _purseInFlight;
        }

        /// <summary>Report the result of the request handed out by NextPurseRequest. Everyone gets a notice.</summary>
        public void CompletePurse(bool ok, string message = null)
        {
            var q = _purseInFlight;
            if (q == null) return;
            _purseInFlight = null;
            if (ok) _purseOrigins.Remove(q.Id);
            else AmendPurse(q, string.IsNullOrEmpty(message) ? "That did not go through." : message);
            string text = NameOf(q.Seat) + ": " + q.Kind + " " + (string.IsNullOrEmpty(q.Label) ? q.ItemKey : q.Label);
            if (ok && q.Cost > 0) text += " (" + q.Cost + " " + q.Currency + ")";
            if (!ok) text += " failed";
            if (!string.IsNullOrEmpty(message)) text += " - " + message;
            AddNotice(text);
        }

        /// <summary>Host turns a guest's suggestion into a real request made by the host.</summary>
        public ActionResult AcceptSuggestion(int actingSeat, int suggestionId)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can accept suggestions.");
            var s = _suggestions.Find(x => x.Id == suggestionId);
            if (s == null) return Fail(ResultCode.NothingToDecide, "That suggestion is gone.");
            if (_purseQueue.Count >= MaxPurseQueue) return Fail(ResultCode.Busy, "Too many requests are waiting.");
            _suggestions.Remove(s);
            _purseQueue.Add(new PurseRequest
            {
                Id = s.Id, Seat = HostSeat, SuggestedBySeat = s.Seat, Kind = s.Kind, ItemKey = s.ItemKey,
                Label = s.Label, Cost = s.Cost, Currency = s.Currency
            });
            Bump();
            return Okay("Queued.");
        }

        public ActionResult DismissSuggestion(int actingSeat, int suggestionId)
        {
            if (actingSeat != HostSeat) return Fail(ResultCode.NotYours, "Only the host can dismiss suggestions.");
            if (_suggestions.RemoveAll(x => x.Id == suggestionId) == 0) return Fail(ResultCode.NothingToDecide, "That suggestion is gone.");
            _purseOrigins.Remove(suggestionId);
            Bump();
            return Okay("Dismissed.");
        }

        private ActionResult DoPurse(ActionRequest r)
        {
            if (!_purseOpen) return Fail(ResultCode.NothingToDecide, "Nothing can be bought right now.");
            if (IsStale(r, _purseOpenedAt)) return Fail(ResultCode.Stale, "Too late, that screen has changed.");
            if (!ShortText(r.PurseKind, false) || !ShortText(r.ItemKey, false) || !ShortText(r.Label, true) || !ShortText(r.Currency, true) || r.Cost < 0)
                return Fail(ResultCode.InvalidOption, "That request is not valid.");

            var q = new PurseRequest
            {
                Id = _nextId++, Seat = r.Seat, Kind = r.PurseKind, ItemKey = r.ItemKey,
                Label = r.Label, Cost = r.Cost, Currency = r.Currency
            };
            bool suggestion = SpendingMode == SpendingMode.HostOnly && r.Seat != HostSeat;
            var list = suggestion ? _suggestions : _purseQueue;
            if (list.Count >= (suggestion ? MaxSuggestions : MaxPurseQueue)) return Fail(ResultCode.Busy, "Too many requests are waiting.");
            list.Add(q);
            _purseOrigins[q.Id] = new KeyValuePair<int, string>(r.Seat, r.ActionId);
            Bump();
            return Okay(suggestion ? "Suggested to the host." : "Request queued.");
        }

        private static bool ShortText(string s, bool optional)
        {
            return string.IsNullOrEmpty(s) ? optional : s.Length <= 64;
        }
    }
}
