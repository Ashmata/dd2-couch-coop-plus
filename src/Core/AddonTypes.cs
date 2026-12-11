using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    // Types for the table extras (Session.Signals.cs and its neighbours). None of them ever acts in the game by itself.

    public enum SignalKind
    {
        /// <summary>"Hit this one": a target, optionally for one hero.</summary>
        Target,
        /// <summary>"Use this skill": a hero and a skill, optionally on a target.</summary>
        Skill,
        /// <summary>One of <see cref="Session.Reactions"/>.</summary>
        React
    }

    public sealed class SignalRequest
    {
        public int Seat;
        /// <summary>0 = everyone else; otherwise the seat it is meant for (all other phones still see it).</summary>
        public int ToSeat;
        public SignalKind Kind;
        public uint HeroId;
        public string SkillId;
        public uint? TargetId;
        public string Reaction;
    }

    public sealed class Signal
    {
        /// <summary>Goes up by one for every signal sent, so a caller can deliver "everything after id N".</summary>
        public int Id;
        public int FromSeat;
        public int ToSeat;
        public SignalKind Kind;
        public uint HeroId;        // 0 = none
        public string SkillId;     // null = none
        public uint? TargetId;
        public string Reaction;    // React only
        public long AtMs;
    }

    public sealed class DibsView
    {
        public string ItemKey;
        /// <summary>Seats that called it, first caller first. Informational only: nothing is blocked.</summary>
        public List<int> Seats = new List<int>();
    }

    public sealed class WishlistView
    {
        public int Seat;
        /// <summary>Trinket ids, in the order they were added.</summary>
        public List<string> Items = new List<string>();
        /// <summary>Display names given with them (same order; null = none given).</summary>
        public List<string> Labels = new List<string>();
    }
}
