using System;
using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core.Tests
{
    /// <summary>Scripted dice. Throws if the core rolls more often than the script expects.</summary>
    public sealed class FakeRandom : IRandom
    {
        private readonly Queue<int> _rolls = new Queue<int>();
        private byte _next = 1;
        public int RollCount;
        public int DefaultRoll; // used when the script is empty; 0 = throw

        public FakeRandom Script(params int[] rolls) { foreach (int r in rolls) _rolls.Enqueue(r); return this; }
        public int Remaining { get { return _rolls.Count; } }

        public int Roll(int sides)
        {
            RollCount++;
            if (_rolls.Count > 0) return _rolls.Dequeue();
            if (DefaultRoll > 0) return DefaultRoll;
            throw new InvalidOperationException("Unexpected dice roll.");
        }

        public void NextBytes(byte[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = _next;
            _next++;
        }
    }

    public sealed class FakeClock : IClock
    {
        public long NowMs { get; set; }
    }

    /// <summary>Host "Ash" in seat 1, guest "Quinn" in seat 2, heroes 10/11 host, 20/21 guest.</summary>
    public sealed class Table
    {
        public readonly FakeRandom Random = new FakeRandom();
        public readonly FakeClock Clock = new FakeClock();
        public readonly Session S;
        public string GuestToken;
        private int _n;

        public Table(SessionOptions options = null, bool withGuest = true)
        {
            S = new Session(Random, Clock, options);
            S.CreateHostSeat("Ash");
            if (!withGuest) return;
            GuestToken = Join("Quinn");
            S.AssignHero(1, 10, 1);
            S.AssignHero(1, 11, 1);
            S.AssignHero(1, 20, 2);
            S.AssignHero(1, 21, 2);
        }

        public string Join(string name)
        {
            var j = S.RequestJoin(S.SessionToken, name);
            return S.ApproveSeat(1, j.PendingId).Token;
        }

        public string NewId() { return "a" + (++_n); }

        public ActionRequest Req(int seat, ActionKind kind, string actionId = null)
        {
            return new ActionRequest { Seat = seat, Kind = kind, ActionId = actionId ?? NewId(), BasedOnVersion = S.Version };
        }

        public ActionResult Skill(int seat, uint hero, string skill, uint? target, string actionId = null, ulong? version = null)
        {
            var r = Req(seat, ActionKind.HeroSkill, actionId);
            r.HeroId = hero; r.SkillId = skill; r.TargetId = target;
            if (version.HasValue) r.BasedOnVersion = version.Value;
            return S.Submit(r);
        }

        public ActionResult Pick(int seat, string option)
        {
            var r = Req(seat, ActionKind.VotePick);
            r.OptionId = option;
            return S.Submit(r);
        }

        public ActionResult Buy(int seat, string item, int cost = 10)
        {
            var r = Req(seat, ActionKind.PurseRequest);
            r.PurseKind = "buy"; r.ItemKey = item; r.Cost = cost; r.Currency = "relics";
            return S.Submit(r);
        }

        public ActionRequest ManageReq(int seat, uint hero, ManageVerb verb, string actionId = null)
        {
            var r = Req(seat, ActionKind.HeroManage, actionId);
            r.HeroId = hero; r.ManageVerb = verb;
            if (verb == ManageVerb.EquipItem) r.ItemKey = "3:trinket_stone";
            else if (verb == ManageVerb.UnequipItem) { r.SlotKind = "trinket"; r.Slot = 0; }
            else r.SkillId = "wicked_slice";
            return r;
        }

        public ActionResult Manage(int seat, uint hero, ManageVerb verb = ManageVerb.EquipSkill, string actionId = null)
        {
            return S.Submit(ManageReq(seat, hero, verb, actionId));
        }

        public static HeroOption[] Options()
        {
            return new[] { new HeroOption("smite", 100, 101), new HeroOption("guard") };
        }

        public static VoteOption[] Roads()
        {
            return new[] { new VoteOption("left", "Left road"), new VoteOption("right", "Right road") };
        }
    }
}
