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
    /// Main thread: the pump (queued network events), polling the game, combat details, looks on the Shared Screen,
    /// pointers and the map feed. Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ main thread

        /// <summary>Call once per frame.</summary>
        public void Pump()
        {
            Action a;
            int n = 0;
            while (n++ < MaxEventsPerPump && _queue.TryDequeue(out a))
            {
                try { a(); }
                catch (Exception e) { _log("event error: " + e.GetType().Name + " " + e.Message); }
            }

            long now = _clock.NowMs;
            if (now - _lastTickMs >= TickMs)
            {
                _lastTickMs = now;
                TickPending(now);
                // A seat no connection holds has lost its line, however that came about (let in while its phone was
                // asleep, say): it shows as Away. Votes and ready checks still wait for it
                // until the host acts. (Does nothing for a host at the PC, or a seat already marked.)
                for (int seat = 1; seat <= Session.MaxSeats; seat++)
                {
                    if (!_session.SeatExists(seat)) continue;
                    bool held = false;
                    foreach (var c in _conns.Values) if (c.Seat == seat && !c.Closed) { held = true; break; }
                    if (!held) _session.MarkAway(seat);
                }
                _session.Tick();
            }
            foreach (var c in _conns.Values)
                if (c.Channel != null && !c.HelloOk && !c.Closed && now - c.OpenedMs >= HelloTimeoutMs)
                {
                    _log("conn " + c.Id + " sent no valid hello within " + (HelloTimeoutMs / 1000) + " s; closed");
                    CloseConn(c, 1008, "no hello");
                }
                else if (c.RefusedMs >= 0 && !c.Closed && c.Seat == 0 && now - c.RefusedMs >= RefusedCloseMs)
                {
                    _log("conn " + c.Id + " was refused; closed");
                    CloseConn(c, 1000, "refused");
                }

            // Each part has its own catch: one read of the game that starts failing (after a game update, say) must not
            // stop the parts after it every frame, and must not leave the host's mouse blocked.
            try
            {
                int interval = _tracker.Snapshot.InCombat ? CombatPollMs : IdlePollMs;
                if (_pollRequested || now - _lastPollMs >= interval)
                {
                    _pollRequested = false;
                    _lastPollMs = now;
                    Poll(now);
                }
            }
            catch (Exception e) { Oops("fight read", e, now); }

            if (_director != null)
            {
                try { _director.Update(now); }
                catch (Exception e) { Oops("decision", e, now); }
            }

            if (_party != null)
            {
                try
                {
                    bool inCombat = _tracker.Snapshot.InCombat;
                    bool flipped = inCombat != _wasInCombat;
                    _wasInCombat = inCombat;
                    if (_partyPollRequested || flipped || now - _lastPartyPollMs >= (inCombat ? PartyCombatPollMs : PartyIdlePollMs))
                        ReadParty(now);
                    DriveManagement();
                    ManageRequest q = _session.NextManageRequest(); // one change per frame, strictly in arrival order
                    if (q != null) RunManage(q, now);
                    FlushOutbox();
                }
                catch (Exception e) { Oops("party", e, now); }
            }

            try { ReadDetail(now); } catch (Exception e) { Oops("detail read", e, now); }
            try { AnswerLooks(now); } catch (Exception e) { Oops("look", e, now); }
            bool derived = true;
            try { Derive(); }
            catch (Exception e) { derived = false; Oops("view", e, now); }
            if (_guardSink != null)
            {
                // The block is worked out in Derive: when that failed, nobody knows whose turn it is, so the mouse is let go.
                try { _guardSink(derived && _panel.GuardBlocked, derived ? _panel.GuardReason : null); }
                catch (Exception e) { Oops("input guard", e, now); }
            }
            try
            {
                BroadcastViews();
                FeedMap(now);
                Point(now);
                if (Pc != null) Pc.Update(now);
            }
            catch (Exception e) { Oops("send", e, now); }
            try
            {
                if (Loot != null)
                {
                    Loot.Update(now, Icons);
                    foreach (var c in _conns.Values)
                        if (c.Seat != 0 && !c.Closed && c.HasView && c.LootRev != Loot.Rev) { c.LootRev = Loot.Rev; Send(c, Loot.Json); }
                }
            }
            catch (Exception e) { Oops("loot", e, now); }
            try { PumpScreens(now); } catch (Exception e) { Oops("screens", e, now); }
            try { PumpExtras(now); } catch (Exception e) { Oops("signals", e, now); }     // signals, dibs, wishlist: Hub/Extras.cs
            try { PumpSelling(now); } catch (Exception e) { Oops("selling", e, now); }    // selling from the shared bag: Hub/Selling.cs
            try { PumpDropping(now); } catch (Exception e) { Oops("drop", e, now); }      // "Drop from bag": Hub/Dropping.cs
            try { PumpShare(); } catch (Exception e) { Oops("screen share", e, now); }    // screen share: Hub/ScreenShare.cs
            try
            {
                if (Inn != null)
                {
                    if (Camp != null && Camp.ChoosingHeroes) { Inn.NewRun(); _session.NewExpedition(); }
                    Inn.Update(now, Icons);
                    foreach (var c in _conns.Values)
                        if (c.Seat != 0 && !c.Closed && c.HasView && c.InnRev != Inn.Rev) { c.InnRev = Inn.Rev; Send(c, Inn.Json); }
                }
            }
            catch (Exception e) { Oops("inn", e, now); }
            try
            {
                if (Camp != null)
                {
                    Camp.Update(now, Icons);
                    foreach (var c in _conns.Values)
                        if (c.Seat != 0 && !c.Closed && c.HasView && c.CampRev != Camp.Rev) { c.CampRev = Camp.Rev; Send(c, Camp.Json); }
                    foreach (var kv in Camp.FreshInfos(Icons))
                        foreach (var c in _conns.Values) if (c.Seat == kv.Key && !c.Closed && c.HasView) Send(c, kv.Value);
                    foreach (var kv in Camp.LateNotes())   // purchases that waited for a reward card to close
                        foreach (var c in _conns.Values) if (c.Seat == kv.Key && !c.Closed && c.HasView) Send(c, kv.Value);
                }
            }
            catch (Exception e) { Oops("camp", e, now); }
        }

        /// <summary>How long the same error stays quiet in the log before it is written again, with its count.</summary>
        public const int SameErrorQuietMs = 30000;
        private readonly Dictionary<string, long[]> _oops = new Dictionary<string, long[]>();

        /// <summary>
        /// One line per error, not one per frame: an error that repeats is written once, then every half minute with how
        /// often it came, so a broken read cannot fill the log file at 60 lines a second.
        /// </summary>
        private void Oops(string where, Exception e, long now)
        {
            string line = where + " error: " + e.GetType().Name + " " + e.Message;
            long[] seen;                                        // [0] last written, [1] times since
            if (_oops.TryGetValue(line, out seen))
            {
                seen[1]++;
                if (now - seen[0] < SameErrorQuietMs) return;
                _log(line + " (" + seen[1] + " more times since)");
                seen[0] = now; seen[1] = 0;
                return;
            }
            if (_oops.Count >= 64) _oops.Clear();              // messages that carry changing numbers must not grow this for ever
            _oops[line] = new long[] { now, 0 };
            _log(line);
        }

        /// <summary>How long a character tapped in the turn order stays highlighted on the Shared Screen.</summary>
        public const int InspectMs = 6000;
        private long _inspectUntil; // 0 = the highlight is a target being aimed at
        private bool _hovering; // someone is highlighted on the Shared Screen for a player
        public const int DetailMs = 800;
        private readonly Dictionary<uint, Adapter.CombatDetail.ActorDetail> _details = new Dictionary<uint, Adapter.CombatDetail.ActorDetail>();
        private string _detailSignature = "";
        private ulong _detailRev, _detailFor;
        private long _nextDetail;

        /// <summary>Tokens and damage over time for the views: after every change in the fight, and about once a second.</summary>
        private void ReadDetail(long now)
        {
            if (Detail == null) return;
            if (!_tracker.Snapshot.InCombat)
            {
                if (_details.Count > 0) { _details.Clear(); _detailSignature = ""; _detailRev++; }
                return;
            }
            if (_tracker.Revision == _detailFor && now < _nextDetail) return;
            bool anyone = false;
            foreach (var c in _conns.Values) if (c.Seat != 0 && !c.Closed) anyone = true;
            if (!anyone) return;
            _detailFor = _tracker.Revision;
            _nextDetail = now + DetailMs;
            List<Adapter.CombatDetail.ActorDetail> all;
            if (!Detail.TryReadAll(out all)) return;
            string signature = CombatLook.Signature(all);
            if (signature == _detailSignature) return;
            _detailSignature = signature;
            _details.Clear();
            foreach (var d in all) _details[d.Id] = d;
            _detailRev++;
        }

        /// <summary>A player tapped a skill without using it: send what it does, and mark its targets on the Shared Screen.</summary>
        private void AnswerLooks(long now)
        {
            if (Detail == null) return;
            bool fight = _tracker.Snapshot.InCombat;
            if (_hovering && (!fight || (_inspectUntil != 0 ? now >= _inspectUntil : _session.GetViewFor(Session.HostSeat).HeroAction == null)))
            {
                string ignored;
                _hovering = false;
                Detail.TryHover(0, out ignored); // the order is given, or the look is over: let go
            }
            foreach (var c in _conns.Values)
            {
                if (c.ReadActor == 0) continue;
                Adapter.CombatDetail.ActorDetail stats;
                if (c.Seat != 0 && !c.Closed && fight && Detail.TryReadOne(c.ReadActor, out stats)) Send(c, CombatLook.Unit(stats));
                c.ReadActor = 0;
            }
            foreach (var c in _conns.Values)
            {
                uint whose = c.ReadMoves;
                c.ReadMoves = 0;
                if (whose == 0 || c.Seat == 0 || c.Closed || !fight || !TurnTracker.IsHero(_tracker.Snapshot.FindActor(whose))) continue;
                // On that hero's turn only what can be used right now; otherwise everything they brought.
                List<string> usable = null;
                if (_tracker.Snapshot.CurrentActorId == whose)
                {
                    usable = new List<string>();
                    foreach (SkillSnapshot k in _tracker.Snapshot.Skills) if (k.IsLegal && !k.IsPass) usable.Add(k.SkillId);
                }
                List<Adapter.CombatDetail.MoveEffect> could;
                if (Detail.TryMoveEffects(whose, usable, out could)) Send(c, CombatLook.Moves(whose, usable != null, could, Icons));
            }
            foreach (var c in _conns.Values)
            {
                if (c.LookActor == null) continue;
                uint id = c.LookActor.Value;
                c.LookActor = null;
                if (c.Seat == 0 || c.Closed || !fight) continue;
                string error;
                if (id == 0) { if (_inspectUntil != 0) _inspectUntil = 1; continue; } // let go on the next pass
                Adapter.CombatDetail.ActorDetail d;
                if (!Detail.TryReadOne(id, out d)) continue;
                if (!Detail.TryHover(id, out error)) _log("character highlight not shown: " + error);
                _hovering = true;
                _inspectUntil = now + InspectMs;
                Send(c, CombatLook.Unit(d));
            }
            foreach (var c in _conns.Values)
            {
                string skill = c.Look;
                c.Look = null;
                if (skill == null || c.Seat == 0 || c.Closed || !_tracker.Snapshot.InCombat) continue;
                HeroActionView ha = _session.GetViewFor(c.Seat).HeroAction;
                bool acting = ha != null && ha.State == HeroActionState.Open && ha.YouMayAct && (c.LookHero == 0 || c.LookHero == ha.HeroId);
                List<uint> targets = null;
                // Someone following another player's turn sees the same numbers, but changes nothing on the Shared Screen.
                bool watching = !acting && ha != null && ha.State == HeroActionState.Open && c.LookHero == ha.HeroId && c.LookTarget == 0;
                if (acting || watching) foreach (var o in ha.Options) if (o.SkillId == skill) targets = new List<uint>(o.TargetIds);
                string error;
                if (targets == null || targets.Count == 0)
                {
                    // Greyed out, or not that hero's turn: only say what it does and why it cannot be used. Nothing changes on the Shared Screen.
                    uint whose = c.LookHero != 0 ? c.LookHero : ha == null ? 0u : ha.HeroId;
                    ActorSnapshot who = _tracker.Snapshot.FindActor(whose);
                    Adapter.CombatDetail.SkillPreview still;
                    if (!TurnTracker.IsHero(who) || !Detail.TryPreview(whose, skill, 0, out still)) continue;
                    string verdict = null;
                    if (_tracker.Snapshot.CurrentActorId == whose)
                        foreach (SkillSnapshot k in _tracker.Snapshot.Skills) if (k.SkillId == skill && !k.IsLegal) verdict = k.Validity ?? "";
                    Send(c, CombatLook.Answer(whose, skill, new List<Adapter.CombatDetail.SkillPreview> { still }, CombatLook.Why(verdict, still, CoopView.Rank1(who))));
                    continue;
                }
                if (c.LookTarget != 0)
                {
                    // Second tap: one target. The skill may have been deselected on the PC meanwhile, so mark it again first.
                    if (targets.Contains(c.LookTarget) && Detail.TryHighlight(ha.HeroId, skill, out error) && !Detail.TryHover(c.LookTarget, out error)) _log("target highlight not shown: " + error);
                    _hovering = true;
                    _inspectUntil = 0;
                    continue;
                }
                if (_hovering && acting) { _hovering = false; Detail.TryHover(0, out error); }
                if (acting && !Detail.TryHighlight(ha.HeroId, skill, out error)) _log("skill highlight not shown: " + error);
                var previews = new List<Adapter.CombatDetail.SkillPreview>();
                foreach (uint t in targets)
                {
                    Adapter.CombatDetail.SkillPreview p;
                    if (previews.Count < 8 && Detail.TryPreview(ha.HeroId, skill, t, out p)) previews.Add(p);
                }
                Send(c, CombatLook.Answer(ha.HeroId, skill, previews));
            }
        }

        /// <summary>The skill selected for the acting hero. Once the order is given it stays until the next hero's turn, so watchers see what was used.</summary>
        private void FollowPick()
        {
            if (!_tracker.Snapshot.InCombat) { Pointers.Pick(""); _pickFor = null; return; }
            HeroActionView ha = _session.GetViewFor(Session.HostSeat).HeroAction;
            if (Detail == null || ha == null || ha.State != HeroActionState.Open) return;
            if (_pickFor != _tracker.OpenKey) { _pickFor = _tracker.OpenKey; Pointers.Pick(""); _unpicked = 0; }
            string skill = Detail.Selected(ha.HeroId);
            if (skill == null) return;
            if (skill != "") { _unpicked = 0; Pointers.Pick(skill); }
            else if (++_unpicked >= 2) Pointers.Pick(""); // two looks in a row: the game lets go of it just before using it
        }

        private void Point(long now)
        {
            if (now >= _nextPointer)
            {
                _nextPointer = now + 200;
                bool guests = false;
                foreach (var c in _conns.Values) if (c.Seat > Session.HostSeat && !c.Closed) guests = true;
                string at = guests && HostPointer != null ? HostPointer() : null;
                // Two looks in a row: a mouse only passing over things marks nothing.
                int mover = Pc == null ? Session.HostSeat : Pc.Mover(now);
                if (mover != Session.HostSeat)
                {
                    // A guest is moving the PC's mouse: the ring is theirs.
                    if (at != null && at == _hostAt) { Pointers.Point(mover, at, now); _guestAt = at; }
                }
                else if (at != null && at == _guestAt) { } // where the guest left it
                // Seat 1 is both the PC mouse and Player 1's phone. The mouse marks only when it comes to rest on something
                // new, so a mouse left lying on a hero no longer takes over (or keeps renewing) a tap from Player 1's phone.
                else if (at != null && at == _hostAt && (at != _mouseMark || Pointers.At(Session.HostSeat) == null || Pointers.At(Session.HostSeat) == at)) { Pointers.Point(Session.HostSeat, at, now); _hostMarked = true; _mouseMark = at; _guestAt = null; }
                else if (at == null && _hostMarked)
                {
                    if (Pointers.At(Session.HostSeat) == _mouseMark) Pointers.Point(Session.HostSeat, null, now); // only takes off what the mouse put there
                    _hostMarked = false; _mouseMark = null;
                }
                _hostAt = at;
                PartyView vote = _session.GetViewFor(Session.HostSeat).Party;
                if (guests || HostOnPhone) FollowPick();
                Pointers.Update(now, _tracker.OpenKey + "|" + _tracker.Snapshot.InCombat + "|" + (vote == null ? "" : vote.DecisionId.ToString()));
            }
            string json = null;
            foreach (var c in _conns.Values) TellPc(c);
            foreach (var c in _conns.Values)
                if (c.Seat != 0 && !c.Closed && c.HasView && c.AtRev != Pointers.Rev) { c.AtRev = Pointers.Rev; Send(c, json ?? (json = Pointers.Json())); }
        }

        private bool _mapErrorLogged;

        private void FeedMap(long now)
        {
            if (Map == null) return;
            bool anyone = false;
            foreach (var c in _conns.Values) if (c.Seat != 0 && !c.Closed) anyone = true;
            if (!anyone) return;
            try
            {
                JourneySnapshot s = _director == null ? null : _director.Snapshot;
                Map.Update(now, _tracker.Snapshot.InCombat, s == null ? 0 : s.ChangeTick, s == null ? null : s.Fork, Icons);
            }
            catch (Exception e)
            {
                if (!_mapErrorLogged) _log("map error (logged once): " + e.GetType().Name + " " + e.Message);
                _mapErrorLogged = true;
            }
            foreach (var c in _conns.Values)
            {
                if (c.Seat == 0 || c.Closed || !c.HasView) continue;
                if (Map.MapJson != null && c.MapRev != Map.MapRev) { c.MapRev = Map.MapRev; Send(c, Map.MapJson); }
                if (Map.PosJson != null && c.MapRev != 0 && c.PosRev != Map.PosRev) { c.PosRev = Map.PosRev; Send(c, Map.PosJson); }
            }
        }

        private void Poll(long now)
        {
            CombatSnapshot snap;
            string error;
            bool ok;
            try { ok = _game.TryReadSnapshot(out snap, out error); }
            catch (Exception e) { ok = false; snap = null; error = e.GetType().Name + " " + e.Message; }
            if (!ok || snap == null)
            {
                // Keep the previous picture; a single failed read must not close anyone's turn.
                if (error != _snapshotErrorLogged)
                {
                    _snapshotErrorLogged = error;
                    _log("could not read the fight: " + error);
                }
                snap = _tracker.Snapshot;
            }
            _tracker.Apply(snap, now);
        }
    }
}
