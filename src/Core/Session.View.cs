using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    public sealed partial class Session
    {
        /// <summary>Everything this seat should see right now. A fresh snapshot each call; no serialization here.</summary>
        public SessionView GetViewFor(int seat)
        {
            bool seated = GetSeat(seat) != null;
            bool host = seated && seat == HostSeat;
            var v = new SessionView { Version = Version, YourSeat = seated ? seat : 0, IsHost = host, SpendingMode = SpendingMode };

            for (int i = 1; i <= MaxSeats; i++)
            {
                var s = _seats[i];
                if (s != null) v.Seats.Add(new SeatView { Seat = i, Name = s.Name, State = s.State, IsHost = i == HostSeat, Takeover = s.Takeover, Slow = s.Slow });
            }

            foreach (var kv in _owners)
                v.Ownership.Add(new OwnershipView { HeroId = kv.Key, Seat = kv.Value, Yours = seated && kv.Value == seat, YouMayAct = CanAct(seat, kv.Key) });

            foreach (var kv in _moves) v.HeroMoves.Add(new HeroMoveView { HeroId = kv.Key, Seat = kv.Value.Seat, ByHost = kv.Value.ByHost });
            foreach (var kv in _before) if (OwnerOf(kv.Key) != kv.Value && GetSeat(kv.Value) != null) v.HeroesBefore.Add(new HeroMoveView { HeroId = kv.Key, Seat = kv.Value });
            foreach (var a in _asks) v.HeroAsks.Add(new HeroAskView { Id = a.Id, HeroId = a.HeroId, FromSeat = a.From, YouAnswer = seated && MayAnswer(seat, a) });

            if (_hero != null)
            {
                var h = new HeroActionView
                {
                    DecisionId = _hero.Id, OpenedAtVersion = _hero.OpenedAt, HeroId = _hero.HeroId, OwnerSeat = OwnerOf(_hero.HeroId),
                    State = _hero.InFlight ? HeroActionState.InFlight : HeroActionState.Open,
                    YouMayAct = !_hero.InFlight && CanAct(seat, _hero.HeroId), CanPass = _hero.CanPass
                };
                foreach (var o in _hero.Options) h.Options.Add(new HeroOption { SkillId = o.SkillId, TargetIds = new List<uint>(o.TargetIds) });
                v.HeroAction = h;
            }

            if (_party != null) v.Party = PartyViewFor(_party, seat, seated);

            v.Purse = new PurseView
            {
                Open = _purseOpen, Context = _purseContext, InFlight = _purseInFlight,
                YouMayBuy = seated && _purseOpen && (host || SpendingMode == SpendingMode.Shared),
                Queued = new List<PurseRequest>(_purseQueue)
            };
            v.Manage = new ManageView
            {
                Open = ManagementOpen, Version = ManageVersion, Why = ManagementOpen ? null : _manageWhy, QueuedCount = _manageQueue.Count,
                InFlight = _manageInFlight == null ? null
                    : new ManageInFlightView { Seat = _manageInFlight.Seat, HeroId = _manageInFlight.HeroId, Verb = _manageInFlight.Verb }
            };
            foreach (var kv in _owners) if (CanAct(seat, kv.Key)) v.Manage.YouMayManage.Add(kv.Key);
            if (host) v.Suggestions.AddRange(_suggestions);
            v.Notices.AddRange(_notices);
            return v;
        }

        private PartyView PartyViewFor(PartyDecision p, int seat, bool seated)
        {
            bool resolved = p.Result != null;
            var pv = new PartyView
            {
                DecisionId = p.Id, OpenedAtVersion = p.OpenedAt, Kind = p.Kind, Title = p.Title,
                Resolved = resolved, YouMayAct = seated && !resolved, Result = p.Result,
                MustBeUnanimousNoDice = p.Kind == PartyKind.BothConfirm, DeclineAllowed = p.DeclineCancels,
                YouAreReady = p.Ready.Contains(seat)
            };
            if (!resolved) pv.WaitingOnSeats = WaitingOn(p);
            foreach (var o in p.Options) pv.Options.Add(new VoteOption(o.Id, o.Label));
            pv.PickedSeats.AddRange(p.Picks.Keys);
            if (resolved || _opt.LivePicks)
                foreach (var kv in p.Picks) pv.Picks.Add(new SeatPick { Seat = kv.Key, OptionId = kv.Value });
            pv.ReadySeats.AddRange(p.Ready);
            string mine;
            if (seated && p.Picks.TryGetValue(seat, out mine)) pv.YourPick = mine;
            return pv;
        }
    }
}
