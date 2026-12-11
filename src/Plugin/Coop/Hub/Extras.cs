using System;
using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// The table extras' share of each frame (signals, dibs, wishlist: Hub/Signals.cs, Hub/Dibs.cs, ...), and a
    /// small helper that sends a state message to every phone whenever what that seat would get has changed.
    /// </summary>
    public sealed partial class CoopHub
    {
        /// <summary>One state message kind: what each connection was last sent.</summary>
        private sealed class ExtrasFeed
        {
            public readonly Dictionary<int, string> Sent = new Dictionary<int, string>();
            public long Key = long.MinValue;
            public string Conns;
        }

        private string _extrasConns;

        private void PumpExtras(long now)
        {
            DeliverSignals();
            var sb = new StringBuilder();
            foreach (var c in _conns.Values)
                if (c.Seat != 0 && !c.Closed && c.HasView) sb.Append(c.Id).Append(':').Append(c.Seat).Append(',');
            _extrasConns = sb.ToString();
            PumpDibs();
            PumpWishlist();
        }

        /// <summary>
        /// Sends <paramref name="jsonFor"/>(seat) to every seated connection with a view, when <paramref name="key"/>
        /// or the connections changed and the text differs from what that connection last got.
        /// </summary>
        private void PushExtras(ExtrasFeed f, long key, Func<int, string> jsonFor)
        {
            if (key == f.Key && _extrasConns == f.Conns) return;
            f.Key = key;
            f.Conns = _extrasConns;
            var bySeat = new Dictionary<int, string>();
            var live = new HashSet<int>();
            foreach (var c in _conns.Values)
            {
                if (c.Seat == 0 || c.Closed || !c.HasView) continue;
                live.Add(c.Id);
                string json, was;
                if (!bySeat.TryGetValue(c.Seat, out json)) bySeat[c.Seat] = json = jsonFor(c.Seat);
                if (f.Sent.TryGetValue(c.Id, out was) && was == json) continue;
                f.Sent[c.Id] = json;
                Send(c, json);
            }
            if (f.Sent.Count > live.Count)
                foreach (int id in new List<int>(f.Sent.Keys)) if (!live.Contains(id)) f.Sent.Remove(id);
        }

        private long ExtrasKey() { return (long)_session.Version * 1000003L + _session.ExtrasRevision; }
    }
}
