using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>
    /// Group decisions (docs/group-decisions.md): turns what the game is waiting on (a fork, an encounter, the
    /// Inn, a prompt) into ONE party decision in the rules core, and the settled decision back into exactly one
    /// call into the game. No Unity, no game types. Main thread only.
    ///
    /// The core owns who picked what, the dice, exactly-once and the three-second afterglow. This class owns the
    /// words on the cards, when a decision opens or is called off, the coach hold, and the few flows that need
    /// more than one game call (leaving the Inn, retreat).
    ///
    /// While no guest is connected nothing here opens or holds anything: the host plays the plain game.
    /// </summary>
    public sealed class DecisionDirector
    {
        public const int IdlePollMs = 250;
        public const int CombatPollMs = 1000;
        public const int HoldRefreshMs = 1000;
        /// <summary>How long the game's "leave the Inn?" dialog may take to appear after Embark was pressed for the party.</summary>
        public const int LeaveDialogTimeoutMs = 3000;
        /// <summary>How long a region picked for the leave flow may take to show as chosen.</summary>
        public const int LeaveRegionTimeoutMs = 10000;
        /// <summary>The game only takes a retreat while a hero is choosing; keep trying this long.</summary>
        public const int RetreatRetryMs = 5000;

        public const string Fork = "fork", Node = "node", Region = "region", Confession = "confession", Lair = "lair",
            Inn = "inn", Embark = "embark", Retreat = "retreat", MoveOn = "moveon";

        /// <summary>
        /// After a fight at a MAJOR stop (see <see cref="MajorNodeTypes"/>) ask everyone "Move on?" and hold the coach
        /// until every present seat is ready. OFF by default: it depends on the coach hold, which has not been
        /// proven in the real game yet. While off, nothing is asked and nothing is held after any fight.
        /// </summary>
        public bool ReadyAfterMajorFight { get; set; }

        /// <summary>
        /// Node type ids (as the journey adapter names the stop the party is at) that count as major: the Lair
        /// ("dungeon"), a region's guardian, the Mountain / final boss. Compared ignoring case. Ordinary fights,
        /// shrines, hospitals, hoarders and encounters are never in it.
        /// </summary>
        public readonly HashSet<string> MajorNodeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "dungeon", "guardian", "mountain", "boss" };

        public const string MovedOn = "The coach moved on.";
        private bool _wasInCombat, _afterFight;

        public const string ForkGone = "The coach took a road on its own.";
        public const string ChoiceGone = "The choice was made on the Shared Screen.";
        public const string FightStarted = "A fight started.";
        public const string FightOver = "The fight is over.";
        public const string LeftInn = "The party left the Inn.";
        public const string RunEndsHere = "The run ends at this Inn: there is no road on. End it in the End Run room on the Shared Screen.";
        public const string SetOut = "The coach has set out.";
        public const string HostAlone = "Nobody else is playing, so the host decides.";
        /// <summary>
        /// Menu and quit questions are the host's alone (2026-12-11): never a vote, and the host's click goes
        /// straight to the game even while another vote is open. By the game's own dialog type
        /// (CommonUiBhv.ConfirmationDialogType): leaving to the main menu or to the desktop, from a run or from the main
        /// menu. <see cref="HostMenuDialogType"/> is the adapter's name for an untyped dialog ("Default",
        /// "HotkeyCloseable") shown while the pause menu, the options or the main menu is open (resolution, feedback,
        /// delete a save, ...). "AbandonRun", "DiscardItem" and every dialog not named here stay votes.
        /// </summary>
        public const string HostMenuDialogType = "HostMenu";
        public static readonly HashSet<string> HostOnlyDialogTypes = new HashSet<string>(StringComparer.Ordinal)
            { "AbandonRunMainMenu", "AbandonRunExitGame", "MainMenuExitGame", HostMenuDialogType };
        public static bool IsHostOnlyDialog(string dialogType) { return dialogType != null && HostOnlyDialogTypes.Contains(dialogType); }
        public const string NotHere = "That cannot be suggested here.";
        public const string Dialog = "dialog", DialogGone = "Answered on the Shared Screen.";
        /// <summary>Banner after the host pressed Yes on a question from the game while another decision is open.</summary>
        public const string FinishFirst = "Finish the open vote first";
        /// <summary>How long a "Retreat?" stays open, and how soon the same player may ask again.</summary>
        public const int RetreatAskMs = 30000, RetreatAgainMs = 20000;
        private readonly Dictionary<int, long> _retreatAsked = new Dictionary<int, long>();
        public const string WhereFirst = "Choose the next region first.";
        /// <summary>How long the screen after the Inn stands before anything is pressed on it.</summary>
        public const int EmbarkLookMs = 2500;
        /// <summary>Closes the open room on the Shared Screen. True = nothing is open. A problem = it cannot be closed, and why.</summary>
        public delegate bool Clearing(out string problem);
        public Clearing ClearInn;
        public const string NoLeaveDialog = "The game did not let the coach leave. Is the bag too full? The host can press Embark on the Shared Screen.";

        private sealed class Opt
        {
            public string Id, Label, Desc, IconId;
            public uint ProposedBy;
            public List<uint> Approve, Disapprove;
            public readonly List<KeyValuePair<string, string>> Tags = new List<KeyValuePair<string, string>>();
        }

        private sealed class Active
        {
            public int CoreId;
            public string Moment, Key, Title, Subtitle, Button;
            public bool Vote, PressAndHold, CanDecline, CoachHold;
            /// <summary>One option only: the first press, from anyone, is enough.</summary>
            public bool Single;
            public long OpenedMs;
            public List<Opt> Options = new List<Opt>();
            /// <summary>Settled or called off: the game has been told (or nothing is left to tell it).</summary>
            public bool Done;
            public string ResultText;
            /// <summary>The vote went to the dice and they are still rolling: the game is told at <see cref="RollUntil"/>.</summary>
            public Instruction Rolling;
            public long RollUntil;
            public HostDice Dice;
        }

        private enum Leave { None, AfterRegion, WaitDialog }

        private readonly Session _session;
        private readonly IClock _clock;
        private readonly IGameJourney _journey;
        private readonly Action<string> _log;
        private readonly Func<bool> _inCombat;
        /// <summary>Whose click on the PC this is (a guest can use the PC's mouse from a phone). Null = the host's.</summary>
        public Func<int> Clicker;
        private int ClickSeat { get { return Clicker == null ? Session.HostSeat : Clicker(); } }
        /// <summary>A sentence for the banner after a swallowed click that is not a vote ("Finish the open vote first"), for two seconds.</summary>
        private string _clickNote;
        private long _clickNoteUntil;
        public const int ClickNoteMs = 2000;
        private JourneySnapshot _snap;
        private long _lastPollMs = long.MinValue / 2;
        private int _lastTick = int.MinValue;
        private bool _pollNow = true;
        private string _readErrorLogged;
        private Active _active;
        /// <summary>Moment already dealt with (settled, called off or handed back to the host): not opened again by itself.</summary>
        private string _handledKey;
        /// <summary>Moment handed back to the host after the game refused or the vote was called off: the host's clicks go straight to the game.</summary>
        private string _fallbackKey;
        private long _holdAt = long.MinValue / 2;
        private bool _holding;
        private Leave _leave;
        /// <summary>Who is ready to set out from this Inn. Nobody leaves the Inn's rooms until everyone is.</summary>
        private readonly SortedSet<int> _resting = new SortedSet<int>();
        private readonly List<int> _heldBy = new List<int>(); // who "Set out" waited for at the last look (LeaveIfLetGo)
        private bool _letGo; // the host let go of the last one missing, and the coach has not left yet
        /// <summary>The game refused the voted region at this Inn: the region is chosen on the Shared Screen.</summary>
        private bool _regionRefused;
        /// <summary>Seat -> the region that player wants next, chosen any time at the Inn; and the regions on offer.</summary>
        private readonly SortedDictionary<int, string> _where = new SortedDictionary<int, string>();
        private List<Opt> _whereOptions = new List<Opt>();
        private bool _mayGo; // the screen after the Inn waits for one Continue
        private long _leaveDeadline;
        private long _retreatUntil = long.MinValue / 2;
        private bool _retreatPending;
        private int _seq;
        private ulong _rev;
        private string _placeSig = "|", _hostScreen;
        /// <summary>The bag has been fine for this long before the window the game opened over it is closed.</summary>
        public const int BagCloseMs = 1500;
        private int _bagOver;
        private bool _bagWasOver, _bagTheirs, _bagAlone; // the game opened the window; the host did; nothing is open beside it
        private long _bagFineAt;
        private string _bagRefusal;
        private string _placeKind, _placeTitle;
        private readonly List<string> _placeLines = new List<string>();
        private readonly List<string> _canPropose = new List<string>();

        /// <param name="inCombat">The hub's own answer to "is a fight on" (from the combat read).</param>
        public DecisionDirector(Session session, IClock clock, IGameJourney journey, Action<string> log, Func<bool> inCombat)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _journey = journey ?? throw new ArgumentNullException(nameof(journey));
            _log = log ?? (s => { });
            _inCombat = inCombat ?? (() => false);
            _session.DiceNotices = false; // said once the dice have landed
        }

        /// <summary>Goes up when the place card or the wording of the decision changed (the core's version covers picks and results).</summary>
        public ulong Revision { get { return _rev; } }

        /// <summary>Latest good read of the journey; null before the first one.</summary>
        public JourneySnapshot Snapshot { get { return _snap; } }

        /// <summary>The coach is being held for a vote right now.</summary>
        public bool Holding { get { return _holding; } }

        /// <summary>Moment of the decision in the views ("fork", "inn", ...), or null.</summary>
        public string ActiveMoment { get { return _active == null ? null : _active.Moment; } }

        // ------------------------------------------------------------ once per frame

        public void Update(long now)
        {
            bool inCombat = _inCombat();
            if (_pollNow || _leave == Leave.WaitDialog || _journey.ChangeTick != _lastTick || now - _lastPollMs >= (inCombat ? CombatPollMs : IdlePollMs))
                Read(now);

            if (_wasInCombat && !inCombat) { _afterFight = true; Read(now); } // a fight just ended: look where we are
            if (inCombat) _afterFight = false;
            _wasInCombat = inCombat;

            CloseBag(now);
            _session.ExpireResolvedParty();
            if (_active != null && _session.PartyDecisionId != _active.CoreId)
            {
                // The afterglow is over, or something else replaced it.
                ReleaseHold();
                _active = null;
                _rev++;
            }

            JourneySnapshot snap = _snap;
            // "Counted", not "connected": every seated guest gets the vote and holds it, away or not, until the host
            // presses Play for Them or Remove (the core's rule: Session.AnyGuestCounted, VoteSeats).
            bool guests = _session.AnyGuestCounted;
            Active a = _active;
            ForgetGoneSeats();
            if (_clickNote != null && now >= _clickNoteUntil) { _clickNote = null; _rev++; }
            // What was dealt with is forgotten as soon as the game shows something else, guests or no guests: otherwise
            // the next Lair prompt or expedition screen got no vote when the guest was away in between.
            if (snap != null && _handledKey != null && (a == null || a.Done) && MomentKey(snap) != _handledKey) { _handledKey = null; _fallbackKey = null; }
            if (IsRolling)
            {
                string gone = WhyGone(a, snap, inCombat);
                if (gone != null) CallOff(a, gone);
                else if (DropRemovedRollers(a, now)) { }
                else if (a.Dice.Waiting && !_session.AnyGuestCounted) Throw(a, now, "no guest is left");
                else if (a.Dice.Waiting && now >= a.RollUntil)
                {
                    // Nobody pressed Roll for 45 s. The dice of the players who are here and simply not pressing roll by
                    // themselves. The die of someone who is away never does: it waits for the host's "Roll for <name>",
                    // and the clock starts again.
                    List<int> here = PresentRollers(a.Dice);
                    if (here.Count > 0) Cast(a, here, now, "nobody pressed Roll");
                    else { a.RollUntil = now + HostDice.AutoRollMs; _session.KeepParty(a.RollUntil + 1000); }
                }
                else if (!a.Dice.Waiting && a.Dice.Thrown < a.Dice.Rounds.Count && now >= a.RollUntil)
                {
                    // A tie has landed: the tied players roll again from their phones (or the Shared Screen).
                    a.Dice.Waiting = true;
                    a.Dice.StartMs = now;
                    a.RollUntil = now + HostDice.AutoRollMs;
                    _session.KeepParty(a.RollUntil + 1000);
                    _rev++;
                }
                else if (!a.Dice.Waiting && now >= a.RollUntil)
                {
                    Instruction settled = a.Rolling;
                    a.Rolling = null;
                    _session.TellDice(settled.Party, LabelOf(a, settled.Party.OptionId));
                    CarryOut(settled, now);
                }
                else if (a.CoachHold && now - _holdAt >= HoldRefreshMs) Hold(now, a.Title);
            }
            else if (a != null && !a.Done)
            {
                string gone = WhyGone(a, snap, inCombat);
                if (gone != null) CallOff(a, gone);
                else
                {
                    ActionResult r = _session.ResolveIfComplete(); // a seat that was removed or is played for is not waited for
                    if (r.Instruction != null) Handle(r.Instruction, now);
                    else if (!_session.AnyGuestCounted) CallOff(a, HostAlone); // the last guest was removed
                }
                if (!a.Done && a.Moment == Retreat && now - a.OpenedMs >= RetreatAskMs) CallOff(a, "Not everyone answered, so the party fights on.");
                if (!a.Done && a.CoachHold && now - _holdAt >= HoldRefreshMs) Hold(now, a.Title);
            }
            else if (guests && !_session.PartyOpen && snap != null)
            {
                bool opened = _leave == Leave.None && (!inCombat || snap.Moment == MomentKinds.Lair || FightQuestion(snap)) && OpenForMoment(snap, MomentName(snap), false, now);
                if (_afterFight && !inCombat)
                {
                    // Leaving a major stop after its fight: everyone says "ready" first. The Lair's own
                    // "press on or leave?" prompt is a vote already, so it is not asked twice.
                    _afterFight = false;
                    if (ReadyAfterMajorFight && !opened && !_session.PartyOpen && snap.Moment != MomentKinds.Lair && IsMajor(snap))
                    {
                        OpenReady(MoveOn, MoveOn + ":" + snap.Place.NodeType, "Move on?", "The coach waits until everyone is ready.", "Ready", false, false, 0, null, now);
                        if (_active != null && _active.Moment == MoveOn && !_active.Done) { _active.CoachHold = true; Hold(now, _active.Title); }
                    }
                }
            }
            else if (!guests) _afterFight = false;

            if (snap != null && snap.Inn == null) { _resting.Clear(); _where.Clear(); _regionRefused = false; }
            LeaveIfLetGo(snap, now);
            if (_heldBy.Count == 0 && _leave == Leave.None && _resting.Count > 0) _heldBy.AddRange(NotResting());
            StepLeave(snap, now);
            StepEmbark(snap, now);
            StepRetreat(inCombat, now);
            RefreshPlace(snap, inCombat);
            if (IsRolling) Brief(_active.Dice);
        }

        /// <summary>
        /// A removed player's "ready to set out", region wish and retreat pause go with them: the next player to get
        /// that seat number starts clean. The hub calls this when it removes a seat; Update sweeps as well.
        /// </summary>
        public void ForgetSeat(int seat)
        {
            bool had = _resting.Remove(seat);
            had |= _where.Remove(seat);
            _retreatAsked.Remove(seat);
            if (had) _rev++;
            if (IsRolling && !_session.SeatExists(seat)) DropRemovedRollers(_active, _clock.NowMs);
        }

        private void ForgetGoneSeats()
        {
            if (_resting.Count == 0 && _where.Count == 0 && _retreatAsked.Count == 0) return;
            for (int i = 1; i <= Session.MaxSeats; i++) if (!_session.SeatExists(i)) ForgetSeat(i);
        }

        private void Read(long now)
        {
            _pollNow = false;
            _lastPollMs = now;
            _lastTick = _journey.ChangeTick;
            JourneySnapshot snap;
            string error;
            bool ok;
            try { ok = _journey.TryReadJourney(out snap, out error); }
            catch (Exception e) { ok = false; snap = null; error = e.GetType().Name + " " + e.Message; }
            if (ok && snap != null)
            {
                _snap = snap;
                _readErrorLogged = null;
                return;
            }
            // Keep the previous picture: one failed read must not call a vote off.
            if (error != _readErrorLogged)
            {
                _readErrorLogged = error;
                _log("could not read the journey: " + error);
            }
        }

        private bool IsMajor(JourneySnapshot s)
        {
            return s != null && s.Place != null && !string.IsNullOrEmpty(s.Place.NodeType) && MajorNodeTypes.Contains(s.Place.NodeType);
        }

        // ------------------------------------------------------------ which moment, and is it still there

        private static string MomentName(JourneySnapshot s)
        {
            switch (s.Moment)
            {
                case MomentKinds.Fork: return Fork;
                case MomentKinds.NodeChoice: return Node;
                case MomentKinds.Confession: return Confession;
                case MomentKinds.RegionChoice: return Region;
                case MomentKinds.Lair: return Lair;
                case MomentKinds.Embark: return Embark;
                case MomentKinds.Dialog: return Dialog;
                default: return null;
            }
        }

        private static string MomentKey(JourneySnapshot s)
        {
            switch (s.Moment)
            {
                case MomentKinds.Fork: return Fork + ":" + (s.Fork == null ? "" : s.Fork.Id);
                case MomentKinds.NodeChoice: return Node + ":" + (s.NodeChoice == null ? "" : s.NodeChoice.Id);
                case MomentKinds.Confession: return Confession;
                case MomentKinds.RegionChoice: return Region;
                case MomentKinds.Lair: return Lair;
                case MomentKinds.Embark: return Embark;
                case MomentKinds.Dialog: return DialogKey(s.Dialog);
                default: return null;
            }
        }

        /// <summary>A real yes/no question (two buttons) is on screen: the only road decision that is also asked during a fight.</summary>
        private static bool FightQuestion(JourneySnapshot s)
        {
            return s != null && s.Moment == MomentKinds.Dialog && s.Dialog != null && s.Dialog.Kind == "confirm" && s.Dialog.HasDecline && !IsHostOnlyDialog(s.Dialog.Type);
        }

        private static string DialogKey(DialogInfo d) { return d == null ? Dialog : Dialog + ":" + d.Type + ":" + d.Title + ":" + d.Body; }

        /// <summary>Why an open decision no longer matches the game, or null while it does.</summary>
        private string WhyGone(Active a, JourneySnapshot s, bool inCombat)
        {
            if (a.Moment == Retreat) return inCombat ? null : FightOver;
            // A yes/no question the game asks in the middle of a fight (abandon the run, from the pause menu) stays a
            // vote: called off here, the host's second click on Yes would go straight to the game.
            if (inCombat && a.Moment != Lair && !(a.Moment == Dialog && FightQuestion(s))) return FightStarted;
            if (s == null) return null;
            switch (a.Moment)
            {
                case Fork: return s.Fork != null && s.Fork.Open && a.Key == Fork + ":" + s.Fork.Id ? null : ForkGone;
                case Node: return s.NodeChoice != null && s.NodeChoice.Selectable && a.Key == Node + ":" + s.NodeChoice.Id ? null : ChoiceGone;
                case Confession: return s.Confession != null ? null : ChoiceGone;
                case Region: return s.Region != null && s.Region.Options.Count > 0 ? null : LeftInn;
                case Lair: return s.Dialog != null && s.Dialog.Kind == "lair" ? null : ChoiceGone;
                case Dialog: return s.Dialog != null && s.Dialog.Kind == "confirm" && a.Key == DialogKey(s.Dialog) ? null : DialogGone; // another question is another vote
                case Embark: return s.Embark != null && s.Embark.ScreenUp ? null : SetOut;
                case Inn: return s.Inn != null ? null : LeftInn;
                case MoveOn: return IsMajor(s) ? null : MovedOn;
                default: return null;
            }
        }

        // ------------------------------------------------------------ opening

        /// <param name="byHostClick">The host clicked the native control: a region may be voted on again.</param>
        private bool OpenForMoment(JourneySnapshot s, string moment, bool byHostClick, long now)
        {
            if (s == null || moment == null || _session.PartyOpen || IsRolling) return false;
            switch (moment)
            {
                case Fork:
                {
                    ForkInfo f = s.Fork;
                    if (f == null || !f.Open) return false;
                    string key = Fork + ":" + f.Id;
                    if (key == _handledKey) return false;
                    var options = ForkOptions(f);
                    if (options.Count < 2) return false; // one road: nothing to vote on
                    OpenVote(Fork, key, "Which road?", "The coach waits at the fork.", options, true, now);
                    return true;
                }
                case Node:
                {
                    NodeChoiceInfo n = s.NodeChoice;
                    if (n == null || !n.Selectable) return false;
                    string key = Node + ":" + n.Id;
                    if (key == _handledKey) return false;
                    var options = new List<Opt>();
                    foreach (NodeOption o in n.Options)
                    {
                        if (o == null || !o.Selectable || string.IsNullOrEmpty(o.Id)) continue;
                        string hero = TextClean.Plain(o.HeroName, "A hero");
                        var opt = new Opt { Id = o.Id, Label = Cut(TextClean.Plain(o.Label, hero + "'s idea"), 80), ProposedBy = o.HeroId, Desc = Cut(JoinPlain(o.PartyLines, ", "), 200), Approve = o.Approve, Disapprove = o.Disapprove };
                        foreach (string line in o.FoeLines) AddTag(opt, "Foe: " + TextClean.Plain(line), "neutral");
                        options.Add(opt);
                    }
                    if (options.Count < 1) return false; // one option: a card with one button, so no phone party is stuck here
                    OpenVote(Node, key, "What do we do here?", Cut(TextClean.Plain(n.Title), 160), options, false, now);
                    return true;
                }
                case Confession:
                {
                    ConfessionInfo c = s.Confession;
                    if (c == null || _handledKey == Confession) return false;
                    var options = new List<Opt>();
                    foreach (ConfessionOption o in c.Options)
                    {
                        if (o == null || o.Locked || string.IsNullOrEmpty(o.Id)) continue;
                        string name = TextClean.Plain(o.Name, Title(o.Id));
                        var rest = new List<string>();
                        foreach (string line in o.Lines) { string t = TextClean.Plain(line); if (t.Length > 0 && t != name) rest.Add(t); }
                        options.Add(new Opt { Id = o.Id, Label = Cut(name, 80), Desc = Cut(string.Join(" ", rest), 200) });
                    }
                    if (options.Count < 1) return false;
                    OpenVote(Confession, Confession, "Which expedition?", "This decides the whole run.", options, false, now);
                    return true;
                }
                case Region:
                {
                    return false; // only StartLeave asks, once everyone has pressed Rest: one player looking at the regions must not pull the others out of the Inn
                }
                case Dialog:
                {
                    // Any other question the game asks (discard, abandon, a first-time notice): phones can answer it too.
                    // A "yes" needs everyone; any "no" is a no. The host's click on the game's own Yes or No is the host's
                    // vote, not the answer (see Native, DialogYes). Only a notice with one button goes straight to the game.
                    DialogInfo q = s.Dialog;
                    string key = DialogKey(q);
                    if (q == null || q.Kind != "confirm" || key == _handledKey || q.Type == InnLeaveDialogType || IsHostOnlyDialog(q.Type)) return false;
                    var answers = new List<Opt> { new Opt { Id = "yes", Label = Cut(TextClean.Plain(q.ConfirmLabel, q.HasDecline ? "Yes" : "Continue"), 80) } };
                    if (q.HasDecline) answers.Add(new Opt { Id = "no", Label = Cut(TextClean.Plain(q.DeclineLabel, "No"), 80) });
                    OpenVote(Dialog, key, Cut(TextClean.Plain(q.Title, "The game asks"), 80), Cut(TextClean.Plain(q.Body), 160), answers, false, now);
                    return true;
                }
                case Lair:
                {
                    DialogInfo d = s.Dialog;
                    if (d == null || d.Kind != "lair" || _handledKey == Lair) return false;
                    var options = new List<Opt>
                    {
                        new Opt { Id = "yes", Label = Cut(TextClean.Plain(d.ConfirmLabel, "Press on"), 80), Desc = "Stay and face what comes next." },
                        new Opt { Id = "no", Label = Cut(TextClean.Plain(d.DeclineLabel, "Leave"), 80), Desc = "Leave with what you have." }
                    };
                    OpenVote(Lair, Lair, "Press on or leave?", Cut(TextClean.Plain(d.Body, TextClean.Plain(d.Title)), 160), options, false, now);
                    return true;
                }
            }
            return false;
        }

        private static List<Opt> ForkOptions(ForkInfo f)
        {
            var options = new List<Opt>();
            var seen = new Dictionary<string, int>();
            foreach (ForkOption o in f.Options)
            {
                if (o == null || !o.Selectable || string.IsNullOrEmpty(o.Id)) continue;
                string label = o.Direction == "left" ? "Left road" : o.Direction == "middle" ? "Middle road" : o.Direction == "right" ? "Right road" : "Road";
                var opt = new Opt { Id = o.Id, Label = label, IconId = o.RoadRevealed && o.RoadIcon != null ? o.RoadIcon : o.NodeRevealed ? o.NodeIcon : null };
                opt.Desc = !o.RoadRevealed ? "Nothing is known about this road."
                    : Cut(TextClean.Plain(o.RoadText, Title(o.RoadType) + " road"), 200);
                if (o.NodeRevealed && o.NodeType != "unknown")
                    AddTag(opt, TextClean.Plain(o.NodeName, Title(o.NodeType)) + " ahead", NodeTone(o.NodeType));
                else AddTag(opt, "Unscouted", "neutral");
                int n;
                seen.TryGetValue(label, out n);
                seen[label] = n + 1;
                options.Add(opt);
            }
            // Two signs the game gave the same direction (or none): number them so the cards differ.
            foreach (var kv in seen)
            {
                if (kv.Value < 2 && kv.Key != "Road") continue;
                int i = 0;
                foreach (Opt o in options) if (o.Label == kv.Key) o.Label = kv.Key + " " + (++i).ToString(CultureInfo.InvariantCulture);
            }
            return options;
        }

        /// <summary>The vote on the next region is on.</summary>
        public bool ChoosingRegion { get { return _active != null && _active.Moment == Region; } }

        private static List<Opt> RegionOptions(RegionChoiceInfo r)
        {
            var options = new List<Opt>();
            foreach (RegionOption o in r.Options)
            {
                if (o == null) continue;
                var opt = new Opt
                {
                    Id = o.Index.ToString(CultureInfo.InvariantCulture), Label = Cut(TextClean.Plain(o.Name, Title(o.TypeId)), 80),
                    Desc = Cut(TextClean.Plain(o.ModifierText), 200), IconId = o.Icon
                };
                string goal = TextClean.Plain(o.GoalText);
                if (goal.Length > 0) AddTag(opt, "Goal: " + goal, "good");
                foreach (string pays in o.Rewards) AddTag(opt, "Reward: " + TextClean.Plain(pays), "good");
                options.Add(opt);
            }
            return options;
        }

        private static string NodeTone(string type)
        {
            string t = (type ?? "").ToLowerInvariant();
            foreach (string good in new[] { "hospital", "oasis", "store", "hoarder", "shrine", "inn", "academic", "watchtower", "assistance", "desperate" })
                if (t.Contains(good)) return "good";
            foreach (string bad in new[] { "combat", "resistance", "cultist", "lair", "creature", "ambush", "boss", "oblivion" })
                if (t.Contains(bad)) return "bad";
            return "neutral";
        }

        private void OpenVote(string moment, string key, string title, string subtitle, List<Opt> options, bool coachHold, long now)
        {
            var core = new List<VoteOption>();
            foreach (Opt o in options) core.Add(new VoteOption(o.Id, o.Label));
            ReleaseHold();
            int id = _session.OpenVote(title, core, 0, moment == Dialog ? "no" : null); // a question from the game needs everyone: without agreement the answer is no
            _active = new Active { CoreId = id, Moment = moment, Key = key, Title = title, Subtitle = subtitle ?? "", Vote = true, Options = options, CoachHold = coachHold, Single = options.Count == 1 && moment != Confession, OpenedMs = now };
            // The expedition decides the whole run: even with one unlocked (a new game offers only Denial) every player
            // present confirms it, so it is never chosen by one player alone (play test 2026-12-10).
            _rev++;
            _log("decision d" + id + " opened: " + moment + " vote, " + options.Count + " options");
            if (coachHold) Hold(now, title);
        }

        /// <summary>Opens a ready check. With a proposer, that seat starts it and is ready at once (through the core, so a re-sent request changes nothing).</summary>
        private ActionResult OpenReady(string moment, string key, string title, string subtitle, string button, bool pressAndHold, bool canDecline,
                                       int proposer, string actionId, long now)
        {
            ReleaseHold();
            ActionResult r;
            // Whoever asks is there, also a host whose own phone went quiet and who pressed Retreat on the PC.
            bool asked = proposer != 0 && _session.SeatExists(proposer);
            if (asked)
            {
                r = _session.Submit(new ActionRequest
                {
                    Seat = proposer, ActionId = actionId ?? "director:" + (++_seq).ToString(CultureInfo.InvariantCulture), BasedOnVersion = _session.Version,
                    Kind = ActionKind.ConfirmPropose, Title = title, DeclineCancels = canDecline
                });
                if (!r.Ok || r.Duplicate) return r;
            }
            else
            {
                _session.OpenConfirm(title, canDecline);
                r = new ActionResult { Code = ResultCode.Ok, Message = "Asked." };
            }
            _active = new Active
            {
                CoreId = _session.PartyDecisionId, Moment = moment, Key = key, Title = title, Subtitle = subtitle ?? "", Button = button,
                PressAndHold = pressAndHold, CanDecline = canDecline, OpenedMs = now
            };
            _rev++;
            _log("decision d" + _active.CoreId + " opened: " + moment + " ready check" + (asked ? ", asked by seat " + proposer : ""));
            if (r.Instruction != null) Handle(r.Instruction, now); // the proposer was the only one to wait for
            return r;
        }

        // ------------------------------------------------------------ settling

        private bool IsRolling { get { return _active != null && !_active.Done && _active.Rolling != null; } }

        /// <summary>The roll to draw on the Shared Screen; null when no dice are rolling.</summary>
        public HostDice Dice { get { return IsRolling ? _active.Dice : null; } }

        private static string LabelOf(Active a, string option)
        {
            foreach (Opt o in a.Options) if (o.Id == option) return o.Label;
            return option;
        }

        /// <summary>
        /// Someone pressed Roll. <paramref name="decision"/> is the id in the views; null = whatever is waiting (the Shared
        /// Screen's button). A press throws the dice of the players who are here: anyone's press on the first throw, a
        /// tied player's after a tie. The die of a player who is away or played for is thrown by the host's press only
        /// (2026-12-11), once the host has no die of the present players left to throw: "Roll for Quinn".
        /// The round is thrown, and the roll goes on, when every die of it has been.
        /// </summary>
        public bool Roll(int seat, string decision)
        {
            if (!IsRolling || !_active.Dice.Waiting || decision != null && decision != "d" + _active.CoreId.ToString(CultureInfo.InvariantCulture)) return false;
            Active a = _active;
            HostDice dice = a.Dice;
            if (dice.Thrown >= dice.Rounds.Count) return false;
            if (seat != Session.HostSeat)
            {
                if (!_session.SeatExists(seat) || _session.IsTakenOver(seat)) return false; // the host rolls for a seat they play for
                _session.Touch(seat);                                                       // pressing Roll shows the player is here
            }
            List<int> here = PresentRollers(dice), away = AwayRollers(dice);
            bool mayThrow = dice.Thrown == 0 || dice.Rounds[dice.Thrown].Exists(d => d.Seat == seat); // after a tie only the tied players
            long now = _clock.NowMs;
            if (mayThrow && here.Count > 0) Cast(a, here, now, "seat " + seat + " pressed Roll");
            else if (seat == Session.HostSeat && away.Count > 0) Cast(a, away, now, "the host rolled for seat " + string.Join(", ", away));
            else return false;
            return true;
        }

        private long _lastRollMs = long.MinValue / 2;

        /// <summary>Throws these seats' dice of the round being thrown; the round itself when none is left lying.</summary>
        private void Cast(Active a, List<int> seats, long now, string why)
        {
            HostDice dice = a.Dice;
            foreach (HostDice.Die die in dice.Rounds[dice.Thrown]) if (die.CastMs == 0 && seats.Contains(die.Seat)) die.CastMs = now;
            _lastRollMs = now;
            if (dice.NextSeats().Count == 0) { Throw(a, now, why); return; }
            a.RollUntil = now + HostDice.AutoRollMs;           // the others get their 45 s from here
            _session.KeepParty(a.RollUntil + 1000);
            _rev++;
            Brief(dice);
            _log("decision d" + a.CoreId + " round " + (dice.Thrown + 1) + " (" + why + "): the dice of seat " + string.Join(", ", seats) + " are thrown; still lying: seat " + string.Join(", ", dice.NextSeats()));
        }

        /// <summary>A die only the host throws: its player (never the host) is away or played for.</summary>
        private bool HostThrows(int seat) { return seat != Session.HostSeat && (_session.StateOf(seat) != SeatState.Connected || _session.IsTakenOver(seat)); }

        /// <summary>Seats whose die still lies there and which only the host can throw.</summary>
        private List<int> AwayRollers(HostDice dice) { return dice.NextSeats().FindAll(HostThrows); }

        /// <summary>Seats whose die still lies there and whose player is here.</summary>
        private List<int> PresentRollers(HostDice dice) { return dice.NextSeats().FindAll(s => !HostThrows(s)); }

        private string Names(List<int> seats, HostDice dice)
        {
            return string.Join(" and ", seats.ConvertAll(n => _session.SeatExists(n) ? _session.NameOf(n) : dice.Rounds[0].Find(d => d.Seat == n) == null ? _session.NameOf(n) : dice.Rounds[0].Find(d => d.Seat == n).Name).ToArray());
        }

        /// <summary>What the Shared Screen's dice plate offers the host right now (HostDice.HostPress) or says instead (HostDice.Note).</summary>
        private void Brief(HostDice dice)
        {
            string press = null, note = null;
            if (dice.Waiting && dice.Thrown < dice.Rounds.Count)
            {
                List<int> here = PresentRollers(dice), away = AwayRollers(dice);
                bool mayThrow = dice.Thrown == 0 || dice.Rounds[dice.Thrown].Exists(d => d.Seat == Session.HostSeat);
                if (mayThrow && here.Count > 0) press = dice.Thrown == 0 ? "Roll the dice" : "Roll again";
                else if (away.Count > 0) press = "Roll for " + Names(away, dice);
                else note = dice.Thrown > 0 && !dice.Partial ? "Tie! Roll again on your phones." : "Waiting for " + Names(here, dice) + " to roll.";
            }
            dice.HostPress = press;
            dice.Note = note;
        }

        /// <summary>The word the phones get for how a vote was settled.</summary>
        private static string How(PartyOutcome o)
        {
            switch (o)
            {
                case PartyOutcome.Dice: return "dice";
                case PartyOutcome.SinglePick: return "single";
                case PartyOutcome.Majority: return "majority";
                case PartyOutcome.NotAgreed: return "split";
                default: return "agreed";
            }
        }

        public const string DecidedWithout = " was removed. The other votes decide.";
        public const string RolledAgain = " was removed, so the dice are rolled again without them.";

        /// <summary>
        /// A player whose die is in this roll was removed before the roll was thrown to the end: they drop out at once. The
        /// vote is settled again from the picks that are left: one option left = agreed, otherwise the dice come out again.
        /// </summary>
        private bool DropRemovedRollers(Active a, long now)
        {
            HostDice dice = a.Dice;
            if (dice == null || dice.Thrown >= dice.Rounds.Count) return false; // thrown to the end: the result stands
            HostDice.Die gone = dice.Rounds[0].Find(d => !_session.SeatExists(d.Seat));
            if (gone == null) return false;
            Instruction again = _session.RerollWithout(gone.Seat);
            if (again == null) return false;
            _log("decision d" + a.CoreId + ": seat " + gone.Seat + " was removed mid-roll; settled again without it");
            _session.AddNotice(gone.Name + (again.Party.Outcome == PartyOutcome.Dice ? RolledAgain : DecidedWithout));
            a.Rolling = null;
            a.Dice = null;
            _rev++;
            Handle(again, now);
            return true;
        }

        private void Throw(Active a, long now, string why)
        {
            foreach (HostDice.Die die in a.Dice.Rounds[a.Dice.Thrown]) if (die.CastMs == 0) die.CastMs = now; // whatever still lay there
            a.Dice.Waiting = false;
            a.Dice.StartMs = now;
            a.Dice.Thrown++;
            bool last = a.Dice.Thrown >= a.Dice.Rounds.Count;
            // One round per press. A tie lands, pauses, then waits for the tied players; the last round is read, then acted on.
            a.RollUntil = now + HostDice.TumbleMs + (last ? HostDice.ReadMs : HostDice.TiePauseMs);
            _session.KeepParty(a.RollUntil + 1000);
            _rev++;
            var rolls = new StringBuilder();
            foreach (var die in a.Dice.Rounds[a.Dice.Thrown - 1]) rolls.Append(" seat ").Append(die.Seat).Append('=').Append(die.Value);
            _log("decision d" + a.CoreId + " round " + a.Dice.Thrown + " of " + a.Dice.Rounds.Count + " (" + why + "):" + rolls
                 + (last ? "; seat " + a.Dice.WinnerSeat + " wins (highest); the game waits " + (a.RollUntil - now) + " ms" : "; a tie, the tied players roll again"));
        }

        /// <summary>A settled decision is carried out at once, except a dice roll: one player presses Roll and the dice land on every screen first.</summary>
        private void Handle(Instruction ins, long now)
        {
            Active a = _active;
            if (ins == null || a == null || a.Done || a.Rolling != null || ins.DecisionId != a.CoreId) return;
            if (ins.Kind != InstructionKind.ApplyVote || ins.Party.Outcome != PartyOutcome.Dice || ins.Party.Rounds.Count == 0)
            {
                CarryOut(ins, now);
                return;
            }
            var dice = new HostDice { Key = "d" + a.CoreId.ToString(CultureInfo.InvariantCulture), Title = a.Title, StartMs = now, Waiting = true, WinnerSeat = ins.Party.WinningSeat, Stepwise = true };
            dice.WinnerText = _session.NameOf(ins.Party.WinningSeat) + " wins the roll: " + LabelOf(a, ins.Party.OptionId);
            foreach (DiceRound round in ins.Party.Rounds)
            {
                var row = new List<HostDice.Die>();
                foreach (DiceRoll roll in round.Rolls) row.Add(new HostDice.Die { Seat = roll.Seat, Name = _session.NameOf(roll.Seat), Value = roll.Value });
                dice.Rounds.Add(row);
            }
            a.Dice = dice;
            a.Rolling = ins;
            a.RollUntil = now + HostDice.AutoRollMs;
            _session.KeepParty(a.RollUntil + 1000);
            _rev++;
            Brief(dice);
            _log("decision d" + a.CoreId + ": a tie, waiting for someone to press Roll");
        }

        private void CarryOut(Instruction ins, long now)
        {
            Active a = _active;
            ClearHighlight();
            a.Done = true;
            _handledKey = a.Key;
            ReleaseHold();
            _rev++;
            if (ins.Kind == InstructionKind.ConfirmCancelled)
            {
                a.ResultText = _session.NameOf(ins.Party.WinningSeat) + " said no.";
                _log("decision d" + a.CoreId + " declined by seat " + ins.Party.WinningSeat);
                return;
            }
            string option = ins.Kind == InstructionKind.ApplyVote ? ins.Party.OptionId : null;
            string label = option;
            foreach (Opt o in a.Options) if (o.Id == option) label = o.Label;
            string error = null;
            bool ok = true;
            try
            {
                switch (a.Moment)
                {
                    case Fork:
                        ok = _journey.TryChooseFork(option, out error);
                        a.ResultText = "The coach takes the " + LowerFirst(label) + ".";
                        break;
                    case Node:
                        ok = _journey.TryChooseNodeOption(option, out error);
                        a.ResultText = "The party chose: " + label + ".";
                        break;
                    case Confession:
                        ok = _journey.TryChooseConfession(option, out error) && _journey.TryConfirmConfession(out error);
                        a.ResultText = "The expedition is set: " + label + ".";
                        break;
                    case Region:
                        int index;
                        ok = int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out index) && _journey.TrySelectRegion(index, out error);
                        a.ResultText = "Next region: " + label + ".";
                        break;
                    case Dialog:
                    case Lair:
                        // Look once more: the answer must reach the question it was given to, never the next one.
                        Read(now);
                        DialogInfo up = _snap == null ? null : _snap.Dialog;
                        if (up == null || up.Kind != (a.Moment == Lair ? "lair" : "confirm") || a.Moment == Dialog && DialogKey(up) != a.Key)
                        {
                            a.ResultText = a.Moment == Lair ? ChoiceGone : DialogGone;
                            _session.AddNotice(a.ResultText);
                            _log("decision d" + a.CoreId + " settled (" + a.Moment + " -> " + option + ") but that question is no longer on screen: nothing pressed");
                            return;
                        }
                        ok = _journey.TryConfirmDialog(option == "yes", out error);
                        a.ResultText = a.Moment == Lair ? "The party chose: " + label + "." : "Answered: " + label + ".";
                        break;
                    case MoveOn:
                        a.ResultText = "Everyone is ready. On we go."; // nothing to press: letting go of the coach is the whole act
                        break;
                    case Retreat:
                        a.ResultText = "The party retreats.";
                        _retreatPending = true;
                        _retreatUntil = now + RetreatRetryMs;
                        StepRetreat(true, now);
                        break;
                }
            }
            catch (Exception e)
            {
                ok = false;
                error = e.GetType().Name + " " + e.Message;
            }
            _pollNow = true;
            if (ok)
            {
                _log("decision d" + a.CoreId + " settled (" + a.Moment + (option == null ? "" : " -> " + option) + ") and carried out");
                return;
            }
            // The game said no: hand the moment back to the host and say so.
            if (string.IsNullOrEmpty(error)) error = "no reason given";
            _fallbackKey = a.Key;
            if (a.Moment == Region) { StayAtInn(null); _regionRefused = true; }
            a.ResultText = "The game refused: " + Ended(error) + " The host decides on the Shared Screen.";
            _session.AddNotice(a.ResultText);
            _log("decision d" + a.CoreId + " settled (" + a.Moment + (option == null ? "" : " -> " + option) + ") but the game REFUSED: " + error);
        }

        private void CallOff(Active a, string why)
        {
            a.Done = true;
            a.Rolling = null;
            a.ResultText = why;
            ClearHighlight();
            _handledKey = a.Key;
            _fallbackKey = a.Key;
            if (a.Moment == Region) StayAtInn(null);
            ReleaseHold();
            if (!_session.CancelParty(why)) _session.AddNotice(why); // dice were rolling: already settled, so only say why it did not happen
            _rev++;
            _log("decision d" + a.CoreId + " called off: " + why);
        }

        private void Hold(long now, string reason)
        {
            _holdAt = now;
            _holding = true;
            try { _journey.SetHold(HoldKind.Fork, true, "The party is voting: " + reason); }
            catch (Exception e) { _log("hold error: " + e.GetType().Name + " " + e.Message); }
        }

        private void ReleaseHold()
        {
            if (!_holding) return;
            _holding = false;
            try { _journey.SetHold(HoldKind.Fork, false, null); }
            catch (Exception e) { _log("hold error: " + e.GetType().Name + " " + e.Message); }
        }

        // ------------------------------------------------------------ leaving the Inn, retreat

        /// <summary>
        /// Everyone "Set out" still waits for: every seat that is not ready, connected or not, except one the host plays for.
        /// The same rule as a vote (Session.VoteSeats): an away player is let go only by the host's Play for Them or Remove.
        /// Until 1.0.4 a dropped phone was let go after ten seconds; with four players the coach left while the host's own
        /// phone was reconnecting (play test 2026-12-23).
        /// </summary>
        public List<int> NotResting()
        {
            var list = new List<int>();
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (!_resting.Contains(i) && _session.SeatExists(i) && (i == Session.HostSeat || !_session.IsTakenOver(i))) list.Add(i);
            return list;
        }

        public bool IsResting(int seat) { return _resting.Contains(seat); }

        /// <summary>"Ready to set out: Quinn. Waiting for Ash" for the Shared Screen; null while nobody is.</summary>
        public string RestLine
        {
            get
            {
                if (_resting.Count == 0 || !_session.AnyGuestCounted) return null;
                var yes = new List<string>();
                var no = new List<string>();
                List<int> away = AwayFromInn();
                foreach (int i in _resting) yes.Add(_session.NameOf(i));
                foreach (int i in NotResting()) no.Add(_session.NameOf(i) + (away.Contains(i) ? " (away)" : ""));
                return no.Count == 0 ? "Everyone is ready. The coach is leaving" : "Ready to set out: " + string.Join(", ", yes) + ". Waiting for " + string.Join(", ", no)
                    + (away.Count == 0 ? "" : away.Count == 1 ? ": press F8 to play for them" : ": press F8 to play for those away");
            }
        }

        /// <summary>Guests who are away and hold up "Set out" now: only the host can let them go. Empty while nobody is ready.</summary>
        private List<int> AwayFromInn()
        {
            return _resting.Count == 0 ? new List<int>() : NotResting().FindAll(i => i != Session.HostSeat && _session.StateOf(i) != SeatState.Connected);
        }

        /// <summary>The host let go of someone (Play for Them, Remove) and that was the last one missing: the coach leaves, as a vote settles then.
        /// Nothing else gets here: a phone dropping off lets nobody go.</summary>
        private void LeaveIfLetGo(JourneySnapshot s, long now)
        {
            if (_heldBy.Exists(i => !_session.SeatExists(i) || _session.IsTakenOver(i))) _letGo = true;
            _heldBy.Clear();
            if (_leave != Leave.None || _resting.Count == 0 || !_session.AnyGuestCounted) { _letGo = false; return; }
            List<int> left = NotResting();
            if (left.Count > 0) { _heldBy.AddRange(left); _letGo = false; return; }
            // Something else is going on (a question, the game is busy): remembered until the coach can go.
            // (_canPropose: the regions to go to are only known from the look after the Inn is ready again.)
            if (!_letGo || s == null || s.Inn == null || !s.Inn.WaitingOnPlayer || !_canPropose.Contains("rest") || Open() != null || IsRolling || _session.PartyOpen) return;
            _letGo = false;
            string problem = StartLeave(now);
            if (problem != null) StayAtInn(problem);
        }

        /// <summary>Who wants which region: option index, seat. For the marks on the game's region cards.</summary>
        public List<KeyValuePair<int, int>> RegionWishes()
        {
            var list = new List<KeyValuePair<int, int>>();
            int index;
            foreach (var kv in _where) if (int.TryParse(kv.Value, out index)) list.Add(new KeyValuePair<int, int>(index, kv.Key));
            return list;
        }

        /// <summary>One player's wish for the next region, changeable until the coach leaves. A wish nobody had before (or one that is gone) asks for ready again.</summary>
        private ActionResult Wish(int seat, string option, string actionId)
        {
            Opt o = _whereOptions.Find(x => x.Id == option);
            if (o == null) return Answer(seat, actionId, ResultCode.InvalidOption, "That is not one of the choices.");
            string was;
            if (_where.TryGetValue(seat, out was) && was == option) return Answer(seat, actionId, ResultCode.Ok, "Noted.");
            var before = new SortedSet<string>(_where.Values);
            _where[seat] = option;
            _session.AddNotice(_session.NameOf(seat) + " wants to go to " + o.Label);
            if (_resting.Count > 0 && !before.SetEquals(_where.Values))
            {
                _resting.Clear();
                _session.AddNotice("The next region changed: get ready again");
            }
            _rev++;
            return Answer(seat, actionId, ResultCode.Ok, "Noted.");
        }

        /// <summary>"Set out" from one player: the one ready check at the Inn. Everyone else stays in the rooms; the last one ready starts the way out.
        /// Only a press does, never someone's phone dropping off.</summary>
        private ActionResult Rest(int seat, bool on, string actionId, long now)
        {
            InnInfo inn = _snap == null ? null : _snap.Inn;
            if (inn == null || !inn.WaitingOnPlayer) return Answer(seat, actionId, ResultCode.InvalidOption, NotHere);
            // The run ends at this Inn (the prologue's last Inn, no road on): there is nowhere to set out to; the game only
            // offers its End Run room. Saying "choose a region on the Shared Screen" there sent players looking for cards
            // that do not exist (seen 2026-12-12).
            if (on && inn.RunEnds) return Answer(seat, actionId, ResultCode.Failed, RunEndsHere);
            _rev++;
            if (on && _regionRefused && !inn.RegionChosen && !inn.CanEmbark) _regionRefused = false; // try the phones' choice once more
            if (!on)
            {
                if (_resting.Remove(seat)) _session.AddNotice(_session.NameOf(seat) + " is not done at the Inn yet");
                return Answer(seat, actionId, ResultCode.Ok, "Not yet.");
            }
            // Each player says where they want to go before they can be ready: nobody's region goes through because the
            // others only pressed Set out (play test 2026-12-11).
            if (_whereOptions.Count > 1 && !_where.ContainsKey(seat) && !_regionRefused) return Answer(seat, actionId, ResultCode.Failed, WhereFirst);
            bool first = _resting.Add(seat);
            if (NotResting().Count > 0)
            {
                if (first) _session.AddNotice(_session.NameOf(seat) + " is ready to set out");
                return Answer(seat, actionId, ResultCode.Ok, "Waiting for the others.");
            }
            string problem = StartLeave(now);
            if (problem == null) return Answer(seat, actionId, ResultCode.Ok, "Everyone is ready.");
            _resting.Remove(seat); // one more press tries again
            return Answer(seat, actionId, ResultCode.Failed, problem);
        }

        /// <summary>Everyone is ready: settle the region from the wishes (the most wishes win, dice for a tie), then leave. Null = on the way.</summary>
        private string StartLeave(long now)
        {
            JourneySnapshot s = _snap;
            string problem = null;
            if (ClearInn != null && !ClearInn(out problem) && problem != null) return "Not yet: " + problem;
            bool chosen = s.Inn.RegionChosen || s.Inn.CanEmbark;
            _leave = Leave.AfterRegion;
            _leaveDeadline = now + LeaveRegionTimeoutMs;
            _pollNow = true;
            if (_regionRefused || _whereOptions.Count == 0)
            {
                if (chosen) return null;
                _leave = Leave.None;
                return "The next region has to be chosen on the Shared Screen first.";
            }
            if (_whereOptions.Count == 1)
            {
                string error;
                if (_journey.TrySelectRegion(s.Region.Options[0].Index, out error)) return null;
                _leave = Leave.None;
                return "The game refused: " + (error ?? "no reason given");
            }
            // Who has no wish goes along with the others and does not count, or the first wish would win with their vote.
            // Everyone here pressed Set out, so everyone's wish counts, also when their phone has gone to sleep since.
            var seats = new List<int>();
            // A seat the host plays for casts no pick: a pick is "the player did something", which would end Play for Them.
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (_session.SeatExists(i) && (i == Session.HostSeat || !_session.IsTakenOver(i))) seats.Add(i);
            string follow = null, wish;
            foreach (int i in seats) if (follow == null && _where.TryGetValue(i, out wish)) follow = wish;
            bool none = follow == null;
            foreach (string w in _where.Values) follow = follow ?? w;
            bool differ = false;
            foreach (int i in seats) differ |= _where.TryGetValue(i, out wish) && wish != follow;
            string ignored;
            if (differ) try { _journey.TryOpenRegionSelect(out ignored); } catch { } // the dice roll over the region cards; fine if it does not open
            OpenVote(Region, Region, "Where to next?", "Everyone is ready.", new List<Opt>(_whereOptions), false, now);
            int vote = _active.CoreId;
            foreach (int i in seats)
            {
                if (!_where.TryGetValue(i, out wish) && !(none && i == Session.HostSeat)) continue;
                Forward(new ActionRequest
                {
                    Seat = i, ActionId = "director:" + (++_seq).ToString(CultureInfo.InvariantCulture), BasedOnVersion = _session.Version,
                    Kind = ActionKind.VotePick, DecisionId = vote, OptionId = wish ?? follow, SaidEarlier = i != Session.HostSeat
                });
            }
            // Everyone who had to say "set out" has: settle it now from the wishes that are in.
            if (_active != null && _active.CoreId == vote && !_active.Done && _active.Rolling == null && _session.PartyOpen)
            {
                ActionResult settled = _session.ResolveVoteNow();
                if (settled.Instruction != null) Handle(settled.Instruction, now);
            }
            return null;
        }

        /// <summary>A reason from the game or an error, ending like a sentence so another can follow.</summary>
        private static string Ended(string reason)
        {
            string r = string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason.Trim();
            return r.EndsWith(".") || r.EndsWith("!") || r.EndsWith("?") ? r : r + ".";
        }

        /// <summary>The coach is not leaving after all: everyone is back in the rooms and gets ready again.</summary>
        private void StayAtInn(string why)
        {
            _leave = Leave.None;
            _resting.Clear();
            _rev++;
            if (why == null) return;
            _session.AddNotice(why);
            _log("leave the Inn: stopped: " + why);
        }

        // ---- the screen after the Inn: new relationships between heroes, then the coach leaves

        private long _embarkSince, _embarkAuto;
        private bool _revealed, _setOut;

        /// <summary>Everyone said "set out" at the Inn, so nothing is asked again: with nothing new to read the coach leaves by itself.
        /// New relationships are revealed first; then one Continue, from anyone, is enough.</summary>
        private void StepEmbark(JourneySnapshot s, long now)
        {
            EmbarkInfo e = s == null ? null : s.Embark;
            _mayGo = false;
            if (e == null || !e.ScreenUp)
            {
                _embarkSince = _embarkAuto = 0;
                _revealed = false;
                if (s != null && s.Inn == null && s.Place.Kind != PlaceKinds.Embark) _setOut = false;
                return;
            }
            if (!_session.AnyGuestCounted || !e.CanConfirm) return;
            if (_embarkSince == 0) _embarkSince = now;
            if (now - _embarkSince < EmbarkLookMs) return;
            string error;
            if (e.Relationships > 0 && !e.RelationshipsApplied)
            {
                if (!_revealed)
                {
                    _revealed = true;
                    _embarkAuto = now;
                    _log("relationships: revealing " + e.Relationships + (_journey.TryRevealRelationships(out error) ? "" : " REFUSED: " + error));
                }
                _pollNow = true;
                _mayGo = now - _embarkAuto > 10000; // the reveal did not work: the game asks on the Shared Screen
                return;
            }
            if (e.Relationships == 0 && _setOut)
            {
                _setOut = false;
                _embarkAuto = now;
                _log("setting out" + (_journey.TryEmbark(out error) ? "" : " REFUSED: " + error));
                return;
            }
            _mayGo = e.Relationships > 0 || now - _embarkAuto > 3000;
        }

        private void StepLeave(JourneySnapshot s, long now)
        {
            if (_leave == Leave.None) return;
            if (s == null || s.Inn == null) { _leave = Leave.None; return; } // gone: the party is on its way
            if (_leave == Leave.AfterRegion)
            {
                if (_session.PartyDecisionId != 0) { _leaveDeadline = now + LeaveRegionTimeoutMs; return; } // the dice, or the result on show
                string problem = null;
                bool clear = ClearInn == null || ClearInn(out problem);
                if (clear && (s.Inn.RegionChosen || s.Inn.CanEmbark))
                {
                    string refused;
                    bool left;
                    try { left = _journey.TryAdvanceInn(out refused); }
                    catch (Exception e) { left = false; refused = e.GetType().Name + " " + e.Message; }
                    _pollNow = true;
                    if (!left) { StayAtInn("The coach cannot leave yet: " + (refused ?? "no reason given")); return; }
                    _log("leave the Inn: Embark pressed for the party");
                    _setOut = true;
                    _leave = Leave.WaitDialog;
                    _leaveDeadline = now + LeaveDialogTimeoutMs;
                }
                else if (problem != null || now >= _leaveDeadline) StayAtInn("The coach cannot leave yet: " + (problem ?? "the Shared Screen is busy"));
                return;
            }
            // WaitDialog: Embark was pressed for the party; the game should now ask "leave?".
            if (s.Dialog != null && s.Dialog.Kind != "lair" && (s.Dialog.Type == null || s.Dialog.Type == InnLeaveDialogType)) // never "yes" to some other question
            {
                _leave = Leave.None;
                string error;
                bool ok;
                try { ok = _journey.TryConfirmDialog(true, out error); }
                catch (Exception e) { ok = false; error = e.GetType().Name + " " + e.Message; }
                _pollNow = true;
                if (!ok) StayAtInn("The game refused to leave the Inn: " + Ended(error) + " The host decides on the Shared Screen.");
                else _log("leave the Inn: dialog confirmed");
            }
            else if (now >= _leaveDeadline)
            {
                StayAtInn(NoLeaveDialog);
            }
        }

        private void StepRetreat(bool inCombat, long now)
        {
            if (!_retreatPending) return;
            if (!inCombat) { _retreatPending = false; return; }
            string error;
            bool ok;
            try { ok = _journey.TryRetreat(out error); }
            catch (Exception e) { ok = false; error = e.GetType().Name + " " + e.Message; }
            if (ok)
            {
                _retreatPending = false;
                _log("retreat carried out");
            }
            else if (now >= _retreatUntil)
            {
                _retreatPending = false;
                _session.AddNotice("The game did not allow the retreat: " + (error ?? "no reason given"));
                _log("retreat REFUSED: " + error);
            }
        }

        // ------------------------------------------------------------ controller messages

        private Active Open() { return _active != null && !_active.Done && _session.PartyOpen ? _active : null; }

        /// <summary>"d17" -> 17. Anything else -> -1, which matches no decision (the answer is then "stale").</summary>
        private static int CoreId(string decision)
        {
            int id;
            return decision != null && decision.Length > 1 && decision[0] == 'd' &&
                   int.TryParse(decision.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 ? id : -1;
        }

        public ActionResult OnVote(int seat, string actionId, ulong v, string decision, string option)
        {
            return Forward(new ActionRequest { Seat = seat, ActionId = actionId, BasedOnVersion = v, Kind = ActionKind.VotePick, DecisionId = CoreId(decision), OptionId = option });
        }

        public ActionResult OnReady(int seat, string actionId, ulong v, string decision, bool ready)
        {
            return Forward(new ActionRequest { Seat = seat, ActionId = actionId, BasedOnVersion = v, Kind = ready ? ActionKind.ConfirmReady : ActionKind.ConfirmUnready, DecisionId = CoreId(decision) });
        }

        public ActionResult OnDecline(int seat, string actionId, ulong v, string decision)
        {
            return Forward(new ActionRequest { Seat = seat, ActionId = actionId, BasedOnVersion = v, Kind = ActionKind.ConfirmDecline, DecisionId = CoreId(decision) });
        }

        private ActionResult Forward(ActionRequest r)
        {
            ActionResult result = _session.Submit(r);
            if (result.Instruction != null) Handle(result.Instruction, _clock.NowMs);
            else if (result.Ok && !result.Duplicate && r.Kind == ActionKind.VotePick && _active != null && _active.Single && !_active.Done)
            {
                ActionResult now = _session.ResolveVoteNow(r.Seat);
                if (now.Instruction != null) Handle(now.Instruction, _clock.NowMs);
            }
            return result;
        }

        private bool _highlighted;

        /// <summary>A player tapped an option without choosing it: show it on the Shared Screen as the mouse would.</summary>
        public void OnLook(string decision, string optionId)
        {
            Active a = Open();
            if (a == null || !a.Vote || CoreId(decision) != a.CoreId || !a.Options.Exists(o => o.Id == optionId)) return;
            string moment = a.Moment == Fork ? MomentKinds.Fork : a.Moment == Node ? MomentKinds.NodeChoice : a.Moment == Region ? MomentKinds.RegionChoice
                : a.Moment == Confession ? MomentKinds.Confession : null;
            if (moment == null) return; // a plain yes/no prompt has nothing to highlight
            string error;
            _highlighted = true;
            if (!_journey.Highlight(moment, optionId, out error)) _log("option highlight not shown: " + error);
        }

        private void ClearHighlight()
        {
            if (!_highlighted) return;
            string ignored;
            _highlighted = false;
            _journey.Highlight(null, null, out ignored);
        }

        /// <summary>A player asks for a ready check from the phone: "rest" (leave the Inn) or "retreat".</summary>
        public ActionResult OnPropose(int seat, string actionId, string kind)
        {
            ActionResult again = _session.Recall(seat, actionId);
            if (again != null) return again;
            if (!_session.SeatExists(seat)) return new ActionResult { Code = ResultCode.NotYours, Message = "You are not seated." };
            if (string.IsNullOrEmpty(actionId) || actionId.Length > Session.MaxActionIdLength) return new ActionResult { Code = ResultCode.BadRequest, Message = "Malformed request." };
            long now = _clock.NowMs;
            string wish = kind != null && kind.StartsWith("where:", StringComparison.Ordinal) ? kind.Substring(6) : null;
            if (!_canPropose.Contains(kind == "unrest" || wish != null ? "rest" : kind ?? "")) return Answer(seat, actionId, ResultCode.InvalidOption, NotHere);
            if (_session.PartyOpen || IsRolling || _leave != Leave.None)
                return Answer(seat, actionId, ResultCode.Busy, "The party is already deciding something" + (_active == null ? "." : ": " + _active.Title));
            if (wish != null) return Wish(seat, wish, actionId);
            if (kind == "go")
            {
                string error;
                bool ok = _journey.TryEmbark(out error);
                _pollNow = true;
                _log("setting out: Continue from seat " + seat + (ok ? "" : " REFUSED: " + error));
                return Answer(seat, actionId, ok ? ResultCode.Ok : ResultCode.Failed, ok ? "Setting out." : error ?? "The game refused.");
            }
            if (kind == "rest" || kind == "unrest") return Rest(seat, kind == "rest", actionId, now);
            long asked;
            if (_retreatAsked.TryGetValue(seat, out asked) && now - asked < RetreatAgainMs) return Answer(seat, actionId, ResultCode.Busy, "You just asked. Give it a moment.");
            _retreatAsked[seat] = now;
            return OpenReady(Retreat, Retreat, "Retreat?", "The party flees this fight.", "Retreat", false, true, seat, actionId, now);
        }

        /// <summary>The director's own answer, kept in the core's action log so a re-sent id gets the same one back.</summary>
        private ActionResult Answer(int seat, string actionId, ResultCode code, string message)
        {
            if (actionId == null) return new ActionResult { Code = code, Message = message };
            return _session.Remember(seat, actionId, code, message);
        }

        // ------------------------------------------------------------ the host's own clicks in the game

        /// <summary>
        /// The host clicked one of the game's own decision controls (the input guard calls this; see
        /// NativeInputGuard.NativeDecisionHandler). <paramref name="kind"/> is the NativeDecisionKind name:
        /// Fork, NodeOption, Region, LeaveInn, Embark, Confession, ConfessionConfirm, DialogYes, DialogNo, Retreat.
        /// True = swallow the click (it was taken as the host's vote or "ready", or the party is still deciding);
        /// false = let the game have it.
        /// </summary>
        /// <param name="optionId">Fork option index, proposing hero id, region index or confession id as text; for LeaveInn
        /// null or "needs-region" (the greyed button); for dialogs "lair" or "confirm".</param>
        /// <param name="dialogType">For a "confirm" dialog: the game's own dialog type name (NativeInputGuard.DecisionDialogType).</param>
        public bool OnNativeClick(string kind, string optionId, string dialogType = null)
        {
            try { return Native(kind, optionId, dialogType); }
            catch (Exception e)
            {
                _log("native click error: " + e.GetType().Name + " " + e.Message);
                return false;
            }
        }

        /// <summary>The game's name for its "leave the Inn?" dialog.</summary>
        public const string InnLeaveDialogType = "InnEmbark";

        private bool Native(string kind, string optionId, string dialogType)
        {
            if (_journey.IsReplaying) return false;        // our own call into the game's handler
            // A host on a gamepad has no mouse for the Roll button: choosing again rolls too (not the click that brought the dice out).
            if (IsRolling && _active.Dice.Waiting && _clock.NowMs - Math.Max(_active.Dice.StartMs, _lastRollMs) > 800 && (kind == "Fork" || kind == "NodeOption" || kind == "Region" || kind == "Confession"))
            {
                Roll(ClickSeat, null);
                return true;
            }
            long now = _clock.NowMs;
            bool question = optionId == "confirm" && (kind == "DialogYes" || kind == "DialogNo");
            if (question && IsHostOnlyDialog(dialogType)) return false; // quit and menu questions are the host's alone, whatever is open
            if (IsRolling) return !question || OtherVoteOpen(kind, dialogType, now); // decided already: clicks wait for the dice
            if (!_session.AnyGuestCounted) return false;   // the host plays alone; a phone gone quiet still counts
            Active a = Open();
            switch (kind)
            {
                case "Fork": return NativeVote(Fork, optionId, now);
                case "NodeOption": return NativeVote(Node, optionId, now);
                case "Region":
                    if (a != null) return NativeVote(Region, optionId, now);
                    if (_leave != Leave.None) return true;
                    Read(now);
                    if (_regionRefused || _snap == null || _snap.Inn == null || !_snap.Inn.WaitingOnPlayer) return false;
                    if (_whereOptions.Count < 2) return false;
                    Wish(ClickSeat, optionId, null); // the same as choosing it on a phone; the game is told once everyone is ready
                    return true;
                case "Confession": return NativeVote(Confession, optionId, now);
                case "ConfessionConfirm": return a != null; // the signature waits for the vote, and for any other open decision
                case "DialogYes":
                case "DialogNo":
                    if (optionId == "confirm")
                    {
                        // The game's general yes/no dialog serves dozens of screens. The Inn's "leave?" is ours only
                        // while the director is about to answer it for the party.
                        if (dialogType == InnLeaveDialogType && (_leave == Leave.WaitDialog || a == null)) return _leave == Leave.WaitDialog;
                        // A real yes/no question the phones are voting on (abandon the run, discard, ...): the host's
                        // click is the host's vote, never the answer, or the host alone would decide for everyone
                        // (play test 2026-12-10: "only Player 1's vote was needed to abandon the run"). A plain notice
                        // with one button is not voted on and still goes straight to the game.
                        Read(now);
                        if (a == null) { OpenForMoment(_snap, Dialog, true, now); a = Open(); }
                        DialogInfo shown = ClickedDialog(dialogType);
                        if (a == null || shown == null || !shown.HasDecline) return false;
                        if (a.Moment == Dialog && a.Key == DialogKey(shown)) return NativeVote(Dialog, kind == "DialogYes" ? "yes" : "no", now);
                        return OtherVoteOpen(kind, dialogType, now);
                    }
                    if (a == null) { Read(now); OpenForMoment(_snap, Lair, true, now); a = Open(); }
                    if (a == null || a.Moment != Lair) return false;
                    return NativeVote(Lair, kind == "DialogYes" ? "yes" : "no", now);
                case "Embark": return false; // everyone was ready at the Inn: anyone may go on
                case "LeaveInn":
                    if (optionId == "needs-region" && _regionRefused) return false; // the greyed button opens the region screen
                    if (a != null) return true;
                    if (_leave != Leave.None) return true;
                    Read(now);
                    if (_whereOptions.Count > 1 && !_where.ContainsKey(ClickSeat) && !_regionRefused)
                    {
                        if (optionId == "needs-region") return false; // opens the region screen, where a click is this player's wish
                        string ignored;
                        _journey.TryOpenRegionSelect(out ignored);
                        return true;
                    }
                    ActionResult rest = Rest(ClickSeat, true, null, now);
                    if (rest.Code == ResultCode.Failed) _session.AddNotice(rest.Message);
                    return rest.Ok || rest.Code == ResultCode.Failed;
                case "Retreat":
                    if (a != null) { if (a.Moment == Retreat) Ready(a, ClickSeat); return true; }
                    if (!_inCombat()) return false;
                    return OpenReady(Retreat, Retreat, "Retreat?", "The party flees this fight.", "Retreat", false, true, ClickSeat, null, now).Ok;
            }
            return false;
        }

        /// <summary>The yes/no question on screen, if it is the one that was clicked (the game's dialog type agrees, where both are known).</summary>
        private DialogInfo ClickedDialog(string dialogType)
        {
            DialogInfo shown = _snap == null ? null : _snap.Dialog;
            if (shown == null || shown.Kind != "confirm" || IsHostOnlyDialog(shown.Type)) return null; // the host's own (quit, menu): not ours
            return shown.Type != null && dialogType != null && shown.Type != dialogType ? null : shown;
        }

        /// <summary>
        /// The host answered a question from the game while a DIFFERENT decision is open (or its dice are rolling). Yes on
        /// a question that also has a No is swallowed, or the host alone could abandon the run past the open vote; No
        /// and one-button notices pass. True = swallow.
        /// </summary>
        private bool OtherVoteOpen(string kind, string dialogType, long now)
        {
            if (kind != "DialogYes") return false;
            Read(now);
            DialogInfo shown = ClickedDialog(dialogType);
            if (shown == null || !shown.HasDecline) return false;
            _clickNote = FinishFirst;
            _clickNoteUntil = now + ClickNoteMs;
            _rev++;
            _log("the host's Yes on a question from the game waits: another decision is open");
            return true;
        }

        /// <summary>
        /// For a host panel button: the host says "ready" to the open ready check (the only way for "Move on?",
        /// which has no control in the game). False when no ready check is open.
        /// </summary>
        public bool ReadyAsHost()
        {
            Active a = Open();
            if (a == null || a.Vote) return false;
            Ready(a, Session.HostSeat);
            return true;
        }

        /// <summary>For a host panel button: the host says "no, keep going" to a ready check that allows it (retreat). False otherwise.</summary>
        public bool DeclineAsHost()
        {
            Active a = Open();
            if (a == null || a.Vote || !a.CanDecline) return false;
            return Forward(new ActionRequest
            {
                Seat = Session.HostSeat, ActionId = "native:" + (++_seq).ToString(CultureInfo.InvariantCulture), BasedOnVersion = _session.Version,
                Kind = ActionKind.ConfirmDecline, DecisionId = a.CoreId
            }).Ok;
        }

        /// <summary>The open ready check for the host panel; null when there is none (votes are made in the game itself).</summary>
        public HostReadyCheck HostCheck()
        {
            Active a = Open();
            if (a == null || a.Vote) return null;
            PartyView pv = _session.GetViewFor(Session.HostSeat).Party;
            if (pv == null || pv.DecisionId != a.CoreId || pv.Result != null) return null;
            return new HostReadyCheck { Id = a.CoreId, Title = a.Title, Button = a.Button ?? "Ready", CanDecline = a.CanDecline, HostIsReady = pv.YouAreReady };
        }

        private bool NativeVote(string moment, string optionId, long now)
        {
            Active a = Open();
            if (a == null)
            {
                // The click beat the next read: look again and open the vote for what is on screen.
                Read(now);
                if (!OpenForMoment(_snap, moment, true, now)) return false;
                a = Open();
                if (a == null) return false;
            }
            if (a.Moment != moment) return true; // one decision at a time: this click waits
            if (!a.Options.Exists(o => o.Id == optionId)) return true;
            Forward(new ActionRequest
            {
                Seat = ClickSeat, ActionId = "native:" + (++_seq).ToString(CultureInfo.InvariantCulture), BasedOnVersion = _session.Version,
                Kind = ActionKind.VotePick, DecisionId = a.CoreId, OptionId = optionId
            });
            return true;
        }

        private void Ready(Active a, int seat)
        {
            Forward(new ActionRequest
            {
                Seat = seat, ActionId = "native:" + (++_seq).ToString(CultureInfo.InvariantCulture), BasedOnVersion = _session.Version,
                Kind = ActionKind.ConfirmReady, DecisionId = a.CoreId
            });
        }

        // ------------------------------------------------------------ view

        /// <summary>The bag is no longer too full, but the window the game opened for it is still up: closed a moment later,
        /// so the coach can drive on from a phone. Tried again every second while something is in the way.</summary>
        private void CloseBag(long now)
        {
            if (!_bagWasOver || _bagOver > 0) { _bagRefusal = null; return; }
            if (!_bagAlone || _session.PartyOpen || _snap != null && _snap.Dialog != null) { _bagFineAt = 0; return; } // the wait starts over afterwards
            if (_bagFineAt == 0) _bagFineAt = now;
            if (now - _bagFineAt < BagCloseMs) return;
            _bagFineAt = now - BagCloseMs + 1000;
            string error;
            bool ok = _journey.TryCloseBag(out error);
            string said = ok ? "closed" : error ?? "refused";
            if (said != _bagRefusal) _log("the bag is fine again; its window: " + said);
            _bagRefusal = said;
            _pollNow = true;
        }

        private void RefreshPlace(JourneySnapshot s, bool inCombat)
        {
            string kind = inCombat ? PlaceKinds.Combat : s == null ? null : s.Place.Kind;
            string title = null;
            _placeLines.Clear();
            _canPropose.Clear();
            if (kind != null)
            {
                title = inCombat ? "In a fight" : TextClean.Plain(s.Place.Title);
                if (title.Length == 0)
                {
                    switch (kind)
                    {
                        case PlaceKinds.Road: title = "On the road"; break;
                        case PlaceKinds.Fork: title = "At a fork in the road"; break;
                        case PlaceKinds.Inn: title = "At the Inn"; break;
                        case PlaceKinds.Hospital: title = "At the hospital"; break;
                        case PlaceKinds.Hoarder: title = "At the hoarder"; break;
                        case PlaceKinds.Embark: title = "Getting ready to set out"; break;
                        case PlaceKinds.HeroSelect: title = "Choosing heroes"; break;
                        case PlaceKinds.BossSelect: title = "Choosing the expedition"; break;
                        case PlaceKinds.Node: title = "At a stop on the road"; break;
                        default: kind = null; break; // nothing worth a card: the page shows its lobby
                    }
                }
            }
            if (kind != null)
            {
                if (!inCombat && s != null)
                    foreach (string line in s.Place.Lines)
                    {
                        string t = Cut(TextClean.Plain(line), 160);
                        if (t.Length > 0 && _placeLines.Count < 4) _placeLines.Add(t);
                    }
                if (inCombat) _canPropose.Add("retreat");
                else if (kind == PlaceKinds.Inn && s != null && s.Inn != null && s.Inn.WaitingOnPlayer) _canPropose.Add("rest");
                else if (kind == PlaceKinds.Embark && _mayGo) _canPropose.Add("go");
            }
            _whereOptions = _canPropose.Contains("rest") && s.Region != null ? RegionOptions(s.Region) : new List<Opt>();
            _placeKind = kind;
            _placeTitle = Cut(title ?? "", 80);
            _hostScreen = inCombat || s == null ? null : s.HostScreen;
            // The game opens the bag by itself when it is too full to drive, and leaves it open once it is not. Nobody asked for
            // that window, so from then on it no longer keeps the phones on their Bag tab: the driver gets the reins back.
            // A bag the host opened while it was fine is theirs to close, whatever happens to it afterwards.
            bool shown = _hostScreen != null && s.BagShown;
            _bagOver = shown ? s.BagOver : 0;
            if (!shown) _bagWasOver = _bagTheirs = false;
            else if (_bagOver > 0 && !_bagTheirs)
            {
                if (!_bagWasOver) _log("the bag is " + _bagOver + " too full to drive");
                _bagWasOver = true;
            }
            else if (s.BagOpen && !_bagWasOver) _bagTheirs = true;
            _bagAlone = shown && s.BagOpen;
            if (!_bagWasOver || _bagOver > 0 || !_bagAlone) _bagFineAt = 0;
            else if (_hostScreen == "bag") _hostScreen = null;
            string sig = (_hostScreen ?? "") + "|" + _bagOver + "|" + (_bagWasOver ? "open" : "") + "|" + (kind == null ? "" : kind + "\n" + _placeTitle + "\n" + string.Join("\n", _placeLines) + "\n" + string.Join(",", _canPropose) + "\n" + string.Join(",", _resting) + "|" + string.Join(",", NotResting())) + "\n" + string.Join(",", _where) + string.Join("|", _whereOptions.ConvertAll(o => o.Id + o.Label + o.Desc + o.Tags.Count));
            if (sig == _placeSig) return;
            _placeSig = sig;
            _rev++;
        }

        /// <summary>Adds "decision" and "place" to a seat's view when there is something to show.</summary>
        public void WriteView(JsonOut j, SessionView sv, IIconIndex icons)
        {
            Active a = _active;
            PartyView pv = sv.Party;
            if (a != null && pv != null && pv.DecisionId == a.CoreId) WriteDecision(j, a, pv, icons);
            if (_hostScreen != null) j.Str("hostScreen", _hostScreen);
            if (_bagWasOver || _bagOver > 0) j.Num("bagOver", _bagOver);
            if (_placeKind == null) return;
            j.Key("place").Obj().Str("kind", _placeKind).Str("title", _placeTitle);
            j.Key("lines").Arr();
            foreach (string line in _placeLines) j.Val(line);
            j.EndArr();
            j.Key("canPropose").Arr();
            foreach (string p in _canPropose) j.Val(p);
            j.EndArr();
            if (_canPropose.Contains("rest"))
            {
                j.Key("resting").Arr();
                foreach (int seat in _resting) j.Val((long)seat);
                j.EndArr().Key("awake").Arr();
                foreach (int seat in NotResting()) j.Val((long)seat);
                j.EndArr();
                if (_whereOptions.Count > 1 && !_regionRefused)
                {
                    j.Key("where").Arr();
                    WriteOptions(j, _whereOptions, icons);
                    j.EndArr().Key("wishes").Arr();
                    foreach (var kv in _where) j.Obj().Num("seat", kv.Key).Str("option", kv.Value).EndObj();
                    j.EndArr();
                }
            }
            j.EndObj();
        }

        private static void Ids(JsonOut j, string name, List<uint> ids)
        {
            if (ids == null || ids.Count == 0) return;
            j.Key(name).Arr();
            foreach (uint id in ids) j.Val((long)id);
            j.EndArr();
        }

        private static void WriteOptions(JsonOut j, List<Opt> options, IIconIndex icons)
        {
            foreach (Opt o in options)
            {
                j.Obj().Str("id", o.Id).Str("label", o.Label).Str("desc", o.Desc ?? "");
                string key = o.IconId == null ? null : IconStore.Key("ui", o.IconId);
                if (icons != null && key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
                j.Key("tags").Arr();
                foreach (var t in o.Tags) j.Obj().Str("text", t.Key).Str("tone", t.Value).EndObj();
                j.EndArr();
                j.Key("proposedBy");
                if (o.ProposedBy == 0) j.Null(); else j.Val((long)o.ProposedBy);
                Ids(j, "approve", o.Approve);
                Ids(j, "disapprove", o.Disapprove);
                j.EndObj();
            }
        }

        /// <summary>
        /// How many ms ago this die was thrown, sent with every thrown die: the phone starts the same tumble that far in,
        /// so it is in step with the Shared Screen, and a phone that joins or wakes late finds the die at rest.
        /// </summary>
        private long Ago(HostDice.Die die) { return Math.Max(0, Math.Min(600000, _clock.NowMs - die.CastMs)); }

        private void WriteDecision(JsonOut j, Active a, PartyView pv, IIconIndex icons)
        {
            bool toRoll = a.Rolling != null && a.Dice.Waiting;   // nobody sees the numbers before someone rolls
            bool midRoll = a.Rolling != null && !a.Dice.Waiting && a.Dice.Thrown < a.Dice.Rounds.Count; // a tie round is in the air
            PartyResult res = toRoll || midRoll ? null : pv.Result;
            bool cancelled = res != null && (res.Outcome == PartyOutcome.Cancelled || res.Outcome == PartyOutcome.Declined || res.Outcome == PartyOutcome.NoPick);
            j.Key("decision").Obj()
             .Str("id", "d" + pv.DecisionId.ToString(CultureInfo.InvariantCulture)).Num("v", pv.OpenedAtVersion)
             .Str("shape", a.Vote ? "vote" : "ready").Str("moment", a.Moment).Str("title", a.Title).Str("subtitle", a.Subtitle)
             .Str("state", toRoll ? "roll" : midRoll ? "rolling" : res == null ? "open" : cancelled ? "cancelled" : "resolved");
            bool part = a.Rolling != null && toRoll && a.Dice.Partial;
            if (a.Rolling != null && (a.Dice.Thrown > 0 || part) && (toRoll || midRoll))
            {
                // The rounds thrown so far, then the dice already thrown of the round that is still waiting for others
                // ("part"), and after a tie who rolls next (only they get the button).
                j.Key("dice").Arr();
                for (int i = 0; i < a.Dice.Thrown + (part ? 1 : 0) && i < a.Dice.Rounds.Count; i++)
                {
                    j.Obj().Key("rolls").Arr();
                    foreach (HostDice.Die die in a.Dice.Rounds[i]) if (die.CastMs != 0) j.Obj().Num("seat", die.Seat).Num("value", die.Value).Num("ago", Ago(die)).EndObj();
                    j.EndArr().EndObj();
                }
                j.EndArr();
                if (part) j.Bool("part", true);
                j.Key("tied").Arr();
                if (toRoll && a.Dice.Thrown > 0) foreach (int seat in a.Dice.NextSeats()) j.Val((long)seat);
                j.EndArr();
            }
            if (toRoll)
            {
                // Dice still lying whose player is away or played for: only the host throws those ("Roll for Quinn").
                j.Key("held").Arr();
                foreach (int seat in a.Dice.NextSeats()) if (HostThrows(seat)) j.Val((long)seat);
                j.EndArr();
            }

            j.Key("waitingOn").Arr();
            if (res == null && !toRoll) foreach (int seat in pv.WaitingOnSeats) j.Val((long)seat);
            j.EndArr();

            if (a.Vote)
            {
                j.Key("options").Arr();
                WriteOptions(j, a.Options, icons);
                j.EndArr();
                j.Key("picks").Arr();
                foreach (SeatPick p in pv.Picks) j.Obj().Num("seat", p.Seat).Str("option", p.OptionId).EndObj();
                j.EndArr();
                j.Key("yourPick");
                if (pv.YourPick == null) j.Null(); else j.Val(pv.YourPick);

                j.Key("result");
                if (res == null || cancelled) j.Null();
                else
                {
                    j.Obj().Str("option", res.OptionId)
                     .Str("how", How(res.Outcome));
                    j.Key("winnerSeat");
                    if (res.WinningSeat == 0) j.Null(); else j.Val((long)res.WinningSeat);
                    j.Key("dice").Arr();
                    for (int i = 0; i < res.Rounds.Count; i++)
                    {
                        j.Obj().Key("rolls").Arr();
                        foreach (DiceRoll roll in res.Rounds[i].Rolls)
                        {
                            j.Obj().Num("seat", roll.Seat).Num("value", roll.Value);
                            HostDice.Die die = a.Dice != null && i < a.Dice.Rounds.Count ? a.Dice.Rounds[i].Find(d => d.Seat == roll.Seat) : null;
                            if (die != null && die.CastMs != 0) j.Num("ago", Ago(die));
                            j.EndObj();
                        }
                        j.EndArr().EndObj();
                    }
                    j.EndArr();
                    j.Str("text", a.ResultText ?? "").EndObj();
                }
            }
            else
            {
                j.Key("ready").Arr();
                foreach (int seat in pv.ReadySeats) j.Val((long)seat);
                j.EndArr();
                j.Bool("canDecline", a.CanDecline).Bool("hold", a.PressAndHold).Str("button", a.Button ?? "Ready");
                if (res != null && res.Outcome == PartyOutcome.Declined) j.Num("declinedBy", res.WinningSeat);
                j.Key("result").Null();
            }
            if (cancelled) j.Str("why", a.ResultText ?? "");
            j.EndObj();
        }

        /// <summary>The answer to a click the host just made on the PC that could not count, for a few seconds.</summary>
        public string HostNote { get { return _clickNote != null && _clock.NowMs < _clickNoteUntil ? _clickNote : null; } }

        /// <summary>
        /// One line for the Shared Screen while a decision is in the views: "Which road? You: Left road. Waiting for
        /// Quinn." Null when there is none.
        /// </summary>
        public string BannerLine()
        {
            if (HostNote != null) return HostNote;
            Active a = _active;
            if (a == null) return null;
            PartyView pv = _session.GetViewFor(Session.HostSeat).Party;
            if (pv == null || pv.DecisionId != a.CoreId) return null;
            if (a.Rolling != null)
            {
                if (!a.Dice.Waiting) return a.Title + " It's a tie. The dice decide.";
                // An away player's die is thrown by the host only: the line says whose, on the first throw as after a tie.
                List<int> gone = AwayRollers(a.Dice), here = PresentRollers(a.Dice);
                return a.Title + (a.Dice.Thrown > 0 ? " Tie! " + Names(a.Dice.NextSeats(), a.Dice) + (a.Dice.NextSeats().Count == 1 ? " rolls again." : " roll again.")
                        : !a.Dice.Partial ? " It's a tie. Anyone can press Roll."
                        : here.Count > 0 ? " It's a tie. Waiting for " + Names(here, a.Dice) + " to roll." : " It's a tie.")
                    + (gone.Count == 0 ? "" : " " + Names(gone, a.Dice) + (gone.Count == 1 ? " is" : " are") + " away: press Roll for them.");
            }
            if (pv.Result != null)
            {
                var done = new StringBuilder(a.Title).Append(' ').Append(a.ResultText ?? "Settled.");
                if (pv.Result.Outcome == PartyOutcome.Dice && pv.Result.Rounds.Count > 0)
                {
                    done.Append(" (dice:");
                    DiceRound last = pv.Result.Rounds[pv.Result.Rounds.Count - 1];
                    for (int i = 0; i < last.Rolls.Count; i++)
                        done.Append(i == 0 ? " " : ", ").Append(_session.NameOf(last.Rolls[i].Seat)).Append(' ').Append(last.Rolls[i].Value.ToString(CultureInfo.InvariantCulture));
                    done.Append(')');
                }
                return done.ToString();
            }
            var sb = new StringBuilder(a.Title).Append(" You: ");
            if (a.Vote)
            {
                string mine = null;
                foreach (Opt o in a.Options) if (o.Id == pv.YourPick) mine = o.Label;
                sb.Append(mine ?? "not picked yet");
            }
            else sb.Append(pv.YouAreReady ? "ready" : "not ready yet");
            sb.Append('.');
            // An away player holds a vote or a ready check until the host acts: never a dead end the host cannot see.
            var others = new List<string>();
            int away = 0;
            foreach (int seat in pv.WaitingOnSeats)
            {
                if (seat == Session.HostSeat) continue;
                bool gone = _session.StateOf(seat) != SeatState.Connected;
                if (gone) away++;
                others.Add(_session.NameOf(seat) + (gone ? " (away)" : ""));
            }
            if (others.Count > 0) sb.Append(" Waiting for ").Append(string.Join(", ", others)).Append(away == 0 ? "." : away == 1 ? ": press F8 to play for them." : ": press F8 to play for those away.");
            else if (pv.WaitingOnSeats.Count > 0) sb.Append(" Everyone else has answered.");
            if (a.CanDecline) sb.Append(" F8 to say no.");
            return sb.ToString();
        }

        public const string AwayHoldsTail = " Play for Them or Remove lets the others go on.";

        /// <summary>For F8's bottom line: "The vote waits for Quinn, who is away. Play for Them or Remove lets the others go on." Null when no away player holds a decision.</summary>
        /// <param name="corner">For the Shared Screen's corner: only what needs the host, and it names F8.</param>
        public string AwayHoldLine(bool corner = false)
        {
            Active a = Open();
            var names = new List<string>();
            if (a != null)
            {
                PartyView pv = _session.GetViewFor(Session.HostSeat).Party;
                if (pv != null && pv.DecisionId == a.CoreId)
                    foreach (int seat in pv.WaitingOnSeats)
                        if (seat != Session.HostSeat && _session.StateOf(seat) != SeatState.Connected) names.Add(_session.NameOf(seat));
            }
            else if (IsRolling && _active.Dice.Waiting)
                foreach (int seat in AwayRollers(_active.Dice)) if (!_session.IsTakenOver(seat)) names.Add(_session.NameOf(seat));
            bool inn = a == null && !IsRolling;
            if (inn) foreach (int seat in AwayFromInn()) names.Add(_session.NameOf(seat));
            if (names.Count == 0) return null;
            string who = string.Join(" and ", names.ToArray());
            if (a == null && !inn) return "The dice wait for " + who + (names.Count == 1 ? ", who is away." : ", who are away.") + " Press Roll for " + who + " on the Shared Screen.";
            return HeldLine(inn ? "The coach waits for " : a.Vote ? "The vote waits for " : "The party waits for ", names, corner);
        }

        /// <summary>Who is away and holds the others up, and what the host can do about it; null when nobody is. The same words for votes, ready checks and road shops.</summary>
        internal static string HeldLine(string what, List<string> names, bool corner)
        {
            if (names.Count == 0) return null;
            return what + string.Join(" and ", names.ToArray()) + (names.Count == 1 ? ", who is away." : ", who are away.") + (corner ? " Press F8 to play for them or remove them." : AwayHoldsTail);
        }

        // ------------------------------------------------------------ words

        private static void AddTag(Opt o, string text, string tone)
        {
            text = Cut(text, 60);
            if (text.Length > 0 && o.Tags.Count < 6) o.Tags.Add(new KeyValuePair<string, string>(text, tone));
        }

        private static string JoinPlain(List<string> lines, string with)
        {
            var list = new List<string>();
            if (lines != null)
                foreach (string line in lines) { string t = TextClean.Plain(line); if (t.Length > 0) list.Add(t); }
            return string.Join(with, list);
        }

        private static string Cut(string s, int max)
        {
            if (s == null) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, char.IsHighSurrogate(s[max - 1]) ? max - 1 : max);
        }

        /// <summary>"rough_patch" -> "Rough patch".</summary>
        private static string Title(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string t = id.Replace('_', ' ').Trim().ToLowerInvariant();
            return t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        private static string LowerFirst(string s)
        {
            return string.IsNullOrEmpty(s) ? "chosen road" : char.ToLowerInvariant(s[0]) + s.Substring(1);
        }
    }
}
