using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Wires <see cref="ScreenFeed"/> (run end, hero death, tutorials, memories, "the Shared Screen needs a click")
    /// into the hub: one read per frame (the feed polls the game itself), one <c>screens</c> message per connection
    /// whenever what that seat sees changed, and the phones' <c>screen</c> messages.
    /// </summary>
    public sealed partial class CoopHub
    {
        /// <summary>Null = no screen cards (the combat-only tests, or no game).</summary>
        public ScreenFeed Screens { get; set; }

        private readonly Dictionary<int, string> _screensSent = new Dictionary<int, string>();
        private int _screensRev = -1;
        private string _screensPhones;

        /// <summary>Seats that have a phone (or browser) connected right now.</summary>
        private List<int> PhoneSeats()
        {
            var seats = new List<int>();
            foreach (var c in _conns.Values)
                if (c.Seat != 0 && !c.Closed && c.HasView && !seats.Contains(c.Seat)) seats.Add(c.Seat);
            seats.Sort();
            return seats;
        }

        private void PumpScreens(long now)
        {
            if (Screens == null) return;
            Screens.Update(now, _tracker.Snapshot, _partySnap);
            List<int> phones = PhoneSeats();
            string sig = string.Join(",", phones);
            bool changed = Screens.Rev != _screensRev || sig != _screensPhones;
            _screensRev = Screens.Rev;
            _screensPhones = sig;
            Dictionary<int, string> bySeat = null;
            var live = new HashSet<int>();
            foreach (var c in _conns.Values)
            {
                if (c.Seat == 0 || c.Closed || !c.HasView) continue;
                live.Add(c.Id);
                string was;
                bool known = _screensSent.TryGetValue(c.Id, out was);
                if (known && !changed) continue;
                if (bySeat == null) bySeat = new Dictionary<int, string>();
                string json;
                if (!bySeat.TryGetValue(c.Seat, out json)) bySeat[c.Seat] = json = Screens.JsonFor(c.Seat, phones);
                if (known && json == was) continue;
                _screensSent[c.Id] = json;
                Send(c, json);
            }
            if (_screensSent.Count > live.Count)
                foreach (int id in new List<int>(_screensSent.Keys)) if (!live.Contains(id)) _screensSent.Remove(id);
        }

        private void ScreenMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0 || Screens == null) return;
            string answer = Screens.Handle(c.Seat, m, PhoneSeats());
            if (answer != null) Send(c, answer);
        }
    }
}
