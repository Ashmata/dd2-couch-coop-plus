using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;

namespace WebHostHarness
{
    /// <summary>
    /// --serve-v3 --journey: a scripted road for group decisions (docs/group-decisions.md), with no game behind it.
    /// After the first fight: a fork with three roads, then an encounter where three heroes each suggest something,
    /// then the Inn (region vote, "leave?" ready check and the game's own dialog), then the setting-out screen.
    /// Console commands "journey road|fork|node|inn|embark|lair" jump straight to a stage.
    /// Every call the hub makes is logged as "journey: Try...(...)" so a test can count them.
    /// </summary>
    internal static partial class Program
    {
        private sealed class ScriptedJourney : IGameJourney
        {
            private readonly IClock _clock;
            private readonly Action<string> _log;
            private string _stage = "road", _next;
            private long _nextAt = long.MaxValue;
            private int _forks, _nodes, _region = -1;
            private bool _regionScreen, _dialog, _forkTaken, _nodeTaken;
            private long _dialogAt = long.MaxValue;

            /// <summary>Set by the harness: what "retreat" does to the scripted fight.</summary>
            public Action Retreat = () => { };
            public bool Held { get; private set; }
            public string Stage { get { return _stage; } }
            public int ChangeTick { get; private set; }
            public bool IsReplaying { get; private set; }

            public ScriptedJourney(IClock clock, Action<string> log) { _clock = clock; _log = log; }

            public void Go(string stage)
            {
                _stage = stage;
                _next = null;
                _nextAt = long.MaxValue;
                _dialog = false;
                _dialogAt = long.MaxValue;
                _forkTaken = _nodeTaken = false;
                if (stage == "fork") _forks++;
                if (stage == "node") _nodes++;
                if (stage == "inn") { _region = -1; _regionScreen = false; }
                ChangeTick++;
                _log("journey: now at " + stage);
            }

            private void Later(string stage, int ms) { _next = stage; _nextAt = _clock.NowMs + ms; }

            /// <summary>The first fight is over: the road forks.</summary>
            public void AfterFight() { if (_stage == "road" && _forks == 0) Later("fork", 1500); }

            public void Tick()
            {
                long now = _clock.NowMs;
                if (now >= _nextAt) Go(_next);
                if (now >= _dialogAt) { _dialogAt = long.MaxValue; _dialog = true; ChangeTick++; }
            }

            public bool TryReadJourney(out JourneySnapshot snap, out string error)
            {
                error = null;
                var s = new JourneySnapshot { ChangeTick = ChangeTick, GameMode = _stage };
                switch (_stage)
                {
                    case "fork":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Fork, Lines = { "The road splits three ways." } };
                        s.Moment = MomentKinds.Fork;
                        s.Fork = new ForkInfo { Id = "f" + _forks, State = _forkTaken ? "CHOICE_SELECTED" : "SLOW_DOWN", Open = !_forkTaken, Held = Held };
                        s.Fork.Options.Add(new ForkOption { Id = "0", Direction = "left", Selectable = true, RoadRevealed = true, RoadType = "rough_patch", RoadText = "Rough road: wheel damage", NodeRevealed = true, NodeType = "hospital", NodeName = "Hospital" });
                        s.Fork.Options.Add(new ForkOption { Id = "1", Direction = "middle", Selectable = true });
                        s.Fork.Options.Add(new ForkOption { Id = "2", Direction = "right", Selectable = true, RoadRevealed = true, RoadType = "combat", RoadText = "Cultists were seen on this road", NodeRevealed = true, NodeType = "oasis", NodeName = "Oasis" });
                        break;
                    case "node":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Node, Title = "A wrecked cart", NodeType = "encounter" };
                        s.Moment = MomentKinds.NodeChoice;
                        s.NodeChoice = new NodeChoiceInfo { Id = "n" + _nodes, Title = "A wrecked cart blocks the road", State = _nodeTaken ? "EFFECT" : "CHOOSE", Selectable = !_nodeTaken };
                        s.NodeChoice.Options.Add(new NodeOption { Id = "101", HeroId = 101, HeroName = "Vann", Label = "Search the wreck", Selectable = true, PartyLines = { "Loot 2", "Stress 2" } });
                        s.NodeChoice.Options.Add(new NodeOption { Id = "103", HeroId = 103, HeroName = "Garrick", Label = "Help the survivors", Selectable = true, PartyLines = { "Food -1", "Flame 10" }, Approve = { 101 }, Disapprove = { 102 } });
                        s.NodeChoice.Options.Add(new NodeOption { Id = "102", HeroId = 102, HeroName = "Odile", Label = "Move on", Selectable = true });
                        break;
                    case "inn":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Inn, NodeType = "inn", Lines = { "The party is resting, eating and shopping." } };
                        s.HostScreen = "bag"; // as in the game, where the Inn keeps the bag open
                        s.Inn = new InnInfo { State = "WAIT_ON_PLAYER", WaitingOnPlayer = true, RegionChosen = _region >= 0, CanEmbark = _region >= 0, SubScreenOpen = _regionScreen, ExitReminders = { "You still have 2 mastery points." } };
                        s.Region = new RegionChoiceInfo { ScreenOpen = _regionScreen, Highlighted = _region, CanEmbark = _region >= 0 };
                        s.Region.Options.Add(new RegionOption { Index = 0, TypeId = "sprawl", Name = "The Sprawl", ModifierText = "Scorched roads", GoalText = "Reach the Inn with 3 torches" });
                        s.Region.Options.Add(new RegionOption { Index = 1, TypeId = "foetor", Name = "The Foetor", ModifierText = "Spoiled food", GoalText = "Win 2 road battles" });
                        s.Region.Options.Add(new RegionOption { Index = 2, TypeId = "tangle", Name = "The Tangle", ModifierText = "Thick fog", GoalText = "Visit a Shrine" });
                        s.Moment = _regionScreen ? MomentKinds.RegionChoice : MomentKinds.InnPhase;
                        if (_dialog)
                        {
                            s.Moment = MomentKinds.Dialog;
                            s.Dialog = new DialogInfo { Kind = "confirm", Title = "Leave the Inn?", ConfirmLabel = "Yes", DeclineLabel = "No", HasDecline = true };
                        }
                        break;
                    case "menu":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Other };
                        s.HostScreen = "drive";
                        break;
                    case "embark":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Embark };
                        s.Moment = MomentKinds.Embark;
                        s.Embark = new EmbarkInfo { ScreenUp = true, CanConfirm = true, Relationships = 1, RelationshipsApplied = _revealed };
                        break;
                    case "lair":
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Node, NodeType = "dungeon", Title = "The Lair" };
                        s.Moment = MomentKinds.Lair;
                        s.Dialog = new DialogInfo { Kind = "lair", Title = "The Lair goes deeper", ConfirmLabel = "Continue", DeclineLabel = "Leave", HasDecline = true };
                        break;
                    default:
                        s.Place = new PlaceInfo { Kind = PlaceKinds.Road, Lines = { "The coach is rolling toward the next stop." } };
                        break;
                }
                snap = s;
                return true;
            }

            private bool _revealed;

            public bool SetHold(HoldKind kind, bool on, string reason)
            {
                if (on != Held) _log("journey: coach " + (on ? "HELD (" + reason + ")" : "released"));
                Held = on;
                return true;
            }

            /// <summary>Stands in for the game's own click handler: while it runs, IsReplaying is true.</summary>
            private bool Call(string what, bool allowed, string refusal, Action then, out string error)
            {
                _log("journey: " + what + (allowed ? "" : " REFUSED: " + refusal));
                error = allowed ? null : refusal;
                if (!allowed) return false;
                IsReplaying = true;
                try { then(); } finally { IsReplaying = false; }
                ChangeTick++;
                return true;
            }

            public bool TryChooseFork(string optionId, out string error)
            {
                return Call("TryChooseFork(" + optionId + ")", _stage == "fork" && !_forkTaken, "There is no fork to choose at.",
                    () => { _forkTaken = true; Held = false; Later(_nodes == 0 ? "node" : "road", 2500); }, out error);
            }

            public bool TryChooseNodeOption(string optionId, out string error)
            {
                return Call("TryChooseNodeOption(" + optionId + ")", _stage == "node" && !_nodeTaken, "There is no choice on screen.",
                    () => { _nodeTaken = true; Later("inn", 2500); }, out error);
            }

            public bool TrySelectRegion(int index, out string error)
            {
                return Call("TrySelectRegion(" + index + ")", _stage == "inn" && index >= 0 && index < 3, "There is no region to choose.", () => { _region = index; }, out error);
            }

            public bool TryOpenRegionSelect(out string error)
            {
                return Call("TryOpenRegionSelect()", _stage == "inn", "Not at the Inn.", () => { _regionScreen = true; }, out error);
            }

            public bool TryRevealRelationships(out string error)
            {
                return Call("TryRevealRelationships()", _stage == "embark", "Not there.", () => { _revealed = true; }, out error);
            }

            public bool TryAdvanceInn(out string error)
            {
                return Call("TryAdvanceInn()", _stage == "inn" && _region >= 0, "Choose the next region first.",
                    () => { _regionScreen = false; _dialogAt = _clock.NowMs + 400; }, out error);
            }

            public bool TryEmbark(out string error)
            {
                return Call("TryEmbark()", _stage == "embark", "The setting-out screen is not up.", () => Later("road", 300), out error);
            }

            public bool TryChooseConfession(string id, out string error) { return Call("TryChooseConfession(" + id + ")", false, "No confession screen in this script.", () => { }, out error); }
            public bool TryConfirmConfession(out string error) { return Call("TryConfirmConfession()", false, "No confession screen in this script.", () => { }, out error); }

            public bool TryConfirmDialog(bool yes, out string error)
            {
                bool lair = _stage == "lair";
                return Call("TryConfirmDialog(" + (yes ? "yes" : "no") + ")", _dialog || lair, "No dialog is on screen.",
                    () => { _dialog = false; if (lair) Later("road", 300); else if (yes) Later("embark", 1500); }, out error);
            }

            public bool Highlight(string moment, string optionId, out string error) { error = null; if (optionId != null) _log("journey: highlight " + moment + " " + optionId); return true; }

            public bool TryCloseBag(out string error) { return Call("TryCloseBag()", true, null, () => { }, out error); }

            public bool TryRetreat(out string error)
            {
                return Call("TryRetreat()", true, null, () => Retreat(), out error);
            }
        }

        /// <summary>
        /// The pretend host for group decisions: answers through the same door the input guard uses in the game
        /// (CoopHub.OnNativeDecision), a moment after the guest. Modes: agree, differ (picks another option, so the
        /// dice come out; says "ready" to ready checks), decline (says no to a ready check that allows it), never.
        /// At the Inn it sets out the way a host does in the game: the greyed Embark button first (no region wish yet,
        /// so not ready; the game would open its region cards), then a region card (the host's own wish: the guest's
        /// region, or another one in "differ"), then the button again. Each player says where before Set out counts.
        /// </summary>
        private sealed class ScriptedHost
        {
            public string Mode = "agree";
            public int DelayMs = 800;
            private int _decision;
            private long _guestAt = long.MaxValue, _restAt = long.MaxValue;
            private bool _pressedEarly;

            public void Tick(CoopHub hub, Session session, IClock clock, Action<string> log)
            {
                DecisionDirector d = hub.Decisions;
                PartyView pv = session.GetViewFor(Session.HostSeat).Party;
                // Set out from the Inn: the pretend host follows the guest there too, one click at a time.
                if (d == null || Mode == "never" || !d.IsResting(2) || d.IsResting(Session.HostSeat)) { _restAt = long.MaxValue; _pressedEarly = false; }
                else if (_restAt == long.MaxValue) _restAt = clock.NowMs + 3 * DelayMs;
                else if (clock.NowMs >= _restAt)
                {
                    _restAt = clock.NowMs + DelayMs;
                    List<KeyValuePair<int, int>> wishes = d.RegionWishes();   // region index, seat
                    if (wishes.Any(w => w.Value == Session.HostSeat))
                    {
                        log("host: rest");
                        hub.OnNativeDecision("LeaveInn", "needs-region");
                    }
                    else if (!_pressedEarly)
                    {
                        _pressedEarly = true;
                        hub.OnNativeDecision("LeaveInn", "needs-region");
                        log("host: set out before choosing a region -> " + (d.IsResting(Session.HostSeat) ? "ready" : "not ready"));
                    }
                    else
                    {
                        int theirs = wishes.Where(w => w.Value != Session.HostSeat).Select(w => w.Key).DefaultIfEmpty(0).First();
                        int mine = Mode == "differ" ? (theirs + 1) % 3 : theirs;
                        log("host: clicks region " + mine);
                        hub.OnNativeDecision("Region", mine.ToString(CultureInfo.InvariantCulture));
                    }
                }
                if (d == null || pv == null || pv.Resolved || Mode == "never") { _guestAt = long.MaxValue; return; }
                if (pv.DecisionId != _decision) { _decision = pv.DecisionId; _guestAt = long.MaxValue; }
                bool vote = pv.Kind == PartyKind.Vote;
                bool hostDone = vote ? pv.YourPick != null : pv.YouAreReady;
                SeatPick guest = pv.Picks.FirstOrDefault(p => p.Seat != Session.HostSeat);
                bool guestIn = vote ? guest != null : pv.ReadySeats.Any(s => s != Session.HostSeat);
                if (hostDone || !guestIn) return;                     // the pretend host follows the guest
                if (_guestAt == long.MaxValue) _guestAt = clock.NowMs;
                if (clock.NowMs - _guestAt < DelayMs) return;
                _guestAt = long.MaxValue;

                string moment = d.ActiveMoment;
                if (!vote)
                {
                    if (Mode == "decline" && pv.DeclineAllowed) { log("host: says no"); hub.DeclineAsHost(); return; }
                    string kind = moment == DecisionDirector.Inn ? "LeaveInn" : moment == DecisionDirector.Embark ? "Embark" : moment == DecisionDirector.Retreat ? "Retreat" : null;
                    log("host: ready (" + (kind ?? "panel") + ")");
                    if (kind == null) hub.ReadyAsHost(); else hub.OnNativeDecision(kind, null);
                    return;
                }
                string option = guest.OptionId;
                if (Mode == "differ") option = pv.Options.Select(o => o.Id).FirstOrDefault(id => id != guest.OptionId) ?? option;
                log("host: clicks " + moment + " option " + option);
                switch (moment)
                {
                    case DecisionDirector.Fork: hub.OnNativeDecision("Fork", option); break;
                    case DecisionDirector.Node: hub.OnNativeDecision("NodeOption", option); break;
                    case DecisionDirector.Region: hub.OnNativeDecision("Region", option); break;
                    case DecisionDirector.Confession: hub.OnNativeDecision("Confession", option); break;
                    case DecisionDirector.Lair: hub.OnNativeDecision(option == "yes" ? "DialogYes" : "DialogNo", "lair"); break;
                }
            }
        }
    }
}
