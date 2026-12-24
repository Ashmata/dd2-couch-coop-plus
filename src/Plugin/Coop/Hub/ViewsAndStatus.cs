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
    /// Views for each seat, the native-screen guard decision, status and the host panel model.
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ views

        private void SendView(Conn c)
        {
            ulong stamp = Stamp;
            Send(c, BuildView(c.Seat, stamp));
            c.SentStamp = stamp;
            c.HasView = true;
        }

        /// <summary>Builds one seat's view and keeps it under <see cref="MaxViewBytes"/> by emptying descriptions if it must.</summary>
        private string BuildView(int seat, ulong stamp)
        {
            int level = _trimLevel;
            string json = CoopView.Build(_session, _tracker, seat, stamp, Icons, _partySnap, level, _director, _details);
            while (level < CoopView.TrimBag && Encoding.UTF8.GetByteCount(json) > MaxViewBytes)
                json = CoopView.Build(_session, _tracker, seat, stamp, Icons, _partySnap, ++level, _director, _details);
            if (level > _trimLevel)
            {
                _trimLevel = level; // stays until the sheets or the bag change
                if (!_trimLogged)
                {
                    _trimLogged = true;
                    _log("view was over " + MaxViewBytes + " bytes; descriptions of " +
                         (level >= CoopView.TrimBag ? "spare skills and bag items" : "spare skills") + " left out (logged once)");
                }
            }
            return json;
        }

        private void BroadcastViews()
        {
            ulong stamp = Stamp;
            string[] perSeat = null;
            foreach (var c in _conns.Values)
            {
                if (c.Seat == 0 || c.Closed || (c.HasView && c.SentStamp == stamp)) continue;
                if (perSeat == null) perSeat = new string[Session.MaxSeats + 1];
                string json = perSeat[c.Seat] ?? (perSeat[c.Seat] = BuildView(c.Seat, stamp));
                Send(c, json);
                c.SentStamp = stamp;
                c.HasView = true;
            }
        }

        // ------------------------------------------------------------ guard, status, panel

        /// <summary>Who is away and holds the others up, wherever the party is.</summary>
        private string AwayLine(bool corner)
        {
            string line = _director == null ? null : _director.AwayHoldLine(corner);
            if (line == null && Inn != null) line = Inn.AwayLine(corner);
            if (line == null && Screens != null) line = Screens.AwayLine(corner);
            return line == null && Camp != null ? Camp.AwayLine(corner) : line;
        }

        /// <summary>Recomputes the guard decision and the panel model, only when something changed.</summary>
        private void Derive()
        {
            ulong stamp = Stamp;
            int clicker = Clicker;
            int corner = (HostOnPhone ? 1 : 0) | (Inn != null && Inn.CheckoutStuck ? 2 : 0) | (Screens != null && Screens.AwayLine(true) != null ? 4 : 0); // what the corner shows depends on these too
            if (corner == _derivedCorner && stamp == _derivedStamp && _guardEnabled == _derivedGuardEnabled && clicker == _derivedClicker && _viewerRev == _derivedViewerRev) return;
            _derivedViewerRev = _viewerRev;
            _derivedClicker = clicker;
            _derivedStamp = stamp;
            _derivedCorner = corner;
            _derivedGuardEnabled = _guardEnabled;

            var p = new PanelModel { GuardEnabled = _guardEnabled };
            CombatSnapshot snap = _tracker.Snapshot;
            SessionView sv = _session.GetViewFor(Session.HostSeat);

            foreach (var j in _session.PendingJoins()) p.Pending.Add(new PanelPending { Id = j.PendingId, Name = PendingName(j) });
            foreach (var x in _viewers.Values) if (!x.Approved) p.Pending.Add(new PanelPending { Id = x.Id, Name = x.Name, Watch = true });
            foreach (var s in sv.Seats)
                p.Seats.Add(new PanelSeat { Seat = s.Seat, Name = s.Name, Connected = s.State == SeatState.Connected, Takeover = s.Takeover, IsHost = s.IsHost });
            PartySnapshot ps = _partySnap;
            if (ps != null && ps.Heroes.Count > 0)
            {
                // The sheets know the party before the first fight, and what each hero carries.
                foreach (HeroSheet h in ps.Heroes)
                {
                    if (h == null) continue;
                    int o = _session.OwnerOf(h.Id);
                    var names = new List<string>();
                    foreach (ItemLine t in h.Trinkets) if (t != null) names.Add(TextClean.Plain(t.Name, t.Id));
                    if (h.CombatItem != null) names.Add(TextClean.Plain(h.CombatItem.Name, h.CombatItem.Id));
                    int equipped = 0;
                    foreach (SheetSkill k in h.Skills) if (k != null && k.Equipped) equipped++;
                    p.Party.Add(new PanelHero
                    {
                        Id = h.Id, Name = CoopView.HeroName(h), Cls = TextClean.Plain(h.ClassName), OwnerSeat = o, OwnerName = _session.NameOf(o),
                        Detail = equipped + "/" + h.SkillSlots + " skills" + (names.Count == 0 ? "" : " · " + string.Join(", ", names))
                    });
                }
            }
            else
            {
                foreach (var h in _tracker.Party)
                {
                    int o = _session.OwnerOf(h.Id);
                    p.Party.Add(new PanelHero { Id = h.Id, Name = h.Name, Cls = h.Cls, OwnerSeat = o, OwnerName = _session.NameOf(o) });
                }
            }
            if (_party != null)
                p.ManageLine = sv.Manage != null && sv.Manage.Open ? "Management: open"
                    : "Management: closed (" + (sv.Manage == null || string.IsNullOrEmpty(sv.Manage.Why) ? CoopView.ManageClosedDefault : sv.Manage.Why) + ")";

            p.InCombat = snap.InCombat;
            ActorSnapshot actor = snap.InCombat ? snap.FindActor(snap.CurrentActorId) : null;
            bool hero = TurnTracker.IsHero(actor);
            if (!snap.InCombat) p.Status = "Not in a fight.";
            else if (actor == null) p.Status = "Fight: between turns.";
            else if (!hero) p.Status = "Enemy turn: " + CoopView.EnemyName(actor);
            else
            {
                int owner = _session.OwnerOf(actor.Id);
                string ownerName = _session.NameOf(owner), heroName = CoopView.HeroName(actor);
                bool takeover = owner != Session.HostSeat && _session.IsTakenOver(owner);
                bool away = owner != Session.HostSeat && _session.StateOf(owner) == SeatState.Away;
                bool choosing = snap.IsSelectState && snap.CurrentActorIsPlayerControlled;

                if (!choosing) p.Status = heroName + " is acting (" + ownerName + ").";
                else if (_tracker.InFlight) p.Status = heroName + ": order sent, waiting for the game.";
                else if (takeover) p.Status = heroName + "'s turn: you play for " + ownerName + ".";
                else p.Status = heroName + "'s turn: " + ownerName + " may act" + (away ? " (away)." : ".");

                p.Banner = away && !takeover
                    ? "Waiting for " + ownerName + " (away): press F8 to play for them"
                    : ownerName + "'s turn: " + heroName;

                // A guest on the PC's mouse gives orders to their own heroes only.
                if (choosing && (clicker != Session.HostSeat ? clicker != owner : _guardEnabled && owner != Session.HostSeat && !takeover))
                {
                    p.GuardBlocked = true;
                    p.GuardReason = ownerName + " is choosing for " + heroName;
                }
            }
            // A group decision outranks the turn line: it is what the table is waiting on.
            string deciding = _director == null ? null : _director.BannerLine();
            if (deciding == null && Inn != null) deciding = Inn.Waiting;
            if (deciding == null && _director != null) deciding = _director.RestLine;
            if (deciding == null && Camp != null) deciding = Camp.Waiting;
            if (deciding != null) p.Banner = deciding;
            // An away player holds a vote until the host acts: F8 says who, and what to press.
            string held = AwayLine(false);
            if (held != null) p.Status = held;
            p.Corner = snap.InCombat || !HostOnPhone ? p.Banner
                : _director != null && _director.HostNote != null ? _director.HostNote
                : Inn != null && Inn.CheckoutStuck ? Inn.Waiting
                : AwayLine(true);
            // Group-vote controls the guard could not hook after a game update: the host must know votes are not asked there.
            string gaps = null;
            try { gaps = VoteGaps == null ? null : VoteGaps(); } catch { }
            if (!string.IsNullOrEmpty(gaps)) p.Status = string.IsNullOrEmpty(p.Status) ? gaps : p.Status + " " + gaps;
            _panel = p;
        }
    }
}
