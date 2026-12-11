using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The host's phone can do the two seat jobs of the F8 panel's "Who's Here" list:
    /// "Play for Them" / "Give Back" (the core's takeover) and "Remove a player".
    /// Same hub calls as the panel, <see cref="SetTakeover"/> and <see cref="KickSeat"/>, so the same rules apply
    /// (only the host, never the host's own seat, the core's own notices). Remove is <c>KickSeat(seat, forget: true)</c>:
    /// the phone is closed, the seat is freed, its heroes go to the host, and that device joins again as new
    /// (PIN, Accept) to a clean seat. The page asks "Remove …?" once more before it sends. Only over the sealed link, like Accept.
    ///
    /// Messages from the host's phone: <c>{type:"playFor", seat, on}</c> and <c>{type:"remove", seat}</c>.
    /// Answer to the asking connection only: <c>{type:"hostnote", ok, text}</c>. The new seat picture arrives in
    /// the next view (the core's version moves).
    /// </summary>
    public sealed partial class CoopHub
    {
        private void HostSeatCommand(Conn c, string type, Dictionary<string, string> m)
        {
            if (c.Seat != Session.HostSeat || c.Channel == null) return; // guests and plain links: ignored, as for "join"
            uint raw;
            int seat = TryId(m, "seat", out raw) && raw <= Session.MaxSeats ? (int)raw : 0;
            if (seat == Session.HostSeat) { HostNote(c, false, "That is your own seat."); return; }
            if (seat == 0 || !_session.SeatExists(seat)) { HostNote(c, false, "That player is not here any more."); return; }
            string name = _session.NameOf(seat);
            if (type == "playFor")
            {
                string on;
                m.TryGetValue("on", out on);
                bool want = on == "true";
                ActionResult r = SetTakeover(seat, want);
                _log("host phone: " + (want ? "play for" : "give back to") + " seat " + seat + (r.Ok ? "" : " refused: " + r.Message));
                HostNote(c, r.Ok, r.Ok ? (want ? "You play for " + name + " now." : name + " has control again.") : r.Message);
                return;
            }
            // "remove": disconnect, forget the device and free the seat; the core gives the heroes to the host.
            bool ok = KickSeat(seat, forget: true);
            HostNote(c, ok, ok ? name + " was removed. Their heroes are yours now." : "That player could not be removed.");
        }

        private void HostNote(Conn c, bool ok, string text)
        {
            Send(c, new JsonOut().Obj().Str("type", "hostnote").Bool("ok", ok).Str("text", text).EndObj().ToString());
        }
    }
}
