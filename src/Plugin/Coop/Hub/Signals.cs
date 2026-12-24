using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Signals (pings): "hit this one", "use this skill", or a quick reaction from the fixed set
    /// (<see cref="Session.Reactions"/>). The core checks and rate-limits them per seat; the hub delivers each one once
    /// to every other seat's phones as a <c>signal</c> message with a ready-made sentence, and keeps the newest as
    /// <see cref="SignalLine"/> for a few seconds for the Shared Screen. Nothing here acts in the game.
    /// Protocol: docs/protocol-addons.md.
    /// </summary>
    public sealed partial class CoopHub
    {
        /// <summary>How long <see cref="SignalLine"/> keeps the newest signal.</summary>
        public const int SignalLineMs = 3000;

        private int _signalSentId;
        private string _signalLine;
        private long _signalLineUntil;

        /// <summary>
        /// The newest signal as one line ("Quinn: Careful!") for <see cref="SignalLineMs"/>, else null. For the
        /// Shared Screen's corner, when the sender has no hero to put a bubble over (docs/protocol-addons.md, "Shared Screen").
        /// </summary>
        public string SignalLine { get { return _signalLine != null && _clock.NowMs < _signalLineUntil ? _signalLine : null; } }

        private sealed class Said { public Speech What; public long Until; }
        private readonly SortedDictionary<int, Said> _said = new SortedDictionary<int, Said>();

        /// <summary>Each player's newest signal while it is fresh, for the speech bubbles (Panel/PingBubbles.cs).</summary>
        public List<Speech> Speeches()
        {
            var list = new List<Speech>();
            foreach (var s in _said.Values) if (_clock.NowMs < s.Until) list.Add(s.What);
            return list;
        }

        /// <summary>The hero who speaks for a player: the one whose turn it is if it is theirs, else their frontmost living one. 0 = none.</summary>
        private uint Speaker(int seat)
        {
            CombatSnapshot snap = _tracker.Snapshot;
            if (!snap.InCombat)
            {
                foreach (PartyHero h in _tracker.Party) if (h.Alive && _session.OwnerOf(h.Id) == seat) return h.Id;
                return 0;
            }
            ActorSnapshot best = null;
            foreach (ActorSnapshot a in snap.Actors)
            {
                if (!TurnTracker.IsHero(a) || !a.Alive || _session.OwnerOf(a.Id) != seat) continue;
                if (a.Id == snap.CurrentActorId) return a.Id;
                if (best == null || a.Rank < best.Rank) best = a;
            }
            return best == null ? 0 : best.Id;
        }

        /// <summary>The signal as its sender would say it: "Careful!", "Vann, hit Cultist!", "Vann, use Slice on Cultist!".</summary>
        private string SpokenText(Signal s)
        {
            if (s.Kind == SignalKind.React) return ReactionWords(s.Reaction);
            string to = s.HeroId == 0 ? null : ActorName(s.HeroId), target = s.TargetId.HasValue ? ActorName(s.TargetId.Value) : null;
            if (s.Kind == SignalKind.Target) return (to == null ? "Hit " : to + ", hit ") + target + "!";
            return (to == null ? "Use " : to + ", use ") + SkillWords(s) + (target == null ? "" : " on " + target) + "!";
        }

        private string SkillWords(Signal s)
        {
            SkillMeta meta = _tracker.MetaOf(s.SkillId);
            return meta == null || string.IsNullOrEmpty(meta.Name) ? s.SkillId : TextClean.Plain(meta.Name, s.SkillId);
        }

        /// <summary><c>{type:"signal", kind, to?, hero?, skill?, target?, react?}</c> from a phone. Answer: <c>addonnote</c>.</summary>
        private void SignalMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0) return;
            string kind, skill, react;
            m.TryGetValue("kind", out kind);
            m.TryGetValue("skill", out skill);
            m.TryGetValue("react", out react);
            uint to, hero, target;
            var req = new SignalRequest { Seat = c.Seat, SkillId = skill, Reaction = react };
            if (TryId(m, "to", out to)) req.ToSeat = to > Session.MaxSeats ? -1 : (int)to; // -1: refused as "not here"
            if (TryId(m, "hero", out hero)) req.HeroId = hero;
            if (TryId(m, "target", out target)) req.TargetId = target;
            switch (kind)
            {
                case "target": req.Kind = SignalKind.Target; break;
                case "skill": req.Kind = SignalKind.Skill; break;
                case "react": req.Kind = SignalKind.React; break;
                default: AddonNote(c, "signal", false, "Malformed request."); return;
            }
            Signal sent;
            ActionResult r = _session.SendSignal(req, out sent);
            AddonNote(c, "signal", r.Ok, r.Message);
            if (r.Ok) DeliverSignals();
        }

        /// <summary>Sends every signal not sent yet to the phones of every seat but the sender's. Called on receipt and every pump.</summary>
        private void DeliverSignals()
        {
            if (_session.LastSignalId == _signalSentId) return;
            foreach (Signal s in _session.SignalsAfter(_signalSentId))
            {
                _signalSentId = s.Id;
                string text = SignalText(s);
                _signalLine = text;
                _signalLineUntil = _clock.NowMs + SignalLineMs;
                _said[s.FromSeat] = new Said { What = new Speech { Seat = s.FromSeat, Hero = Speaker(s.FromSeat), Words = SpokenText(s) }, Until = _signalLineUntil };
                string json = SignalJson(s, text, -1);
                foreach (var c in _conns.Values)
                    if (c.Seat != 0 && c.Seat != s.FromSeat && !c.Closed && c.HasView)
                    {
                        Send(c, json);
                        if (!string.IsNullOrEmpty(c.Token)) _signalSeen[c.Token] = s.Id;
                    }
            }
            _signalSentId = _session.LastSignalId;
        }

        /// <param name="agoMs">Negative for a signal sent as it happens; else how old a missed one is.</param>
        private string SignalJson(Signal s, string text, long agoMs)
        {
            var j = new JsonOut().Obj().Str("type", "signal").Num("id", s.Id).Num("from", s.FromSeat).Str("fromName", _session.NameOf(s.FromSeat))
                .Num("to", s.ToSeat).Str("kind", s.Kind == SignalKind.Target ? "target" : s.Kind == SignalKind.Skill ? "skill" : "react");
            if (s.HeroId != 0) j.Num("hero", s.HeroId);
            if (s.SkillId != null) j.Str("skill", s.SkillId);
            if (s.TargetId.HasValue) j.Num("target", s.TargetId.Value);
            if (s.Reaction != null) j.Str("react", s.Reaction);
            if (agoMs >= 0) j.Bool("missed", true).Num("ago", (int)(agoMs / 1000));
            return j.Str("text", text).EndObj().ToString();
        }

        /// <summary>How far back a phone that comes back gets the signals it missed.</summary>
        public const int MissedSignalMs = 30000;

        /// <summary>Per seat token: the newest signal id the hub delivered to a phone with that token.</summary>
        private readonly Dictionary<string, int> _signalSeen = new Dictionary<string, int>();

        /// <summary>
        /// Called once a connection is seated and has its view. A device the hub has seated before gets, once, the
        /// signals of the last <see cref="MissedSignalMs"/> that were meant for it and never delivered to it; a device
        /// seated for the first time starts from now. <paramref name="pageSaw"/> is the newest id the page says it
        /// showed (hello "signalSeen"; -1 = not sent): it wins, because a line that died silently swallowed what the
        /// hub sent into it.
        /// </summary>
        private void ReplayMissedSignals(Conn c, int pageSaw)
        {
            if (string.IsNullOrEmpty(c.Token) || c.Seat == 0) return;
            int from, upTo = _signalSentId;
            if (!_signalSeen.TryGetValue(c.Token, out from))
            {
                _signalSeen[c.Token] = upTo;
                return;
            }
            if (pageSaw >= 0 && pageSaw <= upTo) from = pageSaw;
            long now = _clock.NowMs;
            foreach (Signal s in _session.SignalsAfter(from))
            {
                if (s.Id > upTo) break; // not delivered to anyone yet: DeliverSignals sends it as new
                if (s.FromSeat == c.Seat || now - s.AtMs > MissedSignalMs) continue;
                Send(c, SignalJson(s, SignalText(s), now - s.AtMs));
            }
            _signalSeen[c.Token] = upTo;
        }

        /// <summary>"Quinn: Careful!", "Quinn: hit Cultist", "Quinn suggests Vann uses Slice on Cultist".</summary>
        private string SignalText(Signal s)
        {
            string who = _session.NameOf(s.FromSeat);
            if (s.Kind == SignalKind.React) return who + ": " + ReactionWords(s.Reaction);
            string target = s.TargetId.HasValue ? ActorName(s.TargetId.Value) : null;
            if (s.Kind == SignalKind.Target)
                return who + ": " + (s.HeroId != 0 ? ActorName(s.HeroId) + ", hit " : "hit ") + target;
            return who + " suggests " + ActorName(s.HeroId) + " uses " + SkillWords(s) + (target == null ? "" : " on " + target);
        }

        public static string ReactionWords(string id)
        {
            switch (id)
            {
                case "nice": return "Nice!";
                case "careful": return "Careful!";
                case "wait": return "Wait!";
                case "go": return "Go!";
                case "help": return "Help!";
                case "thanks": return "Thanks!";
                default: return id;
            }
        }

        /// <summary>A hero's or enemy's name from the latest fight or party read; "#id" if neither knows it.</summary>
        private string ActorName(uint id)
        {
            ActorSnapshot a = _tracker.Snapshot.FindActor(id);
            if (a != null) return a.Team == 0 ? CoopView.HeroName(a) : CoopView.EnemyName(a);
            HeroSheet h = _partySnap == null ? null : _partySnap.FindHero(id);
            return h != null ? CoopView.HeroName(h) : "#" + id;
        }

        /// <summary>Answer to the asking connection only: <c>{type:"addonnote", about, ok, text}</c>.</summary>
        private void AddonNote(Conn c, string about, bool ok, string text)
        {
            Send(c, new JsonOut().Obj().Str("type", "addonnote").Str("about", about).Bool("ok", ok).Str("text", text ?? "").EndObj().ToString());
        }
    }
}
