using System;
using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    // Dibs: a player flags an item in the shared bag as "I'd like that". Purely informational: nothing is ever
    // blocked or reserved. A dibs goes when its item leaves the bag (NoteBag) or its seat is freed.
    public sealed partial class Session
    {
        /// <summary>Most items one seat may have dibs on at once.</summary>
        public const int MaxDibsPerSeat = 32;

        private sealed class DibsEntry { public string ItemKey; public readonly List<int> Seats = new List<int>(); }

        private readonly List<DibsEntry> _dibs = new List<DibsEntry>();
        private HashSet<string> _bagKeys; // null = the bag has not been seen yet

        /// <summary>
        /// Goes up whenever dibs or wishlists change (they do not move <see cref="Version"/>), so the caller
        /// knows when to resend them.
        /// </summary>
        public int ExtrasRevision { get; private set; }

        /// <summary>
        /// The seat calls (on) or withdraws (off) dibs on a bag item. Refused: not seated, bad key, an item not in
        /// the bag (once the bag has been seen), more than <see cref="MaxDibsPerSeat"/>. Calling twice changes nothing.
        /// </summary>
        public ActionResult CallDibs(int seat, string itemKey, bool on)
        {
            var s = GetSeat(seat);
            if (s == null) return Fail(ResultCode.NotYours, "You are not seated.");
            if (!ShortText(itemKey, false)) return Fail(ResultCode.InvalidOption, "That item is not valid.");
            var e = _dibs.Find(x => x.ItemKey == itemKey);
            if (!on)
            {
                if (e != null && e.Seats.Remove(seat))
                {
                    if (e.Seats.Count == 0) _dibs.Remove(e);
                    ExtrasRevision++;
                }
                return Okay("Dibs withdrawn.");
            }
            if (_bagKeys != null && !_bagKeys.Contains(itemKey)) return Fail(ResultCode.InvalidOption, "That item is no longer in the bag.");
            if (e != null && e.Seats.Contains(seat)) return Okay("Dibs called.");
            if (_dibs.FindAll(x => x.Seats.Contains(seat)).Count >= MaxDibsPerSeat) return Fail(ResultCode.Busy, "You have dibs on enough already.");
            if (e == null) _dibs.Add(e = new DibsEntry { ItemKey = itemKey });
            e.Seats.Add(seat);
            MarkPresent(s, true);
            ExtrasRevision++;
            return Okay(e.Seats.Count == 1 ? "Dibs called." : "Dibs called. " + NameOf(e.Seats[0]) + " called it first.");
        }

        /// <summary>
        /// Feed the bag's item keys after every read. Dibs on items no longer there are dropped. When keys move
        /// (an item changed slot), <paramref name="sameItem"/> maps a key to what the item is: a dibs whose key
        /// went follows the one new key of the same item, if there is exactly one. Returns true if dibs changed.
        /// </summary>
        public bool NoteBag(IEnumerable<string> keys, Func<string, string> sameItem = null)
        {
            var now = new HashSet<string>(keys ?? new string[0]);
            var before = _bagKeys;
            _bagKeys = now;
            bool changed = false;
            foreach (var e in new List<DibsEntry>(_dibs))
            {
                if (now.Contains(e.ItemKey)) continue;
                string moved = null;
                if (sameItem != null && before != null)
                {
                    string what = sameItem(e.ItemKey);
                    var fresh = new List<string>();
                    foreach (string k in now)
                        if (!before.Contains(k) && !_dibs.Exists(x => x.ItemKey == k) && sameItem(k) == what) fresh.Add(k);
                    if (fresh.Count == 1) moved = fresh[0];
                }
                if (moved != null) e.ItemKey = moved; else _dibs.Remove(e);
                changed = true;
            }
            if (changed) ExtrasRevision++;
            return changed;
        }

        /// <summary>Every item someone has dibs on, in the order dibs were first called.</summary>
        public List<DibsView> Dibs()
        {
            var list = new List<DibsView>();
            foreach (var e in _dibs) list.Add(new DibsView { ItemKey = e.ItemKey, Seats = new List<int>(e.Seats) });
            return list;
        }

        private void ForgetDibs(int seat)
        {
            foreach (var e in _dibs) if (e.Seats.Remove(seat)) ExtrasRevision++;
            _dibs.RemoveAll(e => e.Seats.Count == 0);
        }
    }
}
