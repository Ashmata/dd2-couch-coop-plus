using System.Collections.Generic;
using System.Globalization;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The player screen on the phones: pass your own hero on, ask for someone else's, say yes or no. The rules are the
    /// core's (Session.Heroes.cs): the host moves any hero at once and answers for a player who is away.
    ///
    /// Messages: <c>{type:"hero", verb:"move", hero, seat}</c>, <c>{verb:"ask", hero}</c>, <c>{verb:"answer", id, yes}</c>,
    /// <c>{verb:"withdraw", id}</c>. Answer to the asking phone: <c>{type:"heronote", ok, text}</c>. The change itself arrives with the next view.
    /// </summary>
    public sealed partial class CoopHub
    {
        private void HeroMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0) return;
            string verb, yes;
            uint hero, id, raw;
            m.TryGetValue("verb", out verb);
            ActionResult r;
            if (verb == "move" && TryId(m, "hero", out hero) && TryId(m, "seat", out raw) && raw <= Session.MaxSeats) r = _session.MoveHero(c.Seat, hero, (int)raw);
            else if (verb == "ask" && TryId(m, "hero", out hero)) r = _session.AskForHero(c.Seat, hero);
            else if (verb == "answer" && TryId(m, "id", out id) && id <= int.MaxValue && m.TryGetValue("yes", out yes)) r = _session.AnswerAsk(c.Seat, (int)id, yes == "true");
            else if (verb == "withdraw" && TryId(m, "id", out id) && id <= int.MaxValue) r = _session.WithdrawAsk(c.Seat, (int)id);
            else return;
            _log("seat " + c.Seat + " hero " + verb + ": " + (r.Ok ? "ok, " : "refused: ") + r.Message);
            Send(c, new JsonOut().Obj().Str("type", "heronote").Bool("ok", r.Ok).Str("text", r.Message).EndObj().ToString());
        }

        /// <summary>For the core's notices. Null while the hero is on no list yet.</summary>
        private string NameOfHero(uint id)
        {
            foreach (PartyHero h in _tracker.Party) if (h.Id == id) return h.Name;
            if (_partySnap != null) foreach (HeroSheet h in _partySnap.Heroes) if (h != null && h.Id == id) return CoopView.HeroName(h);
            return null;
        }
    }
}
