using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    // Signals: a player points out a target or a skill to a partner, or sends a quick reaction.
    // Informational only: a signal never acts, never blocks, and does not move Version (it is delivered as its own message).
    public sealed partial class Session
    {
        /// <summary>The fixed reactions, by id. The page shows its own words or icons for each.</summary>
        public static readonly string[] Reactions = { "nice", "careful", "wait", "go", "help", "thanks" };
        /// <summary>A seat may send this many signals per <see cref="SignalWindowMs"/>; more are refused (Busy).</summary>
        public const int SignalBurst = 3;
        public const int SignalWindowMs = 5000;
        /// <summary>Signals kept for delivery; older ones are gone.</summary>
        public const int MaxSignals = 16;

        private readonly List<Signal> _signals = new List<Signal>();
        private readonly Dictionary<int, Queue<long>> _signalTimes = new Dictionary<int, Queue<long>>();
        private int _lastSignalId;

        /// <summary>Id of the newest signal (0 = none yet).</summary>
        public int LastSignalId { get { return _lastSignalId; } }

        /// <summary>
        /// A seat sends a signal. Ok carries the stored signal in <paramref name="sent"/>; refusals: NotYours (not
        /// seated), InvalidOption (bad shape, unknown reaction, unknown or own seat as addressee), Busy (rate limit).
        /// </summary>
        public ActionResult SendSignal(SignalRequest r, out Signal sent)
        {
            sent = null;
            if (r == null) return Fail(ResultCode.BadRequest, "Malformed request.");
            var s = GetSeat(r.Seat);
            if (s == null) return Fail(ResultCode.NotYours, "You are not seated.");
            if (r.ToSeat != 0 && (r.ToSeat == r.Seat || GetSeat(r.ToSeat) == null)) return Fail(ResultCode.InvalidOption, "That player is not here.");
            switch (r.Kind)
            {
                case SignalKind.Target:
                    if (!r.TargetId.HasValue) return Fail(ResultCode.InvalidOption, "Pick a target first.");
                    break;
                case SignalKind.Skill:
                    if (r.HeroId == 0 || !ShortText(r.SkillId, false)) return Fail(ResultCode.InvalidOption, "Pick a hero and a skill first.");
                    break;
                case SignalKind.React:
                    if (System.Array.IndexOf(Reactions, r.Reaction) < 0) return Fail(ResultCode.InvalidOption, "Unknown reaction.");
                    break;
                default: return Fail(ResultCode.BadRequest, "Malformed request.");
            }

            long now = _clock.NowMs;
            Queue<long> times;
            if (!_signalTimes.TryGetValue(r.Seat, out times)) _signalTimes[r.Seat] = times = new Queue<long>();
            while (times.Count > 0 && now - times.Peek() >= SignalWindowMs) times.Dequeue();
            if (times.Count >= SignalBurst) return Fail(ResultCode.Busy, "Easy there: wait a moment before the next one.");
            times.Enqueue(now);
            MarkPresent(s, true);

            bool react = r.Kind == SignalKind.React;
            sent = new Signal
            {
                Id = ++_lastSignalId, FromSeat = r.Seat, ToSeat = r.ToSeat, Kind = r.Kind, AtMs = now,
                HeroId = react ? 0 : r.HeroId,
                SkillId = r.Kind == SignalKind.Skill ? r.SkillId : null,
                TargetId = react ? null : r.TargetId,
                Reaction = react ? r.Reaction : null
            };
            _signals.Add(sent);
            if (_signals.Count > MaxSignals) _signals.RemoveAt(0);
            return Okay("Sent.");
        }

        /// <summary>Signals newer than <paramref name="afterId"/>, oldest first (at most the last <see cref="MaxSignals"/>).</summary>
        public List<Signal> SignalsAfter(int afterId)
        {
            return _signals.FindAll(x => x.Id > afterId);
        }

        /// <summary>FreeSeat: the seat's rate limit and its signals (sent by or meant for it) are forgotten.</summary>
        private void ForgetSignals(int seat)
        {
            _signalTimes.Remove(seat);
            _signals.RemoveAll(x => x.FromSeat == seat || x.ToSeat == seat);
        }
    }
}
