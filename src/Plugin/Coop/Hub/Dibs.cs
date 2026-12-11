using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Dibs on loot: a player flags an item in the shared bag; every phone sees who called it. Purely informational,
    /// never blocks anyone. The core drops a dibs when its item leaves the bag (fed from every bag read here).
    /// Phone: <c>{type:"dibs", item, on}</c>; answer <c>addonnote</c>. State to every phone: <c>{type:"dibs", items:[...]}</c>.
    /// Protocol: docs/protocol-addons.md.
    /// </summary>
    public sealed partial class CoopHub
    {
        private readonly ExtrasFeed _dibsFeed = new ExtrasFeed();
        private PartySnapshot _dibsBagSeen;

        private void DibsMessage(Conn c, Dictionary<string, string> m)
        {
            if (c.Seat == 0) return;
            string item, on;
            m.TryGetValue("item", out item);
            m.TryGetValue("on", out on);
            ActionResult r = _session.CallDibs(c.Seat, item, on != "false");
            AddonNote(c, "dibs", r.Ok, r.Message);
        }

        private void PumpDibs()
        {
            PartySnapshot snap = _partySnap;
            if (snap != null && snap != _dibsBagSeen && snap.Bag != null)
            {
                _dibsBagSeen = snap;
                var keys = new List<string>();
                foreach (ItemLine it in snap.Bag.Items) if (it != null && it.Key != null) keys.Add(it.Key);
                _session.NoteBag(keys, BagItemId);
            }
            PushExtras(_dibsFeed, ExtrasKey(), DibsJson);
        }

        /// <summary>Bag keys are "slot:itemId": what the item is, wherever it lies.</summary>
        private static string BagItemId(string key)
        {
            int cut = key.IndexOf(':');
            return cut < 0 ? key : key.Substring(cut + 1);
        }

        private string DibsJson(int seat)
        {
            var j = new JsonOut().Obj().Str("type", "dibs").Key("items").Arr();
            foreach (DibsView d in _session.Dibs())
            {
                ItemLine it = _partySnap == null || _partySnap.Bag == null ? null : _partySnap.Bag.Find(d.ItemKey);
                j.Obj().Str("key", d.ItemKey).Str("id", it == null ? BagItemId(d.ItemKey) : it.Id);
                if (it != null) j.Str("name", TextClean.Plain(it.Name, it.Id));
                j.Key("seats").Arr();
                foreach (int s in d.Seats) j.Val(s);
                j.EndArr().Key("names").Arr();
                foreach (int s in d.Seats) j.Val(_session.NameOf(s));
                j.EndArr().Bool("yours", d.Seats.Contains(seat)).EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }
    }
}
