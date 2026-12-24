using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Dd2CouchCoopPlus.Core
{
    // ---------- injectables ----------

    /// <summary>The session's only source of randomness (dice and tokens). Never the game's RNG.</summary>
    public interface IRandom
    {
        /// <summary>Uniform integer in 1..sides inclusive.</summary>
        int Roll(int sides);
        void NextBytes(byte[] buffer);
    }

    public interface IClock
    {
        /// <summary>Monotonic milliseconds.</summary>
        long NowMs { get; }
    }

    /// <summary>Production random source: OS crypto RNG, unbiased rolls.</summary>
    public sealed class CryptoRandom : IRandom, IDisposable
    {
        private readonly RandomNumberGenerator _rng = RandomNumberGenerator.Create();
        private readonly byte[] _four = new byte[4];

        public int Roll(int sides)
        {
            if (sides < 1) throw new ArgumentOutOfRangeException(nameof(sides));
            uint n = (uint)sides, limit = uint.MaxValue - (uint.MaxValue % n);
            uint v;
            do { _rng.GetBytes(_four); v = BitConverter.ToUInt32(_four, 0); } while (v >= limit);
            return (int)(v % n) + 1;
        }

        public void NextBytes(byte[] buffer) { _rng.GetBytes(buffer); }
        public void Dispose() { _rng.Dispose(); }
    }

    public sealed class StopwatchClock : IClock
    {
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        public long NowMs { get { return _sw.ElapsedMilliseconds; } }
    }

    public sealed class SessionOptions
    {
        public int AwayAfterMs = 15000;
        /// <summary>
        /// A ready check (Inn "Set out", retreat, "Move on?") keeps waiting this long for a seat whose connection just
        /// closed, so a Wi-Fi blip does not leave a player behind (Ashmata, 2026-12-11). After it, and for a seat that
        /// only went quiet, the others go without it. Votes have no such clock: they wait until the host acts
        /// (Session.VoteSeats).
        /// </summary>
        public int ReadyGraceMs = 10000;
        public int DiceSides = 20;
        public int MaxRerolls = 20;
        /// <summary>Takeover of a seat ends when that seat's player returns.</summary>
        public bool AutoClearTakeoverOnReturn = true;
        /// <summary>The host sits at the Shared Screen, so seat 1 never goes Away.</summary>
        public bool HostAlwaysPresent = true;
        public SpendingMode SpendingMode = SpendingMode.Shared;
        /// <summary>
        /// Votes show who picked WHAT while they are still open (PartyView.Picks). False = the older rule: only
        /// who has picked is visible until the vote is settled.
        /// </summary>
        public bool LivePicks = true;
        /// <summary>
        /// A settled or cancelled party decision stays in every view this long, then goes by itself (on Tick or
        /// ExpireResolvedParty). 0 or less = it stays until CloseParty or the next decision.
        /// </summary>
        public int PartyRetainMs = 3000;
    }

    // ---------- enums ----------

    public enum SeatState { Connected, Away }
    public enum SpendingMode { Shared, HostOnly }
    public enum JoinCode { Seated, Pending, Rejected, Full }

    public enum ResultCode
    {
        Ok,
        Stale,            // based on a version older than the open decision
        NotYours,         // wrong seat / not host
        NothingToDecide,  // no matching open decision
        InvalidOption,
        Busy,             // decision already in flight, or queue full
        BadRequest,       // malformed request (not logged)
        NoPick,           // ResolveVoteNow with no picks: caller falls back to host
        Waiting,          // ResolveIfComplete: not everyone has answered yet
        Failed            // accepted earlier, but the game later refused it (only seen on a repeated actionId)
    }

    public enum ActionKind { HeroSkill, HeroPass, VotePick, ConfirmReady, ConfirmUnready, ConfirmDecline, PurseRequest, HeroManage, ConfirmPropose }
    public enum ManageVerb { EquipSkill, UnequipSkill, EquipItem, UnequipItem }
    public enum InstructionKind { ExecuteHeroAction, ApplyVote, ConfirmCompleted, ConfirmCancelled }
    public enum PartyKind { Vote, BothConfirm }
    /// <summary>Majority: one option had the most picks. Dice: the options with the most picks were level. NotAgreed: the question needed everyone, and the picks differed.</summary>
    public enum PartyOutcome { Unanimous, Majority, NotAgreed, Dice, SinglePick, NoPick, Confirmed, Declined, Cancelled }
    public enum HeroActionState { Open, InFlight }

    // ---------- requests and results ----------

    /// <summary>One controller request. Fill only the fields the Kind needs.</summary>
    public sealed class ActionRequest
    {
        public int Seat;
        public string ActionId;
        public ulong BasedOnVersion;
        public ActionKind Kind;
        // HeroSkill / HeroPass
        public uint HeroId;
        public string SkillId;
        public uint? TargetId;
        // VotePick
        public string OptionId;
        // VotePick / Confirm*: the party decision this answers (PartyView.DecisionId). 0 = whichever is open.
        public int DecisionId;
        // ConfirmPropose: the ready check to start, with the sender already ready
        public string Title;
        public bool DeclineCancels;
        // PurseRequest
        public string PurseKind;
        public string ItemKey;
        public string Label;
        public int Cost;
        public string Currency;
        // HeroManage: HeroId, plus SkillId (skill verbs), ItemKey (EquipItem), Slot, SlotKind (UnequipItem)
        public ManageVerb ManageVerb;
        public int? Slot;
        /// <summary>"trinket" or "combat".</summary>
        public string SlotKind;
    }

    /// <summary>Something the caller must now do in the game. Handed out exactly once.</summary>
    public sealed class Instruction
    {
        public InstructionKind Kind;
        public int DecisionId;
        public int ActingSeat;
        // ExecuteHeroAction
        public uint HeroId;
        public bool Pass;
        public string SkillId;
        public uint? TargetId;
        // ApplyVote / ConfirmCompleted / ConfirmCancelled
        public PartyResult Party;
    }

    public sealed class ActionResult
    {
        public ResultCode Code;
        public string Message;
        /// <summary>True when this is the stored answer to a repeated actionId. Instruction is then always null.</summary>
        public bool Duplicate;
        public Instruction Instruction;
        public bool Ok { get { return Code == ResultCode.Ok; } }
    }

    public sealed class JoinResult
    {
        public JoinCode Code;
        public string Message;
        public int Seat;        // when Seated
        public int PendingId;   // when Pending
        /// <summary>Token the device stores. Works with Reconnect once the host has approved.</summary>
        public string Token;
    }

    public sealed class PendingJoin
    {
        public int PendingId;
        public string Name;
    }

    // ---------- decision inputs ----------

    public sealed class HeroOption
    {
        public string SkillId;
        /// <summary>Legal targets. Empty = the skill takes no target.</summary>
        public List<uint> TargetIds = new List<uint>();
        public HeroOption() { }
        public HeroOption(string skillId, params uint[] targetIds) { SkillId = skillId; TargetIds.AddRange(targetIds); }
    }

    public sealed class VoteOption
    {
        public string Id;
        public string Label;
        public VoteOption() { }
        public VoteOption(string id, string label) { Id = id; Label = label; }
    }

    public sealed class PurseRequest
    {
        public int Id;
        public int Seat;
        /// <summary>0, or the guest seat whose suggestion the host accepted.</summary>
        public int SuggestedBySeat;
        public string Kind;
        public string ItemKey;
        public string Label;
        public int Cost;
        public string Currency;
    }

    /// <summary>One change to a hero's loadout, handed out by NextManageRequest. The core checks ownership only, not items.</summary>
    public sealed class ManageRequest
    {
        public int Id;
        /// <summary>Who asked (the host, when acting for a taken-over seat).</summary>
        public int Seat;
        public string ActionId;
        public uint HeroId;
        public ManageVerb Verb;
        public string SkillId;
        public string ItemKey;
        public int? Slot;
        public string SlotKind;
    }

    // ---------- party results ----------

    public sealed class SeatPick { public int Seat; public string OptionId; }
    public sealed class DiceRoll { public int Seat; public int Value; }
    public sealed class DiceRound { public List<DiceRoll> Rolls = new List<DiceRoll>(); }

    public sealed class PartyResult
    {
        public PartyKind Kind;
        public PartyOutcome Outcome;
        public string OptionId;     // votes: winning option (null for NoPick)
        public int WinningSeat;     // Dice / SinglePick: whose pick stood; Declined: who declined
        /// <summary>Cancelled: the sentence given to CancelParty. Otherwise null.</summary>
        public string Reason;
        public List<SeatPick> Picks = new List<SeatPick>();
        public List<DiceRound> Rounds = new List<DiceRound>();
    }

    // ---------- views (plain snapshots; treat as read-only) ----------

    public sealed class SessionView
    {
        public ulong Version;
        public int YourSeat;
        public bool IsHost;
        public SpendingMode SpendingMode;
        public List<SeatView> Seats = new List<SeatView>();
        public List<OwnershipView> Ownership = new List<OwnershipView>();
        /// <summary>Heroes that go to another player once their turn is over.</summary>
        public List<HeroMoveView> HeroMoves = new List<HeroMoveView>();
        /// <summary>Who played a hero before the last change ("Ask for yours back").</summary>
        public List<HeroMoveView> HeroesBefore = new List<HeroMoveView>();
        /// <summary>Open questions "may I play that hero?".</summary>
        public List<HeroAskView> HeroAsks = new List<HeroAskView>();
        public HeroActionView HeroAction;   // null when none
        public PartyView Party;             // null when none
        public PurseView Purse;
        public ManageView Manage;
        public List<PurseRequest> Suggestions = new List<PurseRequest>(); // host only
        public List<Notice> Notices = new List<Notice>();
    }

    public sealed class SeatView
    {
        public int Seat;
        public string Name;
        public SeatState State;
        public bool IsHost;
        public bool Takeover;
        /// <summary>The phone's connection is slow.</summary>
        public bool Slow;
    }

    public sealed class OwnershipView { public uint HeroId; public int Seat; public bool Yours; public bool YouMayAct; }

    public sealed class HeroMoveView { public uint HeroId; public int Seat; /* the host ordered it: only the host takes it back */ public bool ByHost; }

    public sealed class HeroAskView
    {
        public int Id, FromSeat;
        public uint HeroId;
        /// <summary>This seat may say yes or no.</summary>
        public bool YouAnswer;
    }

    public sealed class HeroActionView
    {
        public int DecisionId;
        public ulong OpenedAtVersion;
        public uint HeroId;
        public int OwnerSeat;
        public HeroActionState State;
        public bool YouMayAct;
        public bool CanPass;
        public List<HeroOption> Options = new List<HeroOption>();
    }

    public sealed class PartyView
    {
        public int DecisionId;
        public ulong OpenedAtVersion;
        public PartyKind Kind;
        public string Title;
        public bool Resolved;
        public bool YouMayAct;
        public List<int> WaitingOnSeats = new List<int>();
        // Vote
        public List<VoteOption> Options = new List<VoteOption>();
        public List<int> PickedSeats = new List<int>();   // who has picked
        /// <summary>Who picked what. Filled while open only with SessionOptions.LivePicks (the default); always once resolved.</summary>
        public List<SeatPick> Picks = new List<SeatPick>();
        public string YourPick;
        // BothConfirm
        public bool MustBeUnanimousNoDice;
        public bool DeclineAllowed;
        public List<int> ReadySeats = new List<int>();
        public bool YouAreReady;
        /// <summary>Set once resolved: picks and every dice round.</summary>
        public PartyResult Result;
    }

    public sealed class PurseView
    {
        public bool Open;
        public string Context;
        public bool YouMayBuy;      // false = your requests become suggestions (or purse closed)
        public PurseRequest InFlight;
        public List<PurseRequest> Queued = new List<PurseRequest>();
    }

    public sealed class ManageView
    {
        public bool Open;
        /// <summary>Session version at which management last opened; send it back as BasedOnVersion.</summary>
        public ulong Version;
        /// <summary>Why it is closed ("In a fight"). Null while open.</summary>
        public string Why;
        public ManageInFlightView InFlight;   // null when nothing is being executed
        public int QueuedCount;
        /// <summary>Assigned heroes this seat may change (its own, or a taken-over seat's for the host). Not filtered by Open.</summary>
        public List<uint> YouMayManage = new List<uint>();
    }

    public sealed class ManageInFlightView { public int Seat; public uint HeroId; public ManageVerb Verb; }

    public sealed class Notice { public ulong Version; public string Text; }
}
