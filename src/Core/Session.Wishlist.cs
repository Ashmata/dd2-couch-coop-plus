using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    // Wishlist: each seat marks trinkets it would like, so the partner sees them in the shop. Kept for the run
    // (ClearWishlists at a new run), dropped when the seat is freed. Informational only.
    public sealed partial class Session
    {
        public const int MaxWishes = 24;

        private sealed class Wish { public string Id; public string Label; }

        private readonly Dictionary<int, List<Wish>> _wishes = new Dictionary<int, List<Wish>>();

        /// <summary>
        /// The seat adds (on) or removes (off) a trinket id on its wishlist; <paramref name="label"/> is an optional
        /// display name (max 64 characters). Adding again only updates the label.
        /// </summary>
        public ActionResult SetWish(int seat, string trinketId, bool on, string label = null)
        {
            var s = GetSeat(seat);
            if (s == null) return Fail(ResultCode.NotYours, "You are not seated.");
            if (!ShortText(trinketId, false) || !ShortText(label, true)) return Fail(ResultCode.InvalidOption, "That trinket is not valid.");
            List<Wish> list;
            if (!_wishes.TryGetValue(seat, out list)) _wishes[seat] = list = new List<Wish>();
            var w = list.Find(x => x.Id == trinketId);
            if (!on)
            {
                if (w != null) { list.Remove(w); ExtrasRevision++; }
                return Okay("Taken off your wishlist.");
            }
            if (w != null)
            {
                if (!string.IsNullOrEmpty(label) && label != w.Label) { w.Label = label; ExtrasRevision++; }
                return Okay("On your wishlist.");
            }
            if (list.Count >= MaxWishes) return Fail(ResultCode.Busy, "Your wishlist is full.");
            list.Add(new Wish { Id = trinketId, Label = string.IsNullOrEmpty(label) ? null : label });
            MarkPresent(s, true);
            ExtrasRevision++;
            return Okay("On your wishlist.");
        }

        /// <summary>Every seat's wishlist that is not empty, by seat number.</summary>
        public List<WishlistView> Wishlists()
        {
            var views = new List<WishlistView>();
            for (int i = 1; i <= MaxSeats; i++)
            {
                List<Wish> list;
                if (_seats[i] == null || !_wishes.TryGetValue(i, out list) || list.Count == 0) continue;
                var v = new WishlistView { Seat = i };
                foreach (var w in list) { v.Items.Add(w.Id); v.Labels.Add(w.Label); }
                views.Add(v);
            }
            return views;
        }

        /// <summary>Seats that want that trinket, lowest first (for a shop line: "Quinn wants this").</summary>
        public List<int> WhoWishes(string trinketId)
        {
            var seats = new List<int>();
            foreach (var kv in _wishes) if (kv.Value.Exists(w => w.Id == trinketId)) seats.Add(kv.Key);
            seats.Sort();
            return seats;
        }

        /// <summary>A new run started: every wishlist is emptied.</summary>
        public void ClearWishlists()
        {
            bool any = false;
            foreach (var l in _wishes.Values) if (l.Count > 0) any = true;
            _wishes.Clear();
            if (any) ExtrasRevision++;
        }

        private void ForgetWishlist(int seat)
        {
            List<Wish> list;
            if (_wishes.TryGetValue(seat, out list) && list.Count > 0) ExtrasRevision++;
            _wishes.Remove(seat);
        }
    }
}
