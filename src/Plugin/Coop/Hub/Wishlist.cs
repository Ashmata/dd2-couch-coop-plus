using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Wishlist: each player marks trinkets (by item id, as in the shop's offers) they want, so the partner sees it
    /// in the shop. Kept for the run: emptied when hero selection for a new run starts (the same signal that resets
    /// the Inn's shares), and per seat when the seat is freed.
    /// Phone: <c>{type:"wish", item, name?, on}</c>; answer <c>addonnote</c>. State to every phone: <c>{type:"wishlist", lists:[...]}</c>.
    /// Protocol: docs/protocol-addons.md.
    /// </summary>
    public sealed partial class CoopHub
    {
        private readonly ExtrasFeed _wishFeed = new ExtrasFeed();
        private bool _wishNewRunSeen;

        private void WishMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0) return;
            string item, name, on;
            m.TryGetValue("item", out item);
            m.TryGetValue("name", out name);
            m.TryGetValue("on", out on);
            if (name != null) name = TextClean.Plain(name, null);
            ActionResult r = _session.SetWish(c.Seat, item, on != "false", name);
            AddonNote(c, "wish", r.Ok, r.Message);
        }

        private void PumpWishlist()
        {
            bool choosing = Camp != null && Camp.ChoosingHeroes;
            if (choosing && !_wishNewRunSeen) _session.ClearWishlists();
            _wishNewRunSeen = choosing;
            PushExtras(_wishFeed, ExtrasKey(), WishlistJson);
        }

        private string WishlistJson(int seat)
        {
            var j = new JsonOut().Obj().Str("type", "wishlist").Key("lists").Arr();
            foreach (WishlistView w in _session.Wishlists())
            {
                j.Obj().Num("seat", w.Seat).Str("name", _session.NameOf(w.Seat)).Bool("yours", w.Seat == seat).Key("items").Arr();
                for (int i = 0; i < w.Items.Count; i++)
                {
                    j.Obj().Str("id", w.Items[i]);
                    if (w.Labels[i] != null) j.Str("name", w.Labels[i]);
                    j.EndObj();
                }
                j.EndArr().EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }
    }
}
