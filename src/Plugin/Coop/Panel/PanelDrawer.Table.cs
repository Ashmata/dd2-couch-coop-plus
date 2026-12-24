using System.Collections.Generic;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;
using D = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelDraw;
using T = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelTokens;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The Players &amp; Settings tab, first part: who is here, the watchers and the heroes (docs/host-panel-flow.md).</summary>
    public sealed partial class PanelDrawer
    {
        /// <summary>The seat whose Remove link was pressed and waits for "Yes, Remove"; 0 = none.</summary>
        private int _removeAsk;

        private float Table(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a)
        {
            float y = 4f;
            y = Group(t, 0f, y, "Who's Here");
            foreach (PanelSeat s in p.Seats)
            {
                if (s == null) continue;
                bool guest = !s.IsHost, on = guest && s.Takeover, away = guest && !s.Connected;
                RemotePanelDevice far = m.Remote == null ? null : m.Remote.Devices.Find(d => d != null && d.Seat == s.Seat);
                D.Badge(t, new Rect(0f, y + 6f, 32f, 32f), s.Seat);
                GUI.Label(new Rect(46f, y, 200f, 24f), T.ElideEnd(s.Name, 18), t.PanelName);
                GUI.Label(new Rect(46f, y + 23f, 200f, 20f), on ? "You play for them" : !guest ? (m.HostOnPhone ? "This PC and your phone" : "This PC") : away ? "Away" : far != null ? "Remote play" : "Connected",
                    on ? t.PanelGold : away ? t.PanelBadLine : guest ? t.PanelGood : t.PanelSub);
                // Gold while the player is away and nobody plays for them: that is the press being suggested.
                if (guest && B.Press(t, new Rect(Wide - 168f, y + 1f, 168f, High), on ? "Give Back" : "Play for Them", true, away && !on) && a.SetTakeover != null) a.SetTakeover(s.Seat, !on);
                // The host's own seat: their phone as the host controller (PanelDrawer.HostQr.cs).
                if (!guest && B.Press(t, new Rect(Wide - 168f, y + 1f, 168f, High), m.HostOnPhone ? "Replace Phone" : "Use My Phone", true, false)) OpenHostQr(m, a);
                y += 50f;
                if (guest)
                {
                    // Remove: the seat is freed, the heroes go to the host, votes stop waiting for this player. One confirm.
                    if (_removeAsk != s.Seat)
                    {
                        if (B.Link(t, new Rect(Wide - 110f, y - 6f, 110f, 26f), "Remove", true)) _removeAsk = s.Seat;
                    }
                    else
                    {
                        GUI.Label(new Rect(46f, y - 6f, Wide - 46f - 230f, 26f), "Remove " + T.ElideEnd(s.Name, 12) + "? Their heroes go to you.", t.PanelSub);
                        if (B.Link(t, new Rect(Wide - 220f, y - 6f, 120f, 26f), "Yes, Remove", true)) { _removeAsk = 0; if (a.Remove != null) a.Remove(s.Seat); }
                        if (B.Link(t, new Rect(Wide - 80f, y - 6f, 80f, 26f), "Keep", true)) _removeAsk = 0;
                    }
                    y += 24f;
                }
                y = Thin(y);
            }
            y = Say(0f, y, Wide, "Play for Them lets you control a player's heroes while they step away. A group vote waits for an away player until you press Play for Them or Remove.", t.PanelSmall) + 12f;
            if (B.Press(t, new Rect(0f, y, Wide, High), "Add Another Player (Connect Tab)", true, false)) Go(PanelTab.Connect);
            y += High;

            if (HasWatchers(m))
            {
                y = Group(t, 0f, y + 24f, "Watching");
                y = Watchers(t, m, a, y, 0f);
            }
            if (m.Share != null && (m.Share.PageOpen || m.Share.On || m.Share.Problem != null) || m.ShareWindowOpen)
            {
                // Started or starting: every control is here too, whichever guide was used (or none).
                y = Group(t, 0f, y + 24f, "Screen Share");
                y = Share(t, m, a, y, 0f);
            }

            y = Group(t, 0f, y + 24f, "Heroes");
            List<PanelHero> heroes = m.Slots ?? p.Party;
            if (heroes.Count == 0) return Say(0f, y, Wide, "Your party shows here once an expedition starts.", t.PanelSmall);
            foreach (PanelHero h in heroes)
            {
                if (h == null) continue;
                bool two = !string.IsNullOrEmpty(h.Cls) && h.Cls != h.Name;
                GUI.Label(new Rect(0f, y + (two ? 0f : 10f), 226f, 24f), T.ElideEnd(h.Name, T.NameMaxChars), t.PanelName);
                if (two) GUI.Label(new Rect(0f, y + 23f, 226f, 20f), T.ElideEnd(h.Cls, 28), t.PanelSub);
                if (B.Owner(t, new Rect(Wide - 186f, y + 1f, 186f, High), h.OwnerSeat, h.OwnerName))
                {
                    if (m.Slots != null) { if (a.CycleSlot != null) a.CycleSlot((int)h.Id); }
                    else if (a.CycleOwner != null) a.CycleOwner(h.Id);
                }
                y = Thin(y + 50f);
            }
            return Say(0f, y, Wide, "Click a player's name to pass that hero to the next player.", t.PanelSmall);
        }

        private static bool HasWatchers(HostPanelModel m)
        {
            if (m.Viewers != null)
                foreach (ViewerDetail v in m.Viewers)
                    if (v != null && v.Approved) return true;
            return false;
        }

        /// <summary>The watchers the host let in, each with Remove.</summary>
        private static float Watchers(PanelTheme t, HostPanelModel m, HostPanelActions a, float y, float x)
        {
            if (m.Viewers == null) return y;
            foreach (ViewerDetail v in m.Viewers)
            {
                if (v == null || !v.Approved) continue;
                GUI.Label(new Rect(x, y, Wide - x - 120f, 24f), T.ElideEnd(v.Name, 22) + (v.Lost ? "  reconnecting" : v.Watching ? "  watching" : "  connecting"), t.PanelSub);
                if (B.Link(t, new Rect(Wide - 110f, y - 2f, 110f, 26f), "Remove", true) && a.RemoveViewer != null) a.RemoveViewer(v.Id);
                y += 30f;
            }
            return y + 4f;
        }
    }
}
